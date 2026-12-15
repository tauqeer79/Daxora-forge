using System.Globalization;

namespace DataEngineering.Domain;

public enum ScoreTask { Regression, BinaryClassification, MultiClassification }

/// <summary>How one input column becomes model inputs (same rules Data IQ trained with): numbers scaled, missing → mean; categories one-hot.</summary>
public sealed class ScoreFeature
{
    public string Column { get; set; } = "";
    public bool Numeric { get; set; }
    public double Mean { get; set; }
    public double Std { get; set; } = 1;
    public List<string> Levels { get; set; } = [];
    /// <summary>Category: the most common training value (encoded as all zeros).</summary>
    public string? Baseline { get; set; }
    /// <summary>Derived date feature: the date column it is computed from and which part (year, month, day, weekday, hour).</summary>
    public string? Source { get; set; }
    public string? Part { get; set; }
    /// <summary>The input column the row must have.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Input => Source ?? Column;
    public int Width => Numeric ? 1 : Levels.Count;
}

/// <summary>Turns a date value into model-ready numbers (used in training and when scoring, so both agree exactly).</summary>
public static class DateParts
{
    public const string Year = "year", Month = "month", Day = "day", Weekday = "weekday", Hour = "hour";
    public static readonly string[] All = [Year, Month, Day, Weekday, Hour];
    private static readonly string[] Formats = ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss.fffffff", "yyyy/MM/dd", "dd/MM/yyyy", "MM/dd/yyyy", "dd-MM-yyyy", "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ"];

    public static DateTime? ToDate(object? v) => v switch
    {
        null => null,
        DateTime d => d,
        DateTimeOffset o => o.DateTime,
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        string s when DateTime.TryParseExact(s.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d,
        string s when DateTime.TryParse(s.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d,
        _ => null,
    };

    /// <summary>Weekday is 1 (Monday) to 7 (Sunday). Missing or unreadable dates give NaN (scaled to the training mean).</summary>
    public static double Value(object? v, string part) => ToDate(v) is not { } d ? double.NaN : part switch
    {
        Year => d.Year,
        Month => d.Month,
        Day => d.Day,
        Weekday => d.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)d.DayOfWeek,
        Hour => d.Hour + d.Minute / 60.0,
        _ => double.NaN,
    };
}

/// <summary>One decision tree as flat arrays. Feature[i] &lt; 0 marks a leaf; values go left when x[Feature] &lt;= Threshold. Leaf i's outputs are Value[i*Outputs ..].</summary>
public sealed class ScoreTree
{
    public int[] Feature { get; set; } = [];
    public double[] Threshold { get; set; } = [];
    public int[] Left { get; set; } = [];
    public int[] Right { get; set; } = [];
    public double[] Value { get; set; } = [];

    public int Leaf(double[] x)
    {
        var n = 0;
        while (Feature[n] >= 0) n = x[Feature[n]] <= Threshold[n] ? Left[n] : Right[n];
        return n;
    }
}

/// <summary>Training distribution of one column (or of the prediction), for drift monitoring. Numeric: Edges are inner cut points; categories: Levels (others and missing are the last two bins).</summary>
public sealed class ScoreBaseline
{
    public string Column { get; set; } = "";
    public bool Numeric { get; set; }
    public double[] Edges { get; set; } = [];
    public List<string> Levels { get; set; } = [];
    public double[] Shares { get; set; } = [];

    /// <summary>Numeric: one bin per interval plus a missing bin. Category: one per level, then "other", then missing.</summary>
    public int Bins => Numeric ? Edges.Length + 2 : Levels.Count + 2;

