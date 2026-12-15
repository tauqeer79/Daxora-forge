namespace DataEngineering.Intelligence;

public sealed record SegmentProfile(int Segment, int Size, double Share, IReadOnlyList<(string Feature, double Mean, double Overall, double Lift)> Distinctive);

public sealed record SegmentationResult(int K, double Silhouette, IReadOnlyList<int> Assignment, IReadOnlyList<SegmentProfile> Profiles,
    IReadOnlyList<(int K, double Silhouette)> Tried, IReadOnlyList<string> FeatureNames, List<FeatureSpec> Specs, double[][] Centroids,
    string Algorithm = SegmentAlgorithms.KMeans, int Noise = 0, string Settings = "");

public static class SegmentAlgorithms
{
    public const string KMeans = "KMeans", Hierarchical = "Hierarchical", Density = "Density";
    public static readonly string[] All = [KMeans, Hierarchical, Density];
    public static string Label(string a) => a switch { Hierarchical => "Hierarchical (Ward)", Density => "Density (DBSCAN)", _ => "k-means" };
    public static string Describe(string a) => a switch
    {
        Hierarchical => "Merges the closest rows step by step into a tree of groups and cuts it at k. Good for uneven group sizes.",
        Density => "Finds dense areas of any shape and decides the number of groups itself; rows in sparse areas are marked as noise (segment 0). k is ignored.",
        _ => "Splits rows into k round groups around their averages. Fast and a good default.",
    };
}

/// <summary>k-means on standardised features (k-means++ seeding, seeded RNG), k chosen by silhouette when not given.</summary>
public static class Segments
{
    public const int MaxSilhouetteRows = 1000, MaxHierarchyRows = 1500, MaxDensityRows = 3000;

