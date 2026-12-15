namespace DataEngineering.Intelligence;

/// <summary>Headline numbers of a training run, kept small so experiments compare quickly.</summary>
public sealed class RunSummary
{
    public string ScoreName { get; set; } = "";
    public double Score { get; set; }
    public int TrainRows { get; set; }
    public int TestRows { get; set; }
    public double? R2 { get; set; }
    public double? Mae { get; set; }
    public double? Rmse { get; set; }
    public double? Accuracy { get; set; }
    public double? Auc { get; set; }
    public double? MacroF1 { get; set; }
    public List<string> Notes { get; set; } = [];
    public List<FeatureRank> Ranking { get; set; } = [];
}

public sealed class ExperimentRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int Number { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string By { get; set; } = "";
    public List<string> Features { get; set; } = [];
    public double TestShare { get; set; }
    public int Seed { get; set; }
    public double Lambda { get; set; }
    public int? TopK { get; set; }
    public int DatasetRows { get; set; }
    public bool DatasetSampled { get; set; }
    public RunSummary Summary { get; set; } = new();
    public LinearModel Model { get; set; } = new();
    /// <summary>Linear, RandomForest or GradientBoosting.</summary>
    public string Algorithm { get; set; } = Algorithms.Linear;
    /// <summary>The portable model (always set for AutoML runs; older linear runs are converted when needed).</summary>
    public DataEngineering.Domain.ScoringModel? Scoring { get; set; }
    public string Settings { get; set; } = "";
    public double Seconds { get; set; }
    /// <summary>AutoML batch the run belongs to (runs of one batch share the split and are ranked together).</summary>
    public Guid? Batch { get; set; }
    public List<ImportanceItem> Importance { get; set; } = [];
    /// <summary>Mean |SHAP value| per column over test rows (in units of the prediction).</summary>
    public List<ImportanceItem> Shap { get; set; } = [];
    public List<DependenceCurve> Dependence { get; set; } = [];
    /// <summary>The algorithm's settings as name → value (empty for runs before 1.63).</summary>
    public Dictionary<string, string> Parameters { get; set; } = [];
    /// <summary>How the metrics were measured, e.g. hold-out share and seed, and whether settings were tuned.</summary>
    public string Validation { get; set; } = "";
    /// <summary>Fingerprint of the rows trained on (see <see cref="Frame.Fingerprint"/>); empty before 1.63.</summary>
    public string DatasetFingerprint { get; set; } = "";
    /// <summary>Rows the source had when the run read it (the sample may be smaller).</summary>
    public long DatasetSourceRows { get; set; }
}

/// <summary>One aspect of two runs side by side.</summary>
public sealed record RunDifference(string Aspect, string A, string B)
{
    public bool Differs => A != B;
}

public static class TrainingRuns
{
    public static RunSummary Summarise(TrainResult r) => new()
    {
        ScoreName = r.ScoreName, Score = r.Score, TrainRows = r.TrainRows, TestRows = r.TestRows,
        R2 = r.Regression?.R2, Mae = r.Regression?.Mae, Rmse = r.Regression?.Rmse,
        Accuracy = r.Classification?.Accuracy, Auc = r.Classification?.Auc, MacroF1 = r.Classification?.MacroF1,
        Notes = r.Notes.ToList(), Ranking = r.Ranking.ToList(),
    };

    public static string Validation(double testShare, int seed, bool tuned) =>
        $"Hold-out: {(testShare * 100).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}% of rows kept back as test rows (seed {seed}); every metric is measured on them" + (tuned ? "; settings tuned on a validation part of the training rows" : "");

