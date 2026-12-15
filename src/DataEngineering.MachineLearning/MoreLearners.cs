using DataEngineering.Domain;

namespace DataEngineering.Intelligence;

public sealed record ElasticNetOptions(double Lambda = 0.01, double L1Ratio = 0.5, int MaxIter = 200);
public sealed record SvmOptions(double Lambda = 0.001, int Epochs = 15, double Epsilon = 0.1, int Seed = 42);
public sealed record KnnOptions(int K = 10, int MaxPoints = 3000, int Seed = 42);

/// <summary>
/// Elastic net (lasso when L1Ratio = 1), linear SVM and k-nearest neighbours over the same encoded features as the other
/// learners (numbers standardised, categories one-hot). Elastic net and SVM produce ordinary linear weights, so they score
/// anywhere a linear model does (Score step or formula); nearest neighbours keeps a sample of training rows.
/// </summary>
public static class MoreLearners
{
    /// <summary>Regression: coordinate descent on a standardised target. Classification: proximal gradient on the log-loss (one-vs-rest).</summary>
    public static ScoringModel ElasticNet(double[][] x, double[] y, ScoreTask task, int classes, ElasticNetOptions o)
    {
        var p = x.Length == 0 ? 0 : x[0].Length;
        var weights = new List<double[]>();
        if (task == ScoreTask.Regression)
        {
            var mean = y.Average(); var sd = Math.Sqrt(y.Select(v => (v - mean) * (v - mean)).Average()); if (sd <= 0) sd = 1;
            var ys = y.Select(v => (v - mean) / sd).ToArray();
            var w = CoordinateDescent(x, ys, o);
            var full = new double[p + 1];
            full[0] = w[0] * sd + mean;
            for (var j = 1; j <= p; j++) full[j] = w[j] * sd;
            weights.Add(full);
        }
        else
        {
            var heads = task == ScoreTask.BinaryClassification ? new[] { 1 } : Enumerable.Range(0, classes).ToArray();
            foreach (var c in heads) weights.Add(ProximalLogistic(x, y.Select(v => (int)v == c ? 1.0 : 0).ToArray(), o));
        }
        return new ScoringModel { Algorithm = "Linear", Task = task, Weights = weights };
    }

    private static double[] CoordinateDescent(double[][] x, double[] y, ElasticNetOptions o)
    {
        int n = x.Length, p = x[0].Length;
        var w = new double[p + 1];
        var resid = (double[])y.Clone();
        var b = resid.Average(); for (var i = 0; i < n; i++) resid[i] -= b;
        w[0] = b;
        var colSq = new double[p];
        for (var j = 0; j < p; j++) { double s = 0; for (var i = 0; i < n; i++) s += x[i][j] * x[i][j]; colSq[j] = s / n; }
        double l1 = o.Lambda * o.L1Ratio, l2 = o.Lambda * (1 - o.L1Ratio);
        for (var it = 0; it < o.MaxIter; it++)
        {
            double maxDelta = 0;
            for (var j = 0; j < p; j++)
            {
                if (colSq[j] == 0) continue;
                double rho = 0;
                for (var i = 0; i < n; i++) rho += x[i][j] * (resid[i] + x[i][j] * w[j + 1]);
                rho /= n;
                var nw = Math.Sign(rho) * Math.Max(Math.Abs(rho) - l1, 0) / (colSq[j] + l2);
                var delta = nw - w[j + 1];
                if (delta != 0) { for (var i = 0; i < n; i++) resid[i] -= delta * x[i][j]; w[j + 1] = nw; maxDelta = Math.Max(maxDelta, Math.Abs(delta)); }
            }
            var shift = resid.Average(); if (shift != 0) { w[0] += shift; for (var i = 0; i < n; i++) resid[i] -= shift; }
            if (maxDelta < 1e-6) break;
        }
        return w;
    }

    private static double[] ProximalLogistic(double[][] x, double[] y, ElasticNetOptions o)
    {
        int n = x.Length, p = x[0].Length;
        var w = new double[p + 1];
        var step = 0.5;
        double l1 = o.Lambda * o.L1Ratio, l2 = o.Lambda * (1 - o.L1Ratio);
        for (var it = 0; it < o.MaxIter * 2; it++)
        {
            var grad = new double[p + 1];
            for (var i = 0; i < n; i++)
            {
                var z = w[0]; for (var j = 0; j < p; j++) z += w[j + 1] * x[i][j];
                var e = ScoringModel.Sigmoid(z) - y[i];
                grad[0] += e; for (var j = 0; j < p; j++) grad[j + 1] += e * x[i][j];
            }
            w[0] -= step * grad[0] / n;
            for (var j = 1; j <= p; j++)
            {
                var v = w[j] - step * (grad[j] / n + l2 * w[j]);
                w[j] = Math.Sign(v) * Math.Max(Math.Abs(v) - step * l1, 0);
            }
        }
        return w;
    }

