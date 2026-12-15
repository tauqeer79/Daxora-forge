using DataEngineering.Domain;
using System.Globalization;
using System.Text;

namespace DataEngineering.Intelligence;

// ------------------------------------------------------------------ features

/// <summary>How one input column becomes model features. Saved with the model so scoring repeats it exactly.</summary>
public sealed class FeatureSpec
{
    public string Column { get; set; } = "";
    public IqKind Kind { get; set; }
    /// <summary>Numeric: mean and standard deviation used for scaling; missing values become the mean.</summary>
    public double Mean { get; set; }
    public double Std { get; set; } = 1;
    /// <summary>Category: one feature per level (others and missing are all zeros). At most 20 levels.</summary>
    public List<string> Levels { get; set; } = [];
    /// <summary>Category: the most common level (all zeros), which "typical" means in explanations.</summary>
    public string? Baseline { get; set; }

    /// <summary>Derived date feature (see DateParts): source date column and part.</summary>
    public string? Source { get; set; }
    public string? Part { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string Input => Source ?? Column;

    public int Width => Kind is IqKind.Category or IqKind.Text ? Levels.Count : 1;

    public IEnumerable<string> FeatureNames() => Kind is IqKind.Category or IqKind.Text ? Levels.Select(l => $"{Column} = {l}") : [Column];
}

public static class Features
{
    public const int MaxLevels = 20;

    public static List<FeatureSpec> Fit(Frame f, IReadOnlyList<string> columns, IReadOnlyList<int> rows)
    {
        var specs = new List<FeatureSpec>();
        foreach (var name in columns)
        {
            var c = f[name];
            switch (c.Kind)
            {
                case IqKind.Numeric or IqKind.Boolean:
                {
                    var v = rows.Select(i => c.Num[i]).Where(d => !double.IsNaN(d)).ToArray();
                    var mean = v.Length == 0 ? 0 : v.Average();
                    var std = v.Length > 1 ? Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / (v.Length - 1)) : 1;
                    specs.Add(new FeatureSpec { Column = c.Name, Kind = IqKind.Numeric, Mean = mean, Std = std > 0 ? std : 1 });
                    break;
                }
                case IqKind.Category or IqKind.Text:
                {
                    var ordered = rows.Select(i => c.Str[i]).Where(s => !string.IsNullOrEmpty(s)).GroupBy(s => s!)
                        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).ToList();
                    var levels = ordered.Skip(1).Take(MaxLevels).ToList(); // first level is the baseline
                    if (levels.Count > 0) specs.Add(new FeatureSpec { Column = c.Name, Kind = IqKind.Category, Levels = levels, Baseline = ordered[0] });
                    break;
                }
                case IqKind.Date:
                    throw new ArgumentException($"'{c.Name}' is a date. Use a derived number (month, day of week) from a pipeline step, or leave it out.");
            }
        }
        return specs;
    }

    public static double[] Row(Frame f, IReadOnlyList<FeatureSpec> specs, int i)
    {
        var x = new double[specs.Sum(s => s.Width)];
        var k = 0;
        foreach (var s in specs)
        {
            var c = f[s.Column];
            if (s.Kind == IqKind.Numeric)
            {
                var v = c.Num.Length > i && !double.IsNaN(c.Num[i]) ? c.Num[i] : s.Mean;
                x[k++] = (v - s.Mean) / s.Std;
            }
            else
            {
                var level = c.Str[i];
                foreach (var l in s.Levels) x[k++] = level == l ? 1 : 0;
            }
        }
        return x;
    }
}

// ------------------------------------------------------------------ linear algebra

internal static class Linear
{
    /// <summary>Solves A·x = b by Gaussian elimination with partial pivoting (A is small and symmetric positive definite with ridge).</summary>
    public static double[] Solve(double[,] a, double[] b)
    {
        var n = b.Length;
        var m = (double[,])a.Clone();
        var y = (double[])b.Clone();
        for (var col = 0; col < n; col++)
        {
            var piv = col;
            for (var r = col + 1; r < n; r++) if (Math.Abs(m[r, col]) > Math.Abs(m[piv, col])) piv = r;
            if (Math.Abs(m[piv, col]) < 1e-12) throw new InvalidOperationException("The features are linearly dependent; remove duplicated or constant columns.");
            if (piv != col)
            {
                for (var k = 0; k < n; k++) (m[col, k], m[piv, k]) = (m[piv, k], m[col, k]);
                (y[col], y[piv]) = (y[piv], y[col]);
            }
            for (var r = col + 1; r < n; r++)
            {
                var factor = m[r, col] / m[col, col];
                if (factor == 0) continue;
                for (var k = col; k < n; k++) m[r, k] -= factor * m[col, k];
                y[r] -= factor * y[col];
            }
        }
        var x = new double[n];
        for (var r = n - 1; r >= 0; r--)
        {
            var s = y[r];
            for (var k = r + 1; k < n; k++) s -= m[r, k] * x[k];
            x[r] = s / m[r, r];
        }
        return x;
    }
}