    public static SegmentationResult Run(Frame f, IReadOnlyList<string> columns, int? k, int seed = 42, string algorithm = SegmentAlgorithms.KMeans)
    {
        if (columns.Count == 0) throw new ArgumentException("Choose at least one column to segment on.");
        var rows = Enumerable.Range(0, f.Rows).ToList();
        var specs = Features.Fit(f, columns, rows);
        var x = rows.Select(i => Features.Row(f, specs, i)).ToArray();
        if (x.Length < 10) throw new ArgumentException("Segmentation needs at least 10 rows.");
        var rng = new Random(seed);
        var sampleIdx = x.Length <= MaxSilhouetteRows ? Enumerable.Range(0, x.Length).ToList() : Sampling.Shuffle(Enumerable.Range(0, x.Length).ToList(), new Random(seed)).Take(MaxSilhouetteRows).ToList();

        var tried = new List<(int, double)>();
        (int[] Assign, double[][] Centroids, double Sil) best = default;
        var settings = "";
        var noise = 0;
        if (algorithm == SegmentAlgorithms.Density)
        {
            var (assign, eps, minPts) = Dbscan(x, seed);
            noise = assign.Count(a => a < 0);
            var kk = assign.Where(a => a >= 0).DefaultIfEmpty(-1).Max() + 1;
            if (kk < 1) throw new ArgumentException("No dense groups found: every row looks isolated on these columns. Try fewer columns or k-means.");
            var sil = kk < 2 ? 0 : Silhouette(x, assign, sampleIdx.Where(i => assign[i] >= 0).ToList());
            best = (assign, Centroids(x, assign, kk), sil);
            tried.Add((kk, sil));
            settings = $"radius {eps:0.###}, min {minPts} neighbours, {noise:N0} noise rows";
        }
        else if (algorithm == SegmentAlgorithms.Hierarchical)
        {
            var sample = x.Length <= MaxHierarchyRows ? Enumerable.Range(0, x.Length).ToArray() : Sampling.Shuffle(Enumerable.Range(0, x.Length).ToList(), new Random(seed)).Take(MaxHierarchyRows).ToArray();
            var merges = WardMerges(sample.Select(i => x[i]).ToArray());
            foreach (var kk in k is { } fixedK ? [Math.Clamp(fixedK, 2, 12)] : Enumerable.Range(2, 7))
            {
                if (kk >= sample.Length) break;
                var local = Cut(merges, sample.Length, kk);
                var cent = Centroids(sample.Select(i => x[i]).ToArray(), local, kk);
                var assign = x.Select(r => Nearest(r, cent)).ToArray();
                for (var j = 0; j < sample.Length; j++) assign[sample[j]] = local[j];
                var sil = Silhouette(x, assign, sampleIdx);
                tried.Add((kk, sil));
                if (best.Assign is null || sil > best.Sil) best = (assign, cent, sil);
            }
            settings = sample.Length < x.Length ? $"tree built on {sample.Length:N0} rows, the rest joined to the nearest group" : "";
        }
        else
        {
            foreach (var kk in k is { } fixedK ? [Math.Clamp(fixedK, 2, 12)] : Enumerable.Range(2, 7))
            {
                if (kk >= x.Length) break;
                var (assign, centroids) = KMeans(x, kk, new Random(seed + kk));
                var sil = Silhouette(x, assign, sampleIdx);
                tried.Add((kk, sil));
                if (best.Assign is null || sil > best.Sil) best = (assign, centroids, sil);
            }
        }
        var names = specs.SelectMany(s => s.FeatureNames()).ToList();
        // Profiles in original units: numeric means, category shares.
        var profiles = new List<SegmentProfile>();
        if (best.Assign is null || best.Centroids is null)
            throw new ArgumentException("The requested number of groups must be smaller than the number of available rows.", nameof(k));
        var kFinal = best.Centroids.Length;
        for (var s = 0; s < kFinal; s++)
        {
            var members = Enumerable.Range(0, x.Length).Where(i => best.Assign[i] == s).ToList();
            var dist = new List<(string, double, double, double)>();
            var col = 0;
            foreach (var spec in specs)
            {
                if (spec.Kind == IqKind.Numeric)
                {
                    var overall = spec.Mean;
                    var mean = members.Count == 0 ? 0 : members.Average(i => x[i][col] * spec.Std + spec.Mean);
                    dist.Add((spec.Column, mean, overall, spec.Std == 0 ? 0 : (mean - overall) / spec.Std));
                    col++;
                }
                else
                {
                    foreach (var level in spec.Levels)
                    {
                        var overall = x.Average(r => r[col]);
                        var share = members.Count == 0 ? 0 : members.Average(i => x[i][col]);
                        dist.Add(($"{spec.Column} = {level}", 100 * share, 100 * overall, overall == 0 ? 0 : (share - overall) / Math.Sqrt(overall * (1 - overall) + 1e-9)));
                        col++;
                    }
                }
            }
            profiles.Add(new(s + 1, members.Count, (double)members.Count / x.Length, dist.OrderByDescending(d => Math.Abs(d.Item4)).Take(5).ToList()));
        }
        return new(kFinal, best.Sil, best.Assign.Select(a => a + 1).ToList(), profiles.OrderByDescending(p => p.Size).ToList(), tried, names, specs, best.Centroids, algorithm, noise, settings);
    }

    private static double D2(double[] a, double[] b) { var s = 0.0; for (var i = 0; i < a.Length; i++) { var d = a[i] - b[i]; s += d * d; } return s; }

    public static (int[] Assign, double[][] Centroids) KMeans(double[][] x, int k, Random rng, int maxIter = 100)
    {
        var p = x[0].Length;
        // k-means++ seeding
        var centroids = new List<double[]> { (double[])x[rng.Next(x.Length)].Clone() };
        var d = x.Select(r => D2(r, centroids[0])).ToArray();
        while (centroids.Count < k)
        {
            var total = d.Sum();
            var target = rng.NextDouble() * total;
            var idx = 0;
            for (var acc = 0.0; idx < x.Length - 1; idx++) { acc += d[idx]; if (acc >= target) break; }
            centroids.Add((double[])x[idx].Clone());
            for (var i = 0; i < x.Length; i++) d[i] = Math.Min(d[i], D2(x[i], centroids[^1]));
        }
        var assign = new int[x.Length];
        for (var iter = 0; iter < maxIter; iter++)
        {
            var changed = false;
            for (var i = 0; i < x.Length; i++)
            {
                var bestC = 0; var bestD = double.MaxValue;
                for (var c = 0; c < k; c++) { var dd = D2(x[i], centroids[c]); if (dd < bestD) { bestD = dd; bestC = c; } }
                if (assign[i] != bestC || iter == 0) { changed |= assign[i] != bestC; assign[i] = bestC; }
            }
            var sums = new double[k][]; var counts = new int[k];
            for (var c = 0; c < k; c++) sums[c] = new double[p];
            for (var i = 0; i < x.Length; i++) { counts[assign[i]]++; for (var j = 0; j < p; j++) sums[assign[i]][j] += x[i][j]; }
            for (var c = 0; c < k; c++)
                if (counts[c] > 0) for (var j = 0; j < p; j++) centroids[c][j] = sums[c][j] / counts[c];
                else centroids[c] = (double[])x[rng.Next(x.Length)].Clone(); // re-seed an empty cluster
            if (!changed && iter > 0) break;
        }
        return (assign, centroids.ToArray());
    }

