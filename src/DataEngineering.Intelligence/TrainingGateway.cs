using DataEngineering.Application;
using DataEngineering.Connectors.Files;
using DataEngineering.Domain;
using DataEngineering.Domain.Agents;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Intelligence;

/// <summary>
/// Server side of training on Runtime agents. An agent that can train leases the oldest job left for agents, reads the dataset
/// through its own connectors (the connection secret travels in the lease, as for pipeline runs), trains, and sends back the
/// runs. Everything that changes state (storing runs, registering and promoting versions, emails) still happens here, as the
/// person who queued the job.
/// </summary>
public sealed class TrainingGateway(IqStore store, ModelOpsService ops, DataIqService iq, IConnectionRepository connections, ISecretProtector secrets,
    IFileStorage files, IntelligenceOptions options, AccessGuard guard, ILogger<TrainingGateway> log)
{
    /// <summary>The agent renews the lease while it trains (every 30 seconds).</summary>
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(3);

    public async Task<TrainingLease?> LeaseAsync(RuntimeAgent agent, CancellationToken ct = default)
    {
        if (!agent.CanTrain || !options.TrainOnAgents) return null;
        var now = DateTimeOffset.UtcNow;
        var job = await store.UpdateJobsAsync(all =>
        {
            var j = all.Where(x => x.OnAgent && x.Status == TrainingJobStatus.Queued).OrderBy(x => x.QueuedAt).FirstOrDefault();
            if (j is null) return null;
            j.Status = TrainingJobStatus.Running; j.StartedAt = now; j.AgentId = agent.Id; j.AgentName = agent.Name; j.LeaseExpiresAt = now + LeaseDuration;
            return j;
        }, ct);
        if (job is null) return null;
        try
        {
            using (ActingUser.Use(await ops.RequesterAsync(job, ct), maskSensitive: false))
            {
                await guard.RequireAsync(Permission.ManagePipelines, ct);
                await guard.RequireAsync(Permission.TestConnections, ct); // reading the dataset, as on the Data IQ pages
                Experiment e;
                AutoMlSpec spec;
                ScoringModel? champion = null;
                if (job.Kind == TrainingJobKind.AutoMl)
                {
                    e = (await store.ExperimentsAsync(ct)).FirstOrDefault(x => x.Id == job.ExperimentId) ?? throw new NotFoundException("The experiment no longer exists.");
                    spec = new AutoMlSpec(job.Features, job.Algorithms, job.TestShare, job.Seed, job.Tune);
                }
                else
                {
                    var (plan, skipped) = await ops.PlanRetrainAsync(job, null, ct);
                    if (plan is null)
                    {
                        await ops.FinishJobAsync(job, true, skipped!, [], null, ct);
                        return null;
                    }
                    (e, spec, champion) = (plan.Experiment, plan.Spec, DataIqService.Portable(plan.Champion));
                    await store.UpdateJobsAsync(all => { if (all.FirstOrDefault(x => x.Id == job.Id) is { } j) j.ChampionId = plan.Champion.Id; return 0; }, ct);
                }
                var c = await connections.GetAsync(e.Dataset.ConnectionId, ct) ?? throw new NotFoundException("The dataset's connection no longer exists.");
                if (c.IsDisabled || !c.CanRead) throw new ValidationException($"'{c.Name}' is not an enabled source connection.");
                var dataset = new LeaseConnection(c.Id, c.Name, c.ConnectorKey, new(c.Settings, StringComparer.OrdinalIgnoreCase),
                    c.ProtectedSecret is null ? null : secrets.Unprotect(c.ProtectedSecret), c.Settings.GetValueOrDefault(FileSettings.StoredFile), c.Settings.GetValueOrDefault(FileSettings.OriginalName));
                return new TrainingLease(job.Id, job.Title, dataset, e.Dataset.ObjectPath, e.Target, e.Task, spec with { TreeRows = options.AgentTreeRows },
                    options.AgentMaxRows, options.MaxReadRows, (int)LeaseDuration.TotalSeconds, champion);
            }
        }
        catch (Exception ex) when (ex is AppException or InvalidOperationException or ArgumentException)
        {
            await ops.FinishJobAsync(job, false, ex.Message, [], null, ct);
            return null;
        }
    }

    /// <summary>Renews the lease; LeaseLost tells the agent to stop (the job timed out, or is no longer its own).</summary>
    public async Task<TrainingAck> ProgressAsync(RuntimeAgent agent, Guid jobId, TrainingProgress progress, CancellationToken ct = default)
    {
        var mine = await store.UpdateJobsAsync(all =>
        {
            if (all.FirstOrDefault(x => x.Id == jobId) is not { } j || j.AgentId != agent.Id || j.Status != TrainingJobStatus.Running) return false;
            j.LeaseExpiresAt = DateTimeOffset.UtcNow + LeaseDuration;
            return true;
        }, ct);
        return new(!mine);
    }

    /// <summary>Stores what the agent trained and finishes the job (registering and promoting a retrained version as usual).</summary>
    public async Task<bool> CompleteAsync(RuntimeAgent agent, Guid jobId, TrainingOutcome outcome, CancellationToken ct = default)
    {
        var job = (await store.JobsAsync(ct)).FirstOrDefault(x => x.Id == jobId);
        if (job is null || job.AgentId != agent.Id || job.Status != TrainingJobStatus.Running) return false;
        var ok = outcome.Ok;
        var text = outcome.Error;
        List<Guid> runIds = []; Guid? newModel = null;
        if (ok)
        {
            try
            {
                using (ActingUser.Use(await ops.RequesterAsync(job, ct), maskSensitive: false))
                {
                    await guard.RequireAsync(Permission.ManagePipelines, ct);
                    var where = $" (trained on agent {agent.Name})";
                    if (job.Kind == TrainingJobKind.AutoMl)
                    {
                        var e = (await store.ExperimentsAsync(ct)).FirstOrDefault(x => x.Id == job.ExperimentId) ?? throw new NotFoundException("The experiment no longer exists.");
                        var runs = await iq.StoreAutoMlRunsAsync(e, outcome.Runs, job.RequestedBy, where, ct);
                        runIds = runs.Select(r => r.Id).ToList();
                        text = ModelOpsService.Best(runs);
                    }
                    else
                    {
                        var (plan, _) = await ops.PlanRetrainAsync(job, job.ChampionId, ct);
                        var runs = await iq.StoreAutoMlRunsAsync(plan!.Experiment, outcome.Runs, job.RequestedBy, where, ct);
                        (text, runIds, newModel) = await ops.ConcludeRetrainAsync(job, plan, runs, outcome.ChampionScore, ct);
                    }
                }
                if (outcome.Sampled) text += $" Trained on {outcome.DatasetRows:N0} of {outcome.SourceRows:N0} rows.";
            }
            catch (Exception ex) when (ex is AppException or InvalidOperationException or ArgumentException)
            {
                ok = false; text = ex.Message;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ok = false; text = $"Training finished on agent {agent.Name}, but its results could not be stored: {ex.Message}";
                log.LogError(ex, "Storing training job {Job} from agent {Agent} failed", jobId, agent.Name);
            }
        }
        await ops.FinishJobAsync(job, ok, ok ? $"{text} Trained on agent {agent.Name}." : $"On agent {agent.Name}: {text}", runIds, newModel, ct);
        return true;
    }

    /// <summary>An uploaded source file, only for the dataset of a job this agent is training.</summary>
    public async Task<string?> ResolveFileAsync(RuntimeAgent agent, Guid jobId, string token, CancellationToken ct = default)
    {
        var job = (await store.JobsAsync(ct)).FirstOrDefault(x => x.Id == jobId);
        if (job is null || job.AgentId != agent.Id || job.Status != TrainingJobStatus.Running) return null;
        var experimentId = job.Kind == TrainingJobKind.AutoMl ? job.ExperimentId
            : (await store.ModelsAsync(ct)).FirstOrDefault(m => m.Id == job.ChampionId)?.ExperimentId;
        var e = (await store.ExperimentsAsync(ct)).FirstOrDefault(x => x.Id == experimentId);
        if (e is null || await connections.GetAsync(e.Dataset.ConnectionId, ct) is not { } c) return null;
        return c.Settings.GetValueOrDefault(FileSettings.StoredFile) == token ? files.ResolvePath(token) : null;
    }
}
