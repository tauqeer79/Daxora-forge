namespace DataEngineering.Intelligence;

public sealed record RowReason(string Column, string Value, string Why, double Strength);

public sealed record RowAnomaly(int Row, double Score, IReadOnlyList<RowReason> Reasons, IReadOnlyList<string?> Values);

public sealed record RowAnomalyResult(int Rows, int Flagged, double Threshold, IReadOnlyList<string> Columns, IReadOnlyList<RowAnomaly> Top, string Settings);

public sealed record RowAnomalyOptions(int Trees = 100, int SampleSize = 256, double Threshold = 0.6, int Top = 50, int Seed = 42);

/// <summary>
/// Isolation forest (Liu, Ting &amp; Zhou 2008): rows that random splits separate in few steps are unusual across the
/// chosen columns together. Score = 2^(−mean path / c(ψ)); about 0.5 is normal, above 0.6 is unusual.
/// Each flagged row is explained by the columns whose values are furthest from typical (robust z, or rare category).
/// </summary>
public static class RowAnomalies
{
    private sealed class Node { public int Feature = -1; public double Split; public Node? L, R; public int Size; }

    /// <summary>Average path length of an unsuccessful search in a binary search tree of n points.</summary>
    public static double C(int n) => n <= 1 ? 0 : n == 2 ? 1 : 2 * (Math.Log(n - 1) + 0.5772156649) - 2.0 * (n - 1) / n;

    public static RowAnomalyResult Detect(Frame f, IReadOnlyList<string> columns, RowAnomalyOptions? options = null)
    {
        var o = options ?? new RowAnomalyOptions();
        if (columns.Count == 0) throw new ArgumentException("Choose at least one column.");
        var all = Enumerable.Range(0, f.Rows).ToList();
        var specs = Features.Fit(f, columns, all);
        if (specs.Count == 0) throw new ArgumentException("None of the chosen columns has usable values.");
        var x = all.Select(i => Features.Row(f, specs, i)).ToArray();
        if (x.Length < 20) throw new ArgumentException("Row anomaly detection needs at least 20 rows.");
        var psi = Math.Min(o.SampleSize, x.Length);
        var limit = (int)Math.Ceiling(Math.Log2(psi));
        var rng = new Random(o.Seed);
        var trees = new Node[o.Trees];
        for (var t = 0; t < o.Trees; t++)
        {
            var idx = Sampling.Shuffle(all, new Random(rng.Next())).Take(psi).ToArray();
            trees[t] = Grow(x, idx, 0, limit, new Random(rng.Next()));
        }
        var cpsi = C(psi);
        var score = new double[x.Length];
        Parallel.For(0, x.Length, i =>
        {
            var h = 0.0;
            foreach (var tree in trees) h += Path(tree, x[i], 0);
            score[i] = Math.Pow(2, -(h / trees.Length) / cpsi);
        });

        // Per-column explanation material.
        var z = new Dictionary<string, double[]>();
        var share = new Dictionary<string, Dictionary<string, double>>();
        foreach (var c in columns.Select(n => f[n]))
        {
            if (c.Kind == IqKind.Numeric) z[c.Name] = Anomalies.RobustZ(c.Num);
            else share[c.Name] = c.Str.Where(v => !string.IsNullOrEmpty(v)).GroupBy(v => v!).ToDictionary(g => g.Key, g => (double)g.Count() / f.Rows);
        }
        var shown = columns.ToList();
        var flagged = score.Count(s => s >= o.Threshold);
        var top = Enumerable.Range(0, x.Length).OrderByDescending(i => score[i]).ThenBy(i => i).Take(o.Top).Select(i =>
        {
            var reasons = new List<RowReason>();
            foreach (var name in columns)
            {
                var c = f[name];
                if (c.IsMissing(i)) continue;
                if (z.TryGetValue(c.Name, out var zz) && Math.Abs(zz[i]) >= 2)
                    reasons.Add(new(c.Name, Stats.Fmt(c.Num[i]), zz[i] > 0 ? $"high ({zz[i]:0.0} robust z)" : $"low ({zz[i]:0.0} robust z)", Math.Abs(zz[i])));
                else if (share.TryGetValue(c.Name, out var sh) && sh.TryGetValue(c.Str[i]!, out var p) && p < 0.05)
                    reasons.Add(new(c.Name, c.Str[i]!, $"rare value ({p:P1} of rows)", Math.Sqrt(-2 * Math.Log(p))));
            }
            if (reasons.Count == 0) reasons.Add(new("", "", "unusual combination of otherwise normal values", 0));
            return new RowAnomaly(i + 1, score[i], reasons.OrderByDescending(r => r.Strength).Take(3).ToList(), shown.Select(n => f[n].Str[i]).ToList());
        }).ToList();
        return new(x.Length, flagged, o.Threshold, shown, top, $"{o.Trees} trees, {psi} rows per tree");
    }

    private static Node Grow(double[][] x, int[] idx, int depth, int limit, Random rng)
    {
        if (depth >= limit || idx.Length <= 1) return new Node { Size = idx.Length };
        var p = x[0].Length;
        // Pick a feature that still varies among these rows (a few tries), then a uniform split between its min and max.
        for (var attempt = 0; attempt < p * 2; attempt++)
        {
            var f = rng.Next(p);
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var i in idx) { var v = x[i][f]; if (v < lo) lo = v; if (v > hi) hi = v; }
            if (hi <= lo) continue;
            var split = lo + rng.NextDouble() * (hi - lo);
            var l = idx.Where(i => x[i][f] < split).ToArray();
            var r = idx.Where(i => x[i][f] >= split).ToArray();
            return new Node { Feature = f, Split = split, Size = idx.Length, L = Grow(x, l, depth + 1, limit, rng), R = Grow(x, r, depth + 1, limit, rng) };
        }
        return new Node { Size = idx.Length };
    }

    private static double Path(Node n, double[] row, int depth)
    {
        while (n.Feature >= 0) { n = row[n.Feature] < n.Split ? n.L! : n.R!; depth++; }
        return depth + C(n.Size);
    }
}
