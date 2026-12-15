using System.Globalization;
using System.IO.Compression;
using DataEngineering.Domain;

namespace DataEngineering.Application.Governance;

/// <summary>
/// Draws a dashboard tile as a PNG for e-mails (mail clients do not run scripts or show SVG reliably).
/// Pure managed code, no graphics library: a small raster canvas, a 5x7 bitmap font and a PNG encoder.
/// Drawn at twice the displayed size so mail clients scale it down smoothly. Latin and Arabic labels are drawn
/// (Arabic joined, right to left); labels in other scripts are left off the picture and the table under it carries them.
/// </summary>
public static class ChartImage
{
    public const int Width = 1200, Height = 560;
    public const int MaxCategories = 40;
    static readonly uint[] Palette = [0x29a3e0, 0x0b4f8c, 0xf59e0b, 0x10b981, 0xef4444, 0x8b5cf6, 0x64748b, 0xec4899];
    const uint Ink = 0x10233f, Muted = 0x6b7f99, Grid = 0xe3eaf3, Axis = 0xb8c6d8;

    /// <summary>Which chart types get a picture (KPIs, tables and heatmaps stay as HTML).</summary>
    public static bool Supports(ChartType t) => t is ChartType.Bar or ChartType.StackedBar or ChartType.HorizontalBar or ChartType.Funnel
        or ChartType.Line or ChartType.Area or ChartType.Pie or ChartType.Donut or ChartType.Scatter;

    static double? Num(object? v) => v switch
    {
        decimal d => (double)d, double d when double.IsFinite(d) => d, float f when float.IsFinite(f) => f,
        int or long or short or byte => Convert.ToDouble(v, CultureInfo.InvariantCulture), _ => null,
    };

    static string Label(object? v) => DigestRenderer.Format(v);

    /// <summary>Categories and named series from a chart result: [x, measures...] or [x, series, measure].</summary>
    public sealed record Series(string Name, double[] Values);
    public static (List<string> Categories, List<Series> Series) Shape(ChartResult r)
    {
        var rows = r.Rows;
        var cats = new List<string>();
        var index = new Dictionary<string, int>();
        foreach (var row in rows)
        {
            var c = Label(row.Length > 0 ? row[0] : null);
            if (!index.ContainsKey(c)) { if (cats.Count >= MaxCategories) continue; index[c] = cats.Count; cats.Add(c); }
        }
        var series = new List<Series>();
        if (r.Columns.Count < 2) return (cats, series);
        var col1Numeric = rows.Any(x => x.Length > 1 && Num(x[1]) is not null) && rows.All(x => x.Length < 2 || x[1] is null || Num(x[1]) is not null);
        if (!col1Numeric && r.Columns.Count >= 3)
        {
            // Long format: pivot the series column (the eight largest series; the rest is dropped from the picture only).
            var names = rows.GroupBy(x => Label(x[1])).OrderByDescending(g => g.Sum(x => Math.Abs(Num(x[2]) ?? 0))).Take(Palette.Length).Select(g => g.Key).ToList();
            foreach (var n in names)
            {
                var vals = new double[cats.Count];
                foreach (var row in rows.Where(x => Label(x[1]) == n))
                    if (index.TryGetValue(Label(row[0]), out var i)) vals[i] += Num(row[2]) ?? 0;
                series.Add(new(n, vals));
            }
            return (cats, series);
        }
        for (var col = 1; col < r.Columns.Count && series.Count < 4; col++)
        {
            if (!rows.Any(x => col < x.Length && Num(x[col]) is not null)) continue;
            var vals = new double[cats.Count];
            foreach (var row in rows)
                if (index.TryGetValue(Label(row[0]), out var i) && col < row.Length) vals[i] += Num(row[col]) ?? 0;
            series.Add(new(r.Columns[col], vals));
        }
        return (cats, series);
    }

    /// <summary>The PNG, or null when the tile has nothing a picture would add.</summary>
    public static byte[]? Render(ChartType type, ChartResult? r)
    {
        if (r is null || !Supports(type) || r.Rows.Count == 0 || r.Kpi is not null) return null;
        var c = new Canvas(Width, Height);
        var ok = type switch
        {
            ChartType.Pie or ChartType.Donut => Pie(c, r, type == ChartType.Donut),
            ChartType.HorizontalBar or ChartType.Funnel => HBar(c, r),
            ChartType.Scatter => Scatter(c, r),
            _ => Cartesian(c, r, type),
        };
        return ok ? c.Png() : null;
    }

