using System.Globalization;

namespace DataEngineering.Intelligence;

public sealed record ColumnStats(string Name, IqKind Kind, int Count, int Missing, int Distinct,
    double? Mean, double? Std, double? Min, double? Q1, double? Median, double? Q3, double? Max, double? Skew, int Outliers,
    DateTime? First, DateTime? Last, IReadOnlyList<(string Value, int Count)> Top)
{
    public int Unparsed { get; init; }
    public double MissingPct => Count == 0 ? 0 : 100.0 * Missing / Count;
}

public sealed record HistogramBin(double From, double To, int Count);

public enum TimeGrain { Day, Week, Month, Quarter, Year }

public enum Agg { Count, Sum, Mean, Min, Max }

public sealed record SeriesPoint(DateTime Period, double Value, int Rows);

public sealed record Trend(double SlopePerPeriod, double Intercept, double R2, double ChangePct, string Direction);

public static class Stats
{
    public static IEnumerable<double> Values(IqColumn c) => c.Num.Where(v => !double.IsNaN(v));

    public static double Quantile(double[] sorted, double q)
    {
        if (sorted.Length == 0) return double.NaN;
        var pos = (sorted.Length - 1) * q;
        var lo = (int)Math.Floor(pos);
        var hi = (int)Math.Ceiling(pos);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
    }

    public static ColumnStats Describe(IqColumn c, int top = 10) => DescribeCore(c, top) with { Unparsed = c.Unparsed };

