using System.Diagnostics;
using DataEngineering.Domain;

namespace DataEngineering.Intelligence;

public static class Algorithms
{
    public const string Linear = "Linear", RandomForest = "RandomForest", GradientBoosting = "GradientBoosting", DecisionTree = "DecisionTree",
        ExtraTrees = "ExtraTrees", ElasticNet = "ElasticNet", Svm = "Svm", Knn = "Knn";
    public const string PyHistGB = "PyHistGB", PyRandomForest = "PyRandomForest", PyExtraTrees = "PyExtraTrees", PyXGBoost = "PyXGBoost", PyLightGBM = "PyLightGBM";
    public static readonly string[] All = [Linear, ElasticNet, Svm, DecisionTree, RandomForest, ExtraTrees, GradientBoosting, Knn];
    /// <summary>Optional scikit-learn engine (needs Python while training only).</summary>
    public static readonly string[] Python = [PyHistGB, PyXGBoost, PyLightGBM, PyRandomForest, PyExtraTrees];
    public static bool IsPython(string a) => Python.Contains(a);
    public static string Label(string a) => a switch
    {
        RandomForest => "Random forest",
        DecisionTree => "Decision tree",
        ExtraTrees => "Extra trees",
        ElasticNet => "Lasso / Elastic net",
        Svm => "Linear SVM",
        Knn => "K nearest neighbours",
        GradientBoosting => "Gradient boosting",
        PyHistGB => "Hist gradient boosting (scikit-learn)",
        PyRandomForest => "Random forest (scikit-learn)",
        PyExtraTrees => "Extra trees (scikit-learn)",
        PyXGBoost => "XGBoost",
        PyLightGBM => "LightGBM",
        _ => "Linear (ridge / logistic)",
    };
}

/// <param name="Tune">Try several settings per tree algorithm on a validation part of the training rows and keep the best.</param>
/// <param name="TreeRows">Most training rows tree models are grown on (default <see cref="AutoMl.MaxTreeRows"/>); agents may use more.</param>
public sealed record AutoMlSpec(IReadOnlyList<string> Features, IReadOnlyList<string> Algorithms, double TestShare = 0.2, int Seed = 42, bool Tune = false, int? TreeRows = null);

/// <summary>Ready-made AutoML choices, like the "quick / interpretable / high performance" presets of data-science platforms.</summary>
public static class AutoMlModes
{
    public const string Quick = "Quick", Interpretable = "Interpretable", HighPerformance = "HighPerformance", Custom = "Custom";
    public static (IReadOnlyList<string> Algorithms, bool Tune) For(string mode) => mode switch
    {
        Interpretable => ([Algorithms.Linear, Algorithms.ElasticNet, Algorithms.DecisionTree], true),
        HighPerformance => ([Algorithms.Linear, Algorithms.RandomForest, Algorithms.ExtraTrees, Algorithms.GradientBoosting], true),
        _ => ([Algorithms.Linear, Algorithms.RandomForest, Algorithms.GradientBoosting], false),
    };
    public static string Describe(string mode) => mode switch
    {
        Interpretable => "Models a person can read: linear, lasso / elastic net (keeps only the columns that matter) and a single decision tree, each tuned. Slightly less accurate, easy to explain.",
        HighPerformance => "The strongest learners (random forest, extra trees and gradient boosting) with their settings tuned on validation rows, plus linear as a baseline. Slower, usually the most accurate.",
        Custom => "Pick the algorithms and whether to tune them.",
        _ => "Linear, random forest and gradient boosting with sensible default settings. Fast first look.",
    };
}

/// <summary>How much the test score drops when a column's values are shuffled (permutation importance); larger = the model relies on it more.</summary>
public sealed class ImportanceItem
{
    public string Column { get; set; } = "";
    public double Drop { get; set; }
}

/// <summary>Average prediction as one column varies over its typical values, other columns as they are (partial dependence).</summary>
public sealed class DependenceCurve
{
    public string Column { get; set; } = "";
    public bool Numeric { get; set; }
    public List<string> X { get; set; } = [];
    public List<double> Y { get; set; } = [];
    /// <summary>What Y is: the value, P(class), or P(top class).</summary>
    public string Of { get; set; } = "";
}

public sealed record Contribution(string Column, string? Value, string Typical, double Effect);

/// <param name="Typical">"Typical" method: prediction for a row of typical values. SHAP: the average prediction over the background rows (the base value).</param>
public sealed record RowExplanation(double Prediction, string Label, double Typical, IReadOnlyList<Contribution> Contributions, string Of, string Method = "Typical");

public sealed record AutoMlCandidate(string Algorithm, ScoringModel Model, TrainResult Result, double Seconds, string Settings,
    IReadOnlyList<ImportanceItem> Importance, IReadOnlyList<DependenceCurve> Dependence, IReadOnlyList<ImportanceItem>? Shap = null,
    IReadOnlyDictionary<string, string>? Parameters = null);

public static class AutoMl
{
    private static string Inv(object v) => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "";

