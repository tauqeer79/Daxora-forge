using System.Threading.Channels;
using DataEngineering.Application;
using DataEngineering.Application.Operations;
using DataEngineering.Domain;
using DataEngineering.Domain.Scheduling;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Intelligence;

/// <summary>When a model retrains: on its timetable, on its timetable only if its data has drifted, or as soon as drift is found.</summary>
public enum RetrainWhen { Schedule, ScheduleIfDrift, OnDrift }

public enum TrainingJobKind { AutoMl, Retrain }

public enum TrainingJobStatus { Queued, Running, Succeeded, Failed }

/// <summary>Automatic retraining of one registered model name.</summary>
public sealed class RetrainPolicy
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ModelName { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public RetrainWhen When { get; set; } = RetrainWhen.Schedule;
    /// <summary>Weekly, Sunday 02:00 by default. Not used with OnDrift.</summary>
    public string Cron { get; set; } = "0 2 * * 0";
    public string TimeZone { get; set; } = "Asia/Dubai";
    /// <summary>Promote the new version to Production when it scores at least as well as the current one (plus MinGain) on the same new test rows.</summary>
    public bool AutoPromote { get; set; } = true;
    public double MinGain { get; set; }
    public DateTimeOffset? NextRunAt { get; set; }
    public DateTimeOffset? LastRunAt { get; set; }
    public string LastOutcome { get; set; } = "";
    /// <summary>Retraining runs with this person's permissions (the last one to save the policy).</summary>
    public Guid OwnerId { get; set; }
    public string OwnerName { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Training that runs in the background queue instead of on the page: an AutoML comparison, or a retrain.</summary>
public sealed class TrainingJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public TrainingJobKind Kind { get; set; }
    public TrainingJobStatus Status { get; set; } = TrainingJobStatus.Queued;
    public string Title { get; set; } = "";
    public Guid ExperimentId { get; set; }
    public string ModelName { get; set; } = "";
    public string Trigger { get; set; } = "Manual";
    public Guid RequestedById { get; set; }
    public string RequestedBy { get; set; } = "";
    public DateTimeOffset QueuedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string Outcome { get; set; } = "";
    /// <summary>AutoML settings (Kind = AutoMl).</summary>
    public List<string> Features { get; set; } = [];
    public List<string> Algorithms { get; set; } = [];
    public double TestShare { get; set; } = 0.2;
    public int Seed { get; set; } = 42;
    public bool Tune { get; set; }
    /// <summary>Experiment runs this job added.</summary>
    public List<Guid> RunIds { get; set; } = [];
    /// <summary>Registered version a retrain created.</summary>
    public Guid? NewModelId { get; set; }
    /// <summary>Process that queued it: a job left Queued or Running by an earlier process was interrupted by a restart.</summary>
    public Guid ProcessId { get; set; }
    /// <summary>Left for a Runtime agent that can train, instead of this web server (see <see cref="TrainingGateway"/>).</summary>
    public bool OnAgent { get; set; }
    public Guid? AgentId { get; set; }
    public string AgentName { get; set; } = "";
    /// <summary>The agent renews this while it trains; a job past it was lost with its agent.</summary>
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    /// <summary>Retrain on an agent: the version measured against the new one.</summary>
    public Guid? ChampionId { get; set; }
    public bool IsFinished => Status is TrainingJobStatus.Succeeded or TrainingJobStatus.Failed;
}

/// <summary>Jobs waiting for the training worker in this web server process, one at a time, in order.</summary>
public sealed class TrainingQueue
{
    public static readonly Guid ProcessId = Guid.NewGuid();
    private readonly Channel<(string Tenant, Guid JobId)> _jobs = Channel.CreateUnbounded<(string, Guid)>();
    public void Add(string tenant, Guid jobId) => _jobs.Writer.TryWrite((tenant, jobId));
    public IAsyncEnumerable<(string Tenant, Guid JobId)> ReadAllAsync(CancellationToken ct) => _jobs.Reader.ReadAllAsync(ct);
    /// <summary>When each tenant's models were last checked for drift.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> LastWatch { get; } = new();
}

/// <summary>Runs training jobs in the background, so training never holds up a page or the person who started it.</summary>
public sealed class TrainingWorker(IServiceScopeFactory scopes, TrainingQueue queue, ILogger<TrainingWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (tenant, jobId) in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                using (TenantContext.Use(tenant))
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<ModelOpsService>().ExecuteAsync(jobId, stoppingToken);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Training job {Job} failed", jobId);
            }
        }
    }
}

