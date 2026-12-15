using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Rest;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Files;

/// <summary>
/// JSON files: an array of records (streamed), JSON Lines (one record per line, streamed), or a document with the
/// records at a JSON path. Nested objects become dotted columns, as for REST sources.
/// </summary>
public sealed class JsonFileConnector : IConnector, ISourceConnector
{
    public const string Key = "json";

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "JSON file", "File", ConnectionRole.Source,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.BulkRead,
        [
            new(FileSettings.StoredFile, "File", FieldKind.UploadedFile, Required: true),
            new("recordsPath", "Records at JSON path", FieldKind.Text, Placeholder: "data.items",
                Help: "Blank when the file is an array of records or JSON Lines (one record per line)."),
        ],
        [".json", ".jsonl", ".ndjson"],
        "JSON arrays, JSON Lines and nested documents; nested fields become columns.");

    private static string Name(ConnectorContext c) => c.Get(FileSettings.OriginalName, Path.GetFileName(FileSettings.RequirePath(c)));

    public async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var n = 0;
        await foreach (var _ in Records(context, ct)) if (++n >= 100) break;
        return new(n > 0, n > 0 ? $"File readable: {(n >= 100 ? "100+" : n.ToString())} record(s) found." : "No records found. Check 'Records at JSON path'.", null, sw.Elapsed);
    }

    public Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct) =>
        Task.FromResult(new DiscoveryResult([new CatalogObject(Name(context), Name(context), "File", null, null, null)], false));

    public async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (options.Query is not null) throw new NotSupportedException("JSON files do not accept SQL queries.");
        var sample = new List<JsonElement>();
        await foreach (var r in Records(context, ct)) { sample.Add(r); if (sample.Count >= RestConnector.SchemaSampleRecords) break; }
        return new JsonRowReader(RestConnector.InferColumns(sample), Records(context, ct), options.MaxRows);
    }

    internal static async IAsyncEnumerable<JsonElement> Records(ConnectorContext c, [EnumeratorCancellation] CancellationToken ct)
    {
        var path = FileSettings.RequirePath(c);
        var recordsPath = c.Get("recordsPath");
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        var first = FirstNonSpace(fs);
        fs.Position = 0;
        if (recordsPath.Length == 0 && first == '[')
        {
            await foreach (var e in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(fs, cancellationToken: ct)) yield return e;
            yield break;
        }
        if (recordsPath.Length == 0 && first == '{' && IsJsonLines(path))
        {
            using var reader = new StreamReader(fs);
            string? line;
            var n = 0;
            while ((line = await reader.ReadLineAsync(ct)) is not null)
            {
                n++;
                if (line.Trim().Length == 0) continue;
                JsonElement e;
                try { e = JsonDocument.Parse(line).RootElement.Clone(); }
                catch (JsonException ex) { throw new InvalidDataException($"Line {n} is not valid JSON: {ex.Message}"); }
                yield return e;
            }
            yield break;
        }
        // A document: records at a path (the whole file is parsed; very large files should be JSON Lines).
        using var doc = await JsonDocument.ParseAsync(fs, cancellationToken: ct);
        var arr = recordsPath.Length == 0 ? doc.RootElement : RestConnector.At(doc.RootElement, recordsPath);
        if (arr is not { ValueKind: JsonValueKind.Array } a)
            throw new InvalidDataException(recordsPath.Length == 0 ? "The file is a JSON object; set 'Records at JSON path' to its array of records." : $"No array at '{recordsPath}'.");
        foreach (var e in a.EnumerateArray()) yield return e.Clone();
    }

    private static int FirstNonSpace(Stream s)
    {
        int b;
        while ((b = s.ReadByte()) >= 0) if (!char.IsWhiteSpace((char)b) && b != 0xEF && b != 0xBB && b != 0xBF) return b;
        return -1;
    }

    private static bool IsJsonLines(string path)
    {
        using var r = new StreamReader(path);
        var first = r.ReadLine()?.Trim() ?? "";
        var second = r.ReadLine()?.Trim() ?? "";
        return first.StartsWith('{') && first.EndsWith('}') && (second.Length == 0 || second.StartsWith('{'));
    }
}

internal sealed class JsonRowReader(IReadOnlyList<SourceColumn> columns, IAsyncEnumerable<JsonElement> records, long? maxRows) : IRowReader
{
    public IReadOnlyList<SourceColumn> Columns { get; } = columns;
    public bool FilterPushedDown => false;