    // ------------------------------------------------------------------ axis helpers

    static (double Min, double Max, double Step) Nice(double min, double max)
    {
        if (min > 0) min = 0;
        if (max < 0) max = 0;
        if (max - min < 1e-12) max = min + 1;
        var raw = (max - min) / 5;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = new[] { 1, 2, 2.5, 5, 10 }.Select(m => m * mag).First(s => s >= raw);
        return (Math.Floor(min / step) * step, Math.Ceiling(max / step) * step, step);
    }

    public static string Short(double v)
    {
        var a = Math.Abs(v);
        string s = a >= 1e9 ? (v / 1e9).ToString("0.#", CultureInfo.InvariantCulture) + "B"
            : a >= 1e6 ? (v / 1e6).ToString("0.#", CultureInfo.InvariantCulture) + "M"
            : a >= 1e4 ? (v / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + "K"
            : a >= 100 || a == Math.Round(a) ? v.ToString("0", CultureInfo.InvariantCulture)
            : v.ToString("0.##", CultureInfo.InvariantCulture);
        return s;
    }

    static void Legend(Canvas c, IReadOnlyList<string> names, int right, int y)
    {
        if (names.Count < 2) return;
        var x = right;
        for (var i = names.Count - 1; i >= 0; i--)
        {
            var t = Font.Fit(names[i], 18);
            var w = Font.Width(t, 2) + 34;
            x -= w;
            c.Fill(x, y + 2, 16, 16, Palette[i % Palette.Length]);
            c.Text(x + 22, y + 2, t, 2, Ink);
        }
    }

    static void CategoryLabels(Canvas c, List<string> cats, int left, int plotW, int y)
    {
        var slot = (double)plotW / Math.Max(1, cats.Count);
        var maxChars = Math.Max(2, (int)(slot / 12) - 1);
        var every = 1;
        if (maxChars < 4) { every = (int)Math.Ceiling(4.0 / Math.Max(1, slot / 12)); maxChars = Math.Max(4, (int)(slot * every / 12) - 1); }
        for (var i = 0; i < cats.Count; i += every)
        {
            var t = Font.Fit(cats[i], maxChars);
            var w = Font.Width(t, 2);
            c.Text((int)(left + slot * i + slot / 2 - w / 2.0), y, t, 2, Muted);
        }
    }

    // ------------------------------------------------------------------ chart kinds

    static bool Cartesian(Canvas c, ChartResult r, ChartType type)
    {
        var (cats, series) = Shape(r);
        if (cats.Count == 0 || series.Count == 0) return false;
        var stacked = type == ChartType.StackedBar || (type == ChartType.Area && series.Count > 1);
        double lo = 0, hi = 0;
        for (var i = 0; i < cats.Count; i++)
        {
            if (stacked) { hi = Math.Max(hi, series.Sum(s => Math.Max(0, s.Values[i]))); lo = Math.Min(lo, series.Sum(s => Math.Min(0, s.Values[i]))); }
            else foreach (var s in series) { hi = Math.Max(hi, s.Values[i]); lo = Math.Min(lo, s.Values[i]); }
        }
        var (min, max, step) = Nice(lo, hi);
        const int left = 110, right = 30, top = 50, bottom = 70;
        int pw = Width - left - right, ph = Height - top - bottom;
        int Y(double v) => top + (int)Math.Round(ph * (max - v) / (max - min));
        for (var v = min; v <= max + step / 2; v += step)
        {
            var y = Y(v);
            c.Fill(left, y, pw, 2, Grid);
            var t = Short(v);
            c.Text(left - 12 - Font.Width(t, 2), y - 7, t, 2, Muted);
        }
        c.Fill(left, Y(0), pw, 2, Axis);
        Legend(c, series.Select(s => s.Name).ToList(), Width - right, 10);
        var slot = (double)pw / cats.Count;
        if (type is ChartType.Line or ChartType.Area)
        {
            double X(int i) => left + slot * i + slot / 2;
            var baseLine = new double[cats.Count];
            var lines = new List<(double[] Tops, uint Col)>();
            for (var si = 0; si < series.Count; si++)
            {
                var s = series[si];
                var col = Palette[si % Palette.Length];
                var tops = Enumerable.Range(0, cats.Count).Select(i => stacked ? baseLine[i] + s.Values[i] : s.Values[i]).ToArray();
                if (type == ChartType.Area)
                    for (var i = 0; i + 1 < cats.Count; i++)
                        c.Band(X(i), Y(tops[i]), Y(stacked ? baseLine[i] : 0), X(i + 1), Y(tops[i + 1]), Y(stacked ? baseLine[i + 1] : 0), Mix(col, 0xffffff, 0.55));
                lines.Add((tops, col));
                if (stacked) baseLine = tops;
            }
            // Lines over all the fills, so a band never hides the series under it.
            foreach (var (tops, col) in lines)
            {
                for (var i = 0; i + 1 < cats.Count; i++) c.Line(X(i), Y(tops[i]), X(i + 1), Y(tops[i + 1]), 5, col);
                if (cats.Count <= 24) for (var i = 0; i < cats.Count; i++) c.Disc(X(i), Y(tops[i]), 7, col);
            }
        }
        else
        {
            var groupW = slot * 0.72;
            for (var i = 0; i < cats.Count; i++)
            {
                double pos = 0, neg = 0;
                for (var si = 0; si < series.Count; si++)
                {
                    var v = series[si].Values[i];
                    var col = Palette[si % Palette.Length];
                    if (stacked)
                    {
                        var x0 = left + slot * i + (slot - groupW) / 2;
                        var from = v >= 0 ? pos : neg; var to = from + v;
                        if (v >= 0) pos = to; else neg = to;
                        c.FillSpan(x0, Y(Math.Max(from, to)), x0 + groupW, Y(Math.Min(from, to)), col);
                    }
                    else
                    {
                        var bw = groupW / series.Count;
                        var x0 = left + slot * i + (slot - groupW) / 2 + bw * si;
                        c.FillSpan(x0 + 1, Y(Math.Max(0, v)), x0 + bw - 1, Y(Math.Min(0, v)), col);
                    }
                }
            }
        }
        CategoryLabels(c, cats, left, pw, Height - bottom + 16);
        return true;
    }

    static bool HBar(Canvas c, ChartResult r)
    {
        var (cats, series) = Shape(r);
        if (cats.Count == 0 || series.Count == 0) return false;
        var n = Math.Min(cats.Count, 14);
        var vals = series[0].Values.Take(n).ToArray();
        var (min, max, _) = Nice(vals.Min(), vals.Max());
        const int left = 300, right = 130, top = 20, bottom = 20;
        int pw = Width - left - right;
        var slot = (double)(Height - top - bottom) / n;
        int X(double v) => left + (int)Math.Round(pw * (v - min) / (max - min));
        for (var i = 0; i < n; i++)
        {
            var y = top + slot * i;
            var bh = Math.Min(slot * 0.7, 44);
            var y0 = y + (slot - bh) / 2;
            var label = Font.Fit(cats[i], 22);
            c.Text(left - 14 - Font.Width(label, 2), (int)(y0 + bh / 2 - 7), label, 2, Ink);
            c.FillSpan(X(Math.Min(0, vals[i])), y0, X(Math.Max(0, vals[i])), y0 + bh, Palette[0]);
            var t = Short(vals[i]);
            c.Text(X(Math.Max(0, vals[i])) + 10, (int)(y0 + bh / 2 - 7), t, 2, Muted);
        }
        return true;
    }

    static bool Pie(Canvas c, ChartResult r, bool donut)
    {
        var (cats, series) = Shape(r);
        if (cats.Count == 0 || series.Count == 0) return false;
        var pairs = cats.Select((k, i) => (Name: k, Value: Math.Max(0, series[0].Values[i]))).Where(p => p.Value > 0).OrderByDescending(p => p.Value).ToList();
        if (pairs.Count == 0) return false;
        if (pairs.Count > 8) { var other = pairs.Skip(7).Sum(p => p.Value); pairs = pairs.Take(7).Append(("Other", other)).ToList(); }
        var total = pairs.Sum(p => p.Value);
        const int cx = 300, cy = 280, ro = 240;
        var ri = donut ? 130 : 0;
        double start = -Math.PI / 2;
        var spans = new List<(double A0, double A1, uint Col)>();
        for (var i = 0; i < pairs.Count; i++)
        {
            var sweep = 2 * Math.PI * pairs[i].Value / total;
            spans.Add((start, start + sweep, Palette[i % Palette.Length]));
            start += sweep;
        }
        c.Wedges(cx, cy, ro, ri, spans);
        for (var i = 0; i < pairs.Count; i++)
        {
            var y = 70 + i * 54;
            c.Fill(620, y, 22, 22, Palette[i % Palette.Length]);
            var pct = (pairs[i].Value / total).ToString("P0", CultureInfo.InvariantCulture).Replace(" ", "");
            c.Text(656, y + 4, Font.Fit(pairs[i].Name, 26), 2, Ink);
            c.Text(Width - 40 - Font.Width(pct, 2), y + 4, pct, 2, Muted);
        }
        return true;
    }

    static bool Scatter(Canvas c, ChartResult r)
    {
        var cols = Enumerable.Range(0, r.Columns.Count).Where(i => r.Rows.Any(x => i < x.Length && Num(x[i]) is not null)).Take(2).ToList();
        if (cols.Count < 2) return false;
        var pts = r.Rows.Select(x => (X: Num(x[cols[0]]), Y: Num(x[cols[1]]))).Where(p => p.X is not null && p.Y is not null).Select(p => (X: p.X!.Value, Y: p.Y!.Value)).Take(2000).ToList();
        if (pts.Count == 0) return false;
        var (xmin, xmax, xstep) = Nice(pts.Min(p => p.X), pts.Max(p => p.X));
        var (ymin, ymax, ystep) = Nice(pts.Min(p => p.Y), pts.Max(p => p.Y));
        const int left = 110, right = 30, top = 30, bottom = 70;
        int pw = Width - left - right, ph = Height - top - bottom;
        int X(double v) => left + (int)Math.Round(pw * (v - xmin) / (xmax - xmin));
        int Y(double v) => top + (int)Math.Round(ph * (ymax - v) / (ymax - ymin));
        for (var v = ymin; v <= ymax + ystep / 2; v += ystep) { c.Fill(left, Y(v), pw, 2, Grid); var t = Short(v); c.Text(left - 12 - Font.Width(t, 2), Y(v) - 7, t, 2, Muted); }
        for (var v = xmin; v <= xmax + xstep / 2; v += xstep) { var t = Short(v); c.Text(X(v) - Font.Width(t, 2) / 2, Height - bottom + 16, t, 2, Muted); }
        foreach (var p in pts) c.Disc(X(p.X), Y(p.Y), 6, Palette[0]);
        return true;
    }

    static uint Mix(uint a, uint b, double t)
    {
        uint Ch(int s) => (uint)Math.Round(((a >> s) & 0xff) * (1 - t) + ((b >> s) & 0xff) * t);
        return (Ch(16) << 16) | (Ch(8) << 8) | Ch(0);
    }

    // ------------------------------------------------------------------ canvas

    sealed class Canvas(int w, int h)
    {
        readonly uint[] px = Enumerable.Repeat(0xffffffu, w * h).ToArray();

        void Set(int x, int y, uint c) { if (x >= 0 && y >= 0 && x < w && y < h) px[y * w + x] = c; }

        /// <summary>Mixes a colour into a pixel by coverage (0-3), for smooth glyph edges.</summary>
        void Blend(int x, int y, uint c, int a)
        {
            if (x < 0 || y < 0 || x >= w || y >= h || a <= 0) return;
            if (a >= 3) { px[y * w + x] = c; return; }
            var b = px[y * w + x];
            uint Mix(int shift) => (uint)((((c >> shift) & 0xff) * a + ((b >> shift) & 0xff) * (3 - a)) / 3) << shift;
            px[y * w + x] = Mix(16) | Mix(8) | Mix(0);
        }

        public void Fill(int x, int y, int fw, int fh, uint c)
        {
            for (var j = Math.Max(0, y); j < Math.Min(h, y + fh); j++)
                for (var i = Math.Max(0, x); i < Math.Min(w, x + fw); i++) px[j * w + i] = c;
        }

        public void FillSpan(double x0, double y0, double x1, double y1, uint c) =>
            Fill((int)Math.Round(x0), (int)Math.Round(y0), Math.Max(1, (int)Math.Round(x1 - x0)), Math.Max(1, (int)Math.Round(y1 - y0)), c);

        public void Disc(double cx, double cy, int r, uint c)
        {
            for (var j = -r; j <= r; j++)
                for (var i = -r; i <= r; i++)
                    if (i * i + j * j <= r * r) Set((int)cx + i, (int)cy + j, c);
        }

        public void Line(double x0, double y0, double x1, double y1, int width, uint c)
        {
            var len = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0))));
            for (var k = 0; k <= len; k++) Disc(x0 + (x1 - x0) * k / len, y0 + (y1 - y0) * k / len, width / 2, c);
        }

        /// <summary>Fills between a top line and a bottom line from x0 to x1 (area charts).</summary>
        public void Band(double x0, double t0, double b0, double x1, double t1, double b1, uint c)
        {
            for (var x = (int)Math.Round(x0); x <= (int)Math.Round(x1); x++)
            {
                var f = x1 == x0 ? 0 : (x - x0) / (x1 - x0);
                var top = t0 + (t1 - t0) * f; var bot = b0 + (b1 - b0) * f;
                for (var y = (int)Math.Round(Math.Min(top, bot)); y <= (int)Math.Round(Math.Max(top, bot)); y++) Set(x, y, c);
            }
        }

        public void Wedges(int cx, int cy, int ro, int ri, List<(double A0, double A1, uint Col)> spans)
        {
            for (var y = cy - ro; y <= cy + ro; y++)
                for (var x = cx - ro; x <= cx + ro; x++)
                {
                    double dx = x - cx, dy = y - cy, d2 = dx * dx + dy * dy;
                    if (d2 > ro * ro || d2 < ri * ri) continue;
                    var a = Math.Atan2(dy, dx);
                    while (a < -Math.PI / 2) a += 2 * Math.PI;
                    foreach (var s in spans) if (a >= s.A0 && a < s.A1) { Set(x, y, s.Col); break; }
                }
            // White separators between slices.
            if (spans.Count > 1)
                foreach (var s in spans) Line(cx + ri * Math.Cos(s.A0), cy + ri * Math.Sin(s.A0), cx + ro * Math.Cos(s.A0), cy + ro * Math.Sin(s.A0), 4, 0xffffff);
        }

        public void Text(int x, int y, string s, int scale, uint c)
        {
            foreach (var ch in s)
            {
                if (Font.Arabic.TryGetValue(ch, out var ag))
                {
                    // Drawn at its own pixel size, on the same baseline as the bitmap font.
                    var top = y + 7 * scale - ArabicGlyphs.Baseline;
                    for (var row = 0; row < ArabicGlyphs.Height; row++)
                        for (var col = 0; col < ag.Width; col++)
                            Blend(x + ag.Left + col, top + row, c, ag.Coverage(row, col));
                    x += ag.Advance;
                    continue;
                }
                var g = Font.Glyph(ch);
                for (var col = 0; col < 5; col++)
                    for (var row = 0; row < 8; row++)
                        if ((g[col] >> row & 1) != 0) Fill(x + col * scale, y + row * scale, scale, scale, c);
                x += 6 * scale;
            }
        }

        public byte[] Png()
        {
            var raw = new byte[h * (1 + w * 3)];
            for (int y = 0, o = 0; y < h; y++)
            {
                raw[o++] = 0;
                for (var x = 0; x < w; x++) { var p = px[y * w + x]; raw[o++] = (byte)(p >> 16); raw[o++] = (byte)(p >> 8); raw[o++] = (byte)p; }
            }
            using var z = new MemoryStream();
            using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) zs.Write(raw);
            using var ms = new MemoryStream();
            ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            var ihdr = new byte[13];
            BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 2;
            Chunk(ms, "IHDR", ihdr); Chunk(ms, "IDAT", z.ToArray()); Chunk(ms, "IEND", []);
            return ms.ToArray();
        }

        static void BE(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; BE(len, 0, (uint)data.Length); s.Write(len);
            var td = new byte[4 + data.Length];
            for (var i = 0; i < 4; i++) td[i] = (byte)type[i];
            data.CopyTo(td, 4);
            s.Write(td);
            var crc = new byte[4]; BE(crc, 0, Crc(td)); s.Write(crc);
        }

        static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
        {
            var c = (uint)n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            return c;
        }).ToArray();

        public static uint Crc(byte[] b)
        {
            var c = 0xffffffffu;
            foreach (var x in b) c = CrcTable[(c ^ x) & 0xff] ^ (c >> 8);
            return c ^ 0xffffffffu;
        }
    }

    /// <summary>Classic 5x7 bitmap font (columns, least significant bit at the top), printable ASCII.</summary>
    static class Font
    {
        public static int Width(string s, int scale) =>
            s.Length == 0 ? 0 : s.Sum(ch => Arabic.TryGetValue(ch, out var g) ? g.Advance : 6 * scale) - scale;

        /// <summary>
        /// Latin (with accents), Arabic, Persian, Urdu, Hebrew, Greek and Cyrillic text is drawn, right-to-left scripts joined
        /// and in visual order; a label with characters the picture has no glyphs for (CJK, Indic) is left to the table.
        /// </summary>
        public static string Fit(string s, int max)
        {
            s = new string(s.Select(ch => ch < ' ' ? ' ' : ch).ToArray());
            if (s.Length > max) s = s[..Math.Max(1, max - 2)] + "..";
            var v = ArabicText.HasRtl(s) ? ArabicText.Visual(s) : s;
            return v.All(ch => ch is >= ' ' and <= '~' || Arabic.ContainsKey(ch)) ? v : "";
        }

        static char Plain(char c) => c switch { 'é' or 'è' => 'e', 'à' or 'ä' => 'a', 'ü' => 'u', 'ö' => 'o', 'ç' => 'c', _ => '?' };

        public sealed record ArabicGlyph(int Advance, int Left, int Width, byte[] Bits)
        {
            public int Coverage(int row, int col) => Bits[row * ((Width + 3) / 4) + col / 4] >> (2 * (col % 4)) & 3;
        }

        public static readonly Dictionary<char, ArabicGlyph> Arabic = ArabicGlyphs.Data.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(e =>
        {
            var p = e.Split(':');
            var w = int.Parse(p[3], CultureInfo.InvariantCulture);
            var rows = Convert.FromHexString(p[4]);
            return (Ch: (char)Convert.ToInt32(p[0], 16), G: new ArabicGlyph(int.Parse(p[1], CultureInfo.InvariantCulture), int.Parse(p[2], CultureInfo.InvariantCulture), w, rows));
        }).ToDictionary(x => x.Ch, x => x.G);

        public static byte[] Glyph(char c) => c is >= ' ' and <= '~' ? Data[c - ' '] : Data['?' - ' '];

        static readonly byte[][] Data = Parse(
            "0000000000 00005F0000 0007000700 147F147F14 242A7F2A12 2313086462 3649562050 0008070300 001C224100 0041221C00 " +
            "2A1C7F1C2A 08083E0808 0080703000 0808080808 0000606000 2010080402 3E5149453E 00427F4000 7249494946 2141494D33 " +
            "1814127F10 2745454539 3C4A494931 4121110907 3649494936 464949291E 0000140000 0040340000 0008142241 1414141414 " +
            "0041221408 0201590906 3E415D594E 7C1211127C 7F49494936 3E41414122 7F4141413E 7F49494941 7F09090901 3E41415173 " +
            "7F0808087F 00417F4100 2040413F01 7F08142241 7F40404040 7F021C027F 7F0408107F 3E4141413E 7F09090906 3E4151215E " +
            "7F09192946 2649494932 03017F0103 3F4040403F 1F2040201F 3F4038403F 6314081463 0304780403 6159494D43 007F414141 " +
            "0204081020 004141417F 0402010204 4040404040 0003070800 2054547840 7F28444438 3844444428 384444287F 3854545418 " +
            "00087E0902 18A4A49C78 7F08040478 00447D4000 2040403D00 7F10284400 00417F4000 7C04780478 7C08040478 3844444438 " +
            "FC18242418 18242418FC 7C08040408 4854545424 04043F4424 3C4040207C 1C2040201C 3C4030403C 4428102844 4C9090907C " +
            "4464544C44 0008364100 0000770000 0041360800 0201020402");

        static byte[][] Parse(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Convert.FromHexString).ToArray();
    }
}
