using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using ClosedXML.Excel;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Files;

/// <summary>Setting keys shared by file connectors. "filePath" is resolved server-side from the stored upload; users never type a path.</summary>
public static class FileSettings
{
    public const string StoredFile = "file";
    public const string ResolvedPath = "filePath";
    public const string OriginalName = "originalName";

    public static string RequirePath(ConnectorContext c)
    {
        var path = c.Get(ResolvedPath);
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            throw new FileNotFoundException("The uploaded file is no longer on the server. Upload it again.");
        return path;
    }
}

public sealed class ExcelConnector : IConnector, ISourceConnector
{
    public const string Key = "excel";

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "Excel", "File", ConnectionRole.Source,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read,
        [
            new(FileSettings.StoredFile, "Workbook", FieldKind.UploadedFile, Required: true),
            new("headerRow", "Header row", FieldKind.Number, Default: "1",
                Help: "Use 0 for each sheet's first populated row. A single declared Excel table can supply its header row."),
        ],
        [".xlsx", ".xlsm"],
        "Excel 2007+ workbooks (.xlsx, .xlsm). Each worksheet is one object.");

    public Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var path = FileSettings.RequirePath(context);
        using var wb = new XLWorkbook(path);
        var sheets = wb.Worksheets.Count();
        var size = new FileInfo(path).Length;
        return Task.FromResult(new ConnectionTestResult(true,
            $"Workbook opened: {sheets} worksheet(s), {size / 1024.0 / 1024.0:0.0} MB.", null, sw.Elapsed));
    }

    public Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct)
    {
        var path = FileSettings.RequirePath(context);
        var header = Math.Max(0, context.GetInt("headerRow") ?? 1);
        // Fast path: sheet names and sizes straight from the file's index, without loading every cell (seconds for a large workbook).
        if (header > 0 && XlsxIndex.TryRead(path) is { } quick)
            return Task.FromResult(new DiscoveryResult(quick.Select(q => new CatalogObject(q.Name, q.Name, "Worksheet", null, q.Rows is { } r ? Math.Max(0, r - Math.Max(0L, header - q.StartRow + 1)) : null, q.Cols)).ToList(), false,
                $"Row counts exclude the header row ({header})."));
        using var wb = new XLWorkbook(path);
        var list = new List<CatalogObject>();
        foreach (var ws in wb.Worksheets)
        {
            ct.ThrowIfCancellationRequested();
            var used = ws.RangeUsed();
            long? rows = used is null ? 0 : Math.Max(0, used.LastRow().RowNumber() -
                Math.Max(used.FirstRow().RowNumber() - 1, Header(ws, header)));
            int? cols = used?.ColumnCount() ?? 0;
            list.Add(new(ws.Name, ws.Name, "Worksheet", null, rows, cols));
        }
        return Task.FromResult(new DiscoveryResult(list, false, "Estimated worksheet rows exclude headers and may include blank lines."));
    }

    private static int Header(IXLWorksheet ws, int row)
    {
        if (row > 0) return row;
        var tables = ws.Tables.Where(t=>t.ShowHeaderRow).Take(2).ToList();
        if (tables.Count == 1 && ws.LastRowUsed()?.RowNumber() == tables[0].RangeAddress.LastAddress.RowNumber &&
            !tables[0].ShowTotalsRow && ws.FirstColumnUsed()?.ColumnNumber()==tables[0].RangeAddress.FirstAddress.ColumnNumber &&
            ws.LastColumnUsed()?.ColumnNumber()==tables[0].RangeAddress.LastAddress.ColumnNumber)
            return tables[0].RangeAddress.FirstAddress.RowNumber;
        return ws.FirstRowUsed()?.RowNumber() ?? 1;
    }

    public Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        var maxRows = options.MaxRows;
        var path = FileSettings.RequirePath(context);
        var header = Math.Max(0, context.GetInt("headerRow") ?? 1);
        var wb = new XLWorkbook(path);
        try
        {
            var ws = wb.Worksheets.FirstOrDefault(w => w.Name == objectPath)
                     ?? throw new ArgumentException($"Worksheet '{objectPath}' was not found in the workbook.");
            return Task.FromResult<IRowReader>(new ExcelRowReader(wb, ws, Header(ws,header), maxRows));
        }
        catch
        {
            wb.Dispose();
            throw;
        }
    }
}

/// <summary>Reads one worksheet. ClosedXML loads the workbook into memory, so very large sheets should be saved as CSV.</summary>
internal sealed class ExcelRowReader : IRowReader
{
    private readonly XLWorkbook _wb;
    private readonly IXLRange? _range;
    private readonly int _headerRow;
    private readonly long? _max;

