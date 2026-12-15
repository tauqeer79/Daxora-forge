using System.Text.Json;
using System.Text.Json.Serialization;
using DataEngineering.Domain;
using DataEngineering.Domain.Agents;

namespace DataEngineering.Intelligence;

// Wire contract for training on a Runtime agent. As with pipeline runs, the agent always calls out: it leases a training
// job, reads the dataset through its own connectors, trains, and sends back the finished runs. The web server only
// stores the results and decides what happens next (registering, comparing, promoting).

/// <summary>
/// One training job for an agent. <paramref name="Champion"/> is set for a retrain: the version in use, to be measured on the same
/// new test rows as the challenger.
/// </summary>
public sealed record TrainingLease(Guid JobId, string Title, LeaseConnection Dataset, string ObjectPath, string Target, ModelTask Task, AutoMlSpec Spec,
    int MaxRows, long MaxReadRows, int LeaseSeconds, ScoringModel? Champion = null);

public sealed record TrainingProgress(string Step);

public sealed record TrainingAck(bool LeaseLost);

/// <summary>What the agent sends back: the runs (as stored in the experiment), the data it trained on, and the champion's score.</summary>
public sealed record TrainingOutcome(bool Ok, string Error, List<ExperimentRun> Runs, int DatasetRows, long SourceRows, bool Sampled, double? ChampionScore);

public static class TrainingApi
{
    /// <summary>Capability an agent announces in its heartbeat when it can train models.</summary>
    public const string Capability = AgentApi.TrainingCapability;
    public const string Lease = "/api/agent/training/lease";
    public static string Progress(Guid jobId) => $"/api/agent/training/{jobId}/progress";
    public static string Complete(Guid jobId) => $"/api/agent/training/{jobId}/complete";
    public static string File(Guid jobId, string token) => $"/api/agent/training/{jobId}/files/{token}";

    /// <summary>Model scores can be NaN (e.g. AUC with one class in the test rows), which plain JSON cannot carry.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };
}

public static class RemoteTraining
{
    /// <summary>Why AutoML cannot run on this frame and machine, or null. Sets <paramref name="python"/> when a Python algorithm is chosen.</summary>
    public static string? Check(Frame f, AutoMlSpec spec, string pythonPath, out PythonEngine? python)
    {
        python = null;
        var missing = spec.Features.Where(c => !f.Has(c)).ToList();
        if (missing.Count > 0) return $"Column(s) not in the dataset: {string.Join(", ", missing)}.";
        if (!spec.Algorithms.Any(Algorithms.IsPython)) return null;
        python = new PythonEngine(pythonPath);
        var status = python.Probe();
        if (!status.Available) return status.Message;
        var absent = spec.Algorithms.Where(a => Algorithms.IsPython(a) && !status.Usable.Contains(a)).ToList();
        return absent.Count > 0 ? $"{string.Join(", ", absent.Select(Algorithms.Label))} not installed on {Environment.MachineName}. Install with: {status.Missing}" : null;
    }

    /// <summary>Runs a leased job on frame <paramref name="f"/> (on the agent).</summary>
    public static TrainingOutcome Train(Frame f, TrainingLease lease, string pythonPath)
    {
        if (!f.Has(lease.Target)) return Failed($"The target column '{lease.Target}' is no longer in {lease.ObjectPath}.", f);
        if (Check(f, lease.Spec, pythonPath, out var python) is { } problem) return Failed(problem, f);
        var candidates = AutoMl.Run(f, lease.Target, lease.Task, lease.Spec, python);
        var runs = TrainingRuns.FromAutoMl(f, lease.Spec, candidates);
        double? champion = lease.Champion is null ? null : AutoMl.ScoreOn(f, lease.Champion, lease.Target, lease.Task, lease.Spec.TestShare, lease.Spec.Seed);
        return new(true, "", runs, f.Rows, f.SourceRows, f.Sampled, champion);
    }

    private static TrainingOutcome Failed(string error, Frame f) => new(false, error, [], f.Rows, f.SourceRows, f.Sampled, null);
}