    /// <summary>A learner's options record as name → value (structured hyperparameters for experiment tracking).</summary>
    internal static Dictionary<string, string> Params(object options, bool tuned)
    {
        var d = options.GetType().GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.Name != "EqualityContract")
            .ToDictionary(p => p.Name, p => Inv(p.GetValue(options) ?? ""));
        d["Tuned"] = tuned ? "yes" : "no";
        return d;
    }

    public const int MaxTreeRows = 50_000;

    /// <summary>Value accessor for a Frame row in the form the portable model reads (numbers as double, others as text).</summary>
    public static Func<string, object?> Values(Frame f, int i) => c =>
    {
        var col = f[c];
        return col.Kind switch
        {
            IqKind.Numeric or IqKind.Boolean => double.IsNaN(col.Num[i]) ? null : col.Num[i],
            IqKind.Date => col.Dates[i],
            _ => col.Str[i],
        };
    };

    public static ScoringModel FromLinear(LinearModel m) => new()
    {
        Algorithm = Algorithms.Linear, Task = (ScoreTask)(int)m.Task, Target = m.Target, Classes = m.Classes.ToList(),
        Features = Portable(m.Features), Weights = m.Weights.Select(w => (double[])w.Clone()).ToList(),
    };

    public static List<ScoreFeature> Portable(IEnumerable<FeatureSpec> specs) => specs.Select(s => new ScoreFeature
    {
        Column = s.Column, Numeric = s.Kind == IqKind.Numeric, Mean = s.Mean, Std = s.Std, Levels = s.Levels.ToList(), Baseline = s.Baseline, Source = s.Source, Part = s.Part,
    }).ToList();

    /// <summary>
    /// Trains each chosen algorithm on the same stratified split (same seed and test share as a linear experiment run),
    /// measures every one on the same held-out rows, and explains each (permutation importance, partial dependence).
    /// </summary>
    public static List<AutoMlCandidate> Run(Frame f, string target, ModelTask task, AutoMlSpec spec, PythonEngine? python = null)
    {
        if (spec.Algorithms.Count == 0) throw new ArgumentException("Choose at least one algorithm.");
        var unknown = spec.Algorithms.Except(Algorithms.All.Concat(Algorithms.Python)).ToList();
        if (unknown.Count > 0) throw new ArgumentException($"Unknown algorithm(s): {string.Join(", ", unknown)}.");
        var dates = spec.Features.Where(c => f.Has(c) && f[c].Kind == IqKind.Date).ToList();
        // Date columns become numeric parts (year, month, day, weekday, hour) computed the same way when scoring.
        var (withParts, derived) = DateFeatures(f, dates);
        f = withParts;
        var features = spec.Features.Except(dates, StringComparer.OrdinalIgnoreCase).Concat(derived.Keys).ToList();
        var results = new List<AutoMlCandidate>();
        // The linear trainer does the split, labels and checks; tree learners reuse its exact split.
        var swLinear = Stopwatch.StartNew();
        var linear = Training.Train(f, new TrainSpec(target, features, spec.TestShare, spec.Seed, Task: task));
        var linearSeconds = swLinear.Elapsed.TotalSeconds;
        foreach (var fs in linear.Model.Features) if (derived.TryGetValue(fs.Column, out var dp)) { fs.Source = dp.Source; fs.Part = dp.Part; }
        var (train, test, y, classes) = Split(f, target, task, spec.TestShare, spec.Seed);
        var specs = linear.Model.Features;
        foreach (var algo in spec.Algorithms.Distinct())
        {
            var sw = Stopwatch.StartNew();
            var notes = linear.Notes.Where(n => !n.Contains("over-fitting")).ToList();
            foreach (var d in dates)
            {
                var parts = derived.Values.Where(v => v.Source == d).Select(v => v.Part).ToList();
                notes.Add(parts.Count > 0 ? $"Date column {d} was turned into {string.Join(", ", parts)} features." : $"Date column {d} was left out (no usable dates).");
            }
            ScoringModel model; string settings;
            Dictionary<string, string> parameters = [];
            switch (algo)
            {
                case Algorithms.Linear:
                    model = FromLinear(linear.Model);
                    settings = $"λ = {linear.Model.Lambda}";
                    parameters = new() { ["Lambda"] = Inv(linear.Model.Lambda) };
                    break;
                default:
                {
                    var fitRows = train;
                    var treeRows = Math.Max(1_000, spec.TreeRows ?? MaxTreeRows);
                    if (fitRows.Count > treeRows)
                    {
                        fitRows = Sampling.Shuffle(train, new Random(spec.Seed)).Take(treeRows).Order().ToList();
                        notes.Add($"Trees were grown on {treeRows:N0} of the {train.Count:N0} training rows.");
                    }
                    var x = fitRows.Select(i => Features.Row(f, specs, i)).ToArray();
                    var yy = fitRows.Select(i => y[i]).ToArray();
                    var st = (ScoreTask)(int)task;
                    if (Algorithms.IsPython(algo))
                    {
                        if (python is null) throw new ArgumentException("The Python engine is not available on this server.");
                        (model, settings) = python.Train(algo, x, yy, st, classes.Count, spec.Seed, spec.Tune);
                        parameters = new() { ["Engine"] = "Python (scikit-learn)", ["Seed"] = Inv(spec.Seed), ["Tuned"] = spec.Tune ? "yes" : "no" };
                        model.Target = linear.Model.Target; model.Classes = classes; model.Features = Portable(specs);
                        break;
                    }
                    var tuned = spec.Tune ? Tuning.Search(algo, x, yy, st, classes.Count, spec.Seed) : null;
                    var tunedNote = tuned is { } tn ? $"tuned: best of {tn.Tried} settings on validation rows · " : "";
                    if (algo == Algorithms.ElasticNet)
                    {
                        var o = tuned?.Net ?? new ElasticNetOptions();
                        model = MoreLearners.ElasticNet(x, yy, st, classes.Count, o);
                        var kept = model.Weights.Sum(w => w.Skip(1).Count(v => v != 0)); var total = model.Weights.Sum(w => w.Length - 1);
                        settings = $"{tunedNote}λ = {o.Lambda}, L1 share {o.L1Ratio:0.##} ({(o.L1Ratio >= 1 ? "lasso" : "elastic net")}) · {kept} of {total} weights non-zero";
                        parameters = Params(o, tuned is not null);
                    }
                    else if (algo == Algorithms.Svm)
                    {
                        var o = tuned?.Svm ?? new SvmOptions(Seed: spec.Seed);
                        model = MoreLearners.Svm(x, yy, st, classes.Count, o);
                        settings = $"{tunedNote}λ = {o.Lambda}, {o.Epochs} passes{(st == ScoreTask.Regression ? $", ε = {o.Epsilon}" : ", probabilities by Platt scaling")}";
                        parameters = Params(o, tuned is not null);
                    }
                    else if (algo == Algorithms.Knn)
                    {
                        var o = tuned?.Knn ?? new KnnOptions(Seed: spec.Seed);
                        model = MoreLearners.Knn(x, yy, st, o);
                        settings = $"{tunedNote}k = {o.K}, distance-weighted, {model.Points.Count:N0} stored rows";
                        parameters = Params(o, tuned is not null);
                    }
                    else if (algo == Algorithms.ExtraTrees)
                    {
                        var o = tuned?.Forest is { } te ? te with { Trees = 120 } : new ForestOptions(Trees: 100, MaxDepth: 12, MinLeaf: 2, Seed: spec.Seed, Bootstrap: false, Extra: true);
                        model = TreeLearners.Forest(x, yy, st, classes.Count, o);
                        settings = $"{tunedNote}{o.Trees} trees with random cuts, depth ≤ {o.MaxDepth}, ≥ {o.MinLeaf} rows per leaf";
                        parameters = Params(o, tuned is not null);
                    }
                    else if (algo == Algorithms.RandomForest)
                    {
                        var o = tuned?.Forest is { } tf ? tf with { Trees = 120 } : new ForestOptions(Seed: spec.Seed);
                        model = TreeLearners.Forest(x, yy, st, classes.Count, o);
                        settings = $"{tunedNote}{o.Trees} trees, depth ≤ {o.MaxDepth}, ≥ {o.MinLeaf} rows per leaf";
                        parameters = Params(o, tuned is not null);
                    }
                    else if (algo == Algorithms.DecisionTree)
                    {
                        var o = tuned?.Forest ?? Tuning.TreeDefault(spec.Seed);
                        model = TreeLearners.Forest(x, yy, st, classes.Count, o);
                        settings = $"{tunedNote}one tree, depth ≤ {o.MaxDepth}, ≥ {o.MinLeaf} rows per leaf";
                        parameters = Params(o, tuned is not null);
                    }
                    else
                    {
                        var o = tuned?.Boost ?? new BoostOptions(Seed: spec.Seed);
                        var (m, rounds) = TreeLearners.Boost(x, yy, st, classes.Count, o);
                        model = m;
                        settings = $"{tunedNote}{rounds} rounds ({(rounds < o.MaxRounds ? "stopped early on validation rows" : "the maximum")}), learning rate {o.LearningRate}, depth ≤ {o.MaxDepth}";
                        parameters = Params(o, tuned is not null);
                        parameters["RoundsUsed"] = Inv(rounds);
                    }
                    model.Target = linear.Model.Target;
                    model.Classes = classes;
                    model.Features = Portable(specs);
                    break;
                }
            }
            var result = Evaluate(f, model, task, train, test, y, classes, linear, notes);
            var importance = Importance(f, model, test, y, spec.Seed);
            var dependence = Dependence(f, model, test, importance);
            var shap = GlobalShap(f, model, test, spec.Seed);
            sw.Stop();
            results.Add(new(algo, model, result, sw.Elapsed.TotalSeconds + (algo == Algorithms.Linear ? linearSeconds : 0), settings, importance, dependence, shap, parameters));
        }
        return results;
    }

    /// <summary>Adds "{date} (part)" numeric columns for each date column; parts that never vary are skipped. Returns the frame and name → (source, part).</summary>
    public static (Frame Frame, Dictionary<string, (string Source, string Part)> Derived) DateFeatures(Frame f, IReadOnlyList<string> dates)
    {
        var derived = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        var extra = new List<IqColumn>();
        foreach (var d in dates)
        {
            var col = f[d];
            foreach (var part in DateParts.All)
            {
                var num = col.Dates.Select(v => DateParts.Value(v, part)).ToArray();
                if (num.Where(v => !double.IsNaN(v)).Distinct().Take(2).Count() < 2) continue;
                var name = $"{col.Name} ({part})";
                if (f.Has(name)) continue;
                extra.Add(new IqColumn { Name = name, Kind = IqKind.Numeric, Num = num, Str = num.Select(v => double.IsNaN(v) ? null : v.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray() });
                derived[name] = (col.Name, part);
            }
        }
        return (extra.Count == 0 ? f : f.With(extra), derived);
    }

    /// <summary>Same split as Training.Train (rows with a target; stratified by class; Sampling.Shuffle with the seed).</summary>
    internal static (List<int> Train, List<int> Test, double[] Y, List<string> Classes) Split(Frame f, string target, ModelTask task, double testShare, int seed)
    {
        var t = f[target];
        var usable = Enumerable.Range(0, f.Rows).Where(i => !t.IsMissing(i)).ToList();
        var y = new double[f.Rows];
        List<string> classes = [];
        if (task == ModelTask.Regression) foreach (var i in usable) y[i] = t.Num[i];
        else
        {
            classes = usable.Select(i => t.Str[i]!).Distinct().Order(StringComparer.Ordinal).ToList();
            foreach (var i in usable) y[i] = classes.IndexOf(t.Str[i]!);
        }
        var rng = new Random(seed);
        var test = new List<int>(); var train = new List<int>();
        List<List<int>> groups = task == ModelTask.Regression ? [usable] : usable.GroupBy(i => (int)y[i]).Select(g => g.ToList()).ToList();
        foreach (var g in groups)
        {
            var shuffled = Sampling.Shuffle(g, rng);
            var nTest = Math.Max(1, (int)Math.Round(shuffled.Count * testShare));
            test.AddRange(shuffled.Take(nTest)); train.AddRange(shuffled.Skip(nTest));
        }
        return (train, test, y, classes);
    }

    private static TrainResult Evaluate(Frame f, ScoringModel m, ModelTask task, List<int> train, List<int> test, double[] y, List<string> classes, TrainResult linear, List<string> notes)
    {
        double[] P(int i) => m.Predict(m.Encode(Values(f, i)));
        RegressionMetrics? reg = null, trainReg = null; ClassificationMetrics? cls = null; double? trainAcc = null;
        var trainSample = train.Count > 5000 ? train.Take(5000).ToList() : train;
        switch (task)
        {
            case ModelTask.Regression:
                reg = Metrics.Regression(test.Select(i => y[i]).ToList(), test.Select(i => P(i)[0]).ToList());
                trainReg = Metrics.Regression(trainSample.Select(i => y[i]).ToList(), trainSample.Select(i => P(i)[0]).ToList());
                if (trainReg.R2 - reg.R2 > 0.15) notes.Add($"R² is {trainReg.R2:0.00} on training rows but {reg.R2:0.00} on test rows: the model may be over-fitting.");
                break;
            case ModelTask.BinaryClassification:
            {
                var p = test.Select(i => P(i)[1]).ToList();
                cls = Metrics.Classification(test.Select(i => (int)y[i]).ToList(), p.Select(v => v >= 0.5 ? 1 : 0).ToList(), classes, p);
                trainAcc = trainSample.Average(i => (P(i)[1] >= 0.5 ? 1 : 0) == (int)y[i] ? 1.0 : 0);
                break;
            }
            default:
            {
                int Top(int i) { var p = P(i); return Array.IndexOf(p, p.Max()); }
                cls = Metrics.Classification(test.Select(i => (int)y[i]).ToList(), test.Select(Top).ToList(), classes);
                trainAcc = trainSample.Average(i => Top(i) == (int)y[i] ? 1.0 : 0);
                break;
            }
        }
        if (cls is not null && trainAcc - cls.Accuracy > 0.1) notes.Add($"Accuracy is {trainAcc:P0} on training rows but {cls.Accuracy:P0} on test rows: the model may be over-fitting.");
        return new TrainResult(new LinearModel { Task = task, Target = m.Target, Features = linear.Model.Features, Classes = classes, Lambda = linear.Model.Lambda,
                Weights = m.Algorithm == Algorithms.Linear ? linear.Model.Weights : [] },
            train.Count, test.Count, linear.DroppedRows, reg, cls, trainReg, trainAcc, linear.Ranking, notes);
    }

    /// <summary>
    /// The experiment score (R², AUC or macro F1, as TrainResult.Score) of an existing model on the held-out rows that a new
    /// run with this test share and seed uses, so a retrained version and the one it replaces are compared on the same rows.
    /// Null when the model cannot be measured on this data (a column it needs is gone, or the classes changed).
    /// </summary>
    public static double? ScoreOn(Frame f, ScoringModel m, string target, ModelTask task, double testShare, int seed)
    {
        if (!f.Has(target)) return null;
        var dates = m.Features.Where(x => x.Source is not null).Select(x => x.Source!).Distinct().Where(f.Has).ToList();
        if (dates.Count > 0) f = DateFeatures(f, dates).Frame;
        if (m.Features.Select(x => x.Input).Distinct().Any(c => !f.Has(c))) return null;
        var (_, test, y, classes) = Split(f, target, task, testShare, seed);
        if (test.Count == 0) return null;
        if (task != ModelTask.Regression && !classes.SequenceEqual(m.Classes)) return null;
        var p = test.Select(i => m.Predict(m.Encode(Values(f, i)))).ToList();
        var actual = test.Select(i => (int)y[i]).ToList();
        switch (task)
        {
            case ModelTask.Regression:
                var r2 = Metrics.Regression(test.Select(i => y[i]).ToList(), p.Select(v => v[0]).ToList()).R2;
                return double.IsNaN(r2) ? null : r2;
            case ModelTask.BinaryClassification:
            {
                var prob = p.Select(v => v[1]).ToList();
                var c = Metrics.Classification(actual, prob.Select(v => v >= 0.5 ? 1 : 0).ToList(), classes, prob);
                return c.Auc ?? c.Accuracy;
            }
            default:
                return Metrics.Classification(actual, p.Select(v => Array.IndexOf(v, v.Max())).ToList(), classes).MacroF1;
        }
    }

    /// <summary>Score used for importance: R² (regression), AUC (binary, accuracy if one class), accuracy (multi-class).</summary>
    internal static double Score(ScoringModel m, IReadOnlyList<double[]> x, IReadOnlyList<double> y)
    {
        var p = x.Select(m.Predict).ToList();
        return m.Task switch
        {
            ScoreTask.Regression => Metrics.Regression(y, p.Select(v => v[0]).ToList()).R2 is var r && double.IsNaN(r) ? 0 : r,
            ScoreTask.BinaryClassification => Metrics.Auc(y.Select(v => (int)v).ToList(), p.Select(v => v[1]).ToList()) ?? p.Select((v, i) => (v[1] >= 0.5 ? 1 : 0) == (int)y[i] ? 1.0 : 0).Average(),
            _ => p.Select((v, i) => Array.IndexOf(v, v.Max()) == (int)y[i] ? 1.0 : 0).Average(),
        };
    }

    /// <summary>Permutation importance on up to 2,000 test rows: each column's encoded values are shuffled across rows (3 repeats, seeded).</summary>
    public static List<ImportanceItem> Importance(Frame f, ScoringModel m, IReadOnlyList<int> test, double[] y, int seed)
    {
        var rows = test.Count > 2000 ? Sampling.Shuffle(test.ToList(), new Random(seed)).Take(2000).ToList() : test.ToList();
        var x = rows.Select(i => m.Encode(Values(f, i))).ToList();
        var yy = rows.Select(i => y[i]).ToList();
        var baseScore = Score(m, x, yy);
        var items = new List<ImportanceItem>();
        var offset = 0;
        foreach (var feat in m.Features)
        {
            var w = feat.Width;
            var drops = new List<double>();
            for (var rep = 0; rep < 3; rep++)
            {
                var rng = new Random(seed + 31 * rep + offset);
                var perm = Sampling.Shuffle(Enumerable.Range(0, x.Count).ToList(), rng);
                var shuffled = x.Select((row, r) => { var c = (double[])row.Clone(); Array.Copy(x[perm[r]], offset, c, offset, w); return c; }).ToList();
                drops.Add(baseScore - Score(m, shuffled, yy));
            }
            items.Add(new ImportanceItem { Column = feat.Column, Drop = Math.Round(drops.Average(), 6) });
            offset += w;
        }
        return items.OrderByDescending(i => i.Drop).ToList();
    }

    public static string Of(ScoringModel m) => m.Task switch
    {
        ScoreTask.Regression => m.Target,
        ScoreTask.BinaryClassification => $"P({m.Target} = {m.Classes[1]})",
        _ => $"P(most likely {m.Target})",
    };

    /// <summary>Partial dependence for the 4 most important columns, over up to 500 test rows.</summary>
    public static List<DependenceCurve> Dependence(Frame f, ScoringModel m, IReadOnlyList<int> test, IReadOnlyList<ImportanceItem> importance)
    {
        var rows = test.Take(500).ToList();
        var x = rows.Select(i => m.Encode(Values(f, i))).ToList();
        var curves = new List<DependenceCurve>();
        foreach (var col in importance.Take(4).Select(i => i.Column))
        {
            var idx = m.Features.FindIndex(x2 => x2.Column == col);
            var feat = m.Features[idx];
            var offset = m.Features.Take(idx).Sum(x2 => x2.Width);
            var curve = new DependenceCurve { Column = col, Numeric = feat.Numeric, Of = Of(m) };
            if (feat.Numeric)
            {
                var values = test.Select(i => f[col].Num[i]).Where(v => !double.IsNaN(v)).Order().ToArray();
                if (values.Length == 0) continue;
                var grid = Enumerable.Range(0, 11).Select(q => values[(int)((long)q * (values.Length - 1) / 10)]).Distinct().ToList();
                foreach (var v in grid)
                {
                    var enc = (v - feat.Mean) / feat.Std;
                    curve.X.Add(v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                    curve.Y.Add(x.Average(r => { var c = (double[])r.Clone(); c[offset] = enc; return ScoringModel.Headline(m.Task, m.Predict(c)); }));
                }
            }
            else
            {
                var baseline = f[col].Str.Where(s => !string.IsNullOrEmpty(s) && !feat.Levels.Contains(s!)).GroupBy(s => s).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "(other)";
                foreach (var (label, level) in new[] { (baseline!, -1) }.Concat(feat.Levels.Select((l, k) => (l, k))).Take(13))
                {
                    curve.X.Add(label);
                    curve.Y.Add(x.Average(r => { var c = (double[])r.Clone(); for (var k = 0; k < feat.Width; k++) c[offset + k] = k == level ? 1 : 0; return ScoringModel.Headline(m.Task, m.Predict(c)); }));
                }
            }
            curves.Add(curve);
        }
        return curves;
    }

    /// <summary>
    /// Why one row got its prediction: for each input column, how the prediction changes when that value alone is replaced by a
    /// typical one (the training mean, or the most common category). Effects are not additive for tree models; they show direction and size.
    /// </summary>
    public static RowExplanation Explain(ScoringModel m, Func<string, object?> value)
    {
        var x = m.Encode(value);
        var p = m.Predict(x);
        var pred = ScoringModel.Headline(m.Task, p);
        var label = m.Task == ScoreTask.Regression ? pred.ToString("#,##0.####", System.Globalization.CultureInfo.InvariantCulture)
            : m.Task == ScoreTask.BinaryClassification ? m.Classes[p[1] >= 0.5 ? 1 : 0] : m.Classes[Array.IndexOf(p, p.Max())];
        var typicalX = new double[x.Length];
        var typical = ScoringModel.Headline(m.Task, m.Predict(typicalX));
        var list = new List<Contribution>();
        var offset = 0;
        foreach (var f in m.Features)
        {
            var c = (double[])x.Clone();
            for (var k = 0; k < f.Width; k++) c[offset + k] = 0;
            var effect = pred - ScoringModel.Headline(m.Task, m.Predict(c));
            var v = f.Part is null ? value(f.Column) : DateParts.Value(value(f.Input), f.Part) is var dv && double.IsNaN(dv) ? null : dv;
            list.Add(new(f.Column, v is double d ? d.ToString("#,##0.####", System.Globalization.CultureInfo.InvariantCulture) : ScoringModel.ToText(v),
                f.Numeric ? f.Mean.ToString("#,##0.###", System.Globalization.CultureInfo.InvariantCulture) : f.Baseline ?? "most common", effect));
            offset += f.Width;
        }
        return new(pred, label, typical, list.OrderByDescending(c => Math.Abs(c.Effect)).ToList(), Of(m));
    }

    public const int ShapExactColumns = 10, ShapBackground = 64;

    /// <summary>
    /// SHAP values for one row: each input column's Shapley value, with "absent" columns taken from background rows
    /// (interventional SHAP). Exact over all column subsets up to 10 columns, otherwise paired (antithetic) permutation
    /// sampling. Either way base + Σ effects = prediction exactly. Classifiers are explained on the probability of the
    /// predicted class (P(positive) for binary).
    /// </summary>
    public const int GlobalShapRows = 100, GlobalShapBackground = 32;

    /// <summary>Model-wide SHAP: mean |SHAP value| per column over up to 100 test rows (against 32 other test rows as background, seeded).</summary>
    public static List<ImportanceItem> GlobalShap(Frame f, ScoringModel m, IReadOnlyList<int> test, int seed)
    {
        var rng = new Random(seed + 7);
        var shuffled = Sampling.Shuffle(test.ToList(), rng);
        var bg = shuffled.Take(GlobalShapBackground).Select(i => m.Encode(Values(f, i))).ToList();
        if (bg.Count == 0) return [];
        // Explained rows are other test rows when there are enough; small test sets reuse them.
        var rows = shuffled.Count > GlobalShapBackground ? shuffled.Skip(GlobalShapBackground).Take(GlobalShapRows).ToList() : shuffled.Take(GlobalShapRows).ToList();
        var sums = new double[m.Features.Count];
        var lockObj = new object();
        Parallel.ForEach(rows, i =>
        {
            var e = Shap(m, Values(f, i), bg, seed + i, permutations: 8, preferExact: false);
            lock (lockObj) foreach (var c in e.Contributions) sums[m.Features.FindIndex(x => x.Column == c.Column)] += Math.Abs(c.Effect);
        });
        return m.Features.Select((x, j) => new ImportanceItem { Column = x.Column, Drop = Math.Round(sums[j] / Math.Max(1, rows.Count), 6) })
            .OrderByDescending(x => x.Drop).ToList();
    }

    public static RowExplanation Shap(ScoringModel m, Func<string, object?> value, IReadOnlyList<double[]> background, int seed = 42, int permutations = 64, bool preferExact = true)
    {
        if (background.Count == 0) throw new ArgumentException("SHAP needs background rows.");
        var x = m.Encode(value);
        var p = m.Predict(x);
        var k = m.Task switch { ScoreTask.Regression => 0, ScoreTask.BinaryClassification => 1, _ => Array.IndexOf(p, p.Max()) };
        var label = m.Task == ScoreTask.Regression ? p[0].ToString("#,##0.####", System.Globalization.CultureInfo.InvariantCulture)
            : m.Task == ScoreTask.BinaryClassification ? m.Classes[p[1] >= 0.5 ? 1 : 0] : m.Classes[k];
        var of = m.Task == ScoreTask.Regression ? m.Target : $"P({m.Target} = {m.Classes[k]})";
        var groups = new List<(int Start, int Width)>();
        var off = 0;
        foreach (var f in m.Features) { groups.Add((off, f.Width)); off += f.Width; }
        var g = groups.Count;
        var z = new double[x.Length];
        // Average prediction when the groups in `mask` come from the row and the rest from each background row.
        double V(ulong mask)
        {
            var sum = 0.0;
            foreach (var b in background)
            {
                Array.Copy(b, z, z.Length);
                for (var i = 0; i < g; i++) if ((mask >> i & 1) == 1) Array.Copy(x, groups[i].Start, z, groups[i].Start, groups[i].Width);
                sum += m.Predict(z)[k];
            }
            return sum / background.Count;
        }
        var phi = new double[g];
        var full = g >= 64 ? ulong.MaxValue : (1UL << g) - 1;
        double baseValue;
        // Exact when small (always up to 10 columns for a single row; for bulk use, only when cheaper than sampling).
        if (g <= ShapExactColumns && (preferExact || (1 << g) <= g * Math.Max(2, permutations)))
        {
            var v = new double[1 << g];
            for (var s = 0; s < v.Length; s++) v[s] = V((ulong)s);
            baseValue = v[0];
            var fact = new double[g + 1]; fact[0] = 1; for (var i = 1; i <= g; i++) fact[i] = fact[i - 1] * i;
            for (var i = 0; i < g; i++)
                for (var s = 0; s < v.Length; s++)
                {
                    if ((s >> i & 1) == 1) continue;
                    var size = System.Numerics.BitOperations.PopCount((uint)s);
                    phi[i] += fact[size] * fact[g - size - 1] / fact[g] * (v[s | 1 << i] - v[s]);
                }
        }
        else
        {
            var rng = new Random(seed);
            baseValue = V(0);
            var top = V(full);
            var runs = Math.Max(2, permutations / 2 * 2);
            for (var r = 0; r < runs; r += 2)
            {
                var order = Sampling.Shuffle(Enumerable.Range(0, g).ToList(), rng);
                foreach (var seq in new[] { order, Enumerable.Reverse(order).ToList() })
                {
                    ulong mask = 0; var prev = baseValue;
                    for (var j = 0; j < g; j++)
                    {
                        mask |= 1UL << seq[j];
                        var cur = j == g - 1 ? top : V(mask);
                        phi[seq[j]] += cur - prev; prev = cur;
                    }
                }
            }
            for (var i = 0; i < g; i++) phi[i] /= runs;
        }
        var list = new List<Contribution>();
        for (var i = 0; i < g; i++)
        {
            var f = m.Features[i];
            var raw = f.Part is null ? value(f.Column) : DateParts.Value(value(f.Input), f.Part) is var dv && double.IsNaN(dv) ? null : dv;
            list.Add(new(f.Column, raw is double d ? d.ToString("#,##0.####", System.Globalization.CultureInfo.InvariantCulture) : ScoringModel.ToText(raw),
                f.Numeric ? f.Mean.ToString("#,##0.###", System.Globalization.CultureInfo.InvariantCulture) : f.Baseline ?? "most common", phi[i]));
        }
        return new(p[k], label, baseValue, list.OrderByDescending(c => Math.Abs(c.Effect)).ToList(), of, "SHAP");
    }

    /// <summary>Training distributions for drift monitoring: deciles for numbers, top 12 values for categories, and the prediction's deciles.</summary>
    public static void AttachBaseline(ScoringModel m, Frame f, IReadOnlyList<int> rows)
    {
        m.Baseline = [];
        foreach (var col in m.Features.Select(x => x.Column).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!f.Has(col)) continue;
            var c = f[col];
            var numeric = c.Kind is IqKind.Numeric or IqKind.Boolean;
            var b = new ScoreBaseline { Column = c.Name, Numeric = numeric };
            if (numeric) b.Edges = Deciles(rows.Select(i => c.Num[i]).Where(v => !double.IsNaN(v)));
            else b.Levels = rows.Select(i => c.Str[i]).Where(s => !string.IsNullOrEmpty(s)).GroupBy(s => s!).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(12).Select(g => g.Key).ToList();
            b.Shares = Shares(b, rows.Select(i => numeric ? (object?)(double.IsNaN(c.Num[i]) ? null : c.Num[i]) : c.Str[i]));
            m.Baseline.Add(b);
        }
        var preds = rows.Select(i => ScoringModel.Headline(m.Task, m.Predict(m.Encode(Values(f, i))))).ToList();
        var pb = new ScoreBaseline { Column = "prediction", Numeric = true, Edges = Deciles(preds) };
        pb.Shares = Shares(pb, preds.Select(v => (object?)v));
        m.PredictionBaseline = pb;
    }

    private static double[] Deciles(IEnumerable<double> values)
    {
        var v = values.Order().ToArray();
        if (v.Length == 0) return [];
        return Enumerable.Range(1, 9).Select(q => v[(int)((long)q * (v.Length - 1) / 10)]).Distinct().ToArray();
    }

    private static double[] Shares(ScoreBaseline b, IEnumerable<object?> values)
    {
        var counts = new long[b.Bins];
        foreach (var v in values) counts[b.Bin(v)]++;
        var total = Math.Max(1, counts.Sum());
        return counts.Select(c => c / (double)total).ToArray();
    }
}