    public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var index = Columns.Select((c, i) => (c.Name, i)).ToDictionary(x => x.Name, x => x.i);
        long n = 0;
        await foreach (var r in records.WithCancellation(ct))
        {
            if (maxRows is { } m && n++ >= m) yield break;
            var values = new object?[Columns.Count];
            if (r.ValueKind == JsonValueKind.Object)
            {
                var flat = new Dictionary<string, JsonElement>();
                RestConnector.Flatten(r, "", flat);
                foreach (var (k, v) in flat) if (index.TryGetValue(k, out var i)) values[i] = RestConnector.Value(v, Columns[i]);
            }
            yield return values;
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
/// Apache Parquet files through Parquet.Net (loaded by reflection, so the code does not bind to one library version's
/// API). Row groups are read one at a time, so memory is bounded by the largest row group.
/// </summary>
public sealed class ParquetConnector : IConnector, ISourceConnector
{
    public const string Key = "parquet";

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "Parquet file", "File", ConnectionRole.Source,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.BulkRead,
        [new(FileSettings.StoredFile, "File", FieldKind.UploadedFile, Required: true)],
        [".parquet"],
        "Apache Parquet (flat columns; nested lists and maps are read as text).");

    private static Assembly Lib() =>
        AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Parquet") ?? Assembly.Load("Parquet");

    internal static async Task<(dynamic Reader, Stream Stream)> OpenAsync(string path, CancellationToken ct)
    {
        var type = Lib().GetType("Parquet.ParquetReader") ?? throw new InvalidOperationException("The Parquet library is not installed with this program.");
        var create = type.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m => m.Name == "CreateAsync" && m.GetParameters().FirstOrDefault()?.ParameterType == typeof(Stream))
                     ?? throw new InvalidOperationException("Unsupported Parquet library version.");
        var stream = File.OpenRead(path);
        var args = create.GetParameters().Select((p, i) => i == 0 ? stream : p.ParameterType == typeof(CancellationToken) ? ct : p.HasDefaultValue ? p.DefaultValue : null).ToArray();
        var task = (Task)create.Invoke(null, args)!;
        await task;
        return (task.GetType().GetProperty("Result")!.GetValue(task)!, stream);
    }

    public async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var (reader, stream) = await OpenAsync(FileSettings.RequirePath(context), ct);
        await using var _ = stream;
        using var __ = (IDisposable)reader;
        object[] fields = ((Array)reader.Schema.GetDataFields()).Cast<object>().ToArray();
        return new(true, $"Parquet readable: {fields.Length} column(s), {(int)reader.RowGroupCount} row group(s).", null, sw.Elapsed);
    }

    public Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct)
    {
        var name = context.Get(FileSettings.OriginalName, Path.GetFileName(FileSettings.RequirePath(context)));
        return Task.FromResult(new DiscoveryResult([new CatalogObject(name, name, "File", null, null, null)], false));
    }

    public async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (options.Query is not null) throw new NotSupportedException("Parquet files do not accept SQL queries.");
        var (reader, stream) = await OpenAsync(FileSettings.RequirePath(context), ct);
        object[] fields = ((Array)reader.Schema.GetDataFields()).Cast<object>().ToArray();
        var columns = fields.Select(f =>
        {
            dynamic d = f;
            Type clr = Nullable.GetUnderlyingType((Type)d.ClrType) ?? (Type)d.ClrType;
            return new SourceColumn((string)d.Name, Data.AdoRowReader.MapClrType(clr, null, 38, 10), true, clr.Name, true);
        }).ToList();
        return new ParquetRowReader(reader, stream, fields, columns, options.MaxRows);
    }
}

internal sealed class ParquetRowReader(dynamic reader, Stream stream, object[] fields, IReadOnlyList<SourceColumn> columns, long? maxRows) : IRowReader
{
    public IReadOnlyList<SourceColumn> Columns { get; } = columns;
    public bool FilterPushedDown => false;

    public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        long n = 0;
        int groups = reader.RowGroupCount;
        for (var g = 0; g < groups; g++)
        {
            dynamic group = reader.OpenRowGroupReader(g);
            try
            {
                var data = new Array[fields.Length];
                for (var c = 0; c < fields.Length; c++)
                {
                    Task task = group.ReadColumnAsync((dynamic)fields[c], ct);
                    await task;
                    dynamic column = task.GetType().GetProperty("Result")!.GetValue(task)!;
                    data[c] = (Array)column.Data;
                }
                var rows = data.Length == 0 ? 0 : data[0].Length;
                for (var r = 0; r < rows; r++)
                {
                    if (maxRows is { } m && n++ >= m) yield break;
                    var values = new object?[fields.Length];
                    for (var c = 0; c < fields.Length; c++)
                        values[c] = data[c].GetValue(r) switch { DateTimeOffset o => o.UtcDateTime, var v => v };
                    yield return values;
                }
            }
            finally { ((IDisposable)group).Dispose(); }
        }
    }

    public async ValueTask DisposeAsync()
    {
        ((IDisposable)reader).Dispose();
        await stream.DisposeAsync();
    }
}