    public string BinLabel(int b)
    {
        static string N(double v) => Math.Abs(v) switch
        {
            >= 1e6 => (v / 1e6).ToString("0.##", CultureInfo.InvariantCulture) + "M",
            >= 1e4 => (v / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + "k",
            >= 100 => v.ToString("0", CultureInfo.InvariantCulture),
            _ => v.ToString("0.###", CultureInfo.InvariantCulture),
        };
        if (b == Bins - 1) return "(missing)";
        if (!Numeric) return b < Levels.Count ? Levels[b] : "(other)";
        if (Edges.Length == 0) return "all";
        return b == 0 ? $"≤ {N(Edges[0])}" : b == Edges.Length ? $"> {N(Edges[^1])}" : $"{N(Edges[b - 1])} – {N(Edges[b])}";
    }

    public int Bin(object? value)
    {
        if (Numeric)
        {
            var d = ScoringModel.ToNumber(value);
            if (double.IsNaN(d)) return Bins - 1;
            var i = Array.BinarySearch(Edges, d);
            return i >= 0 ? i : ~i;
        }
        var s = ScoringModel.ToText(value);
        if (s is null) return Bins - 1;
        var k = Levels.IndexOf(s);
        return k >= 0 ? k : Levels.Count;
    }

    /// <summary>Population stability index of observed counts against the training shares (small floor so empty bins don't explode).</summary>
    public double Psi(long[] counts)
    {
        var total = counts.Sum();
        if (total == 0 || Shares.Length != counts.Length) return 0;
        var psi = 0.0;
        for (var b = 0; b < counts.Length; b++)
        {
            var e = Math.Max(Shares[b], 1e-4);
            var a = Math.Max(counts[b] / (double)total, 1e-4);
            psi += (a - e) * Math.Log(a / e);
        }
        return psi;
    }
}

/// <summary>
/// A trained model in a portable form the pipeline runtime can score without Data IQ code: linear (ridge / logistic),
/// random forest (averaged leaf values) or gradient boosting (sum of trees, then sigmoid or softmax). Immutable once registered.
/// </summary>
public sealed class ScoringModel
{
    public Guid ModelId { get; set; }
    public string Name { get; set; } = "";
    public int Version { get; set; }
    /// <summary>Linear, RandomForest or GradientBoosting.</summary>
    public string Algorithm { get; set; } = "Linear";
    public ScoreTask Task { get; set; }
    public string Target { get; set; } = "";
    public List<string> Classes { get; set; } = [];
    public List<ScoreFeature> Features { get; set; } = [];
    /// <summary>Linear: [class][0 = intercept, 1.. = weights]; multi-class is one-vs-rest.</summary>
    public List<double[]> Weights { get; set; } = [];
    public List<ScoreTree> Trees { get; set; } = [];
    /// <summary>Nearest neighbours: stored training rows (encoded), their targets (value or class index) and how many to use.</summary>
    public List<double[]> Points { get; set; } = [];
    public double[] PointY { get; set; } = [];
    public int K { get; set; } = 10;
    /// <summary>Leaf width: forests store class probabilities (K) or the value (1); boosting stores one value per tree.</summary>
    public int Outputs { get; set; } = 1;
    public double LearningRate { get; set; } = 1;
    /// <summary>Boosting: the starting raw score per output (classes for multi-class).</summary>
    public double[] Init { get; set; } = [];
    public List<ScoreBaseline> Baseline { get; set; } = [];
    public ScoreBaseline? PredictionBaseline { get; set; }

    public string Label => $"{Name} v{Version}";
    public int Width => Features.Sum(f => f.Width);

    public static double Sigmoid(double z) => z >= 0 ? 1 / (1 + Math.Exp(-z)) : Math.Exp(z) / (1 + Math.Exp(z));

    public static double ToNumber(object? v) => v switch
    {
        null => double.NaN,
        bool b => b ? 1 : 0,
        double d => d,
        float f => f,
        decimal m => (double)m,
        int or long or short or byte => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        string s => s.Trim().ToLowerInvariant() switch
        {
            "" => double.NaN,
            "true" or "yes" or "y" => 1,
            "false" or "no" or "n" => 0,
            var t => double.TryParse(t, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var p) ? p : double.NaN,
        },
        _ => double.NaN,
    };

