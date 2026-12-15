using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Files;

/// <summary>
/// Writes an Excel workbook (.xlsx, one worksheet) without a third-party library: rows stream into the sheet XML on disk,
/// and the Office Open XML package is assembled on completion. Numbers stay numbers, dates are real Excel dates
/// (formatted), text is stored inline, the header row is bold and frozen. Replace semantics: the file appears only
/// when the load completes. At most 1,048,575 data rows (Excel's limit).
/// </summary>
public sealed class XlsxFileWriter(string path, TargetTableSpec spec, string sheetName = "Data") : ITableWriter
{
    public const int MaxRows = 1_048_575;
    private string _sheetXml = "";
    private XmlWriter? _xml;
    private FileStream? _file;
    private long _written;
    private bool _completed;

    public Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct)
    {
        if (spec.WriteMode is WriteMode.Upsert or WriteMode.History or WriteMode.Append)
            throw new InvalidOperationException($"Excel files are written whole: use Replace or Recreate, not {spec.WriteMode}.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _sheetXml = path + ".sheet.xml";
        _file = new FileStream(_sheetXml, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        _xml = XmlWriter.Create(_file, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        _xml.WriteStartDocument(true);
        _xml.WriteStartElement("worksheet", Ns);
        _xml.WriteStartElement("sheetViews", Ns); _xml.WriteStartElement("sheetView", Ns); _xml.WriteAttributeString("workbookViewId", "0");
        _xml.WriteStartElement("pane", Ns); _xml.WriteAttributeString("ySplit", "1"); _xml.WriteAttributeString("topLeftCell", "A2");
        _xml.WriteAttributeString("activePane", "bottomLeft"); _xml.WriteAttributeString("state", "frozen");
        _xml.WriteEndElement(); _xml.WriteEndElement(); _xml.WriteEndElement();
        _xml.WriteStartElement("cols", Ns);
        for (var i = 0; i < spec.Columns.Count; i++)
        {
            _xml.WriteStartElement("col", Ns);
            _xml.WriteAttributeString("min", (i + 1).ToString(CultureInfo.InvariantCulture)); _xml.WriteAttributeString("max", (i + 1).ToString(CultureInfo.InvariantCulture));
            _xml.WriteAttributeString("width", spec.Columns[i].Type.Type is CanonicalType.DateTime or CanonicalType.DateTimeOffset ? "20" : "16");
            _xml.WriteAttributeString("customWidth", "1");
            _xml.WriteEndElement();
        }
        _xml.WriteEndElement();
        _xml.WriteStartElement("sheetData", Ns);
        WriteRow(1, spec.Columns.Select(c => (object?)c.Name).ToArray(), header: true);
        return Task.FromResult<IReadOnlyList<string>>([$"Writing Excel workbook {Path.GetFileName(path)} (replaced on success)."]);
    }

    public async Task WriteBatchAsync(IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        if (_written + rows.Count > MaxRows) throw new InvalidOperationException($"Excel holds at most {MaxRows:N0} rows per sheet; use CSV for larger outputs.");
        foreach (var r in rows) WriteRow(_written++ + 2, r, header: false);
        _xml!.Flush();
        await Task.CompletedTask;
    }

    private void WriteRow(long rowNumber, object?[] values, bool header)
    {
        var x = _xml!;
        x.WriteStartElement("row", Ns);
        x.WriteAttributeString("r", rowNumber.ToString(CultureInfo.InvariantCulture));
        for (var i = 0; i < values.Length; i++)
        {
            var v = values[i];
            if (v is null) continue;
            x.WriteStartElement("c", Ns);
            x.WriteAttributeString("r", ColumnName(i) + rowNumber.ToString(CultureInfo.InvariantCulture));
            var type = header ? CanonicalType.String : spec.Columns[i].Type.Type;
            switch (v)
            {
                case bool b when !header:
                    x.WriteAttributeString("t", "b");
                    x.WriteElementString("v", Ns, b ? "1" : "0");
                    break;
                case DateTime d when !header:
                    x.WriteAttributeString("s", type == CanonicalType.Date || d.TimeOfDay == TimeSpan.Zero ? "2" : "3");
                    x.WriteElementString("v", Ns, d.ToOADate().ToString("R", CultureInfo.InvariantCulture));
                    break;
                case DateTimeOffset o when !header:
                    x.WriteAttributeString("s", "3");
                    x.WriteElementString("v", Ns, o.UtcDateTime.ToOADate().ToString("R", CultureInfo.InvariantCulture));
                    break;
                case int or long or short or byte or decimal or double or float when !header:
                    if (v is double dv && (double.IsNaN(dv) || double.IsInfinity(dv))) goto default;
                    x.WriteElementString("v", Ns, Convert.ToString(v, CultureInfo.InvariantCulture));
                    break;
                default:
                    var text = v switch { byte[] bytes => Convert.ToBase64String(bytes), IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => v.ToString() ?? "" };
                    if (text.Length > 32767) text = text[..32767];
                    x.WriteAttributeString("t", "inlineStr");
                    if (header) x.WriteAttributeString("s", "1");
                    x.WriteStartElement("is", Ns);
                    x.WriteStartElement("t", Ns);
                    if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))) x.WriteAttributeString("xml", "space", null, "preserve");
                    x.WriteString(Clean(text));
                    x.WriteEndElement(); x.WriteEndElement();
                    break;
            }
            x.WriteEndElement();
        }
        x.WriteEndElement();
    }

    /// <summary>Characters XML 1.0 cannot carry are dropped (Excel cannot store them either).</summary>
    private static string Clean(string s) => s.Any(c => c < 0x20 && c is not ('\t' or '\n' or '\r')) ? new string(s.Where(c => c >= 0x20 || c is '\t' or '\n' or '\r').ToArray()) : s;

    public static string ColumnName(int index)
    {
        var sb = new StringBuilder();
        for (var n = index + 1; n > 0; n = (n - 1) / 26) sb.Insert(0, (char)('A' + (n - 1) % 26));
        return sb.ToString();
    }

    public async Task<WriteSummary> CompleteAsync(CancellationToken ct)
    {
        var x = _xml!;
        x.WriteEndElement(); // sheetData
        if (_written > 0 || spec.Columns.Count > 0)
        {
            x.WriteStartElement("autoFilter", Ns);
            x.WriteAttributeString("ref", $"A1:{ColumnName(Math.Max(0, spec.Columns.Count - 1))}{_written + 1}");
            x.WriteEndElement();
        }
        x.WriteEndElement(); // worksheet
        x.Flush();
        x.Dispose(); _xml = null;
        await _file!.DisposeAsync(); _file = null;

        var tmp = path + ".writing";
        await using (var zipStream = new FileStream(tmp, FileMode.Create))
        using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Create))
        {
            void Text(string name, string body)
            {
                using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(body);
            }
            Text("[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/><Override PartName="/docProps/app.xml" ContentType="application/vnd.openxmlformats-officedocument.extended-properties+xml"/></Types>""");
            Text("_rels/.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties" Target="docProps/app.xml"/></Relationships>""");
            Text("docProps/app.xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties"><Application>Daxora ETL</Application></Properties>""");
            Text("xl/workbook.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="{Ns}" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{System.Security.SecurityElement.Escape(SheetName(sheetName))}" sheetId="1" r:id="rId1"/></sheets></workbook>""");
            Text("xl/_rels/workbook.xml.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
            Text("xl/styles.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="{Ns}"><numFmts count="1"><numFmt numFmtId="164" formatCode="yyyy-mm-dd hh:mm:ss"/></numFmts><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="4"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="14" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>""");
            var sheet = zip.CreateEntry("xl/worksheets/sheet1.xml", CompressionLevel.Optimal);
            await using (var es = sheet.Open())
            await using (var fs = File.OpenRead(_sheetXml))
                await fs.CopyToAsync(es, ct);
        }
        File.Delete(_sheetXml);
        File.Move(tmp, path, overwrite: true);
        _completed = true;
        return new WriteSummary(_written, 0);
    }

    /// <summary>Excel sheet names: up to 31 characters, none of : \ / ? * [ ].</summary>
    public static string SheetName(string s)
    {
        var clean = new string(s.Where(c => c is not (':' or '\\' or '/' or '?' or '*' or '[' or ']')).ToArray()).Trim();
        if (clean.Length == 0) clean = "Data";
        return clean.Length > 31 ? clean[..31] : clean;
    }

    public async ValueTask DisposeAsync()
    {
        if (_xml is not null) { try { _xml.Dispose(); } catch { /* already broken */ } }
        if (_file is not null) await _file.DisposeAsync();
        if (!_completed)
        {
            foreach (var f in new[] { _sheetXml, path + ".writing" })
                if (f.Length > 0 && File.Exists(f)) File.Delete(f);
        }
    }

    private const string Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
}