/// <summary>
/// Automatic tuning: each candidate setting is trained on 80% of the training rows and scored on the other 20% (never on the
/// test rows, which stay for the final, fair comparison). Grids are small on purpose so a run stays in minutes, not hours.
/// </summary>
public static class Tuning
{
    public const int MaxSearchRows = 20_000;
    public sealed record Best(ForestOptions? Forest, BoostOptions? Boost, int Tried, double Score, ElasticNetOptions? Net = null, SvmOptions? Svm = null, KnnOptions? Knn = null);

    public static ForestOptions TreeDefault(int seed) => new(Trees: 1, MaxDepth: 6, MinLeaf: 20, FeatureShare: 1.0, Seed: seed, Bootstrap: false);

    public static IEnumerable<ForestOptions> ForestGrid(int seed) =>
        from d in new[] { 6, 10, 16 } from l in new[] { 1, 3, 10 } select new ForestOptions(Trees: 40, MaxDepth: d, MinLeaf: l, Seed: seed);

    public static IEnumerable<ForestOptions> TreeGrid(int seed) =>
        from d in new[] { 3, 4, 6, 8, 12 } from l in new[] { 5, 20, 50 } select TreeDefault(seed) with { MaxDepth = d, MinLeaf = l };

    public static IEnumerable<BoostOptions> BoostGrid(int seed) =>
        from lr in new[] { 0.05, 0.1, 0.2 } from d in new[] { 3, 4, 6 } select new BoostOptions(LearningRate: lr, MaxDepth: d, Seed: seed);