    /// <summary>Text form used for category levels (as Data IQ read them: trimmed, invariant, true/false).</summary>
    public static string? ToText(object? v)
    {
        var s = v switch
        {
            null => null,
            string x => x,
            bool b => b ? "true" : "false",
            DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            DateTimeOffset o => o.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            double or float or decimal or int or long or short or byte => Convert.ToDouble(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => v.ToString(),
        };
        s = s?.Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }

    public double[] Encode(Func<string, object?> value)
    {
        var x = new double[Width];
        var k = 0;
        foreach (var f in Features)
        {
            var v = value(f.Input);
            if (f.Numeric)
            {
                var d = f.Part is null ? ToNumber(v) : DateParts.Value(v, f.Part);
                x[k++] = ((double.IsNaN(d) ? f.Mean : d) - f.Mean) / f.Std;
            }
            else
            {
                var s = ToText(v);
                foreach (var l in f.Levels) x[k++] = s == l ? 1 : 0;
            }
        }
        return x;
    }

    private static double Dot(double[] w, double[] x) { var s = w[0]; for (var j = 0; j < x.Length; j++) s += w[j + 1] * x[j]; return s; }

    /// <summary>Regression: [value]. Binary: [p(class 0), p(class 1)]. Multi-class: probability per class.</summary>
    public double[] Predict(double[] x)
    {
        switch (Algorithm)
        {
            case "Linear":
                if (Task == ScoreTask.Regression) return [Dot(Weights[0], x)];
                if (Task == ScoreTask.BinaryClassification) { var p = Sigmoid(Dot(Weights[0], x)); return [1 - p, p]; }
                var raw = Weights.Select(w => Sigmoid(Dot(w, x))).ToArray();
                var sum = raw.Sum();
                return raw.Select(r => sum == 0 ? 1.0 / raw.Length : r / sum).ToArray();
            case "RandomForest":
            {
                var acc = new double[Outputs];
                foreach (var t in Trees) { var leaf = t.Leaf(x); for (var k = 0; k < Outputs; k++) acc[k] += t.Value[leaf * Outputs + k]; }
                for (var k = 0; k < Outputs; k++) acc[k] /= Math.Max(1, Trees.Count);
                if (Task == ScoreTask.Regression) return acc;
                var s = acc.Sum();
                return acc.Select(a => s == 0 ? 1.0 / acc.Length : a / s).ToArray();
            }
            case "GradientBoosting":
            {
                var per = Task == ScoreTask.MultiClassification ? Classes.Count : 1;
                var raw2 = (double[])Init.Clone();
                for (var t = 0; t < Trees.Count; t++) raw2[t % per] += LearningRate * Trees[t].Value[Trees[t].Leaf(x)];
                if (Task == ScoreTask.Regression) return raw2;
                if (Task == ScoreTask.BinaryClassification) { var p = Sigmoid(raw2[0]); return [1 - p, p]; }
                var max = raw2.Max();
                var e = raw2.Select(r => Math.Exp(r - max)).ToArray();
                var es = e.Sum();
                return e.Select(v => v / es).ToArray();
            }
            case "Knn":
            {
                var n = Points.Count;
                var d = new (double Dist, int Row)[n];
                for (var i = 0; i < n; i++) { double s2 = 0; var pt = Points[i]; for (var j = 0; j < x.Length && j < pt.Length; j++) { var df = x[j] - pt[j]; s2 += df * df; } d[i] = (s2, i); }
                var near = d.OrderBy(v => v.Dist).ThenBy(v => v.Row).Take(Math.Max(1, K)).ToArray();
                var wsum = 0.0;
                if (Task == ScoreTask.Regression)
                {
                    double acc2 = 0;
                    foreach (var (dist, row) in near) { var w = 1 / (Math.Sqrt(dist) + 1e-6); acc2 += w * PointY[row]; wsum += w; }
                    return [acc2 / wsum];
                }
                var votes = new double[Math.Max(2, Classes.Count)];
                foreach (var (dist, row) in near) { var w = 1 / (Math.Sqrt(dist) + 1e-6); votes[(int)PointY[row]] += w; wsum += w; }
                // A little smoothing so probabilities are never exactly 0 or 1.
                return votes.Select(v => (v + 0.5 / votes.Length * wsum / near.Length) / (wsum + 0.5 * wsum / near.Length)).ToArray();
            }
            default: throw new NotSupportedException($"Unknown model algorithm '{Algorithm}'.");
        }
    }

    /// <summary>The headline prediction as a number: the value, P(positive class), or the top class's probability.</summary>
    public static double Headline(ScoreTask task, double[] p) => task switch
    {
        ScoreTask.Regression => p[0],
        ScoreTask.BinaryClassification => p[1],
        _ => p.Max(),
    };

    public static string Safe(string v)
    {
        var t = new string(v.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray()).Trim('_');
        return t.Length == 0 ? "blank" : t.Length > 30 ? t[..30] : t;
    }

    /// <summary>Columns a Score step adds (same names as the formula steps).</summary>
    public IReadOnlyList<string> OutputNames(string prefix) => Task switch
    {
        ScoreTask.Regression => [prefix, prefix + "_model"],
        ScoreTask.BinaryClassification => [prefix + "_label", prefix + "_probability", prefix + "_model"],
        _ => [prefix + "_label", .. Classes.Select(c => $"{prefix}_p_{Safe(c)}"), prefix + "_model"],
    };
}

/// <summary>What one Score step saw in one run: counts per baseline bin for each input and for the prediction (for drift monitoring).</summary>
public sealed class ModelScoreStats
{
    public Guid ModelId { get; set; }
    public string Model { get; set; } = "";
    public long Rows { get; set; }
    public Dictionary<string, long[]> Inputs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public long[] Prediction { get; set; } = [];
    public double PredictionMean { get; set; }
}