    public ExcelRowReader(XLWorkbook wb, IXLWorksheet ws, int headerRow, long? max)
    {
        _wb = wb;
        _range = ws.RangeUsed();
        _headerRow = headerRow;
        _max = max;
        var names = new List<string>();
        if (_range is not null)
        {
            var head = _range.Rows().FirstOrDefault(r => r.RowNumber() == headerRow);
            for (var c = 1; c <= _range.ColumnCount(); c++)
                names.Add(head is null ? "" : head.Cell(c).GetFormattedString());
        }
        Columns = FileColumns.Normalise(names).Select(n => new SourceColumn(n, ColumnType.Text(), true, "cell", false)).ToList();
    }

    public IReadOnlyList<SourceColumn> Columns { get; }
    public bool FilterPushedDown => false;

    public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        if (_range is null) yield break;
        long count = 0;
        foreach (var row in _range.Rows())
        {
            if (row.RowNumber() <= _headerRow) continue;
            ct.ThrowIfCancellationRequested();
            var values = new object?[Columns.Count];
            var any = false;
            for (var c = 0; c < values.Length; c++)
            {
                values[c] = CellValue(row.Cell(c + 1));
                any |= values[c] is not null;
            }
            if (!any) continue;
            yield return values;
            if (_max is { } m && ++count >= m) yield break;
            if ((count & 0x3FF) == 0) await Task.Yield();
        }
    }

    private static object? CellValue(IXLCell cell) => cell.DataType switch
    {
        XLDataType.Blank => null,
        XLDataType.Number => cell.GetDouble(),
        XLDataType.Boolean => cell.GetBoolean(),
        XLDataType.DateTime => cell.GetDateTime(),
        XLDataType.TimeSpan => cell.GetTimeSpan().ToString(),
        XLDataType.Error => throw new InvalidDataException($"Excel cell {cell.Address} contains an error. Correct it before importing."),
        _ => cell.GetString()
    };

    public ValueTask DisposeAsync()
    {
        _wb.Dispose();
        return ValueTask.CompletedTask;
    }
}

internal static class FileColumns
{
    /// <summary>Blank headers become Column_N; duplicates get a numeric suffix. Order is preserved.</summary>
    public static List<string> Normalise(IEnumerable<string> raw)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        var i = 0;
        foreach (var r in raw)
        {
            i++;
            var name = string.IsNullOrWhiteSpace(r) ? $"Column_{i}" : r.Trim();
            var candidate = name;
            for (var n = 2; !used.Add(candidate); n++) candidate = $"{name}_{n}";
            result.Add(candidate);
        }
        return result;
    }
}

public sealed class CsvConnector : IConnector, ISourceConnector
{
    public const string Key = "csv";

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "CSV", "File", ConnectionRole.Source,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.BulkRead,
        [
            new(FileSettings.StoredFile, "File", FieldKind.UploadedFile, Required: true),
            new("delimiter", "Delimiter", FieldKind.Choice, Default: "Comma", Choices: ["Comma", "Semicolon", "Tab", "Pipe"]),
            new("hasHeader", "First row is a header", FieldKind.Boolean, Default: "true"),
            new("encoding", "Encoding", FieldKind.Choice, Default: "UTF-8", Choices: ["UTF-8", "UTF-16", "Windows-1252", "ISO-8859-1"]),
        ],
        [".csv", ".txt"],
        "Delimited text files with quoted fields (RFC 4180).");

    private static Encoding GetEncoding(ConnectorContext c) => c.Get("encoding", "UTF-8") switch
    {
        "UTF-16" => Encoding.Unicode,
        "Windows-1252" => CodePagesOrLatin1(1252),
        "ISO-8859-1" => Encoding.Latin1,
        _ => new UTF8Encoding(false, throwOnInvalidBytes:true)
    };

    private static Encoding CodePagesOrLatin1(int codePage)
    {
        return CodePagesEncodingProvider.Instance.GetEncoding(codePage)
            ?? throw new InvalidOperationException("The configured code page is unavailable.");
    }

    public static CsvRecordReader Open(ConnectorContext c)
    {
        var path = FileSettings.RequirePath(c);
        var reader = new StreamReader(path, GetEncoding(c), detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);
        return new CsvRecordReader(reader, CsvRecordReader.ParseDelimiter(c.Get("delimiter", "Comma")));
    }

    public Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        using var csv = Open(context);
        var first = csv.Read();
        if (first is null)
            return Task.FromResult(new ConnectionTestResult(false, "The file is empty.", null, sw.Elapsed));
        return Task.FromResult(new ConnectionTestResult(true,
            $"File readable: {first.Count} column(s) in the first row.", null, sw.Elapsed));
    }

    public Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct)
    {
        var name = context.Get(FileSettings.OriginalName, Path.GetFileName(FileSettings.RequirePath(context)));
        using var csv = Open(context);
        var first = csv.Read();
        long rows = 0;
        while (csv.ReadData(first?.Count ?? 0) is not null)
        {
            rows++;
            if ((rows & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
        }
        if (first is not null && !context.GetBool("hasHeader", true)) rows++;
        var obj = new CatalogObject(name, name, "File", null, rows, first?.Count ?? 0);
        return Task.FromResult(new DiscoveryResult([obj], false, "Row count is exact (full file scan)."));
    }

    public Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        var maxRows = options.MaxRows;
        var csv = Open(context);
        try
        {
            var first = csv.Read() ?? [];
            var hasHeader = context.GetBool("hasHeader", true);
            var names = hasHeader ? FileColumns.Normalise(first) : FileColumns.Normalise(first.Select(_ => ""));
            return Task.FromResult<IRowReader>(new CsvRowReader(csv, names, hasHeader ? null : first, maxRows));
        }
        catch
        {
            csv.Dispose();
            throw;
        }
    }
}