    private static ScoringModel WithClasses(ScoringModel m, int classes) { m.Classes = Enumerable.Range(0, classes).Select(i => i.ToString()).ToList(); return m; }

    public static Best Search(string algo, double[][] x, double[] y, ScoreTask task, int classes, int seed)
    {
        var idx = Sampling.Shuffle(Enumerable.Range(0, x.Length).ToList(), new Random(seed + 101));
        if (idx.Count > MaxSearchRows) idx = idx.Take(MaxSearchRows).ToList();
        var nVal = Math.Max(1, idx.Count / 5);
        var val = idx.Take(nVal).ToArray(); var fit = idx.Skip(nVal).ToArray();
        var xf = fit.Select(i => x[i]).ToArray(); var yf = fit.Select(i => y[i]).ToArray();
        var xv = val.Select(i => x[i]).ToList(); var yv = val.Select(i => y[i]).ToList();
        double Rate(ScoringModel m) => AutoMl.Score(m, xv, yv);
        if (algo == Algorithms.ElasticNet)
        {
            var grid = (from l in new[] { 0.0003, 0.001, 0.003, 0.01, 0.03, 0.1 } from r in new[] { 1.0, 0.5 } select new ElasticNetOptions(l, r)).ToList();
            var best = grid.Select(o => (o, s: Rate(MoreLearners.ElasticNet(xf, yf, task, classes, o)))).MaxBy(t => t.s);
            return new(null, null, grid.Count, best.s, Net: best.o);
        }
        if (algo == Algorithms.Svm)
        {
            var grid = new[] { 0.0001, 0.001, 0.01, 0.1 }.Select(l => new SvmOptions(l, Seed: seed)).ToList();
            var best = grid.Select(o => (o, s: Rate(MoreLearners.Svm(xf, yf, task, classes, o)))).MaxBy(t => t.s);
            return new(null, null, grid.Count, best.s, Svm: best.o);
        }
        if (algo == Algorithms.Knn)
        {
            var grid = new[] { 3, 5, 10, 20, 40 }.Select(k => new KnnOptions(k, Seed: seed)).ToList();
            var best = grid.Select(o => (o, s: Rate(MoreLearners.Knn(xf, yf, task, o) is var km ? WithClasses(km, classes) : null!))).MaxBy(t => t.s);
            return new(null, null, grid.Count, best.s, Knn: best.o);
        }
        if (algo == Algorithms.GradientBoosting)
        {
            var grid = BoostGrid(seed).ToList();
            var scored = grid.Select(o => (o, s: Rate(TreeLearners.Boost(xf, yf, task, classes, o).Model))).ToList();
            var best = scored.MaxBy(t => t.s);
            return new(null, best.o, grid.Count, best.s);
        }
        else
        {
            var grid = (algo == Algorithms.DecisionTree ? TreeGrid(seed) : algo == Algorithms.ExtraTrees ? ForestGrid(seed).Select(o => o with { Bootstrap = false, Extra = true }) : ForestGrid(seed)).ToList();
            var scored = grid.Select(o => (o, s: Rate(TreeLearners.Forest(xf, yf, task, classes, o)))).ToList();
            var best = scored.MaxBy(t => t.s);
            return new(best.o, null, grid.Count, best.s);
        }
    }
}
