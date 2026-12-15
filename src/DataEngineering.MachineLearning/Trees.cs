using DataEngineering.Domain;

namespace DataEngineering.Intelligence;

/// <summary>Histogram trees: each feature is cut into at most 32 quantile bins on the training rows; splits are chosen on bin edges.</summary>
internal sealed class Binned
{
    public const int MaxBins = 32;
    public readonly byte[][] Bins;        // [feature][row]
    public readonly double[][] Edges;     // [feature] upper edge of bin b (x <= Edges[b] → bin ≤ b)
    public readonly int Rows, Features;

    public Binned(double[][] x)
    {
        Rows = x.Length;
        Features = Rows == 0 ? 0 : x[0].Length;
        Bins = new byte[Features][];
        Edges = new double[Features][];
        for (var f = 0; f < Features; f++)
        {
            var values = new double[Rows];
            for (var i = 0; i < Rows; i++) values[i] = x[i][f];
            var distinct = values.Distinct().Order().ToArray();
            double[] edges;
            if (distinct.Length <= MaxBins)
                edges = distinct.Take(distinct.Length - 1).Select((v, k) => (v + distinct[k + 1]) / 2).ToArray();
            else
            {
                var sorted = values.Order().ToArray();
                edges = Enumerable.Range(1, MaxBins - 1).Select(q => sorted[(int)((long)q * (Rows - 1) / MaxBins)]).Distinct().ToArray();
            }
            Edges[f] = edges;
            var b = new byte[Rows];
            for (var i = 0; i < Rows; i++)
            {
                var k = Array.BinarySearch(edges, values[i]);
                b[i] = (byte)(k >= 0 ? k : ~k);
            }
            Bins[f] = b;
        }
    }

    public int BinCount(int f) => Edges[f].Length + 1;
}

/// <summary>
/// Grows one tree on gradients (Outputs per row) and hessians: gain = Σ G²/(H+λ) left + right − parent; leaf = −G/(H+λ).
/// Random forests pass g = −y, h = 1, λ = 0 (leaf = mean, gain = variance reduction; one-hot classes give Gini).
/// </summary>
internal sealed class TreeGrower(Binned data, int outputs, int maxDepth, int minLeaf, double lambda, int featuresPerSplit, Random rng, bool extra = false)
{
    private readonly List<int> _feature = [], _left = [], _right = [];
    private readonly List<double> _threshold = [], _value = [];

    public ScoreTree Grow(int[] rows, double[] g, double[] h)
    {
        Node(rows, g, h, 0);
        return new ScoreTree { Feature = [.. _feature], Threshold = [.. _threshold], Left = [.. _left], Right = [.. _right], Value = [.. _value] };
    }

    private int NewNode()
    {
        _feature.Add(-1); _threshold.Add(0); _left.Add(-1); _right.Add(-1);
        for (var k = 0; k < outputs; k++) _value.Add(0);
        return _feature.Count - 1;
    }

