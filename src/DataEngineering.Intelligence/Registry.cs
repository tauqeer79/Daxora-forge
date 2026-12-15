using System.Text.Json;
using System.Text.Json.Serialization;

namespace DataEngineering.Intelligence;

public sealed class DatasetRef
{
    public Guid ConnectionId { get; set; }
    public string ConnectionName { get; set; } = "";
    public string ObjectPath { get; set; } = "";
    public override string ToString() => $"{ConnectionName} · {ObjectPath}";
}

/// <summary>A question asked of one dataset: predict Target. Each run tries a feature set and settings; runs are compared on the same score.</summary>
public sealed class Experiment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public DatasetRef Dataset { get; set; } = new();
    public string Target { get; set; } = "";
    public ModelTask Task { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<ExperimentRun> Runs { get; set; } = [];
}

public enum ModelStage { Staging, Production, Archived }

/// <summary>A versioned model in the registry. Versions are immutable; only the stage changes.</summary>
public sealed class RegisteredModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public int Version { get; set; }
    public ModelStage Stage { get; set; } = ModelStage.Staging;
    public Guid ExperimentId { get; set; }
    public Guid RunId { get; set; }
    public int RunNumber { get; set; }
    public DatasetRef TrainedOn { get; set; } = new();
    public ModelTask Task { get; set; }
    public string Target { get; set; } = "";
    public RunSummary Summary { get; set; } = new();
    public LinearModel Model { get; set; } = new();
    public string Algorithm { get; set; } = Algorithms.Linear;
    /// <summary>Portable model with its training baseline (drift monitoring); scored by pipeline Score steps.</summary>
    public DataEngineering.Domain.ScoringModel? Scoring { get; set; }
    public List<ImportanceItem> Importance { get; set; } = [];
    /// <summary>Mean |SHAP value| per column over test rows (in units of the prediction).</summary>
    public List<ImportanceItem> Shap { get; set; } = [];
    public List<DependenceCurve> Dependence { get; set; } = [];
    /// <summary>Pipeline expression for regression and binary models; null for multi-class.</summary>
    public string? ScoringExpression { get; set; }
    public string RegisteredBy { get; set; } = "";
    public DateTimeOffset RegisteredAt { get; set; } = DateTimeOffset.UtcNow;
    public string StageChangedBy { get; set; } = "";
    public DateTimeOffset? StageChangedAt { get; set; }
    /// <summary>Set when this version was made by automatic retraining: what it was compared with and why it was or wasn't promoted.</summary>
    public string RetrainNote { get; set; } = "";
    /// <summary>Monitoring status when the scheduler last looked (Stable, Shift, Drift); a drift alert goes out when it turns to Drift.</summary>
    public string WatchStatus { get; set; } = "";
    public string WatchSummary { get; set; } = "";
    public DateTimeOffset? WatchAt { get; set; }
    /// <summary>A Staging version scored alongside Production on every serving request (shadow): logged, never returned.</summary>
    public bool Shadow { get; set; }
}

/// <summary>A bearer key for the model serving API, valid for one model name. Only its hash is stored.</summary>
public sealed class ServingKey
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ModelName { get; set; } = "";
    public string Name { get; set; } = "";
    public string KeyHash { get; set; } = "";
    public string Hint { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastUsedAt { get; set; }
    public long Requests { get; set; }
    public long Rows { get; set; }
    public bool Revoked { get; set; }
}

/// <summary>One served row scored by Production and by the shadow version (headline numbers and top classes only, no inputs).</summary>
public sealed class ShadowRecord
{
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string ModelName { get; set; } = "";
    public int ChampionVersion { get; set; }
    public int ChallengerVersion { get; set; }
    public double Champion { get; set; }
    public double Challenger { get; set; }
    public string? ChampionClass { get; set; }
    public string? ChallengerClass { get; set; }
}

public sealed class IntelligenceOptions
{
    public string DataPath { get; set; } = "App_Data";
    public int MaxRows { get; set; } = 100_000;
    public long MaxReadRows { get; set; } = 5_000_000;
    /// <summary>Interpreter for the optional Python AutoML engine (DATAFORGE_PYTHON, else python3 / python).</summary>
    public string PythonPath { get; set; } = PythonEngine.DefaultPath;
    /// <summary>Train on a Runtime agent that can train when one is online, instead of on this web server.</summary>
    public bool TrainOnAgents { get; set; } = true;
    /// <summary>Rows an agent samples for training (it has the memory and CPU to itself, so it can take more than the web server).</summary>
    public int AgentMaxRows { get; set; } = 1_000_000;
    /// <summary>Rows tree models are grown on when training on an agent (50,000 on the web server).</summary>
    public int AgentTreeRows { get; set; } = 200_000;
}

