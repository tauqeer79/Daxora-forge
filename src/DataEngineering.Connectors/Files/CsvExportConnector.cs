using System.Globalization;
using System.Text;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Files;

/// <summary>
/// File destination: writes one UTF-8 CSV per target table under the Runtime agent's output root
/// (Agent:OutputRoot). Users choose only a folder name, never a path.
/// </summary>
public sealed class CsvExportConnector : IConnector, ITargetConnector
{
    public const string Key = "csvexport";
    public const string OutputRootSetting = "__outputRoot";

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "File export folder (CSV or Excel)", "File", ConnectionRole.Destination,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.Write | ConnectorCapabilities.BulkWrite,
        [
            new("folder", "Folder name", FieldKind.Text, Required: true, Placeholder: "curated_exports",
                Help: "A folder under the Runtime agent's output root. Letters, digits, dash and underscore only."),
            new("format", "File format", FieldKind.Choice, Default: "CSV", Choices: ["CSV", "Excel"],
                Help: "CSV: UTF-8, any size, Append allowed. Excel: one .xlsx with a worksheet named after the table, up to 1,048,575 rows, Replace only."),
        ],
        [],
        "Writes one file per target table (UTF-8 CSV or Excel .xlsx) on the Runtime agent's server.");

    public static string FolderName(ConnectorContext c)
    {
        var folder = c.Get("folder");
        if (!System.Text.RegularExpressions.Regex.IsMatch(folder, "^[A-Za-z0-9_-]{1,64}$"))
            throw new ArgumentException("Folder name may contain only letters, digits, dash and underscore (1 to 64 characters).");
        return folder;
    }

    public Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var folder = FolderName(context);
        var root = context.Get(OutputRootSetting);
        if (root.Length == 0)
            return Task.FromResult(new ConnectionTestResult(true, $"Folder name '{folder}' is valid. Files are written on the Runtime agent under its output root."));
        var dir = Path.Combine(root, folder);
        Directory.CreateDirectory(dir);
        var probe = Path.Combine(dir, $".probe-{Guid.NewGuid():N}");
        File.WriteAllText(probe, "ok");
        File.Delete(probe);
        return Task.FromResult(new ConnectionTestResult(true, $"{dir} is writable."));
    }

    public Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct) =>
        Task.FromResult(new DiscoveryResult([], false, "Export folders are destinations only."));

    public string NativeTypeFor(ColumnType type) => type.Type switch
    {
        CanonicalType.Date => "text (yyyy-MM-dd)",
        CanonicalType.DateTime => "text (ISO 8601)",
        _ => "text"
    };

    public Task<ITableWriter> OpenWriterAsync(ConnectorContext context, TargetTableSpec spec, CancellationToken ct)
    {
        var root = context.Get(OutputRootSetting);
        if (root.Length == 0) throw new InvalidOperationException("CSV export runs only on a Runtime agent with Agent:OutputRoot configured.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(spec.Table, "^[A-Za-z0-9_.-]{1,100}$") || spec.Table.Contains(".."))
            throw new ArgumentException("Target table name for a CSV export may contain letters, digits, dot, dash and underscore only.");
        var dir = Path.Combine(root, FolderName(context));
        return Task.FromResult<ITableWriter>(context.Get("format", "CSV") == "Excel"
            ? new XlsxFileWriter(Path.Combine(dir, spec.Table + ".xlsx"), spec, spec.Table)
            : new CsvFileWriter(Path.Combine(dir, spec.Table + ".csv"), spec));
    }
}

/// <summary>Replace and Recreate write to a temp file swapped in on completion; Append truncates back on failure. Either way a failed run leaves the old file.</summary>
internal sealed class CsvFileWriter(string path, TargetTableSpec spec) : ITableWriter
{
    private StreamWriter? _out;
    private string _writingTo = "";
    private bool _completed;
    private FileStream? _writerLease;

    public async Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var notes = new List<string>();
        var header = string.Join(",", spec.Columns.Select(c => Escape(c.Name)));
        if (spec.WriteMode == WriteMode.Upsert)
            throw new InvalidOperationException("CSV export folders do not support Upsert. Use Append or Replace.");
        ct.ThrowIfCancellationRequested();
        // Keep a stable lock inode. Removing it would allow a competing writer on Unix.
        _writerLease = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        _writingTo = path + ".writing";
        if (spec.WriteMode == WriteMode.Append && File.Exists(path))
        {
            using (var r = new StreamReader(path))
            {
                var existing = r.ReadLine() ?? "";
                if (existing != header)
                    throw new InvalidOperationException($"{Path.GetFileName(path)} has different columns ({existing}). Use Replace or Recreate.");
            }
            await using (var prior = File.OpenRead(path))
            await using (var stage = File.Create(_writingTo))
            {
                await prior.CopyToAsync(stage, ct);
                prior.Position = prior.Length - 1;
                if (prior.ReadByte() is not (10 or 13)) stage.WriteByte(10);
            }
            _out = new StreamWriter(_writingTo, append: true, new UTF8Encoding(false));
            notes.Add($"Appending to {path}.");
        }
        else
        {
            if (!File.Exists(path) && !spec.CreateIfMissing && spec.WriteMode == WriteMode.Append)
                throw new InvalidOperationException($"{path} does not exist and 'create if missing' is off.");
            _out = new StreamWriter(_writingTo, append: false, new UTF8Encoding(false)) { NewLine = "\n" };
            _out.WriteLine(header);
            notes.Add($"Writing {path} (replaced on success).");
        }
        return notes;
    }

    public async Task WriteBatchAsync(IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            for (var i = 0; i < row.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Escape(Format(row[i], spec.Columns[i].Type)));
            }
            sb.Append('\n');
        }
        await _out!.WriteAsync(sb, ct);
        _written += rows.Count;
    }

    private long _written;


    public async Task<WriteSummary> CompleteAsync(CancellationToken ct)
    {
        await _out!.FlushAsync(ct);
        await LoadFaults.AtAsync(LoadFaults.BeforeCommit);
        await _out.DisposeAsync();
        _out = null;
        ct.ThrowIfCancellationRequested();
        File.Move(_writingTo, path, overwrite: true);
        _completed = true;
        await LoadFaults.AtAsync(LoadFaults.AfterCommit);
        return new WriteSummary(_written, 0);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_out is not null) await _out.DisposeAsync();
            if (!_completed && _writerLease is not null && _writingTo.EndsWith(".writing")) File.Delete(_writingTo);
        }
        finally { _writerLease?.Dispose(); _writerLease = null; }
    }

    private static string Format(object? v, ColumnType t) => v switch
    {
        null => "",
        DateTime d when t.Type == CanonicalType.Date => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.ToString("O", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        byte[] bytes => Convert.ToBase64String(bytes),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? ""
    };

    private static string Escape(string s) =>
        s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
