namespace DataEngineering.Intelligence;

public sealed record TrainSpec(string Target, IReadOnlyList<string> Features, double TestShare = 0.2, int Seed = 42, double Lambda = 0.001,
    int? TopK = null, ModelTask? Task = null);

public sealed record FeatureRank(string Column, double Association, double Weight, bool Selected);

/// <summary>Everything a training run produced; metrics are always computed on rows the model did not see.</summary>
public sealed record TrainResult(LinearModel Model, int TrainRows, int TestRows, int DroppedRows,
    RegressionMetrics? Regression, ClassificationMetrics? Classification, RegressionMetrics? TrainRegression, double? TrainAccuracy,
    IReadOnlyList<FeatureRank> Ranking, IReadOnlyList<string> Notes)
{
    /// <summary>The single number experiments are compared on: R² for regression, AUC for binary, macro F1 for multi-class.</summary>
    public double Score => Model.Task switch
    {
        ModelTask.Regression => Regression?.R2 ?? double.NaN,
        ModelTask.BinaryClassification => Classification?.Auc ?? Classification?.Accuracy ?? double.NaN,
        _ => Classification?.MacroF1 ?? double.NaN,
    };
    public string ScoreName => Model.Task switch { ModelTask.Regression => "R²", ModelTask.BinaryClassification => "AUC", _ => "Macro F1" };
}

public static class Training
{
    public static ModelTask InferTask(IqColumn target) => target.Kind switch
    {
        IqKind.Boolean => ModelTask.BinaryClassification,
        IqKind.Numeric => target.Num.Where(v => !double.IsNaN(v)).Distinct().Count() == 2 ? ModelTask.BinaryClassification : ModelTask.Regression,
        IqKind.Category or IqKind.Text => target.Str.Where(s => !string.IsNullOrEmpty(s)).Distinct().Count() == 2 ? ModelTask.BinaryClassification : ModelTask.MultiClassification,
        _ => throw new ArgumentException($"'{target.Name}' is a date and cannot be predicted directly."),
    };