// ------------------------------------------------------------------ models

public enum ModelTask { Regression, BinaryClassification, MultiClassification }

/// <summary>A trained linear model: intercept + weights over standardised/one-hot features. Multi-class keeps one weight row per class (one-vs-rest).</summary>
public sealed class LinearModel
{
    public ModelTask Task { get; set; }
    public string Target { get; set; } = "";
    public List<FeatureSpec> Features { get; set; } = [];
    public List<string> Classes { get; set; } = [];
    /// <summary>[class][0 = intercept, 1.. = feature weights]. Regression and binary have one row.</summary>
    public List<double[]> Weights { get; set; } = [];
    public double Lambda { get; set; }

    public static double Sigmoid(double z) => z >= 0 ? 1 / (1 + Math.Exp(-z)) : Math.Exp(z) / (1 + Math.Exp(z));

    private static double Dot(double[] w, double[] x) { var s = w[0]; for (var j = 0; j < x.Length; j++) s += w[j + 1] * x[j]; return s; }

    /// <summary>Regression: the value. Binary: probability of Classes[1]. Multi-class: index of the most likely class.</summary>
    public double Predict(double[] x) => Task switch
    {
        ModelTask.Regression => Dot(Weights[0], x),
        ModelTask.BinaryClassification => Sigmoid(Dot(Weights[0], x)),
        _ => Enumerable.Range(0, Weights.Count).MaxBy(k => Dot(Weights[k], x)),
    };

    public double[] Probabilities(double[] x)
    {
        if (Task == ModelTask.BinaryClassification) { var p = Sigmoid(Dot(Weights[0], x)); return [1 - p, p]; }
        var raw = Weights.Select(w => Sigmoid(Dot(w, x))).ToArray();
        var sum = raw.Sum();
        return raw.Select(r => sum == 0 ? 1.0 / raw.Length : r / sum).ToArray();
    }

    /// <summary>Ridge regression via the normal equations (intercept not penalised).</summary>
    public static LinearModel FitRegression(double[][] x, double[] y, double lambda)
    {
        var p = x.Length == 0 ? 0 : x[0].Length;
        var a = new double[p + 1, p + 1];
        var b = new double[p + 1];
        for (var i = 0; i < x.Length; i++)
        {
            var row = new double[p + 1]; row[0] = 1; Array.Copy(x[i], 0, row, 1, p);
            for (var r = 0; r <= p; r++) { b[r] += row[r] * y[i]; for (var c = 0; c <= p; c++) a[r, c] += row[r] * row[c]; }
        }
        for (var j = 1; j <= p; j++) a[j, j] += lambda * x.Length;
        return new LinearModel { Task = ModelTask.Regression, Weights = [Linear.Solve(a, b)], Lambda = lambda };
    }

    /// <summary>L2-regularised logistic regression by Newton–Raphson (IRLS); converges in a few iterations for these sizes.</summary>
    public static double[] FitLogistic(double[][] x, double[] y, double lambda, int maxIter = 50)
    {
        var p = x.Length == 0 ? 0 : x[0].Length;
        var w = new double[p + 1];
        for (var iter = 0; iter < maxIter; iter++)
        {
            var g = new double[p + 1];
            var h = new double[p + 1, p + 1];
            for (var i = 0; i < x.Length; i++)
            {
                var row = new double[p + 1]; row[0] = 1; Array.Copy(x[i], 0, row, 1, p);
                var mu = Sigmoid(Dot(w, x[i]));
                var wt = Math.Max(mu * (1 - mu), 1e-9);
                for (var r = 0; r <= p; r++)
                {
                    g[r] += (mu - y[i]) * row[r];
                    for (var c = 0; c <= p; c++) h[r, c] += wt * row[r] * row[c];
                }
            }
            for (var j = 1; j <= p; j++) { g[j] += lambda * x.Length * w[j]; h[j, j] += lambda * x.Length; }
            h[0, 0] += 1e-9;
            var step = Linear.Solve(h, g);
            var max = 0.0;
            for (var j = 0; j <= p; j++) { w[j] -= step[j]; max = Math.Max(max, Math.Abs(step[j])); }
            if (max < 1e-7) break;
        }
        return w;
    }
}

// ------------------------------------------------------------------ metrics

public sealed record RegressionMetrics(int N, double R2, double Mae, double Rmse, double Mape);