    /// <summary>Mean silhouette over a sample of points (exact over the sample).</summary>
    public static double Silhouette(double[][] x, int[] assign, IReadOnlyList<int> sample)
    {
        var total = 0.0; var n = 0;
        var byCluster = sample.GroupBy(i => assign[i]).ToDictionary(g => g.Key, g => g.ToList());
        if (byCluster.Count < 2) return 0;
        foreach (var i in sample)
        {
            var own = byCluster[assign[i]];
            if (own.Count < 2) continue;
            var a = own.Where(j => j != i).Average(j => Math.Sqrt(D2(x[i], x[j])));
            var b = byCluster.Where(kv => kv.Key != assign[i]).Min(kv => kv.Value.Average(j => Math.Sqrt(D2(x[i], x[j]))));
            total += (b - a) / Math.Max(a, b); n++;
        }
        return n == 0 ? 0 : total / n;
    }

    private static double[][] Centroids(double[][] x, int[] assign, int k)
    {
        var p = x[0].Length; var c = new double[k][]; var n = new int[k];
        for (var i = 0; i < k; i++) c[i] = new double[p];
        for (var i = 0; i < x.Length; i++) { if (assign[i] < 0) continue; n[assign[i]]++; for (var j = 0; j < p; j++) c[assign[i]][j] += x[i][j]; }
        for (var i = 0; i < k; i++) if (n[i] > 0) for (var j = 0; j < p; j++) c[i][j] /= n[i];
        return c;
    }

    private static int Nearest(double[] r, double[][] c) { var b = 0; var bd = double.MaxValue; for (var i = 0; i < c.Length; i++) { var d = D2(r, c[i]); if (d < bd) { bd = d; b = i; } } return b; }

    /// <summary>Ward agglomeration with the nearest-neighbour-chain algorithm (O(n²)); returns merges (a, b, height).</summary>
    public static List<(int A, int B, double H)> WardMerges(double[][] x)
    {
        var n = x.Length;
        var d = new double[n][];
        for (var i = 0; i < n; i++) { d[i] = new double[n]; for (var j = 0; j < i; j++) d[i][j] = d[j][i] = D2(x[i], x[j]); }
        var size = Enumerable.Repeat(1, n).ToArray();
        var active = Enumerable.Repeat(true, n).ToArray();
        var merges = new List<(int, int, double)>();
        var chain = new List<int>();
        var left = n;
        while (left > 1)
        {
            if (chain.Count == 0) chain.Add(Array.IndexOf(active, true));
            while (true)
            {
                var a = chain[^1];
                var prev = chain.Count > 1 ? chain[^2] : -1;
                var b = prev; var bd = prev >= 0 ? d[a][prev] : double.MaxValue;
                for (var j = 0; j < n; j++) if (active[j] && j != a && d[a][j] < bd) { bd = d[a][j]; b = j; }
                if (b == prev) break;
                chain.Add(b);
            }
            var u = chain[^1]; var v = chain[^2];
            chain.RemoveRange(chain.Count - 2, 2);
            merges.Add((u, v, d[u][v]));
            // Lance–Williams Ward update (on squared distances); the merged cluster keeps index v.
            for (var j = 0; j < n; j++)
            {
                if (!active[j] || j == u || j == v) continue;
                var t = size[u] + size[v] + size[j];
                var nd = ((size[u] + size[j]) * d[u][j] + (size[v] + size[j]) * d[v][j] - size[j] * d[u][v]) / t;
                d[v][j] = d[j][v] = nd;
            }
            size[v] += size[u]; active[u] = false; left--;
        }
        return merges;
    }