    private int Node(int[] rows, double[] g, double[] h, int depth)
    {
        var id = NewNode();
        var G = new double[outputs]; double H = 0;
        foreach (var i in rows) { for (var k = 0; k < outputs; k++) G[k] += g[i * outputs + k]; H += h[i]; }
        for (var k = 0; k < outputs; k++) _value[id * outputs + k] = H + lambda <= 0 ? 0 : -G[k] / (H + lambda);
        if (depth >= maxDepth || rows.Length < 2 * minLeaf) return id;

        double parent = 0; for (var k = 0; k < outputs; k++) parent += G[k] * G[k] / (H + lambda + 1e-12);
        var candidates = Enumerable.Range(0, data.Features).ToArray();
        if (featuresPerSplit < data.Features)
        {
            for (var j = candidates.Length - 1; j > 0; j--) { var r = rng.Next(j + 1); (candidates[j], candidates[r]) = (candidates[r], candidates[j]); }
            candidates = candidates.Take(featuresPerSplit).ToArray();
        }
        var best = new (double Gain, int Feature, int Bin)[candidates.Length];
        // Extra trees: one random cut per feature instead of the best one (drawn here, so the parallel loop stays deterministic).
        var cut = extra ? candidates.Select(f => data.BinCount(f) > 1 ? rng.Next(data.BinCount(f) - 1) : -1).ToArray() : null;
        Parallel.For(0, candidates.Length, new ParallelOptions { MaxDegreeOfParallelism = rows.Length > 2000 ? Environment.ProcessorCount : 1 }, c =>
        {
            var f = candidates[c];
            var nb = data.BinCount(f);
            var gb = new double[nb * outputs]; var hb = new double[nb]; var cb = new int[nb];
            var bins = data.Bins[f];
            foreach (var i in rows)
            {
                var b = bins[i];
                for (var k = 0; k < outputs; k++) gb[b * outputs + k] += g[i * outputs + k];
                hb[b] += h[i]; cb[b]++;
            }
            var gl = new double[outputs]; double hl = 0; var cl = 0;
            var top = (Gain: 0.0, Feature: -1, Bin: -1);
            for (var b = 0; b < nb - 1; b++)
            {
                for (var k = 0; k < outputs; k++) gl[k] += gb[b * outputs + k];
                hl += hb[b]; cl += cb[b];
                if (cut is not null && b != cut[c]) continue;
                if (cl < minLeaf) continue;
                if (rows.Length - cl < minLeaf) break;
                var hr = H - hl;
                double score = 0;
                for (var k = 0; k < outputs; k++) { var gr = G[k] - gl[k]; score += gl[k] * gl[k] / (hl + lambda + 1e-12) + gr * gr / (hr + lambda + 1e-12); }
                var gain = score - parent;
                if (gain > top.Gain + 1e-12) top = (gain, f, b);
            }
            best[c] = top;
        });
        var pick = best.Where(b => b.Feature >= 0).OrderByDescending(b => b.Gain).ThenBy(b => b.Feature).FirstOrDefault();
        if (pick.Feature < 0 || pick.Gain <= 1e-9) return id;

        var fb = data.Bins[pick.Feature];
        var leftRows = rows.Where(i => fb[i] <= pick.Bin).ToArray();
        var rightRows = rows.Where(i => fb[i] > pick.Bin).ToArray();
        _feature[id] = pick.Feature;
        _threshold[id] = data.Edges[pick.Feature][pick.Bin];
        var l = Node(leftRows, g, h, depth + 1);
        _left[id] = l;
        var r2 = Node(rightRows, g, h, depth + 1);
        _right[id] = r2;
        return id;
    }
}

public sealed record ForestOptions(int Trees = 80, int MaxDepth = 10, int MinLeaf = 3, double? FeatureShare = null, int Seed = 42, bool Bootstrap = true, bool Extra = false);

public sealed record BoostOptions(int MaxRounds = 300, double LearningRate = 0.1, int MaxDepth = 4, int MinLeaf = 10, double Lambda = 1, double Subsample = 0.8, int Patience = 20, int Seed = 42);

/// <summary>Random forests and gradient boosting over encoded features (classes as 0..K−1 in y).</summary>
public static class TreeLearners
{
    public static ScoringModel Forest(double[][] x, double[] y, ScoreTask task, int classes, ForestOptions o)
    {
        var data = new Binned(x);
        var n = x.Length;
        var outputs = task == ScoreTask.Regression ? 1 : classes;
        var g = new double[n * outputs];
        for (var i = 0; i < n; i++)
            if (task == ScoreTask.Regression) g[i] = -y[i]; else g[i * outputs + (int)y[i]] = -1;
        var h = Enumerable.Repeat(1.0, n).ToArray();
        var share = o.FeatureShare ?? (task == ScoreTask.Regression ? 1.0 : 1.0 / Math.Sqrt(Math.Max(1, data.Features)));
        var mtry = Math.Max(1, (int)Math.Round(data.Features * share));
        var trees = new ScoreTree[o.Trees];
        Parallel.For(0, o.Trees, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, t =>
        {
            var rng = new Random(o.Seed * 7919 + t);
            var rows = new int[n];
            for (var i = 0; i < n; i++) rows[i] = o.Bootstrap ? rng.Next(n) : i;
            Array.Sort(rows);
            trees[t] = new TreeGrower(data, outputs, o.MaxDepth, o.MinLeaf, 0, mtry, rng, o.Extra).Grow(rows, g, h);
        });
        return new ScoringModel { Algorithm = "RandomForest", Task = task, Trees = [.. trees], Outputs = outputs };
    }

