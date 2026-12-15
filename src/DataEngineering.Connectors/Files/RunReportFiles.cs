using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Files;

/// <summary>A built report: file name, MIME type and content.</summary>
public sealed record ReportDocument(string FileName, string ContentType, byte[] Content);

/// <summary>
/// Formatted run reports: an Excel workbook (title, run facts, bold header with filter and frozen pane, number formats,
/// totals row) or a PDF (landscape A4 table, header repeated on every page, page numbers). The PDF uses the standard
/// Helvetica font, which covers Latin text; choose Excel for Arabic text.
/// </summary>
public static class RunReportFiles
{
    public sealed record Column(string Name, CanonicalType Type);

    public static ReportDocument Build(ReportFormat format, string title, string subtitle, IReadOnlyList<Column> columns, IReadOnlyList<object?[]> rows, string? note)
    {
        var safe = string.Concat(title.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '_')).Trim();
        if (safe.Length == 0) safe = "report";
        var stamp = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return format == ReportFormat.Pdf
            ? new($"{safe} {stamp}.pdf", "application/pdf", Pdf(title, subtitle, columns, rows, note))
            : new($"{safe} {stamp}.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Excel(title, subtitle, columns, rows, note));
    }

    private static bool IsNumber(CanonicalType t) => t is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double;