    /// <summary>
    /// Linear SVM by stochastic sub-gradient (Pegasos). Classification: hinge loss per class (one-vs-rest), then the margins are
    /// turned into probabilities (Platt scaling) and folded into the weights. Regression: ε-insensitive loss on a standardised target.
    /// </summary>
    public static ScoringModel Svm(double[][] x, double[] y, ScoreTask task, int classes, SvmOptions o)
    {
        int n = x.Length, p = x[0].Length;
        var weights = new List<double[]>();
        double[] Train(Func<int, double> target, bool regression)
        {
            var w = new double[p + 1];
            var rng = new Random(o.Seed);
            var order = Enumerable.Range(0, n).ToArray();
            long t = 0;
            for (var ep = 0; ep < o.Epochs; ep++)
            {
                for (var k = n - 1; k > 0; k--) { var r = rng.Next(k + 1); (order[k], order[r]) = (order[r], order[k]); }
                foreach (var i in order)
                {
                    t++;
                    var eta = 1.0 / (o.Lambda * (t + 100));
                    var z = w[0]; for (var j = 0; j < p; j++) z += w[j + 1] * x[i][j];
                    var yi = target(i);
                    double g = regression ? (Math.Abs(z - yi) > o.Epsilon ? Math.Sign(z - yi) : 0) : (yi * z < 1 ? -yi : 0);
                    for (var j = 0; j < p; j++) w[j + 1] -= eta * (o.Lambda * w[j + 1] + g * x[i][j]);
                    w[0] -= eta * g * 0.1;
                }
            }
            return w;
        }
        if (task == ScoreTask.Regression)
        {
            var mean = y.Average(); var sd = Math.Sqrt(y.Select(v => (v - mean) * (v - mean)).Average()); if (sd <= 0) sd = 1;
            var w = Train(i => (y[i] - mean) / sd, true);
            var full = new double[p + 1]; full[0] = w[0] * sd + mean; for (var j = 1; j <= p; j++) full[j] = w[j] * sd;
            weights.Add(full);
        }
        else
        {
            var heads = task == ScoreTask.BinaryClassification ? new[] { 1 } : Enumerable.Range(0, classes).ToArray();
            foreach (var c in heads)
            {
                var w = Train(i => (int)y[i] == c ? 1 : -1, false);
                // Platt scaling: P = sigmoid(a·margin + b), fitted on the training margins.
                var m = new double[n]; for (var i = 0; i < n; i++) { var z = w[0]; for (var j = 0; j < p; j++) z += w[j + 1] * x[i][j]; m[i] = z; }
                double a = 1, b = 0;
                for (var it = 0; it < 300; it++)
                {
                    double ga = 0, gb = 0;
                    for (var i = 0; i < n; i++) { var e = ScoringModel.Sigmoid(a * m[i] + b) - ((int)y[i] == c ? 1 : 0); ga += e * m[i]; gb += e; }
                    a -= 0.5 * ga / n; b -= 0.5 * gb / n;
                }
                weights.Add(w.Select((v, k) => k == 0 ? a * v + b : a * v).ToArray());
            }
        }
        return new ScoringModel { Algorithm = "Linear", Task = task, Weights = weights };
    }

    /// <summary>k nearest neighbours (distance-weighted) over a seeded sample of the training rows.</summary>
    public static ScoringModel Knn(double[][] x, double[] y, ScoreTask task, KnnOptions o)
    {
        var idx = Enumerable.Range(0, x.Length).ToList();
        if (idx.Count > o.MaxPoints) idx = Sampling.Shuffle(idx, new Random(o.Seed)).Take(o.MaxPoints).Order().ToList();
        return new ScoringModel { Algorithm = "Knn", Task = task, Points = idx.Select(i => x[i]).ToList(), PointY = idx.Select(i => y[i]).ToArray(), K = o.K };
    }
}
