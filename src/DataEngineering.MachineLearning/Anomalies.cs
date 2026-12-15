namespace DataEngineering.Intelligence;

public enum AnomalyKind { NumericOutlier, TimeSeries, CategorySpike, Volume, Quality }

public sealed record Anomaly(AnomalyKind Kind, string Column, string Where, double Value, double Expected, double Score, string Explanation);

public sealed record AnomalyOptions(string? DateColumn = null, TimeGrain Grain = TimeGrain.Day, double Threshold = 3.5, int MaxPerKind = 25);

/// <summary>
/// Deterministic anomaly detection with robust statistics: modified z-scores (median and MAD) for values,
/// residuals from a rolling median for time series, and share changes against the baseline for categories.
/// </summary>
public static class Anomalies
{
    /// <summary>Modified z-score (Iglewicz–Hoaglin): 0.6745·(x − median)/MAD. |z| above 3.5 is the usual outlier cut-off.</summary>
    public static double[] RobustZ(IReadOnlyList<double> x)
    {
        var v = x.Where(d => !double.IsNaN(d)).OrderBy(d => d).ToArray();
        var z = new double[x.Count];
        if (v.Length < 5) return z;
        var med = Stats.Quantile(v, .5);
        var mad = Stats.Quantile(v.Select(d => Math.Abs(d - med)).OrderBy(d => d).ToArray(), .5);
        if (mad == 0)
        {
            // More than half the values are identical: fall back to the mean absolute deviation.
            var meanAd = v.Average(d => Math.Abs(d - med));
            if (meanAd == 0) return z;
            for (var i = 0; i < x.Count; i++) z[i] = double.IsNaN(x[i]) ? 0 : (x[i] - med) / (1.253314 * meanAd);
            return z;
        }
        for (var i = 0; i < x.Count; i++) z[i] = double.IsNaN(x[i]) ? 0 : 0.6745 * (x[i] - med) / mad;
        return z;
    }