    public static TrainResult Train(Frame f, TrainSpec spec)
    {
        var notes = new List<string>();
        var target = f[spec.Target];
        var featureCols = spec.Features.Where(c => !string.Equals(c, spec.Target, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (featureCols.Count == 0) throw new ArgumentException("Choose at least one feature column other than the target.");
        if (spec.TestShare is < 0.05 or > 0.5) throw new ArgumentException("The test share must be between 5% and 50%.");
        var task = spec.Task ?? InferTask(target);

        // Rows with a target value only.
        var usable = Enumerable.Range(0, f.Rows).Where(i => !target.IsMissing(i)).ToList();
        var dropped = f.Rows - usable.Count;
        if (dropped > 0) notes.Add($"{dropped:N0} rows without a {target.Name} value were left out.");
        if (usable.Count < 20) throw new ArgumentException($"Only {usable.Count} rows have a {target.Name} value; at least 20 are needed.");

        // Labels
        List<string> classes = [];
        double[] yAll = new double[f.Rows];
        if (task == ModelTask.Regression)
        {
            if (target.Kind != IqKind.Numeric) throw new ArgumentException($"Regression needs a numeric target; '{target.Name}' is {target.Kind}.");
            foreach (var i in usable) yAll[i] = target.Num[i];
        }
        else
        {
            classes = usable.Select(i => target.Str[i]!).Distinct().Order(StringComparer.Ordinal).ToList();
            if (task == ModelTask.BinaryClassification && classes.Count != 2) throw new ArgumentException($"Binary classification needs exactly two classes; '{target.Name}' has {classes.Count}.");
            if (classes.Count > 20) throw new ArgumentException($"'{target.Name}' has {classes.Count} classes; at most 20 are supported.");
            foreach (var i in usable) yAll[i] = classes.IndexOf(target.Str[i]!);
        }

        // Split: stratified by class for classification so both sides see every class.
        var rng = new Random(spec.Seed);
        var test = new List<int>(); var train = new List<int>();
        List<List<int>> groups = task == ModelTask.Regression ? [usable] : usable.GroupBy(i => (int)yAll[i]).Select(g => g.ToList()).ToList();
        foreach (var g in groups)
        {
            var shuffled = Sampling.Shuffle(g, rng);
            var nTest = Math.Max(1, (int)Math.Round(shuffled.Count * spec.TestShare));
            test.AddRange(shuffled.Take(nTest)); train.AddRange(shuffled.Skip(nTest));
        }
        if (train.Count < 10) throw new ArgumentException("Too few training rows after the split.");

        // Univariate association on training rows only, for ranking and optional selection.
        var association = featureCols.ToDictionary(c => c, c => Association(f, c, train, yAll, task, classes.Count), StringComparer.OrdinalIgnoreCase);
        var selected = spec.TopK is { } k && k > 0 && k < featureCols.Count
            ? association.OrderByDescending(kv => kv.Value).Take(k).Select(kv => kv.Key).ToList()
            : featureCols;
        if (selected.Count < featureCols.Count) notes.Add($"Feature selection kept the {selected.Count} column(s) most associated with {target.Name} on the training rows.");

        var specs = Features.Fit(f, selected, train);
        if (specs.Count == 0) throw new ArgumentException("None of the chosen columns can be used as features.");
        double[][] X(IEnumerable<int> rows) => rows.Select(i => Features.Row(f, specs, i)).ToArray();
        var xTrain = X(train); var xTest = X(test);
        var yTrain = train.Select(i => yAll[i]).ToArray();

        var model = new LinearModel { Task = task, Target = target.Name, Features = specs, Classes = classes, Lambda = spec.Lambda };
        RegressionMetrics? reg = null, trainReg = null; ClassificationMetrics? cls = null; double? trainAcc = null;
        switch (task)
        {
            case ModelTask.Regression:
            {
                model.Weights = LinearModel.FitRegression(xTrain, yTrain, spec.Lambda).Weights;
                reg = Metrics.Regression(test.Select(i => yAll[i]).ToList(), xTest.Select(model.Predict).ToList());
                trainReg = Metrics.Regression(yTrain, xTrain.Select(model.Predict).ToList());
                break;
            }
            case ModelTask.BinaryClassification:
            {
                model.Weights = [LinearModel.FitLogistic(xTrain, yTrain, spec.Lambda)];
                var p = xTest.Select(model.Predict).ToList();
                cls = Metrics.Classification(test.Select(i => (int)yAll[i]).ToList(), p.Select(v => v >= 0.5 ? 1 : 0).ToList(), classes, p);
                trainAcc = xTrain.Select((x, i) => (model.Predict(x) >= 0.5 ? 1 : 0) == (int)yTrain[i] ? 1.0 : 0).Average();
                break;
            }
            default:
            {
                model.Weights = Enumerable.Range(0, classes.Count).Select(c => LinearModel.FitLogistic(xTrain, yTrain.Select(v => v == c ? 1.0 : 0).ToArray(), spec.Lambda)).ToList();
                cls = Metrics.Classification(test.Select(i => (int)yAll[i]).ToList(), xTest.Select(x => (int)model.Predict(x)).ToList(), classes);
                trainAcc = xTrain.Select((x, i) => (int)model.Predict(x) == (int)yTrain[i] ? 1.0 : 0).Average();
                break;
            }
        }

        // Weight per column on the standardised scale (largest absolute weight across its features and classes).
        var weightOf = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var idx = 1;
        foreach (var s in specs)
        {
            var w = 0.0;
            for (var j = 0; j < s.Width; j++, idx++) w = Math.Max(w, model.Weights.Max(row => Math.Abs(row[idx])));
            weightOf[s.Column] = w;
        }
        var ranking = featureCols.Select(c => new FeatureRank(c, association[c], weightOf.GetValueOrDefault(c), weightOf.ContainsKey(c)))
            .OrderByDescending(r => r.Selected).ThenByDescending(r => r.Weight).ThenByDescending(r => r.Association).ToList();

        if (task == ModelTask.Regression && trainReg is not null && reg is not null && trainReg.R2 - reg.R2 > 0.15)
            notes.Add($"R² is {trainReg.R2:0.00} on training rows but {reg.R2:0.00} on test rows: the model may be over-fitting. Try fewer features or a larger regularisation.");
        if (reg is not null && reg.R2 < 0.05)
            notes.Add($"R² is {reg.R2:0.000}: these features predict {target.Name} no better than its average. Look for other features, or check whether {target.Name} depends on anything in this data.");
        if (cls is not null && trainAcc - cls.Accuracy > 0.1)
            notes.Add($"Accuracy is {trainAcc:P0} on training rows but {cls.Accuracy:P0} on test rows: the model may be over-fitting.");
        if (cls is not null)
        {
            var majority = groups.Max(g => g.Count) / (double)usable.Count;
            notes.Add($"Always predicting the most common class would score {majority:P0} accuracy; compare against that.");
        }
        return new(model, train.Count, test.Count, dropped, reg, cls, trainReg, trainAcc, ranking, notes);
    }

    /// <summary>|correlation| for numeric features; for categories the correlation ratio η (share of target variance explained by the levels).</summary>
    private static double Association(Frame f, string column, IReadOnlyList<int> rows, double[] y, ModelTask task, int classes)
    {
        var c = f[column];
        if (task == ModelTask.MultiClassification)
        {
            // Max over one-vs-rest indicators.
            return Enumerable.Range(0, classes).Max(k => Single(c, rows, rows.Select(i => y[i] == k ? 1.0 : 0).ToArray()));
        }
        return Single(c, rows, rows.Select(i => y[i]).ToArray());
    }

    private static double Single(IqColumn c, IReadOnlyList<int> rows, double[] y)
    {
        if (c.Kind is IqKind.Numeric or IqKind.Boolean)
        {
            var r = Stats.Pearson(rows.Select(i => c.Num[i]).ToArray(), y);
            return double.IsNaN(r) ? 0 : Math.Abs(r);
        }
        if (c.Kind is IqKind.Category or IqKind.Text)
        {
            var mean = y.Average();
            var ssTot = y.Sum(v => (v - mean) * (v - mean));
            if (ssTot == 0) return 0;
            var ssBetween = rows.Select((i, k) => (Level: c.Str[i] ?? "", Y: y[k])).GroupBy(t => t.Level)
                .Sum(g => g.Count() * Math.Pow(g.Average(t => t.Y) - mean, 2));
            return Math.Sqrt(ssBetween / ssTot);
        }
        return 0;
    }
}