    /// <summary>Cluster labels 0..k-1 after applying the n−k lowest merges.</summary>
    public static int[] Cut(List<(int A, int B, double H)> merges, int n, int k)
    {
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        foreach (var m in merges.OrderBy(m => m.H).Take(n - k)) parent[Find(m.A)] = Find(m.B);
        var map = new Dictionary<int, int>();
        return Enumerable.Range(0, n).Select(i => { var r = Find(i); if (!map.TryGetValue(r, out var l)) map[r] = l = map.Count; return l; }).ToArray();
    }

    /// <summary>DBSCAN on a sample with the radius picked at the knee of the sorted k-distance curve; the rest join the nearest core row within the radius, else noise (−1).</summary>
    public static (int[] Assign, double Eps, int MinPts) Dbscan(double[][] x, int seed)
    {
        var p = x[0].Length;
        var minPts = Math.Clamp(2 * p, 4, 20);
        var sample = x.Length <= MaxDensityRows ? Enumerable.Range(0, x.Length).ToArray() : Sampling.Shuffle(Enumerable.Range(0, x.Length).ToList(), new Random(seed)).Take(MaxDensityRows).ToArray();
        var m = sample.Length;
        var dist = new double[m][];
        Parallel.For(0, m, i => { dist[i] = new double[m]; for (var j = 0; j < m; j++) dist[i][j] = Math.Sqrt(D2(x[sample[i]], x[sample[j]])); });
        var kd = dist.Select(r => r.OrderBy(v => v).ElementAt(Math.Min(minPts, m - 1))).OrderBy(v => v).ToArray();
        // Knee: the point furthest below the straight line from the first to the last k-distance.
        var knee = 0; var far = -1.0;
        for (var i = 0; i < kd.Length; i++)
        {
            var line = kd[0] + (kd[^1] - kd[0]) * i / Math.Max(1, kd.Length - 1);
            if (line - kd[i] > far) { far = line - kd[i]; knee = i; }
        }
        var eps = Math.Max(kd[knee], 1e-9);
        var core = Enumerable.Range(0, m).Select(i => dist[i].Count(v => v <= eps) >= minPts).ToArray();
        var label = Enumerable.Repeat(-1, m).ToArray();
        var next = 0;
        for (var i = 0; i < m; i++)
        {
            if (!core[i] || label[i] >= 0) continue;
            var queue = new Queue<int>(); queue.Enqueue(i); label[i] = next;
            while (queue.Count > 0)
            {
                var q = queue.Dequeue();
                if (!core[q]) continue;
                for (var j = 0; j < m; j++) if (label[j] < 0 && dist[q][j] <= eps) { label[j] = next; queue.Enqueue(j); }
            }
            next++;
        }
        // Splinters smaller than 1% of rows (and at least 2 × minPts) are noise, not groups; renumber the rest by size.
        var minSize = Math.Max(2 * minPts, m / 100);
        var keep = label.Where(l => l >= 0).GroupBy(l => l).Where(g => g.Count() >= minSize).OrderByDescending(g => g.Count()).Select((g, n) => (g.Key, n)).ToDictionary(t => t.Key, t => t.n);
        for (var i = 0; i < m; i++) label[i] = label[i] >= 0 && keep.TryGetValue(label[i], out var nl) ? nl : -1;
        core = Enumerable.Range(0, m).Select(i => core[i] && label[i] >= 0).ToArray();
        var assign = Enumerable.Repeat(-1, x.Length).ToArray();
        for (var i = 0; i < m; i++) assign[sample[i]] = label[i];
        if (m < x.Length)
        {
            var cores = Enumerable.Range(0, m).Where(i => core[i]).ToArray();
            var inSample = new HashSet<int>(sample);
            Parallel.For(0, x.Length, i =>
            {
                if (inSample.Contains(i)) return;
                var bd = double.MaxValue; var bl = -1;
                foreach (var c in cores) { var dd = D2(x[i], x[sample[c]]); if (dd < bd) { bd = dd; bl = label[c]; } }
                assign[i] = Math.Sqrt(bd) <= eps ? bl : -1;
            });
        }
        return (assign, eps, minPts);
    }
}