    /// <summary>Side by side: data, features, algorithm, settings, validation and every metric.</summary>
    public static List<RunDifference> Compare(ExperimentRun a, ExperimentRun b)
    {
        static string N(double? v) => v is { } x && !double.IsNaN(x) ? x.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) : "—";
        var rows = new List<RunDifference>
        {
            new("Data fingerprint", a.DatasetFingerprint.Length > 0 ? a.DatasetFingerprint : "not recorded", b.DatasetFingerprint.Length > 0 ? b.DatasetFingerprint : "not recorded"),
            new("Rows used", $"{a.DatasetRows:N0}{(a.DatasetSampled ? " (sample)" : "")}", $"{b.DatasetRows:N0}{(b.DatasetSampled ? " (sample)" : "")}"),
            new("Algorithm", Algorithms.Label(a.Algorithm), Algorithms.Label(b.Algorithm)),
            new("Features", string.Join(", ", a.Features.Order()), string.Join(", ", b.Features.Order())),
            new("Validation", a.Validation.Length > 0 ? a.Validation : Validation(a.TestShare, a.Seed, false), b.Validation.Length > 0 ? b.Validation : Validation(b.TestShare, b.Seed, false)),
        };
        foreach (var k in a.Parameters.Keys.Union(b.Parameters.Keys).Order())
            rows.Add(new($"Setting: {k}", a.Parameters.GetValueOrDefault(k, "—"), b.Parameters.GetValueOrDefault(k, "—")));
        if (a.Parameters.Count == 0 || b.Parameters.Count == 0) rows.Add(new("Settings", a.Settings, b.Settings));
        rows.Add(new($"{a.Summary.ScoreName} (test)", N(a.Summary.Score), N(b.Summary.Score)));
        foreach (var (name, x, y) in new[] { ("R²", a.Summary.R2, b.Summary.R2), ("MAE", a.Summary.Mae, b.Summary.Mae), ("RMSE", a.Summary.Rmse, b.Summary.Rmse),
                     ("Accuracy", a.Summary.Accuracy, b.Summary.Accuracy), ("AUC", a.Summary.Auc, b.Summary.Auc), ("Macro F1", a.Summary.MacroF1, b.Summary.MacroF1) })
            if (x is not null || y is not null) rows.Add(new(name, N(x), N(y)));
        rows.Add(new("Training rows / test rows", $"{a.Summary.TrainRows:N0} / {a.Summary.TestRows:N0}", $"{b.Summary.TrainRows:N0} / {b.Summary.TestRows:N0}"));
        return rows;
    }

    /// <summary>One experiment run per AutoML candidate. Number, By and Batch are set by whoever stores them.</summary>
    public static List<ExperimentRun> FromAutoMl(Frame f, AutoMlSpec spec, IEnumerable<AutoMlCandidate> candidates)
    {
        var fingerprint = f.Fingerprint();
        return candidates.Select(c => FromCandidate(f, spec, c, fingerprint)).ToList();
    }

    private static ExperimentRun FromCandidate(Frame f, AutoMlSpec spec, AutoMlCandidate c, string fingerprint)
    {
        var run = new ExperimentRun
        {
            Parameters = c.Parameters?.ToDictionary() ?? [], Validation = Validation(spec.TestShare, spec.Seed, spec.Tune && c.Algorithm != Algorithms.Linear),
            DatasetFingerprint = fingerprint, DatasetSourceRows = f.SourceRows,
            Features = spec.Features.ToList(), TestShare = spec.TestShare, Seed = spec.Seed, Lambda = c.Result.Model.Lambda,
            DatasetRows = f.Rows, DatasetSampled = f.Sampled, Model = c.Result.Model, Summary = Summarise(c.Result),
            Algorithm = c.Algorithm, Scoring = c.Model, Settings = c.Settings, Seconds = Math.Round(c.Seconds, 2),
            Importance = c.Importance.ToList(), Shap = c.Shap?.ToList() ?? [], Dependence = c.Dependence.ToList(),
        };
        if (f.Sampled) run.Summary.Notes.Insert(0, $"Trained on a reservoir sample of {f.Rows:N0} of {f.SourceRows:N0} rows.");
        return run;
    }
}