public sealed record ClassMetrics(string Class, int Support, double Precision, double Recall, double F1);

public sealed record ClassificationMetrics(int N, double Accuracy, double? Auc, double MacroF1, IReadOnlyList<ClassMetrics> PerClass, IReadOnlyList<string> Labels, int[,] Confusion);

public static class Metrics
{
    public static RegressionMetrics Regression(IReadOnlyList<double> actual, IReadOnlyList<double> predicted)
    {
        var n = actual.Count;
        if (n == 0) return new(0, double.NaN, double.NaN, double.NaN, double.NaN);
        var mean = actual.Average();
        double ssRes = 0, ssTot = 0, abs = 0, ape = 0; var apeN = 0;
        for (var i = 0; i < n; i++)
        {
            var e = actual[i] - predicted[i];
            ssRes += e * e; ssTot += (actual[i] - mean) * (actual[i] - mean); abs += Math.Abs(e);
            if (actual[i] != 0) { ape += Math.Abs(e / actual[i]); apeN++; }
        }
        return new(n, ssTot == 0 ? double.NaN : 1 - ssRes / ssTot, abs / n, Math.Sqrt(ssRes / n), apeN == 0 ? double.NaN : 100 * ape / apeN);
    }

    public static ClassificationMetrics Classification(IReadOnlyList<int> actual, IReadOnlyList<int> predicted, IReadOnlyList<string> labels, IReadOnlyList<double>? positiveScores = null)
    {
        var k = labels.Count;
        var cm = new int[k, k];
        for (var i = 0; i < actual.Count; i++) cm[actual[i], predicted[i]]++;
        var per = new List<ClassMetrics>();
        for (var c = 0; c < k; c++)
        {
            int tp = cm[c, c], fp = 0, fn = 0, support = 0;
            for (var j = 0; j < k; j++) { if (j != c) { fp += cm[j, c]; fn += cm[c, j]; } support += cm[c, j]; }
            var precision = tp + fp == 0 ? 0 : (double)tp / (tp + fp);
            var recall = tp + fn == 0 ? 0 : (double)tp / (tp + fn);
            per.Add(new(labels[c], support, precision, recall, precision + recall == 0 ? 0 : 2 * precision * recall / (precision + recall)));
        }
        var correct = Enumerable.Range(0, k).Sum(c => cm[c, c]);
        double? auc = positiveScores is null || k != 2 ? null : Auc(actual, positiveScores);
        return new(actual.Count, actual.Count == 0 ? 0 : (double)correct / actual.Count, auc, per.Average(p => p.F1), per, labels, cm);
    }

    /// <summary>Area under the ROC curve via the rank-sum (Mann–Whitney) statistic, with average ranks for ties.</summary>
    public static double? Auc(IReadOnlyList<int> actual, IReadOnlyList<double> score)
    {
        var pos = actual.Count(a => a == 1); var neg = actual.Count - pos;
        if (pos == 0 || neg == 0) return null;
        var order = Enumerable.Range(0, actual.Count).OrderBy(i => score[i]).ToArray();
        var ranks = new double[actual.Count];
        for (var i = 0; i < order.Length;)
        {
            var j = i;
            while (j + 1 < order.Length && score[order[j + 1]] == score[order[i]]) j++;
            var avg = (i + j) / 2.0 + 1;
            for (var t = i; t <= j; t++) ranks[order[t]] = avg;
            i = j + 1;
        }
        var sumPos = Enumerable.Range(0, actual.Count).Where(i => actual[i] == 1).Sum(i => ranks[i]);
        return (sumPos - pos * (pos + 1) / 2.0) / ((double)pos * neg);
    }
}

// ------------------------------------------------------------------ expression export

/// <summary>
/// Turns a regression or binary model into an expression in the pipeline expression language, so scoring runs
/// inside an ordinary pipeline as a Derived column step. Data IQ code never runs in the ETL runtime.
/// </summary>
public static class ScoringExpression
{
    private static string N(double v) => v.ToString("0.############", CultureInfo.InvariantCulture);

    public static string Linear(LinearModel m, double[] w)
    {
        var sb = new StringBuilder(N(w[0]));
        var k = 1;
        foreach (var f in m.Features)
        {
            if (f.Kind == IqKind.Numeric)
            {
                var weight = w[k++];
                if (weight == 0) continue;
                // ((COALESCE([x], mean) - mean) / std) * w
                sb.Append($" + ((COALESCE([{f.Column}], {N(f.Mean)}) - {N(f.Mean)}) / {N(f.Std)}) * {N(weight)}");
            }
            else
            {
                foreach (var level in f.Levels)
                {
                    var weight = w[k++];
                    if (weight == 0) continue;
                    sb.Append($" + (CASE WHEN TO_TEXT([{f.Column}]) = '{level.Replace("'", "''")}' THEN {N(weight)} ELSE 0 END)");
                }
            }
        }
        return sb.ToString();
    }