    private static string Text(object? v) => v switch
    {
        null => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        decimal m => m.ToString("#,##0.##", CultureInfo.InvariantCulture),
        double x => x.ToString("#,##0.##", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };

    // ------------------------------------------------------------------ Excel

    private static byte[] Excel(string title, string subtitle, IReadOnlyList<Column> cols, IReadOnlyList<object?[]> rows, string? note)
    {
        const string Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        static string X(string s) => SecurityElement.Escape(new string(s.Where(c => c >= 0x20 || c is '\t' or '\n' or '\r').ToArray())) ?? "";
        string Col(int i) => XlsxFileWriter.ColumnName(i);
        var sb = new StringBuilder();
        var headerRow = note is null ? 4 : 5;
        var last = headerRow + rows.Count;
        var totalRow = last + 1;
        var hasTotals = rows.Count > 0 && cols.Any(c => IsNumber(c.Type));
        sb.Append($"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="{Ns}" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");
        sb.Append($"""<sheetViews><sheetView workbookViewId="0"><pane ySplit="{headerRow}" topLeftCell="A{headerRow + 1}" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        sb.Append("<cols>");
        for (var i = 0; i < cols.Count; i++)
        {
            var width = Math.Clamp(Math.Max(cols[i].Name.Length, rows.Take(500).Select(r => Text(r[i]).Length).DefaultIfEmpty(0).Max()) + 3, 8, 60);
            sb.Append($"""<col min="{i + 1}" max="{i + 1}" width="{width}" customWidth="1"/>""");
        }
        sb.Append("</cols><sheetData>");
        void Str(int row, int col, string text, int style) => sb.Append($"""<c r="{Col(col)}{row}" t="inlineStr" s="{style}"><is><t xml:space="preserve">{X(text)}</t></is></c>""");
        sb.Append("""<row r="1" ht="24" customHeight="1">"""); Str(1, 0, title, 4); sb.Append("</row>");
        sb.Append("""<row r="2">"""); Str(2, 0, subtitle, 0); sb.Append("</row>");
        if (note is not null) { sb.Append("""<row r="3">"""); Str(3, 0, note, 8); sb.Append("</row>"); }
        sb.Append($"""<row r="{headerRow}">""");
        for (var i = 0; i < cols.Count; i++) Str(headerRow, i, cols[i].Name, 5);
        sb.Append("</row>");
        for (var r = 0; r < rows.Count; r++)
        {
            var rn = headerRow + 1 + r;
            sb.Append($"""<row r="{rn}">""");
            for (var i = 0; i < cols.Count; i++)
            {
                var v = rows[r][i];
                var at = $"{Col(i)}{rn}";
                switch (v)
                {
                    case null: break;
                    case bool b: sb.Append($"""<c r="{at}" t="b"><v>{(b ? 1 : 0)}</v></c>"""); break;
                    case DateTime d: sb.Append($"""<c r="{at}" s="{(d.TimeOfDay == TimeSpan.Zero ? 2 : 3)}"><v>{d.ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>"""); break;
                    case DateTimeOffset o: sb.Append($"""<c r="{at}" s="3"><v>{o.DateTime.ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>"""); break;
                    case int or long or short or byte: sb.Append($"""<c r="{at}" s="7"><v>{Convert.ToString(v, CultureInfo.InvariantCulture)}</v></c>"""); break;
                    case decimal or double or float: sb.Append($"""<c r="{at}" s="6"><v>{Convert.ToDouble(v, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture)}</v></c>"""); break;
                    default: Str(rn, i, Text(v), 0); break;
                }
            }
            sb.Append("</row>");
        }
        if (hasTotals)
        {
            sb.Append($"""<row r="{totalRow}">""");
            Str(totalRow, 0, IsNumber(cols[0].Type) ? "" : "Total", 1);
            for (var i = 0; i < cols.Count; i++)
                if (IsNumber(cols[i].Type) && !(i == 0))
                    sb.Append($"""<c r="{Col(i)}{totalRow}" s="{(cols[i].Type is CanonicalType.Int32 or CanonicalType.Int64 ? 9 : 10)}"><f>SUM({Col(i)}{headerRow + 1}:{Col(i)}{last})</f></c>""");
            sb.Append("</row>");
        }
        sb.Append("</sheetData>");
        if (cols.Count > 0) sb.Append($"""<autoFilter ref="A{headerRow}:{Col(cols.Count - 1)}{Math.Max(last, headerRow)}"/>""");
        sb.Append("</worksheet>");

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Put(string name, string body) { using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false)); w.Write(body); }
            Put("[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
            Put("_rels/.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Put("xl/workbook.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="{Ns}" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Report" sheetId="1" r:id="rId1"/></sheets><definedNames><definedName name="_xlnm._FilterDatabase" localSheetId="0" hidden="1">Report!$A${headerRow}:${Col(Math.Max(0, cols.Count - 1))}${Math.Max(last, headerRow)}</definedName></definedNames></workbook>""");
            Put("xl/_rels/workbook.xml.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
            // Styles: 0 normal, 1 bold, 2 date, 3 date-time, 4 title, 5 header (bold, green fill, bottom border), 6 decimal, 7 whole, 8 italic note, 9 bold whole total, 10 bold decimal total.
            Put("xl/styles.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="{Ns}"><numFmts count="3"><numFmt numFmtId="164" formatCode="yyyy-mm-dd hh:mm"/><numFmt numFmtId="165" formatCode="#,##0.00"/><numFmt numFmtId="166" formatCode="#,##0"/></numFmts><fonts count="4"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="16"/><color rgb="FF087A3B"/><name val="Calibri"/></font><font><i/><sz val="10"/><color rgb="FF666666"/><name val="Calibri"/></font></fonts><fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFE3F4EA"/><bgColor indexed="64"/></patternFill></fill></fills><borders count="2"><border><left/><right/><top/><bottom/><diagonal/></border><border><left/><right/><top/><bottom style="thin"><color rgb="FF087A3B"/></bottom><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="11"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="14" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/><xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="166" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="0" fontId="3" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="166" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1" applyNumberFormat="1"/><xf numFmtId="165" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1" applyNumberFormat="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>""");
            Put("xl/worksheets/sheet1.xml", sb.ToString());
        }
        return ms.ToArray();
    }

    // ------------------------------------------------------------------ PDF

    private const double PageW = 842, PageH = 595, Margin = 36, RowH = 13, FontSize = 8;

    private static byte[] Pdf(string title, string subtitle, IReadOnlyList<Column> cols, IReadOnlyList<object?[]> rows, string? note)
    {
        // Column widths from content (Helvetica averages about half the font size per character).
        var avail = PageW - 2 * Margin;
        var want = cols.Select((c, i) => (double)Math.Clamp(Math.Max(c.Name.Length, rows.Take(300).Select(r => Text(r[i]).Length).DefaultIfEmpty(0).Max()), 4, 40)).ToArray();
        var sum = Math.Max(1, want.Sum());
        var widths = want.Select(w => w / sum * avail).ToArray();
        int MaxChars(double w) => Math.Max(1, (int)((w - 4) / (FontSize * 0.5)));
        string Fit(string s, double w) { var m = MaxChars(w); return s.Length <= m ? s : s[..Math.Max(1, m - 1)] + "~"; }

        var top = PageH - Margin;
        var firstBody = top - 20 - 14 - (note is null ? 0 : 12) - 10;
        var perFirst = Math.Max(1, (int)((firstBody - Margin - 14) / RowH) - 1);
        var perNext = Math.Max(1, (int)((top - Margin - 14) / RowH) - 1);
        var pages = new List<List<object?[]>>();
        var idx = 0;
        do
        {
            var n = pages.Count == 0 ? perFirst : perNext;
            pages.Add(rows.Skip(idx).Take(n).ToList());
            idx += n;
        } while (idx < rows.Count);

        var contents = new List<string>();
        for (var p = 0; p < pages.Count; p++)
        {
            var c = new StringBuilder();
            var y = top;
            if (p == 0)
            {
                c.Append(TextOp("F2", 14, Margin, y - 14, title, (0.03, 0.48, 0.23)));
                y -= 20 + 14;
                c.Append(TextOp("F1", 9, Margin, y + 4, subtitle, (0.3, 0.3, 0.3)));
                if (note is not null) { y -= 12; c.Append(TextOp("F1", 8, Margin, y + 4, note, (0.45, 0.45, 0.45))); }
                y -= 10;
            }
            // Header band.
            c.Append(CultureInfo.InvariantCulture, $"0.89 0.96 0.92 rg {Margin:0.##} {y - RowH:0.##} {avail:0.##} {RowH:0.##} re f\n");
            var x = Margin;
            for (var i = 0; i < cols.Count; i++) { c.Append(TextOp("F2", FontSize, x + 2, y - RowH + 3.5, Fit(cols[i].Name, widths[i]), (0, 0, 0))); x += widths[i]; }
            y -= RowH;
            c.Append(CultureInfo.InvariantCulture, $"0.03 0.48 0.23 RG 0.6 w {Margin:0.##} {y:0.##} m {Margin + avail:0.##} {y:0.##} l S\n");
            for (var r = 0; r < pages[p].Count; r++)
            {
                if (r % 2 == 1) c.Append(CultureInfo.InvariantCulture, $"0.97 0.97 0.97 rg {Margin:0.##} {y - RowH:0.##} {avail:0.##} {RowH:0.##} re f\n");
                x = Margin;
                for (var i = 0; i < cols.Count; i++)
                {
                    var t = Fit(Text(pages[p][r][i]), widths[i]);
                    var tx = IsNumber(cols[i].Type) ? x + widths[i] - 2 - t.Length * FontSize * 0.5 : x + 2;
                    c.Append(TextOp("F1", FontSize, tx, y - RowH + 3.5, t, (0, 0, 0)));
                    x += widths[i];
                }
                y -= RowH;
            }
            c.Append(TextOp("F1", 7, PageW - Margin - 60, Margin - 18, $"Page {p + 1} of {pages.Count}", (0.4, 0.4, 0.4)));
            contents.Add(c.ToString());
        }

        // Objects: 1 catalog, 2 pages, 3 Helvetica, 4 Helvetica-Bold, then a page and its content per page.
        var objs = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(" ", Enumerable.Range(0, pages.Count).Select(i => $"{5 + 2 * i} 0 R"))}] /Count {pages.Count} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
        };
        for (var i = 0; i < pages.Count; i++)
        {
            objs.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageW} {PageH}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {6 + 2 * i} 0 R >>");
            var body = contents[i];
            objs.Add($"<< /Length {Latin1.GetByteCount(body)} >>\nstream\n{body}endstream");
        }
        using var ms = new MemoryStream();
        void W(string s) { var b = Latin1.GetBytes(s); ms.Write(b, 0, b.Length); }
        W("%PDF-1.4\n%âãÏÓ\n");
        var offsets = new List<long>();
        for (var i = 0; i < objs.Count; i++) { offsets.Add(ms.Position); W($"{i + 1} 0 obj\n{objs[i]}\nendobj\n"); }
        var xref = ms.Position;
        W($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static readonly Encoding Latin1 = Encoding.Latin1;

    /// <summary>A text-showing operation; characters outside Latin-1 (e.g. Arabic) print as '?' with the standard fonts.</summary>
    private static string TextOp(string font, double size, double x, double y, string text, (double R, double G, double B) color)
    {
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            var c = ch > 255 ? '?' : ch < 32 ? ' ' : ch;
            if (c is '(' or ')' or '\\') sb.Append('\\');
            sb.Append(c);
        }
        return string.Create(CultureInfo.InvariantCulture, $"BT {color.R:0.###} {color.G:0.###} {color.B:0.###} rg /{font} {size:0.#} Tf {x:0.##} {y:0.##} Td ({sb}) Tj ET\n");
    }
}