/// <summary>Data IQ's own store (dataiq/*.json), separate from the ETL metadata.</summary>
public sealed class IqStore(IntelligenceOptions options)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string Dir => DataEngineering.Application.TenantContext.Current == DataEngineering.Application.TenantContext.Default
        ? Path.Combine(options.DataPath, "dataiq") : Path.Combine(options.DataPath, "tenants", DataEngineering.Application.TenantContext.Current, "dataiq");

    private async Task<List<T>> LoadAsync<T>(string file, CancellationToken ct)
    {
        var path = Path.Combine(Dir, file);
        if (!File.Exists(path)) return [];
        await using var s = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<T>>(s, Json, ct) ?? [];
    }

    private async Task SaveAllAsync<T>(string file, List<T> items, CancellationToken ct)
    {
        Directory.CreateDirectory(Dir);
        var path = Path.Combine(Dir, file);
        var tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, JsonSerializer.SerializeToUtf8Bytes(items, Json), ct);
        File.Move(tmp, path, overwrite: true);
    }

    public async Task<List<Experiment>> ExperimentsAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { return await LoadAsync<Experiment>("experiments.json", ct); } finally { _lock.Release(); }
    }

    public async Task<List<RegisteredModel>> ModelsAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { return await LoadAsync<RegisteredModel>("models.json", ct); } finally { _lock.Release(); }
    }

    public async Task<T> UpdateExperimentsAsync<T>(Func<List<Experiment>, T> change, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { var all = await LoadAsync<Experiment>("experiments.json", ct); var r = change(all); await SaveAllAsync("experiments.json", all, ct); return r; }
        finally { _lock.Release(); }
    }

    public async Task<T> UpdateModelsAsync<T>(Func<List<RegisteredModel>, T> change, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { var all = await LoadAsync<RegisteredModel>("models.json", ct); var r = change(all); await SaveAllAsync("models.json", all, ct); return r; }
        finally { _lock.Release(); }
    }

    public async Task<List<RetrainPolicy>> PoliciesAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { return await LoadAsync<RetrainPolicy>("retrain.json", ct); } finally { _lock.Release(); }
    }

    public async Task<T> UpdatePoliciesAsync<T>(Func<List<RetrainPolicy>, T> change, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { var all = await LoadAsync<RetrainPolicy>("retrain.json", ct); var r = change(all); await SaveAllAsync("retrain.json", all, ct); return r; }
        finally { _lock.Release(); }
    }

    public async Task<List<ServingKey>> ServingKeysAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { return await LoadAsync<ServingKey>("serving-keys.json", ct); } finally { _lock.Release(); }
    }

    public async Task<T> UpdateServingKeysAsync<T>(Func<List<ServingKey>, T> change, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { var all = await LoadAsync<ServingKey>("serving-keys.json", ct); var r = change(all); await SaveAllAsync("serving-keys.json", all, ct); return r; }
        finally { _lock.Release(); }
    }

    public async Task<List<ShadowRecord>> ShadowAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { return await LoadAsync<ShadowRecord>("shadow.json", ct); } finally { _lock.Release(); }
    }

    /// <summary>Appends shadow records, keeping the newest <paramref name="keep"/> per model name.</summary>
    public async Task AppendShadowAsync(IReadOnlyList<ShadowRecord> records, int keep, CancellationToken ct = default)
    {
        if (records.Count == 0) return;
        await _lock.WaitAsync(ct);
        try
        {
            var all = await LoadAsync<ShadowRecord>("shadow.json", ct);
            all.AddRange(records);
            all = all.GroupBy(r => r.ModelName, StringComparer.OrdinalIgnoreCase).SelectMany(g => g.OrderByDescending(r => r.At).Take(keep)).ToList();
            await SaveAllAsync("shadow.json", all, ct);
        }
        finally { _lock.Release(); }
    }

    public async Task<List<TrainingJob>> JobsAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { return await LoadAsync<TrainingJob>("jobs.json", ct); } finally { _lock.Release(); }
    }

    /// <summary>Keeps the newest 200 jobs.</summary>
    public async Task<T> UpdateJobsAsync<T>(Func<List<TrainingJob>, T> change, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            var all = await LoadAsync<TrainingJob>("jobs.json", ct);
            var r = change(all);
            if (all.Count > 200) all = all.OrderByDescending(j => j.QueuedAt).Take(200).ToList();
            await SaveAllAsync("jobs.json", all, ct);
            return r;
        }
        finally { _lock.Release(); }
    }
}