    public const int MaxClasses = 12;

    private static string Sig(string z) => $"(1 / (1 + POWER(2.718281828459045, -({z}))))";
    private static string Lit(string v) => "'" + v.Replace("'", "''") + "'";

    /// <summary>Column-safe version of a class label, for per-class probability columns.</summary>
    public static string Safe(string v)
    {
        var t = new string(v.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray()).Trim('_');
        return t.Length == 0 ? "blank" : t.Length > 30 ? t[..30] : t;
    }

    /// <summary>Output columns the scoring steps add, for previews and docs.</summary>
    public static IReadOnlyList<string> OutputNames(LinearModel m, string prefix) => m.Task switch
    {
        ModelTask.Regression => [prefix, prefix + "_model"],
        ModelTask.BinaryClassification => [prefix + "_label", prefix + "_probability", prefix + "_model"],
        _ => [prefix + "_label", .. m.Classes.Select(c => $"{prefix}_p_{Safe(c)}"), prefix + "_model"],
    };

    /// <summary>
    /// Ordinary Derived-column steps that score a registered model inside a pipeline: the prediction, a label for
    /// classifiers (binary: probability ≥ 0.5; multi-class: highest probability), per-class probabilities, and which
    /// model version scored the row. Only arithmetic and CASE in the pipeline expression language; no Data IQ code runs.
    /// </summary>
    public static List<StepDefinition> Steps(LinearModel m, string modelLabel, string prefix)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(prefix, "^[A-Za-z][A-Za-z0-9_]{0,40}$"))
            throw new ArgumentException("The output name must start with a letter and use letters, digits or _ (up to 41 characters).");
        var name = $"Score: {modelLabel}";
        StepDefinition D(string col, string expr, ColumnType t) => new() { Kind = StepKind.Derive, Name = name, OutputColumn = col, Expression = expr, OutputType = t };
        var steps = new List<StepDefinition>();
        switch (m.Task)
        {
            case ModelTask.Regression:
                steps.Add(D(prefix, Linear(m, m.Weights[0]), new(CanonicalType.Double)));
                break;
            case ModelTask.BinaryClassification:
                steps.Add(D(prefix + "_probability", Sig(Linear(m, m.Weights[0])), new(CanonicalType.Double)));
                steps.Add(D(prefix + "_label", $"CASE WHEN [{prefix}_probability] >= 0.5 THEN {Lit(m.Classes[1])} ELSE {Lit(m.Classes[0])} END", ColumnType.Text(100)));
                break;
            default:
            {
                if (m.Classes.Count > MaxClasses) throw new NotSupportedException($"Models with more than {MaxClasses} classes are scored in Data IQ only.");
                var sigs = m.Weights.Select(w => Sig(Linear(m, w))).ToList();
                var sum = "(" + string.Join(" + ", sigs) + ")";
                var cols = m.Classes.Select(c => $"{prefix}_p_{Safe(c)}").ToList();
                if (cols.Distinct(StringComparer.OrdinalIgnoreCase).Count() != cols.Count) throw new NotSupportedException("Two classes map to the same column name; rename the classes in the source data.");
                for (var k = 0; k < cols.Count; k++) steps.Add(D(cols[k], $"{sigs[k]} / {sum}", new(CanonicalType.Double)));
                var whens = string.Join(" ", Enumerable.Range(0, cols.Count - 1).Select(k =>
                    $"WHEN {string.Join(" AND ", Enumerable.Range(0, cols.Count).Where(j => j != k).Select(j => $"[{cols[k]}] >= [{cols[j]}]"))} THEN {Lit(m.Classes[k])}"));
                steps.Insert(cols.Count, D(prefix + "_label", $"CASE {whens} ELSE {Lit(m.Classes[^1])} END", ColumnType.Text(100)));
                break;
            }
        }
        steps.Add(D(prefix + "_model", Lit(modelLabel), ColumnType.Text(120)));
        return steps;
    }

    public static string For(LinearModel m) => m.Task switch
    {
        ModelTask.Regression => Linear(m, m.Weights[0]),
        // 1 / (1 + e^-z) written with POWER, which the expression language has.
        ModelTask.BinaryClassification => $"1 / (1 + POWER(2.718281828459045, -({Linear(m, m.Weights[0])})))",
        _ => throw new NotSupportedException("Multi-class models are scored in Data IQ; only regression and binary models export to a pipeline step."),
    };
}