    /// <summary>
    /// Gradient boosting (squared error, log-loss or softmax). 15% of the training rows are held back to choose the number of
    /// rounds (stops after Patience rounds without improvement); the model keeps the best round count.
    /// </summary>
    public static (ScoringModel Model, int Rounds) Boost(double[][] x, double[] y, ScoreTask task, int classes, BoostOptions o)
    {
        var n = x.Length;
        var rng = new Random(o.Seed);
        var order = Enumerable.Range(0, n).OrderBy(_ => rng.Next()).ToArray();
        var nVal = Math.Max(1, (int)(n * 0.15));
        var val = order.Take(nVal).Order().ToArray();
        var fit = order.Skip(nVal).Order().ToArray();
        var data = new Binned(fit.Select(i => x[i]).ToArray());
        var yf = fit.Select(i => y[i]).ToArray();
        var yv = val.Select(i => y[i]).ToArray();
        var xv = val.Select(i => x[i]).ToArray();
        var m = fit.Length;
        var per = task == ScoreTask.MultiClassification ? classes : 1;

        var init = new double[per];
        if (task == ScoreTask.Regression) init[0] = yf.Average();
        else if (task == ScoreTask.BinaryClassification) { var p = Math.Clamp(yf.Average(), 1e-4, 1 - 1e-4); init[0] = Math.Log(p / (1 - p)); }
        else for (var k = 0; k < per; k++) init[k] = Math.Log(Math.Max(1e-4, yf.Count(v => (int)v == k) / (double)m));

        var raw = new double[m * per]; var rawV = new double[val.Length * per];
        for (var i = 0; i < m; i++) for (var k = 0; k < per; k++) raw[i * per + k] = init[k];
        for (var i = 0; i < val.Length; i++) for (var k = 0; k < per; k++) rawV[i * per + k] = init[k];
        var trees = new List<ScoreTree>();
        var bestLoss = Loss(task, per, rawV, yv); var bestRounds = 0;
        var g = new double[m]; var h = new double[m];
        for (var round = 1; round <= o.MaxRounds; round++)
        {
            var sample = fit.Length <= 1 ? Enumerable.Range(0, m).ToArray() : Enumerable.Range(0, m).Where(_ => rng.NextDouble() < o.Subsample).ToArray();
            if (sample.Length < 2 * o.MinLeaf) sample = Enumerable.Range(0, m).ToArray();
            for (var k = 0; k < per; k++)
            {
                for (var i = 0; i < m; i++)
                {
                    switch (task)
                    {
                        case ScoreTask.Regression: g[i] = raw[i] - yf[i]; h[i] = 1; break;
                        case ScoreTask.BinaryClassification: { var p = ScoringModel.Sigmoid(raw[i]); g[i] = p - yf[i]; h[i] = Math.Max(p * (1 - p), 1e-6); break; }
                        default:
                        {
                            var max = double.MinValue; for (var c = 0; c < per; c++) max = Math.Max(max, raw[i * per + c]);
                            double s = 0; for (var c = 0; c < per; c++) s += Math.Exp(raw[i * per + c] - max);
                            var p = Math.Exp(raw[i * per + k] - max) / s;
                            g[i] = p - ((int)yf[i] == k ? 1 : 0); h[i] = Math.Max(p * (1 - p), 1e-6); break;
                        }
                    }
                }
                var tree = new TreeGrower(data, 1, o.MaxDepth, o.MinLeaf, o.Lambda, data.Features, rng).Grow(sample, g, h);
                trees.Add(tree);
                // Update this class's raw scores (all fitting rows: tree applies to binned values; use the raw x for exactness).
                for (var i = 0; i < m; i++) raw[i * per + k] += o.LearningRate * tree.Value[tree.Leaf(x[fit[i]])];
                for (var i = 0; i < val.Length; i++) rawV[i * per + k] += o.LearningRate * tree.Value[tree.Leaf(xv[i])];
            }
            var loss = Loss(task, per, rawV, yv);
            if (loss < bestLoss - 1e-9) { bestLoss = loss; bestRounds = round; }
            else if (round - bestRounds >= o.Patience) break;
        }
        var keep = Math.Max(1, bestRounds) * per;
        return (new ScoringModel { Algorithm = "GradientBoosting", Task = task, Trees = trees.Take(keep).ToList(), LearningRate = o.LearningRate, Init = init, Outputs = 1 }, Math.Max(1, bestRounds));
    }

    private static double Loss(ScoreTask task, int per, double[] raw, double[] y)
    {
        if (y.Length == 0) return 0;
        double s = 0;
        for (var i = 0; i < y.Length; i++)
        {
            switch (task)
            {
                case ScoreTask.Regression: s += (raw[i] - y[i]) * (raw[i] - y[i]); break;
                case ScoreTask.BinaryClassification: { var p = Math.Clamp(ScoringModel.Sigmoid(raw[i]), 1e-12, 1 - 1e-12); s -= y[i] == 1 ? Math.Log(p) : Math.Log(1 - p); break; }
                default:
                {
                    var max = double.MinValue; for (var c = 0; c < per; c++) max = Math.Max(max, raw[i * per + c]);
                    double z = 0; for (var c = 0; c < per; c++) z += Math.Exp(raw[i * per + c] - max);
                    s -= raw[i * per + (int)y[i]] - max - Math.Log(z); break;
                }
            }
        }
        return s / y.Length;
    }
}