    public static List<Anomaly> Detect(Frame f, AnomalyOptions o)
    {
        var found = new List<Anomaly>();
        // 1. Numeric outliers per column.
        foreach (var c in f.Columns.Where(c => c.Kind == IqKind.Numeric))
        {
            var z = RobustZ(c.Num);
            var med = Stats.Quantile(Stats.Values(c).OrderBy(d => d).ToArray(), .5);
            found.AddRange(Enumerable.Range(0, f.Rows).Where(i => Math.Abs(z[i]) > o.Threshold).OrderByDescending(i => Math.Abs(z[i])).Take(o.MaxPerKind)
                .Select(i => new Anomaly(AnomalyKind.NumericOutlier, c.Name, $"row {i + 1}", c.Num[i], med, z[i],
                    $"{Stats.Fmt(c.Num[i])} is {Math.Abs(z[i]):0.0} robust deviations {(z[i] > 0 ? "above" : "below")} the median {Stats.Fmt(med)}.")));
        }
        if (o.DateColumn is null || !f.Has(o.DateColumn) || f[o.DateColumn].Kind != IqKind.Date) return found;

        // 2. Volume: rows per period.
        var volume = Stats.Series(f, o.DateColumn, null, Agg.Count, o.Grain);
        found.AddRange(SeriesAnomalies(volume, "(rows)", AnomalyKind.Volume, o, "rows"));

        // 3. Time series of every numeric measure (sum per period).
        foreach (var c in f.Columns.Where(c => c.Kind == IqKind.Numeric))
            found.AddRange(SeriesAnomalies(Stats.Series(f, o.DateColumn, c.Name, Agg.Sum, o.Grain), c.Name, AnomalyKind.TimeSeries, o, "total"));

        // 4. Quality: share of missing values per period, per column.
        var dc = f[o.DateColumn];
        var periods = Enumerable.Range(0, f.Rows).Where(i => dc.Dates[i] is not null).GroupBy(i => Stats.Truncate(dc.Dates[i]!.Value, o.Grain)).OrderBy(g => g.Key).ToList();
        if (periods.Count >= 6)
            foreach (var c in f.Columns.Where(c => c.Name != dc.Name))
            {
                var pts = periods.Select(g => new SeriesPoint(g.Key, 100.0 * g.Count(c.IsMissing) / g.Count(), g.Count())).ToList();
                if (pts.All(p => p.Value == 0)) continue;
                found.AddRange(SeriesAnomalies(pts, c.Name, AnomalyKind.Quality, o, "% missing").Where(a => a.Value > a.Expected));
            }

        // 5. Category spikes: a category's share in a period against its share over all periods.
        if (periods.Count >= 4)
            foreach (var c in f.Columns.Where(c => c.Kind is IqKind.Category or IqKind.Boolean))
            {
                var overall = Enumerable.Range(0, f.Rows).Where(i => !c.IsMissing(i)).GroupBy(i => c.Str[i]!).ToDictionary(g => g.Key, g => (double)g.Count());
                var total = overall.Values.Sum();
                if (total == 0) continue;
                var spikes = new List<Anomaly>();
                foreach (var g in periods)
                {
                    var n = g.Count(i => !c.IsMissing(i));
                    if (n < 20) continue; // too few rows for a stable share
                    foreach (var cat in g.Where(i => !c.IsMissing(i)).GroupBy(i => c.Str[i]!))
                    {
                        var p0 = overall[cat.Key] / total;
                        var p = (double)cat.Count() / n;
                        var se = Math.Sqrt(p0 * (1 - p0) / n);
                        if (se == 0) continue;
                        var zc = (p - p0) / se;
                        if (zc > o.Threshold + 0.5 && p - p0 > 0.05)
                            spikes.Add(new(AnomalyKind.CategorySpike, c.Name, $"{g.Key:yyyy-MM-dd} · {cat.Key}", 100 * p, 100 * p0, zc,
                                $"'{cat.Key}' was {100 * p:0.#}% of {c.Name} in the {o.Grain.ToString().ToLowerInvariant()} of {g.Key:yyyy-MM-dd}, against {100 * p0:0.#}% overall (z = {zc:0.0})."));
                    }
                }
                found.AddRange(spikes.OrderByDescending(a => a.Score).Take(o.MaxPerKind));
            }
        return found;
    }

    /// <summary>Points far from the rolling median of their neighbours (window 7), scaled by the MAD of the residuals.</summary>
    public static List<Anomaly> SeriesAnomalies(IReadOnlyList<SeriesPoint> s, string column, AnomalyKind kind, AnomalyOptions o, string unit)
    {
        if (s.Count < 8) return [];
        const int half = 3;
        var expected = new double[s.Count];
        var resid = new double[s.Count];
        for (var i = 0; i < s.Count; i++)
        {
            var window = new List<double>();
            for (var j = Math.Max(0, i - half); j <= Math.Min(s.Count - 1, i + half); j++) if (j != i) window.Add(s[j].Value);
            window.Sort();
            expected[i] = Stats.Quantile(window.ToArray(), .5);
            resid[i] = s[i].Value - expected[i];
        }
        var z = RobustZ(resid);
        return Enumerable.Range(0, s.Count).Where(i => Math.Abs(z[i]) > o.Threshold).OrderByDescending(i => Math.Abs(z[i])).Take(o.MaxPerKind)
            .Select(i => new Anomaly(kind, column, s[i].Period.ToString("yyyy-MM-dd"), s[i].Value, expected[i], z[i],
                $"{(column == "(rows)" ? "Row count" : column)} {unit} {Stats.Fmt(s[i].Value)} in the {o.Grain.ToString().ToLowerInvariant()} of {s[i].Period:yyyy-MM-dd}; nearby periods suggest about {Stats.Fmt(expected[i])} (z = {z[i]:0.0}).")).ToList();
    }
}
