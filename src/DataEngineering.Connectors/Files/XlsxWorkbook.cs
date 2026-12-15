using System.IO.Compression;
using System.Text;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Files;

/// <summary>A small table for <see cref="XlsxWorkbook"/>: column names and rows (numbers, dates, text, booleans).</summary>
public sealed record XlsxSheet(string Name, IReadOnlyList<string> Columns, IReadOnlyList<object?[]> Rows);

/// <summary>Builds a workbook with several worksheets (each written by <see cref="XlsxFileWriter"/>, then packaged together).</summary>
public static class XlsxWorkbook
{
    public static async Task<byte[]> BuildAsync(IReadOnlyList<XlsxSheet> sheets, CancellationToken ct = default)
    {
        if (sheets.Count == 0) throw new ArgumentException("A workbook needs at least one sheet.");
        var temp = Path.Combine(Path.GetTempPath(), "dataforge-xlsx", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var names = new List<string>();
            var parts = new List<byte[]>();
            byte[]? styles = null;
            for (var i = 0; i < sheets.Count; i++)
            {
                var s = sheets[i];
                var name = Unique(XlsxFileWriter.SheetName(s.Name), names);
                names.Add(name);
                var cols = s.Columns.Select((c, j) => new TargetColumn(c.Length == 0 ? $"Column{j + 1}" : c, TypeOf(s.Rows, j), true)).ToList();
                var spec = new TargetTableSpec("", name, cols, WriteMode.Replace, true, 1000, 60, null, null);
                var file = Path.Combine(temp, $"{i}.xlsx");
                await using (var w = new XlsxFileWriter(file, spec, name))
                {
                    await w.PrepareAsync(ct);
                    if (s.Rows.Count > 0) await w.WriteBatchAsync(s.Rows.Take(XlsxFileWriter.MaxRows).ToList(), ct);
                    await w.CompleteAsync(ct);
                }
                using var zip = ZipFile.OpenRead(file);
                parts.Add(Read(zip, "xl/worksheets/sheet1.xml"));
                styles ??= Read(zip, "xl/styles.xml");
            }

            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                void Text(string n, string body) { using var w = new StreamWriter(zip.CreateEntry(n, CompressionLevel.Optimal).Open(), new UTF8Encoding(false)); w.Write(body); }
                void Bytes(string n, byte[] b) { using var e = zip.CreateEntry(n, CompressionLevel.Optimal).Open(); e.Write(b); }
                var overrides = string.Concat(names.Select((_, i) => $"""<Override PartName="/xl/worksheets/sheet{i + 1}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>"""));
                Text("[Content_Types].xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>{overrides}<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
                Text("_rels/.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
                var sheetList = string.Concat(names.Select((n, i) => $"""<sheet name="{System.Security.SecurityElement.Escape(n)}" sheetId="{i + 1}" r:id="rId{i + 1}"/>"""));
                Text("xl/workbook.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>{sheetList}</sheets></workbook>""");
                var rels = string.Concat(names.Select((_, i) => $"""<Relationship Id="rId{i + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i + 1}.xml"/>"""));
                Text("xl/_rels/workbook.xml.rels", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{rels}<Relationship Id="rId{names.Count + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
                Bytes("xl/styles.xml", styles!);
                for (var i = 0; i < parts.Count; i++) Bytes($"xl/worksheets/sheet{i + 1}.xml", parts[i]);
            }
            return ms.ToArray();
        }
        finally { try { Directory.Delete(temp, true); } catch { /* temp */ } }
    }

    private static byte[] Read(ZipArchive zip, string name)
    {
        using var s = zip.GetEntry(name)!.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static string Unique(string name, List<string> taken)
    {
        var n = name; var k = 2;
        while (taken.Contains(n, StringComparer.OrdinalIgnoreCase)) { var suffix = $" ({k++})"; n = (name.Length + suffix.Length > 31 ? name[..(31 - suffix.Length)] : name) + suffix; }
        return n;
    }

    private static ColumnType TypeOf(IReadOnlyList<object?[]> rows, int i)
    {
        var v = rows.Select(r => i < r.Length ? r[i] : null).FirstOrDefault(x => x is not null);
        return v switch
        {
            DateTime d => d.TimeOfDay == TimeSpan.Zero ? new ColumnType(CanonicalType.Date) : new ColumnType(CanonicalType.DateTime),
            DateTimeOffset => new ColumnType(CanonicalType.DateTimeOffset),
            int or long or short or byte or decimal or double or float => new ColumnType(CanonicalType.Decimal, null, 28, 6),
            bool => new ColumnType(CanonicalType.Boolean),
            _ => ColumnType.Text(),
        };
    }
}