    private static ColumnStats DescribeCore(IqColumn c, int top)
    {
        var missing = Enumerable.Range(0, c.Count).Count(c.IsMissing);
        var distinct = c.Str.Where(s => !string.IsNullOrEmpty(s)).Distinct().Count();
        var topValues = c.Kind is IqKind.Category or IqKind.Text or IqKind.Boolean
            ? c.Str.Where(s => !string.IsNullOrEmpty(s)).GroupBy(s => s!).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ThenBy(x => x.Key).Take(top).ToList()
            : [];
        if (c.Kind == IqKind.Date)
        {
            var ds = c.Dates.Where(d => d is not null).Select(d => d!.Value).ToList();
            return new(c.Name, c.Kind, c.Count, missing, distinct, null, null, null, null, null, null, null, null, 0,
                ds.Count == 0 ? null : ds.Min(), ds.Count == 0 ? null : ds.Max(), topValues);
        }
        if (c.Kind is not (IqKind.Numeric or IqKind.Boolean))
            return new(c.Name, c.Kind, c.Count, missing, distinct, null, null, null, null, null, null, null, null, 0, null, null, topValues);
        var v = Values(c).OrderBy(x => x).ToArray();
        if (v.Length == 0) return new(c.Name, c.Kind, c.Count, missing, distinct, null, null, null, null, null, null, null, null, 0, null, null, topValues);
        var mean = v.Average();
        var std = v.Length > 1 ? Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / (v.Length - 1)) : 0;
        var q1 = Quantile(v, .25); var q3 = Quantile(v, .75); var iqr = q3 - q1;
        var outliers = v.Count(x => x < q1 - 1.5 * iqr || x > q3 + 1.5 * iqr);
        double? skew = std > 0 && v.Length > 2 ? v.Sum(x => Math.Pow((x - mean) / std, 3)) * v.Length / ((v.Length - 1.0) * (v.Length - 2.0)) : null;
        return new(c.Name, c.Kind, c.Count, missing, distinct, mean, std, v[0], q1, Quantile(v, .5), q3, v[^1], skew, outliers, null, null, topValues);
    }

    /// <summary>Equal-width bins (Freedman–Diaconis width, between 5 and 40 bins).</summary>
    public static List<HistogramBin> Histogram(IqColumn c)
    {
        var v = Values(c).OrderBy(x => x).ToArray();
        if (v.Length == 0) return [];
        double min = v[0], max = v[^1];
        if (max == min) return [new(min, max, v.Length)];
        var iqr = Quantile(v, .75) - Quantile(v, .25);
        var width = iqr > 0 ? 2 * iqr / Math.Cbrt(v.Length) : (max - min) / 10;
        var bins = Math.Clamp((int)Math.Ceiling((max - min) / width), 5, 40);
        width = (max - min) / bins;
        var counts = new int[bins];
        foreach (var x in v) counts[Math.Min(bins - 1, (int)((x - min) / width))]++;
        return Enumerable.Range(0, bins).Select(i => new HistogramBin(min + i * width, min + (i + 1) * width, counts[i])).ToList();
    }

    /// <summary>Pearson correlation over rows where both values are present; NaN when fewer than 3 pairs or no variance.</summary>
    public static double Pearson(double[] a, double[] b)
    {
        double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0; var n = 0;
        for (var i = 0; i < a.Length; i++)
        {
            if (double.IsNaN(a[i]) || double.IsNaN(b[i])) continue;
            n++; sx += a[i]; sy += b[i]; sxx += a[i] * a[i]; syy += b[i] * b[i]; sxy += a[i] * b[i];
        }
        if (n < 3) return double.NaN;
        var cov = sxy - sx * sy / n; var vx = sxx - sx * sx / n; var vy = syy - sy * sy / n;
        return vx <= 0 || vy <= 0 ? double.NaN : cov / Math.Sqrt(vx * vy);
    }

    public static (IReadOnlyList<string> Names, double[,] Matrix) Correlation(Frame f, int maxColumns = 15)
    {
        var cols = f.Columns.Where(c => c.Kind is IqKind.Numeric or IqKind.Boolean).Take(maxColumns).ToList();
        var m = new double[cols.Count, cols.Count];
        for (var i = 0; i < cols.Count; i++)
            for (var j = i; j < cols.Count; j++)
                m[i, j] = m[j, i] = i == j ? 1 : Pearson(cols[i].Num, cols[j].Num);
        return (cols.Select(c => c.Name).ToList(), m);
    }

    public static DateTime Truncate(DateTime d, TimeGrain g) => g switch
    {
        TimeGrain.Day => d.Date,
        TimeGrain.Week => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7)), // ISO week starts Monday
        TimeGrain.Month => new DateTime(d.Year, d.Month, 1),
        TimeGrain.Quarter => new DateTime(d.Year, (d.Month - 1) / 3 * 3 + 1, 1),
        _ => new DateTime(d.Year, 1, 1),
    };

    public static DateTime Next(DateTime p, TimeGrain g, int k = 1) => g switch
    {
        TimeGrain.Day => p.AddDays(k),
        TimeGrain.Week => p.AddDays(7 * k),
        TimeGrain.Month => p.AddMonths(k),
        TimeGrain.Quarter => p.AddMonths(3 * k),
        _ => p.AddYears(k),
    };

    /// <summary>Aggregates a measure per period. Empty periods between the first and last are filled (0 for Count/Sum, gap otherwise).</summary>
    public static List<SeriesPoint> Series(Frame f, string dateColumn, string? measure, Agg agg, TimeGrain grain)
    {
        var dc = f[dateColumn];
        if (dc.Kind != IqKind.Date) throw new ArgumentException($"'{dateColumn}' is not a date column.");
        var mc = measure is null ? null : f[measure];
        if (mc is not null && mc.Kind is not (IqKind.Numeric or IqKind.Boolean)) throw new ArgumentException($"'{measure}' is not numeric.");
        var groups = new SortedDictionary<DateTime, List<double>>();
        for (var i = 0; i < f.Rows; i++)
        {
            if (dc.Dates[i] is not { } d) continue;
            var key = Truncate(d, grain);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = [];
            list.Add(mc is null ? 1 : mc.Num[i]);
        }
        var points = new List<SeriesPoint>();
        if (groups.Count == 0) return points;
        for (var p = groups.Keys.First(); p <= groups.Keys.Last(); p = Next(p, grain))
        {
            if (!groups.TryGetValue(p, out var list)) { if (agg is Agg.Count or Agg.Sum) points.Add(new(p, 0, 0)); continue; }
            var vals = list.Where(v => !double.IsNaN(v)).ToList();
            var value = agg switch
            {
                Agg.Count => list.Count,
                Agg.Sum => vals.Sum(),
                Agg.Mean => vals.Count == 0 ? double.NaN : vals.Average(),
                Agg.Min => vals.Count == 0 ? double.NaN : vals.Min(),
                _ => vals.Count == 0 ? double.NaN : vals.Max(),
            };
            if (!double.IsNaN(value)) points.Add(new(p, value, list.Count));
        }
        return points;
    }

    /// <summary>Least-squares line through the series (x = period index).</summary>
    public static Trend LinearTrend(IReadOnlyList<double> y)
    {
        var n = y.Count;
        if (n < 3) return new(0, n > 0 ? y[0] : 0, 0, 0, "Not enough periods");
        double mx = (n - 1) / 2.0, my = y.Average(), sxy = 0, sxx = 0, ss = 0;
        for (var i = 0; i < n; i++) { sxy += (i - mx) * (y[i] - my); sxx += (i - mx) * (i - mx); ss += (y[i] - my) * (y[i] - my); }
        var slope = sxy / sxx;
        var intercept = my - slope * mx;
        var r2 = ss == 0 ? 0 : slope * slope * sxx / ss;
        var start = intercept; var end = intercept + slope * (n - 1);
        var change = start == 0 ? 0 : 100 * (end - start) / Math.Abs(start);
        var dir = r2 < 0.1 || Math.Abs(change) < 2 ? "Flat" : slope > 0 ? "Rising" : "Falling";
        return new(slope, intercept, r2, change, dir);
    }

    public static string Fmt(double? v) => v is null || double.IsNaN(v.Value) ? "—"
        : Math.Abs(v.Value) >= 1e6 ? v.Value.ToString("#,0", CultureInfo.InvariantCulture)
        : Math.Abs(v.Value) >= 100 ? v.Value.ToString("#,0.##", CultureInfo.InvariantCulture)
        : v.Value.ToString("0.####", CultureInfo.InvariantCulture);
}