/// <summary>
/// Model operations: background training, automatic retraining with a fair comparison against the version in use, and
/// drift watching (an email when a model's data turns to drift, and items in Needs attention).
/// </summary>
public sealed class ModelOpsService(DataIqService iq, IqStore store, FrameCache cache, TrainingQueue queue, AccessGuard guard, AuditWriter audit,
    RunAlerts alerts, IUserRepository users, IAgentRepository agents, IntelligenceOptions options, ILogger<ModelOpsService> log) : IScheduledTask, IAttentionSource, IRecommendationSource
{
    /// <summary>How often the scheduler re-checks every model's monitoring status.</summary>
    public static readonly TimeSpan WatchInterval = TimeSpan.FromMinutes(10);

    /// <summary>A job left for the agents trains on this web server instead when no agent that can train has been online for this long.</summary>
    public static readonly TimeSpan AgentWait = TimeSpan.FromMinutes(2);

    /// <summary>Whether a Runtime agent that can train is online now (and training on agents is allowed).</summary>
    public async Task<bool> AgentCanTrainAsync(CancellationToken ct = default) =>
        options.TrainOnAgents && (await agents.ListAsync(ct)).Any(a => a.IsOnline && a.CanTrain);

    // ------------------------------------------------------------------ jobs

    public async Task<TrainingJob> QueueAutoMlAsync(Guid experimentId, AutoMlSpec spec, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var e = (await store.ExperimentsAsync(ct)).FirstOrDefault(x => x.Id == experimentId) ?? throw new NotFoundException("The experiment no longer exists.");
        if (spec.Features.Count == 0) throw new ValidationException("Choose at least one feature column.");
        if (spec.Algorithms.Count == 0) throw new ValidationException("Choose at least one algorithm.");
        var job = new TrainingJob
        {
            Kind = TrainingJobKind.AutoMl, Title = $"AutoML on {e.Name}", ExperimentId = e.Id, RequestedById = user.Id, RequestedBy = user.UserName,
            Features = spec.Features.ToList(), Algorithms = spec.Algorithms.ToList(), TestShare = spec.TestShare, Seed = spec.Seed, Tune = spec.Tune,
        };
        await EnqueueAsync(job, ct);
        return job;
    }

    public async Task<TrainingJob> RetrainNowAsync(string modelName, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        return await QueueRetrainAsync(modelName, "Manual", user.Id, user.UserName, ct)
            ?? throw new ValidationException($"'{modelName}' is already being retrained.");
    }

    /// <summary>Jobs, newest first; optionally for one experiment or one model name.</summary>
    public async Task<IReadOnlyList<TrainingJob>> JobsAsync(Guid? experimentId = null, string? modelName = null, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return (await store.JobsAsync(ct))
            .Where(j => (experimentId is null || j.ExperimentId == experimentId) && (modelName is null || string.Equals(j.ModelName, modelName, StringComparison.OrdinalIgnoreCase)))
            .Select(Interrupted).OrderByDescending(j => j.QueuedAt).ToList();
    }

    public async Task<TrainingJob?> JobAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return (await store.JobsAsync(ct)).Where(j => j.Id == id).Select(Interrupted).FirstOrDefault();
    }

    /// <summary>A job a previous server process left unfinished will never finish: show it as failed.</summary>
    private static TrainingJob Interrupted(TrainingJob j)
    {
        if (!j.IsFinished && !j.OnAgent && j.ProcessId != TrainingQueue.ProcessId)
        {
            j.Status = TrainingJobStatus.Failed;
            j.Outcome = "Stopped: the server restarted before this job finished. Start it again.";
        }
        return j;
    }

    private async Task EnqueueAsync(TrainingJob job, CancellationToken ct)
    {
        job.ProcessId = TrainingQueue.ProcessId;
        job.OnAgent = await AgentCanTrainAsync(ct);
        await store.UpdateJobsAsync(all => { all.Add(job); return 0; }, ct);
        if (!job.OnAgent) queue.Add(TenantContext.Current, job.Id);
    }

    private async Task<TrainingJob?> QueueRetrainAsync(string modelName, string trigger, Guid userId, string userName, CancellationToken ct)
    {
        var name = modelName.Trim();
        var models = (await store.ModelsAsync(ct)).Where(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (models.Count == 0) throw new NotFoundException($"No model is registered as '{name}'.");
        if ((await store.JobsAsync(ct)).Select(Interrupted).Any(j => j.Kind == TrainingJobKind.Retrain && !j.IsFinished && string.Equals(j.ModelName, name, StringComparison.OrdinalIgnoreCase)))
            return null;
        var job = new TrainingJob { Kind = TrainingJobKind.Retrain, Title = $"Retrain {models[0].Name}", ModelName = models[0].Name, Trigger = trigger, RequestedById = userId, RequestedBy = userName };
        await EnqueueAsync(job, ct);
        return job;
    }

    /// <summary>Runs one job on this web server (called by the training worker), as the person who queued it.</summary>
    public async Task ExecuteAsync(Guid jobId, CancellationToken ct)
    {
        var job = await store.UpdateJobsAsync(all =>
        {
            var j = all.FirstOrDefault(x => x.Id == jobId);
            if (j is null || j.Status != TrainingJobStatus.Queued || j.OnAgent) return null;
            j.Status = TrainingJobStatus.Running; j.StartedAt = DateTimeOffset.UtcNow;
            return j;
        }, ct);
        if (job is null) return;
        string outcome; var ok = true; List<Guid> runIds = []; Guid? newModel = null;
        try
        {
            using (ActingUser.Use(await RequesterAsync(job, ct), maskSensitive: false))
            {
                if (job.Kind == TrainingJobKind.AutoMl)
                {
                    var runs = await iq.AutoMlAsync(job.ExperimentId, new AutoMlSpec(job.Features, job.Algorithms, job.TestShare, job.Seed, job.Tune), ct);
                    runIds = runs.Select(r => r.Id).ToList();
                    outcome = Best(runs);
                }
                else
                {
                    var (plan, skipped) = await PlanRetrainAsync(job, null, ct);
                    if (plan is null) outcome = skipped!;
                    else
                    {
                        var e = plan.Experiment;
                        // Fresh rows from the source, not the copy cached for browsing.
                        cache.Forget(e.Dataset.ConnectionId, e.Dataset.ObjectPath);
                        var runs = await iq.AutoMlAsync(e.Id, plan.Spec, ct);
                        var frame = await iq.LoadAsync(e.Dataset.ConnectionId, e.Dataset.ObjectPath, ct);
                        var championScore = AutoMl.ScoreOn(frame, DataIqService.Portable(plan.Champion), e.Target, e.Task, plan.Spec.TestShare, plan.Spec.Seed);
                        (outcome, runIds, newModel) = await ConcludeRetrainAsync(job, plan, runs, championScore, ct);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is AppException or ArgumentException or InvalidOperationException or IOException)
        {
            ok = false; outcome = ex.Message;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ok = false; outcome = $"Training failed: {ex.Message}";
            log.LogError(ex, "Training job {Job} failed", jobId);
        }
        await FinishJobAsync(job, ok, outcome, runIds, newModel, ct);
    }

    internal static string Best(IReadOnlyList<ExperimentRun> runs)
    {
        var best = runs.MaxBy(r => double.IsNaN(r.Summary.Score) ? double.MinValue : r.Summary.Score)!;
        return $"Trained {runs.Count} model(s). Best: {Algorithms.Label(best.Algorithm)} with {best.Summary.ScoreName} {best.Summary.Score:0.###} (run {best.Number}).";
    }

    /// <summary>
    /// The person who queued the job, to act as (their permissions apply); refuses when their account is gone. The caller calls
    /// ActingUser.Use itself: the acting user is async-local, so setting it inside an async helper would not reach the caller.
    /// </summary>
    internal async Task<Guid> RequesterAsync(TrainingJob job, CancellationToken ct)
    {
        var user = await users.GetAsync(job.RequestedById, ct);
        if (user is null || user.IsDisabled) throw new AccessDeniedException($"{job.RequestedBy}'s account is disabled or deleted, so the job cannot run as them.");
        return user.Id;
    }

    /// <summary>Records how a job ended (wherever it ran): the job, the retrain policy, an email when retraining failed, and the audit log.</summary>
    internal async Task FinishJobAsync(TrainingJob job, bool ok, string outcome, List<Guid> runIds, Guid? newModel, CancellationToken ct)
    {
        await store.UpdateJobsAsync(all =>
        {
            if (all.FirstOrDefault(x => x.Id == job.Id) is not { } j) return 0;
            j.Status = ok ? TrainingJobStatus.Succeeded : TrainingJobStatus.Failed; j.EndedAt = DateTimeOffset.UtcNow; j.Outcome = outcome;
            j.RunIds = runIds; j.NewModelId = newModel; j.LeaseExpiresAt = null;
            return 0;
        }, ct);
        if (job.Kind == TrainingJobKind.Retrain)
        {
            await store.UpdatePoliciesAsync(all =>
            {
                if (all.FirstOrDefault(p => string.Equals(p.ModelName, job.ModelName, StringComparison.OrdinalIgnoreCase)) is { } p) { p.LastRunAt = DateTimeOffset.UtcNow; p.LastOutcome = (ok ? "" : "Failed: ") + outcome; }
                return 0;
            }, ct);
            if (!ok) await alerts.ModelAsync($"Retraining failed: {job.ModelName}", $"Model: {job.ModelName}\nStarted by: {job.Trigger} ({job.RequestedBy})\n\n{outcome}", job.ModelName, ct);
        }
        await audit.WriteAsync(job.RequestedBy, job.Kind == TrainingJobKind.AutoMl ? "dataiq.automl-job" : "dataiq.retrain", job.Kind == TrainingJobKind.AutoMl ? job.Title : job.ModelName,
            $"{job.Trigger}{(job.AgentName.Length > 0 ? $" on agent {job.AgentName}" : "")}: {outcome}", ok, ct);
    }

    /// <summary>What a retrain trains and what it is measured against.</summary>
    internal sealed record RetrainPlan(RegisteredModel Champion, RetrainPolicy? Policy, Experiment Experiment, AutoMlSpec Spec);

    /// <summary>
    /// The version in use (Production, else the newest not archived) and how it was trained: the same algorithm, features, test
    /// share and seed. Returns a reason instead when a scheduled retrain is skipped because the data has not shifted.
    /// </summary>
    /// <param name="championId">The version already chosen when the job started (a retrain finishing on an agent).</param>
    internal async Task<(RetrainPlan? Plan, string? Skipped)> PlanRetrainAsync(TrainingJob job, Guid? championId, CancellationToken ct)
    {
        var versions = (await store.ModelsAsync(ct)).Where(m => string.Equals(m.Name, job.ModelName, StringComparison.OrdinalIgnoreCase)).ToList();
        var champion = (championId is { } id ? versions.FirstOrDefault(m => m.Id == id) : null)
            ?? versions.FirstOrDefault(m => m.Stage == ModelStage.Production)
            ?? versions.Where(m => m.Stage != ModelStage.Archived).MaxBy(m => m.Version)
            ?? throw new ValidationException($"'{job.ModelName}' has no version in Production or Staging to retrain.");
        var policy = (await store.PoliciesAsync(ct)).FirstOrDefault(p => string.Equals(p.ModelName, champion.Name, StringComparison.OrdinalIgnoreCase));
        if (championId is null && job.Trigger == "Schedule" && policy?.When == RetrainWhen.ScheduleIfDrift)
        {
            var status = (await iq.MonitorCoreAsync(champion, ct)).Status;
            if (status is not ("Drift" or "Shift"))
                return (null, $"Skipped: v{champion.Version}'s data is {status.ToLowerInvariant()}, and this model only retrains when its data has shifted.");
        }
        var e = (await store.ExperimentsAsync(ct)).FirstOrDefault(x => x.Id == champion.ExperimentId)
            ?? throw new ValidationException($"The experiment that trained {champion.Name} v{champion.Version} was deleted, so it cannot be retrained the same way. Train a new version in Experiments.");
        var source = e.Runs.FirstOrDefault(r => r.Id == champion.RunId);
        var features = source?.Features ?? (champion.Scoring?.Features.Select(f => f.Input) ?? champion.Model.Features.Select(f => f.Input)).Distinct().ToList();
        return (new RetrainPlan(champion, policy, e, new AutoMlSpec(features, [champion.Algorithm], source?.TestShare ?? 0.2, source?.Seed ?? 42, Tune: true)), null);
    }

    /// <summary>
    /// Registers the retrained version and promotes it when the policy allows and it scored at least as well as the version in use
    /// on the same new test rows (plus the policy's minimum improvement).
    /// </summary>
    internal async Task<(string Outcome, List<Guid> Runs, Guid? Model)> ConcludeRetrainAsync(TrainingJob job, RetrainPlan plan, IReadOnlyList<ExperimentRun> runs, double? championScore, CancellationToken ct)
    {
        var (champion, policy, e) = (plan.Champion, plan.Policy, plan.Experiment);
        var challenger = runs[0];
        var score = challenger.Summary.Score;
        var name = challenger.Summary.ScoreName;
        var minGain = policy?.MinGain ?? 0;
        var better = championScore is { } cs && !double.IsNaN(score) && score >= cs + minGain;
        var comparison = championScore is { } c
            ? $"{name} {score:0.###} against {c:0.###} for v{champion.Version} on the same {challenger.Summary.TestRows:N0} new test rows"
            : $"{name} {score:0.###}; v{champion.Version} could not be measured on the new data (a column it needs is missing or the classes changed)";

        var registered = await iq.RegisterAsync(e.Id, challenger.Id, champion.Name, ct);
        string decision;
        if (policy?.AutoPromote != true) decision = "Kept in Staging: automatic promotion is off.";
        else if (!better) decision = championScore is null ? "Kept in Staging for review: the versions could not be compared." : $"Kept in Staging: it is not better than v{champion.Version}" + (minGain > 0 ? $" by at least {minGain:0.###}." : ".");
        else
        {
            try { await iq.SetStageAsync(registered.Id, ModelStage.Production, ct); decision = $"Promoted to Production; v{champion.Version} is archived if it was in Production."; }
            catch (AccessDeniedException) { decision = $"Kept in Staging: {job.RequestedBy} does not have the Deploy permission needed to promote it."; }
        }
        var note = $"Retrained ({job.Trigger.ToLowerInvariant()}) from v{champion.Version}: {comparison}. {decision}";
        await store.UpdateModelsAsync(all => { if (all.FirstOrDefault(m => m.Id == registered.Id) is { } m) m.RetrainNote = note; return 0; }, ct);
        await alerts.ModelAsync($"{champion.Name} v{registered.Version}: " + (decision.StartsWith("Promoted") ? "retrained and promoted" : "retrained, waiting for review"),
            $"Model: {champion.Name}\nNew version: v{registered.Version} ({Algorithms.Label(challenger.Algorithm)})\n\n{note}\n\nPipelines keep the model version they were given. Move them to the new version on the model's Versions & pipelines tab.",
            champion.Name, ct);
        return ($"v{registered.Version}: {comparison}. {decision}", runs.Select(r => r.Id).ToList(), registered.Id);
    }

    // ------------------------------------------------------------------ policies

    public async Task<RetrainPolicy?> PolicyAsync(string modelName, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return (await store.PoliciesAsync(ct)).FirstOrDefault(p => string.Equals(p.ModelName, modelName, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<RetrainPolicy> SavePolicyAsync(RetrainPolicy input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var name = input.ModelName.Trim();
        if (!(await store.ModelsAsync(ct)).Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase))) throw new NotFoundException($"No model is registered as '{name}'.");
        if (input.AutoPromote && input.Enabled && !RolePermissions.Has(user.Role, Permission.DeployPipelines))
            throw new ValidationException("Automatic promotion puts versions into Production, which needs the Deploy permission. Turn it off, or ask someone who can deploy to save this.");
        if (input.MinGain is < 0 or > 1) throw new ValidationException("The minimum improvement must be between 0 and 1.");
        DateTimeOffset? next = null;
        if (input.When != RetrainWhen.OnDrift)
        {
            Cron cron;
            try { cron = Cron.Parse(input.Cron.Trim()); }
            catch (FormatException ex) { throw new ValidationException($"The timetable is not valid: {ex.Message}"); }
            next = cron.Next(DateTimeOffset.UtcNow, ScheduleAppService.Zone(input.TimeZone));
        }
        var saved = await store.UpdatePoliciesAsync(all =>
        {
            var p = all.FirstOrDefault(x => string.Equals(x.ModelName, name, StringComparison.OrdinalIgnoreCase));
            if (p is null) { p = new RetrainPolicy { ModelName = name }; all.Add(p); }
            p.Enabled = input.Enabled; p.When = input.When; p.Cron = input.Cron.Trim(); p.TimeZone = input.TimeZone; p.AutoPromote = input.AutoPromote; p.MinGain = input.MinGain;
            p.NextRunAt = input.Enabled ? next : null; p.OwnerId = user.Id; p.OwnerName = user.UserName; p.UpdatedAt = DateTimeOffset.UtcNow;
            return p;
        }, ct);
        await audit.WriteAsync(user.UserName, "dataiq.retrain-policy", name,
            $"{(saved.Enabled ? "on" : "off")}, {saved.When}{(saved.When == RetrainWhen.OnDrift ? "" : $" {saved.Cron} {saved.TimeZone}")}, auto-promote {(saved.AutoPromote ? "on" : "off")}", ct: ct);
        return saved;
    }

    // ------------------------------------------------------------------ scheduler pass

    /// <summary>Queues retraining that is due, and every 10 minutes re-checks each model's monitoring status (drift email, retrain on drift).</summary>
    public async Task<int> TickAsync(DateTimeOffset now, CancellationToken ct)
    {
        var started = 0;
        try
        {
            await SweepAgentJobsAsync(now, ct);
            foreach (var p in (await store.PoliciesAsync(ct)).Where(p => p.Enabled && p.When != RetrainWhen.OnDrift && p.NextRunAt is { } at && at <= now))
            {
                DateTimeOffset? next = null;
                try { next = Cron.Parse(p.Cron).Next(now, ScheduleAppService.Zone(p.TimeZone)); } catch (Exception ex) when (ex is FormatException or ValidationException) { }
                await store.UpdatePoliciesAsync(all => { if (all.FirstOrDefault(x => x.Id == p.Id) is { } x) x.NextRunAt = next; return 0; }, ct);
                if (await QueueRetrainAsync(p.ModelName, "Schedule", p.OwnerId, p.OwnerName, ct) is not null) started++;
            }
            var key = TenantContext.Current;
            if (queue.LastWatch.TryGetValue(key, out var last) && now - last < WatchInterval) return started;
            queue.LastWatch[key] = now;
            started += await WatchAsync(now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Model operations pass failed");
        }
        return started;
    }

    /// <summary>
    /// Jobs whose agent stopped renewing its lease fail (the agent or its server went down); jobs left for agents train here
    /// instead when no agent that can train has been online for <see cref="AgentWait"/>.
    /// </summary>
    private async Task SweepAgentJobsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var jobs = await store.JobsAsync(ct);
        foreach (var j in jobs.Where(j => j.OnAgent && j.Status == TrainingJobStatus.Running && j.LeaseExpiresAt < now))
            await FinishJobAsync(j, false, $"Agent {j.AgentName} stopped responding while training. Start it again.", [], null, ct);
        var waiting = jobs.Where(j => j.OnAgent && j.Status == TrainingJobStatus.Queued && now - j.QueuedAt >= AgentWait).ToList();
        if (waiting.Count == 0 || await AgentCanTrainAsync(ct)) return;
        var ids = waiting.Select(j => j.Id).ToHashSet();
        await store.UpdateJobsAsync(all =>
        {
            foreach (var j in all.Where(j => ids.Contains(j.Id) && j.Status == TrainingJobStatus.Queued)) { j.OnAgent = false; j.ProcessId = TrainingQueue.ProcessId; }
            return 0;
        }, ct);
        foreach (var id in ids) queue.Add(TenantContext.Current, id);
    }

    private async Task<int> WatchAsync(DateTimeOffset now, CancellationToken ct)
    {
        var started = 0;
        var policies = await store.PoliciesAsync(ct);
        foreach (var m in (await store.ModelsAsync(ct)).Where(m => m.Stage != ModelStage.Archived && m.Scoring?.PredictionBaseline is not null))
        {
            var mon = await iq.MonitorCoreAsync(m, ct);
            if (mon.Runs.Count == 0) continue;
            var turnedDrift = mon.Status == "Drift" && m.WatchStatus != "Drift";
            await store.UpdateModelsAsync(all =>
            {
                if (all.FirstOrDefault(x => x.Id == m.Id) is { } x) { x.WatchStatus = mon.Status; x.WatchSummary = mon.Summary; x.WatchAt = now; }
                return 0;
            }, ct);
            if (!turnedDrift) continue;
            var policy = policies.FirstOrDefault(p => p.Enabled && string.Equals(p.ModelName, m.Name, StringComparison.OrdinalIgnoreCase));
            var retrain = m.Stage == ModelStage.Production && policy?.When == RetrainWhen.OnDrift
                && await QueueRetrainAsync(m.Name, "Drift", policy.OwnerId, policy.OwnerName, ct) is not null;
            if (retrain) started++;
            await alerts.ModelAsync($"Model drift: {m.Name} v{m.Version}",
                $"Model: {m.Name} v{m.Version} ({m.Stage})\nPredicts: {m.Target}\n\n{mon.Summary}\n\n" +
                (retrain ? "Retraining has started automatically; you will get another email with the result." : "Open the model's Monitor tab to see which columns changed, then retrain it or check the source."),
                m.Name, ct);
        }
        return started;
    }

    // ------------------------------------------------------------------ needs attention

    public async Task<IReadOnlyList<AttentionItem>> ItemsAsync(CancellationToken ct)
    {
        var items = new List<AttentionItem>();
        var models = await store.ModelsAsync(ct);
        foreach (var m in models.Where(m => m.Stage != ModelStage.Archived && m.WatchStatus == "Drift"))
            items.Add(new(AttentionLevel.Problem, "Model drift", $"{m.Name} v{m.Version}", m.WatchSummary, "/predictions", "Review", m.WatchAt));
        foreach (var m in models.Where(m => m.Stage == ModelStage.Staging && m.RetrainNote.Length > 0))
            if (!models.Any(x => x.Name == m.Name && x.Version > m.Version && x.Stage != ModelStage.Archived))
                items.Add(new(AttentionLevel.Waiting, "Model review", $"{m.Name} v{m.Version}", m.RetrainNote, "/predictions", "Review", m.RegisteredAt));
        var jobs = (await store.JobsAsync(ct)).Select(Interrupted).Where(j => j.Kind == TrainingJobKind.Retrain).OrderByDescending(j => j.QueuedAt).ToList();
        foreach (var j in jobs.GroupBy(j => j.ModelName, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).Where(j => j.Status == TrainingJobStatus.Failed))
            items.Add(new(AttentionLevel.Problem, "Retraining failed", j.ModelName, j.Outcome, "/predictions", "Open", j.EndedAt ?? j.QueuedAt));
        return items;
    }

    /// <summary>Serving keys unused this long are worth revoking.</summary>
    public static readonly TimeSpan UnusedKey = TimeSpan.FromDays(90);

    public async Task<IReadOnlyList<Recommendation>> RecommendationsAsync(CancellationToken ct)
    {
        var list = new List<Recommendation>();
        var policies = await store.PoliciesAsync(ct);
        foreach (var m in (await store.ModelsAsync(ct)).Where(m => m.Stage == ModelStage.Production && m.WatchStatus is "Drift" or "Shift"))
            if (!policies.Any(p => p.Enabled && string.Equals(p.ModelName, m.Name, StringComparison.OrdinalIgnoreCase) && p.When != RetrainWhen.Schedule))
                list.Add(new("Model", $"{m.Name}: retrain when its data drifts",
                    $"Monitoring shows {m.WatchStatus.ToLowerInvariant()} in the data it scores ({m.WatchSummary}) and no retraining policy reacts to drift. A retrained version replaces it only if it scores at least as well on the same new test rows.",
                    "/predictions", "Set up retraining"));
        var now = DateTimeOffset.UtcNow;
        foreach (var k in (await store.ServingKeysAsync(ct)).Where(k => !k.Revoked && now - (k.LastUsedAt ?? k.CreatedAt) > UnusedKey))
            list.Add(new("Security", $"{k.ModelName}: revoke the unused serving key '{k.Name}'",
                k.LastUsedAt is { } lu ? $"Last used {(now - lu).Days} days ago." : $"Never used since it was created {(now - k.CreatedAt).Days} days ago.", "/predictions", "Review keys"));
        return list;
    }
}