internal sealed class CsvRowReader(CsvRecordReader csv, List<string> names, List<string>? firstDataRow, long? max) : IRowReader
{
    public IReadOnlyList<SourceColumn> Columns { get; } = names.Select(n => new SourceColumn(n, ColumnType.Text(), true, "text", false)).ToList();
    public bool FilterPushedDown => false;

    public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        long count = 0;
        var width = Columns.Count;
        if (firstDataRow is not null)
        {
            yield return Shape(firstDataRow, width);
            if (max is { } m0 && ++count >= m0) yield break;
        }
        while (csv.ReadData(width) is { } record)
        {
            yield return Shape(record, width);
            if (max is { } m && ++count >= m) yield break;
            if ((count & 0xFFF) == 0) { ct.ThrowIfCancellationRequested(); await Task.Yield(); }
        }
    }

    /// <summary>Short rows are padded with nulls; extra fields are rejected before shaping.</summary>
    private static object?[] Shape(List<string> record, int width)
    {
        var row = new object?[width];
        for (var i = 0; i < width && i < record.Count; i++) row[i] = record[i];
        return row;
    }

    public ValueTask DisposeAsync()
    {
        csv.Dispose();
        return ValueTask.CompletedTask;
    }
}


/// <summary>Reads an .xlsx file's sheet list and each sheet's used range (the &lt;dimension&gt; at the top of the sheet) without parsing cells.</summary>
internal static class XlsxIndex
{
    public sealed record Sheet(string Name, long? Rows, int? Cols, long StartRow);

    public static List<Sheet>? TryRead(string path)
    {
        try
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(path);
            var wbEntry = zip.GetEntry("xl/workbook.xml"); var relEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
            if (wbEntry is null || relEntry is null) return null;
            System.Xml.Linq.XDocument Load(System.IO.Compression.ZipArchiveEntry e) { using var st = e.Open(); return System.Xml.Linq.XDocument.Load(st); }
            var rels = Load(relEntry).Root!.Elements().ToDictionary(e => (string)e.Attribute("Id")!, e => (string)e.Attribute("Target")!);
            var result = new List<Sheet>();
            foreach (var sh in Load(wbEntry).Descendants().Where(e => e.Name.LocalName == "sheet"))
            {
                var name = (string?)sh.Attribute("name") ?? "";
                var rid = sh.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
                if (rid is null || !rels.TryGetValue(rid, out var target)) return null;
                var entryName = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
                var entry = zip.GetEntry(entryName);
                if (entry is null) return null;
                var (rows, cols, start) = Dimension(entry);
                if (rows is null) return null;   // no dimension recorded: fall back to the full reader
                result.Add(new(name, rows, cols, start));
            }
            return result;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Rows and columns of the used range from &lt;dimension ref="A1:V162995"/&gt;, read from the first elements only.</summary>
    private static (long? Rows, int? Cols, long StartRow) Dimension(System.IO.Compression.ZipArchiveEntry entry)
    {
        using var st = entry.Open();
        using var xr = System.Xml.XmlReader.Create(st, new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit });
        while (xr.Read())
        {
            if (xr.NodeType != System.Xml.XmlNodeType.Element) continue;
            if (xr.LocalName == "sheetData") return (null, null, 1);
            if (xr.LocalName != "dimension") continue;
            var refv = xr.GetAttribute("ref") ?? "";
            var parts = refv.Split(':');
            var end = parts[^1];
            var m = System.Text.RegularExpressions.Regex.Match(end, "^([A-Z]+)([0-9]+)$");
            if (!m.Success) return (null, null, 1);
            var col = m.Groups[1].Value.Aggregate(0, (a, ch) => a * 26 + (ch - 'A' + 1));
            var startRow = parts.Length > 1 && System.Text.RegularExpressions.Regex.Match(parts[0], "[0-9]+$") is { Success: true } sm ? long.Parse(sm.Value) : 1;
            var startCol = parts.Length > 1 && System.Text.RegularExpressions.Regex.Match(parts[0], "^[A-Z]+") is { Success: true } sc ? sc.Value.Aggregate(0, (a, ch) => a * 26 + (ch - 'A' + 1)) : 1;
            return (long.Parse(m.Groups[2].Value) - startRow + 1, col - startCol + 1, startRow);
        }
        return (null, null, 1);
    }
}
