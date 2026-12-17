using System.Security.Cryptography;
using System.Text;
using DataEngineering.Application.Connections;
using DataEngineering.Connectors.Files;
using DataEngineering.Domain;
using DataEngineering.Domain.Agents;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Application.Pipelines;

public sealed record RunDetail(RunRecord Run, IReadOnlyList<RunLogEntry> Log);

public sealed record RunNowResult(RunRecord Run, string? Warning);

public sealed class RunAppService(
    IRunRepository runs,
    IRunLogStore logs,
    IPipelineVersionRepository versions,
    IPipelineRepository pipelines,
    IAgentRepository agents,
    ISettingsStore settings,
    IPackageStore packages,
    AccessGuard guard,
    AuditWriter audit,
    Platform.ProjectService projectScope)
{
    public async Task<PublishedWarehouseManifest> WarehouseManifestAsync(Guid runId, CancellationToken ct = default)
    {
        var run = (await GetAsync(runId, ct)).Run;
        if (run.Status != RunStatus.Succeeded) throw new ValidationException("Warehouse metadata requires a successful load.");
        if (await pipelines.GetAsync(run.PipelineId, ct) is null) throw new NotFoundException("The warehouse pipeline no longer exists.");
        var version = (await versions.ListAsync(run.PipelineId, ct)).SingleOrDefault(v => v.Version == run.Version);
        if (version?.DesignJson is null) throw new NotFoundException("The saved design for this load is unavailable.");
        var design = System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(version.DesignJson, Operations.DesignJson.Options);
        if (design?.WarehouseSemantics is not { } semantics) throw new NotFoundException("The pipeline has no warehouse model metadata.");
        var flow = PipelineAppService.AnalyzeFlow(design);
        if (!flow.Ok) throw new ValidationException(flow.Errors);
        WarehouseRelationship CheckDestination(WarehouseRelationship relation)
        {
            if (run.PublishedSchema is not { ConstraintCoverage: ConstraintCatalogCoverage.VisibleCatalog } catalog ||
                relation.PublishedTarget is null || relation.DestinationMembers.Count == 0) return relation;
            var key = catalog.ForeignKeys.FirstOrDefault(fk => fk.TargetPath == relation.PublishedTarget &&
                fk.Columns.Count == relation.DestinationMembers.Count && fk.Columns.All(relation.DestinationMembers.Contains));
            return relation with {
                DestinationConstraintState = key is null ? "NoVisibleDeclaration" : key.Disabled ? "Disabled" : key.Untrusted ? "Unvalidated" : "DeclaredEnabled",
                DestinationConstraintName = key?.Name
            };
        }
        semantics = semantics with { Relationships = semantics.Relationships.Select(CheckDestination).ToList() };
        return new(1, run.Id, run.PipelineId, run.Version, version.Sha256, run.EndedAt, semantics.Summary?.DetailSource ?? design.Source.ObjectPath,
            design.Target.Schema, design.Target.Table, semantics, flow.Final.Select(c =>
                new PublishedWarehouseColumn(c.Name, c.Type.ToString(), c.Nullable, c.Sources, c.Ops)).ToList(),
            run.RowsRead, run.RowsWritten, run.RowsRejected, run.QualityScore, run.ReconcilePassed) {
                QuarantinedRows = run.Metrics?.QuarantinedRows ?? 0, ExecutionSeconds = run.Metrics?.TotalSeconds, AgentPeakMemoryMb = run.Metrics?.AgentPeakMemoryMb,
                DestinationCatalog = run.PublishedSchema, LoadMode = design.LoadMode.ToString(), WatermarkColumn = design.WatermarkColumn, Watermark = run.WatermarkTo,
                QualityChecks = run.Quality.Select(q => new PublishedQualityCheck(q.Name,q.Kind.ToString(),q.Severity.ToString(),q.Checked,q.Failed,q.Passed)).ToList()
            };
    }

    public Task<RunNowResult> RunNowAsync(Guid pipelineId, CancellationToken ct = default) => RunNowAsync(pipelineId, null, ct);

    /// <summary>Run now with run-form values (checked against the pipeline's run inputs; defaults fill the gaps).</summary>
    public async Task<RunNowResult> RunNowAsync(Guid pipelineId, IReadOnlyDictionary<string, string>? values, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        var scope = await projectScope.ScopeAsync(ct);
        if (!scope.CanOpen(p.ProjectId)) throw new NotFoundException("The pipeline no longer exists.");
        if (!scope.CanRun(p.ProjectId)) throw new AccessDeniedException("Running in this project needs the Operator role or higher; ask the project's owner.");
        var env = (await settings.GetAsync(ct)).Application.EnvironmentName;
        var version = VersionToRun(p, env, scheduled: false, out var why);
        if (version is null) throw new ValidationException(why);
        RunInput.Resolve(p.Inputs, values, out var problems);
        if (problems.Count > 0) throw new ValidationException(string.Join(" ", problems));
        var run = await QueueAsync(p, version.Value, values is null ? "Run now" : "Run form", user.UserName, ct, values);
        var online = (await agents.ListAsync(ct)).Any(a => a.IsOnline);
        return new(run, online ? null : "No Runtime agent is online. The run stays queued until an agent connects (see Runtime Settings).");
    }

    /// <summary>
    /// Which version a run uses. Development runs the latest compiled design on Run now; schedules everywhere,
    /// and Run now in QA and Production, run only the deployed version.
    /// </summary>
    public static int? VersionToRun(PipelineDefinition p, string environment, bool scheduled, out string why)
    {
        why = "";
        if (p.IsDisabled) { why = $"'{p.Name}' is disabled."; return null; }
        if (p.CurrentVersion == 0) { why = $"'{p.Name}' has no compiled version. Open and save it first."; return null; }
        var deployedOnly = scheduled || !string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase);
        if (!deployedOnly) return p.CurrentVersion;
        if (p.DeployedVersion is { } d) return d;
        why = scheduled
            ? $"'{p.Name}' has no deployed version. Deploy it on the Deployments page."
            : $"'{p.Name}' has no deployed version, and {environment} runs only deployed versions. Deploy it on the Deployments page.";
        return null;
    }

    /// <summary>Queues a run without a permission check: callers (Run now, the scheduler) authorise first.</summary>
    internal async Task<RunRecord> QueueAsync(PipelineDefinition p, int version, string trigger, string requestedBy, CancellationToken ct, IReadOnlyDictionary<string, string>? values = null, Guid? requestId = null, Guid? scenarioId = null)
    {
        if (requestId is Guid retryId && await runs.GetAsync(retryId, ct) is { } existing)
        {
            if (existing.PipelineId != p.Id || existing.Version != version)
                throw new ValidationException("A recovered scenario step refers to a different pipeline version.");
            return existing;
        }
        if ((await runs.QueryAsync(new RunQuery { PipelineId = p.Id, ActiveOnly = true, Take = 1 }, ct)).Count > 0)
            throw new ValidationException($"'{p.Name}' already has a queued or running run.");
        var retries = (await settings.GetAsync(ct)).Runtime.MaxRetries;
        // The load policy comes from the package being run, which may be an older deployed version than the design.
        var package = await packages.LoadAsync(p.Id, version, ct) ?? throw new ValidationException($"Version {version} of '{p.Name}' has no stored package.");
        var load = Compiler.PackageSerializer.Read(package).Pipeline.Load;
        var run = new RunRecord
        {
            Id = requestId ?? Guid.NewGuid(), ScenarioId = scenarioId,
            PipelineId = p.Id, PipelineName = p.Name, Version = version, RequestedBy = requestedBy, Trigger = trigger,
            MaxAttempts = retries + 1, Pool = p.AgentPool.Trim(),
            WatermarkColumn = string.Equals(load.Mode, nameof(LoadMode.Incremental), StringComparison.OrdinalIgnoreCase)
                              || string.Equals(load.Mode, nameof(LoadMode.ChangeTracking), StringComparison.OrdinalIgnoreCase) ? load.WatermarkColumn : null
        };
        // Run inputs: form values, else defaults (schedules and plain Run now get the defaults).
        if (p.Inputs.Count > 0)
        {
            var prm = RunInput.Resolve(p.Inputs, values, out var problems);
            if (problems.Count > 0 && values is not null) throw new ValidationException(string.Join(" ", problems));
            if (prm.Count > 0) run.Params = prm;
        }
        await runs.SaveAsync(run, ct);
        await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Info, $"Queued version {run.Version} by {requestedBy} ({trigger})."
            + (run.Params is { Count: > 0 } rp ? $" Inputs: {string.Join(", ", rp.Select(kv => $"{kv.Key} = {kv.Value}"))}." : ""))], ct);
        // Stream cycles are queued every few seconds by the platform: Start and Stop are audited instead.
        if (trigger != StreamService.Trigger) await audit.WriteAsync(requestedBy, "run.queue", p.Name, $"run {run.Id:N}, version {run.Version}, {trigger}", ct: ct);
        return run;
    }

    /// <summary>Manual retry of a failed or cancelled run: a new run of the same version (an incremental run resumes from the last committed watermark).</summary>
    public async Task<RunRecord> RetryAsync(Guid runId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var old = await runs.GetAsync(runId, ct) ?? throw new NotFoundException("The run no longer exists.");
        if (old.Status is not (RunStatus.Failed or RunStatus.Cancelled)) throw new ValidationException("Only failed or cancelled runs can be retried.");
        var p = await pipelines.GetAsync(old.PipelineId, ct) ?? throw new NotFoundException("The pipeline was deleted.");
        await projectScope.RequireRunAsync(p.ProjectId, ct);
        if (p.IsDisabled) throw new ValidationException($"'{p.Name}' is disabled.");
        if ((await runs.QueryAsync(new RunQuery { PipelineId = p.Id, ActiveOnly = true, Take = 1 }, ct)).Count > 0)
            throw new ValidationException($"'{p.Name}' already has a queued or running run.");
        var run = new RunRecord
        {
            PipelineId = p.Id, PipelineName = p.Name, Version = old.Version, RequestedBy = user.UserName, Trigger = "Manual retry",
            RetryOfRunId = old.Id, LoadKey = old.EffectiveLoadKey, MaxAttempts = 1, WatermarkColumn = old.WatermarkColumn, Pool = old.Pool
        };
        await runs.SaveAsync(run, ct);
        await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Info, $"Manual retry of run {old.Id:N} (version {old.Version}) by {user.UserName}.")], ct);
        await audit.WriteAsync(user.UserName, "run.retry", p.Name, $"run {run.Id:N} retries {old.Id:N}", ct: ct);
        return run;
    }

    public async Task<IReadOnlyList<RunRecord>> ListAsync(Guid? pipelineId = null, int take = 200, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var visible = await projectScope.PipelineFilterAsync(ct);
        // Newest first, read in pages from the store until enough visible runs are found (projects can hide pipelines).
        var result = new List<RunRecord>();
        var pageSize = Math.Max(take, 100);
        for (var skip = 0; result.Count < take; skip += pageSize)
        {
            var page = await runs.QueryAsync(new RunQuery { PipelineId = pipelineId, Skip = skip, Take = pageSize }, ct);
            result.AddRange(page.Where(r => visible(r.PipelineId)));
            if (page.Count < pageSize) break;
        }
        return result.Take(take).ToList();
    }

    public async Task<(IReadOnlyList<RunRecord> Items, int Total)> HistoryPageAsync(Guid? pipeline, RunStatus? status, string? search, int offset, int limit, CancellationToken ct = default)
    {
        var actor = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projectScope.ScopeAsync(ct);
        var query = new RunQuery
        {
            PipelineId = pipeline, Statuses = status is {} selected ? [selected] : null,
            SearchText = string.IsNullOrWhiteSpace(search) ? null : search.Trim()
        };
        if (actor.Role != AppRole.Administrator || scope.Focus.HasValue)
        {
            var visible = (await pipelines.ListAsync(ct)).Where(p => scope.Sees(p.ProjectId)).Select(p => p.Id).ToList();
            if (visible.Count == 0 || (pipeline is {} requested && !visible.Contains(requested))) return ([], 0);
            query = query with { PipelineIds = visible };
        }
        var total = await runs.CountAsync(query, ct);
        return (await runs.QueryAsync(query with { Skip = Math.Max(0, offset), Take = Math.Clamp(limit, 1, 100) }, ct), total);
    }
    public async Task<RunDetail> GetAsync(Guid runId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var run = await runs.GetAsync(runId, ct) ?? throw new NotFoundException("The run no longer exists.");
        await projectScope.RequirePipelineHistoryAsync(run.PipelineId, false, ct);
        return new(run, await logs.ReadAsync(runId, ct));
    }

    public async Task CancelAsync(Guid runId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var run = await runs.GetAsync(runId, ct) ?? throw new NotFoundException("The run no longer exists.");
        await projectScope.RequirePipelineHistoryAsync(run.PipelineId, true, ct);
        if (run.IsFinished) throw new ValidationException("The run has already finished.");
        if (run.Status == RunStatus.Queued)
        {
            run.Status = RunStatus.Cancelled;
            run.EndedAt = DateTimeOffset.UtcNow;
            run.Error = $"Cancelled by {user.UserName} before it started.";
        }
        else run.CancelRequested = true;
        await runs.SaveAsync(run, ct);
        await logs.AppendAsync(runId, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning, $"Cancellation requested by {user.UserName}.")], ct);
        await audit.WriteAsync(user.UserName, "run.cancel", run.PipelineName, $"run {run.Id:N}", ct: ct);
    }
}

public sealed record AgentRegistration(RuntimeAgent Agent, string Token);

public sealed class AgentAppService(IAgentRepository agents, AccessGuard guard, AuditWriter audit)
{
    public async Task<IReadOnlyList<RuntimeAgent>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPlatform, ct);
        return (await agents.ListAsync(ct)).OrderBy(a => a.Name).ToList();
    }

    /// <summary>Creates an agent identity. The token is returned once; only its SHA-256 is stored.</summary>
    public async Task<AgentRegistration> RegisterAsync(string name, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageAgents, ct);
        name = Text.Clean(name);
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z0-9 ._-]{2,64}$"))
            throw new ValidationException("Agent name must be 2 to 64 letters, digits, spaces, dots, dashes or underscores.");
        if ((await agents.ListAsync(ct)).Any(a => !a.IsRevoked && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"An active agent is already named '{name}'.");
        var token = "deagent_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var agent = new RuntimeAgent { Name = name, TokenHash = AgentGateway.Hash(token), TokenHint = token[^4..], CreatedBy = user.UserName };
        await agents.SaveAsync(agent, ct);
        await audit.WriteAsync(user.UserName, "agent.register", name, ct: ct);
        return new(agent, token);
    }

    public async Task RevokeAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageAgents, ct);
        var a = await agents.GetAsync(id, ct) ?? throw new NotFoundException("The agent no longer exists.");
        await agents.UpdateAsync(id, current => current.IsRevoked = true, ct);
        await audit.WriteAsync(user.UserName, "agent.revoke", a.Name, ct: ct);
    }

    /// <summary>Assigns the agent to a runtime pool (e.g. qa, production). Blank: the agent takes only unpooled runs.</summary>
    public async Task DrainAsync(Guid id, bool paused, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageAgents, ct);
        var agent = await agents.UpdateAsync(id, a =>
        {
            if (a.IsRevoked) throw new ValidationException("A revoked agent cannot be resumed.");
            a.Draining = paused;
        }, ct) ?? throw new NotFoundException("Unknown agent.");
        await audit.WriteAsync(user.UserName, paused ? "agent.drain" : "agent.resume", agent.Name, ct: ct);
    }

    public async Task SetPoolAsync(Guid id, string pool, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageAgents, ct);
        var a = await agents.GetAsync(id, ct) ?? throw new NotFoundException("The agent no longer exists.");
        var p = Text.Clean(pool).ToLowerInvariant();
        if (p.Length > 40 || p.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '-' or '_'))) throw new ValidationException("A pool name uses letters, digits, - and _ (at most 40).");
        await agents.UpdateAsync(id, current => current.Pool = p, ct);
        await audit.WriteAsync(user.UserName, "agent.pool", a.Name, p.Length == 0 ? "no pool" : p, ct: ct);
    }
}

/// <summary>
/// Server side of the agent protocol. Authenticated by agent token, not by user session.
/// Secrets leave the server only inside a lease, only for connections that run uses.
/// </summary>
public sealed class AgentGateway(
    IAgentRepository agents,
    IRunRepository runs,
    IRunLogStore logs,
    IPackageStore packages,
    IPipelineRepository pipelines,
    IConnectionRepository connections,
    ISecretProtector secrets,
    IFileStorage files,
    IWatermarkRepository watermarks,
    ISettingsStore settings,
    IAuditLog auditLog,
    Operations.RunAlerts alerts,
    ISchemaDriftRepository drifts,
    IBackfillRepository backfills,
    ILlmUsageRepository llmUsage,
    IAggregateRepository aggregates,
    IServiceProvider services)
{
    /// <summary>
    /// After a backfill rewrote part of a table, every pipeline that reads that table runs once, so the tables built
    /// from it catch up (and, in turn, their own aggregates). Aggregate pipelines are refreshed by the aggregate itself.
    /// </summary>
    private async Task QueueDependentsAsync(PipelineDefinition writer, RunRecord cause, CancellationToken ct)
    {
        var env = (await settings.GetAsync(ct)).Application.EnvironmentName;
        var active = (await runs.QueryAsync(RunQuery.Active, ct)).Select(r => r.PipelineId).ToHashSet();
        var aggPipelines = (await aggregates.ListAsync(ct)).SelectMany(a => a.State.Select(s => s.PipelineId)).ToHashSet();
        foreach (var p in await pipelines.ListAsync(ct))
        {
            if (p.Id == writer.Id || p.IsDisabled || aggPipelines.Contains(p.Id) || active.Contains(p.Id)) continue;
            if (p.Source.ConnectionId != writer.Target.ConnectionId || !Operations.AggregateLayerService.SameTable(p.Source.ObjectPath, writer.Target.Schema, writer.Target.Table)) continue;
            if (RunAppService.VersionToRun(p, env, scheduled: true, out var why) is not { } version)
            {
                await logs.AppendAsync(cause.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning, $"'{p.Name}' reads {writer.Target.Table} but was not re-run: {why}")], ct);
                continue;
            }
            var next = new RunRecord { PipelineId = p.Id, PipelineName = p.Name, Version = version, RequestedBy = "backfill", MaxAttempts = 2, Pool = p.AgentPool.Trim(),
                                       QueuedAt = DateTimeOffset.UtcNow, Trigger = $"Dependent of backfilled {writer.Target.Table}" };
            await runs.SaveAsync(next, ct);
            await logs.AppendAsync(cause.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Info, $"Backfill finished: queued '{p.Name}', which reads {writer.Target.Table} (run {next.Id:N}).")], ct);
        }
    }

    /// <summary>Two minutes. Reliability tests shorten it with DAXORA_TEST_LEASE_SECONDS (15 s at least) so lease expiry is quick to reach.</summary>
    public static readonly TimeSpan LeaseDuration =
        int.TryParse(Environment.GetEnvironmentVariable("DAXORA_TEST_LEASE_SECONDS"), out var s) && s >= 15 ? TimeSpan.FromSeconds(s) : TimeSpan.FromMinutes(2);

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public async Task<RuntimeAgent?> AuthenticateAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token) || !token.StartsWith("deagent_")) return null;
        var hash = Hash(token);
        var match = (await agents.ListAsync(ct)).FirstOrDefault(a =>
            CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a.TokenHash), Encoding.ASCII.GetBytes(hash)));
        return match is { IsRevoked: false } ? match : null;
    }

    public async Task HeartbeatAsync(RuntimeAgent agent, AgentHello hello, CancellationToken ct = default)
    {
        var wasOnline = agent.IsOnline;
        var saved = await agents.UpdateAsync(agent.Id, current =>
        {
            if (current.IsRevoked || current.TokenHash != agent.TokenHash) return;
            current.LastSeenAt = DateTimeOffset.UtcNow;
            current.Version = Trunc(hello.Version, 32);
            current.Host = Trunc(hello.Host, 128);
            current.Os = Trunc(hello.Os, 128);
            current.Slots = hello.Slots is > 0 ? hello.Slots : null;
            current.ActiveRuns = hello.ActiveRuns is >= 0 && hello.ActiveRuns <= current.Slots ? hello.ActiveRuns : null;
            current.WorkingSetMiB = hello.WorkingSetMiB is >= 0 ? hello.WorkingSetMiB : null;
            current.CpuPercent = hello.CpuPercent is >= 0 and <= 100 ? hello.CpuPercent : null;
            current.CanTrain = hello.Capabilities?.Contains(AgentApi.TrainingCapability, StringComparer.OrdinalIgnoreCase) == true;
        }, ct);
        if (saved == null || saved.IsRevoked || saved.TokenHash != agent.TokenHash) return;
        // Keep the authenticated caller's snapshot in sync without overwriting concurrent
        // administrative updates in the repository.
        agent.LastSeenAt = saved.LastSeenAt;
        agent.Version = saved.Version;
        agent.Host = saved.Host;
        agent.Os = saved.Os;
        agent.Slots = saved.Slots;
        agent.ActiveRuns = saved.ActiveRuns;
        agent.WorkingSetMiB = saved.WorkingSetMiB;
        agent.CpuPercent = saved.CpuPercent;
        agent.CanTrain = saved.CanTrain;
        if (!wasOnline)
            await Audit(agent, "agent.online", agent.Name, $"{agent.Host} · {agent.Os} · v{agent.Version}", true, ct);
    }

    /// <param name="have">Package hashes the agent already holds: the package bytes are not sent again (stream cycles lease every few seconds).</param>
    public async Task<RunLease?> LeaseAsync(RuntimeAgent agent, CancellationToken ct = default, IReadOnlySet<string>? have = null)
    {
        var current = await agents.UpdateAsync(agent.Id, a =>
        {
            if (!a.IsRevoked && a.TokenHash == agent.TokenHash) a.LastSeenAt = DateTimeOffset.UtcNow;
        }, ct);
        if (current == null || current.IsRevoked || current.Draining || current.TokenHash != agent.TokenHash) return null;
        agent = current;
        var run = await runs.ClaimNextAsync(agent.Id, agent.Name, LeaseDuration, ct, agent.Pool, (await settings.GetAsync(ct)).Runtime.MaxConcurrency);
        if (run is null) return null;

        try
        {
            var package = await packages.LoadAsync(run.PipelineId, run.Version, ct)
                          ?? throw new InvalidOperationException($"Package for version {run.Version} is missing.");
            var pipeline = await pipelines.GetAsync(run.PipelineId, ct) ?? throw new InvalidOperationException("Pipeline was deleted.");
            var ids = ConnectionIdsOf(Compiler.PackageSerializer.Read(package));
            var leaseConnections = new List<LeaseConnection>();
            foreach (var id in ids)
            {
                var c = await connections.GetAsync(id, ct) ?? throw new InvalidOperationException("A connection used by the pipeline was deleted.");
                if (c.IsDisabled) throw new InvalidOperationException($"Connection '{c.Name}' is disabled.");
                var token = c.Settings.GetValueOrDefault(FileSettings.StoredFile);
                leaseConnections.Add(new(c.Id, c.Name, c.ConnectorKey, new(c.Settings, StringComparer.OrdinalIgnoreCase),
                    c.ProtectedSecret is null ? null : secrets.Unprotect(c.ProtectedSecret), token, c.Settings.GetValueOrDefault(FileSettings.OriginalName)));
            }
            string? watermark = null;
            if (run.WatermarkColumn is not null)
            {
                var wm = await watermarks.GetAsync(run.PipelineId, ct);
                if (wm is not null && string.Equals(wm.Column, run.WatermarkColumn, StringComparison.OrdinalIgnoreCase)) watermark = wm.Value;
                run.WatermarkFrom = watermark;
                await runs.SaveAsync(run, ct);
            }
            var startNote = $"Started on agent {agent.Name} ({agent.Host}), attempt {run.Attempt} of {run.MaxAttempts}."
                + (run.WatermarkColumn is null ? "" : watermark is null ? $" Incremental on {run.WatermarkColumn}: no watermark yet, loading all rows." : $" Incremental on {run.WatermarkColumn} > {watermark}.");
            await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Info, startNote)], ct);
            // Stream cycles start every few seconds: their finish is audited when they load something.
            if (run.Trigger != StreamService.Trigger) await Audit(agent, "run.start", run.PipelineName, $"run {run.Id:N}, version {run.Version}, attempt {run.Attempt}", true, ct);
            var previous = (await runs.QueryAsync(new RunQuery { PipelineId = run.PipelineId, Statuses = [RunStatus.Succeeded], Take = 5 }, ct)).Where(x => x.Id != run.Id)
                .MaxBy(x => x.EndedAt);
            LeaseLlm? llm = null;
            var aiStep = (Compiler.PackageSerializer.Read(package).Transformations.Steps ?? []).FirstOrDefault(s => s.Enabled && s.Kind == StepKind.AiEnrich);
            if (aiStep is not null)
            {
                var all = await settings.GetAsync(ct);
                LlmSettings? ls = aiStep.AiProfileId is { } pid ? all.LlmProfiles.FirstOrDefault(p => p.Id == pid) : all.Llm;
                var profile = ls is LlmProfile named ? named.Name : "Default";
                if (ls is null)
                    await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning, "The model connection chosen for the AI step no longer exists; choose another one in the step.")], ct);
                else if (ls.MonthlyTokenBudget > 0 && await llmUsage.MonthTokensAsync(profile, ct) >= ls.MonthlyTokenBudget)
                    await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning, $"The monthly token budget of '{profile}' is used up, so the AI step has no model this run.")], ct);
                else if (ls.IsConfigured)
                    llm = new(ls.Endpoint, ls.Model, ls.ProtectedApiKey is null ? null : secrets.Unprotect(ls.ProtectedApiKey), ls.TimeoutSeconds, ls.Provider, all.GenAi.RedactPii);
            }
            LeasePython? python = null;
            if ((Compiler.PackageSerializer.Read(package).Transformations.Steps ?? []).Any(s => s.Enabled && s.Kind == StepKind.Python))
            {
                var py = (await settings.GetAsync(ct)).Python;
                if (py.Enabled) python = new(py.AllowedModules, py.TimeoutSeconds, py.MaxMemoryMb);
            }
            var sha = Compiler.PackageSerializer.Sha256(package);
            // Commits the control plane already knows about; a newer one in the destination ledger is a load whose report was lost.
            var baseline = Math.Max(pipeline.WatermarkResetEpoch, (await watermarks.GetAsync(run.PipelineId, ct))?.Epoch ?? 0);
            foreach (var done in await runs.QueryAsync(new RunQuery { PipelineId = run.PipelineId, Statuses = [RunStatus.Succeeded], Take = 20 }, ct))
                baseline = Math.Max(baseline, done.FenceEpoch);
            return new(run.Id, run.Version, have?.Contains(sha) == true ? "" : Convert.ToBase64String(package), sha, leaseConnections,
                (int)LeaseDuration.TotalSeconds, watermark, run.Attempt, previous?.RowsWritten, llm,
                run.PartitionColumn, run.PartitionFrom, run.PartitionTo, python, run.Params, (await settings.GetAsync(ct)).Organization.HolidayMap(),
                pipeline.Report is { Enabled: true } rp && run.BackfillId is null && run.AggregateId is null ? new LeaseReport(rp.Format, rp.Title, Math.Clamp(rp.MaxRows, 1, RunReportSettings.RowLimit)) : null,
                run.EffectiveLoadKey, run.FenceEpoch, baseline);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await FinishAsync(run, RunStatus.Failed, $"Could not start: {ex.Message}", ct, retryable: false);
            return null;
        }
    }

    public async Task<ProgressAck> ProgressAsync(RuntimeAgent agent, Guid runId, RunProgress p, CancellationToken ct = default)
    {
        var run = await runs.GetAsync(runId, ct);
        if (run is null || run.AgentId != agent.Id || run.IsFinished) return new(true, true);
        run.CurrentStep = Trunc(p.Step, 200);
        run.RowsRead = p.RowsRead;
        run.RowsWritten = p.RowsWritten;
        run.RowsRejected = p.RowsRejected;
        run.LeaseExpiresAt = DateTimeOffset.UtcNow + LeaseDuration;
        await runs.SaveAsync(run, ct);
        if (p.Log.Count > 0) await logs.AppendAsync(runId, p.Log.Take(200), ct);
        await agents.UpdateAsync(agent.Id, a =>
        {
            if (!a.IsRevoked && a.TokenHash == agent.TokenHash) a.LastSeenAt = DateTimeOffset.UtcNow;
        }, ct);
        return new(run.CancelRequested, false);
    }

    public async Task CompleteAsync(RuntimeAgent agent, Guid runId, RunCompletion c, CancellationToken ct = default)
    {
        var run = await runs.GetAsync(runId, ct);
        if (run is null || run.AgentId != agent.Id) return;
        if (run.IsFinished && !await TakeBackAsync(agent, run, c, ct)) return;
        run.RowsRead = c.RowsRead;
        run.RowsWritten = c.RowsWritten;
        run.RowsRejected = c.RowsRejected;
        run.RowsInserted = c.RowsInserted;
        run.RowsUpdated = c.RowsUpdated;
        run.Fenced = c.Fenced;
        if (c.Log.Count > 0) await logs.AppendAsync(runId, c.Log.Take(500), ct);
        if (c.AlreadyCommitted is { } earlier && c.Status == RunStatus.Succeeded)
        {
            run.Fenced = true;
            await logs.AppendAsync(runId, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning,
                $"This load had already been committed by attempt {earlier.AttemptId:N} at {earlier.CommittedAt:yyyy-MM-dd HH:mm:ss} UTC (destination commit ledger); this attempt wrote nothing, so no row was loaded twice.")], ct);
            await ConfirmCommittedAsync(earlier, run, ct);
        }
        if (c.Recovered is { } found) await ConfirmCommittedAsync(found, run, ct);
        var status = c.Status is RunStatus.Succeeded or RunStatus.Failed or RunStatus.Cancelled ? c.Status : RunStatus.Failed;
        run.Quality = c.Quality?.ToList() ?? [];
        run.QualityScore = DataQuality.QualityEvaluator.Score(run.Quality);
        run.Drift = c.Drift?.ToList() ?? [];
        run.Reconciliation = c.Reconciliation?.Take(50).Select(l => Trunc(l, 400)).ToList();
        run.PublishedSchema = c.PublishedSchema;
        run.ReconcilePassed = c.ReconcilePassed;
        run.ModelScores = status == RunStatus.Succeeded ? c.ModelScores?.Take(20).ToList() ?? [] : [];
        if (c.Metrics is { } m)
        {
            // The agent's own figures; sizes are bounded so a faulty agent cannot bloat the run record.
            m.Stages = m.Stages.Take(200).Select(x => x with { Name = Trunc(x.Name, 200), Location = Trunc(x.Location, 40), Kind = Trunc(x.Kind, 20), Note = Trunc(x.Note, 400) }).ToList();
            m.Warnings = m.Warnings.Take(20).Select(w => Trunc(w, 400)).ToList();
            m.PushedFilter = m.PushedFilter is null ? null : Trunc(m.PushedFilter, 2000);
            run.Metrics = m;
        }
        if (c.LlmUsage is { Calls: > 0 } lu)
        {
            var all = await settings.GetAsync(ct);
            var pkgStep = (await packages.LoadAsync(run.PipelineId, run.Version, ct)) is { } bytes
                ? (Compiler.PackageSerializer.Read(bytes).Transformations.Steps ?? []).FirstOrDefault(x => x.Enabled && x.Kind == StepKind.AiEnrich) : null;
            var prof = pkgStep?.AiProfileId is { } pid ? all.LlmProfiles.FirstOrDefault(p => p.Id == pid) : null;
            LlmSettings used = prof ?? all.Llm;
            await llmUsage.AddAsync(new LlmUsage
            {
                User = run.RequestedBy, Purpose = $"pipeline: {run.PipelineName}", Profile = prof?.Name ?? "Default", Provider = used.Provider, Model = used.Model,
                Calls = lu.Calls, InputTokens = lu.InputTokens, OutputTokens = lu.OutputTokens, Redactions = lu.Redactions, Ok = lu.Failures == 0,
                Error = lu.Failures > 0 ? $"{lu.Failures} failed call(s)" : null, RunId = run.Id, Milliseconds = (long)(run.Duration?.TotalMilliseconds ?? 0),
            }, ct);
        }
        SchemaDriftEvent? driftEvent = null;
        if (run.Drift.Count > 0)
        {
            var p = await pipelines.GetAsync(run.PipelineId, ct);
            var src = p is null ? null : await connections.GetAsync(p.Source.ConnectionId, ct);
            var fresh = new SchemaDriftEvent
            {
                PipelineId = run.PipelineId, PipelineName = run.PipelineName, Version = run.Version, RunId = run.Id,
                ConnectionName = src?.Name ?? "", ObjectPath = p?.Source.ObjectPath ?? "", Changes = run.Drift, StoppedRun = c.StoppedByDrift,
            };
            var open = (await drifts.ListAsync(ct)).FirstOrDefault(e => e.PipelineId == run.PipelineId && !e.Acknowledged && e.Signature == fresh.Signature);
            if (open is null) { await drifts.SaveAsync(fresh, ct); driftEvent = fresh; } // only a new change alerts
            else
            {
                open.Occurrences++; open.LastSeenAt = DateTimeOffset.UtcNow; open.RunId = run.Id; open.Version = run.Version; open.StoppedRun |= c.StoppedByDrift;
                await drifts.SaveAsync(open, ct);
            }
        }

        // The watermark moves only after the target committed. A failed or cancelled run leaves it where it was.
        if (status == RunStatus.Succeeded && run.WatermarkColumn is not null)
        {
            if (!string.IsNullOrEmpty(c.NewWatermark))
            {
                var pipeline = await pipelines.GetAsync(run.PipelineId, ct);
                var type = pipeline?.Columns.FirstOrDefault(x => string.Equals(x.TargetName, run.WatermarkColumn, StringComparison.OrdinalIgnoreCase))?.TargetType.Type
                           ?? (run.WatermarkColumn == ChangeTrackingInfo.VersionColumn && long.TryParse(c.NewWatermark, out _) ? CanonicalType.Int64 : CanonicalType.String);
                var current = await watermarks.GetAsync(run.PipelineId, ct);
                if (current is not null && run.FenceEpoch > 0 && current.Epoch > run.FenceEpoch)
                    await logs.AppendAsync(runId, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning,
                        $"Watermark kept at {current.Value}: it was set by a newer run ({current.RunId:N}), and an older result never moves it back.")], ct);
                else
                {
                    await watermarks.SaveAsync(new PipelineWatermark { PipelineId = run.PipelineId, Column = run.WatermarkColumn, Type = type, Value = c.NewWatermark, RunId = run.Id, Epoch = run.FenceEpoch }, ct);
                    await logs.AppendAsync(runId, [new(DateTimeOffset.UtcNow, RunLogLevel.Info, $"Watermark advanced: {run.WatermarkColumn} = {c.NewWatermark}.")], ct);
                }
                run.WatermarkTo = c.NewWatermark;
            }
            else
            {
                run.WatermarkTo = run.WatermarkFrom;
                await logs.AppendAsync(runId, [new(DateTimeOffset.UtcNow, RunLogLevel.Info, "No new rows; watermark unchanged.")], ct);
            }
        }
        if (!string.IsNullOrEmpty(c.FailedStep)) run.CurrentStep = Trunc(c.FailedStep, 200);
        await FinishAsync(run, status, Trunc(c.Error, 4000), ct, agent, c.Retryable, beforeWrite: BeforeWrite(c.FailedStep));
        await alerts.GovernanceAsync(run, driftEvent, ct);
        if (status == RunStatus.Succeeded && c.Report is { } report)
        {
            await logs.AppendAsync(runId, [new(DateTimeOffset.UtcNow, RunLogLevel.Info, $"Report {report.FileName} received; emailing it to the report recipients.")], ct);
            await alerts.RunReportAsync(run, report, ct);
        }
    }

    /// <summary>The sweeper's error for a run whose agent stopped reporting.</summary>
    public static string LeaseExpiredError(string agentName) =>
        $"Agent {agentName} stopped reporting for {(LeaseDuration.TotalMinutes >= 1 ? $"{LeaseDuration.TotalMinutes:0} minutes" : $"{LeaseDuration.TotalSeconds:0} seconds")} (stopped, crashed or lost network). A load that had not committed is rolled back by the database.";

    /// <summary>The wording before 1.64.1, still on runs recorded by earlier versions.</summary>
    private static string LegacyLeaseExpiredError(string agentName) =>
        LeaseExpiredError(agentName).Replace("A load that had not committed is rolled back by the database.", "The target transaction is rolled back by the database.");

    public static bool LeaseExpired(RunRecord run) => run.Status == RunStatus.Failed && (run.Error == LeaseExpiredError(run.AgentName) || run.Error == LegacyLeaseExpiredError(run.AgentName));

    /// <summary>
    /// A result that arrives after the lease expired (the web server or the network was down while the agent finished).
    /// A success means the destination committed: it is recorded (watermark included) and the automatic retry, if it has not
    /// started, is cancelled, so the rows are not loaded twice. Returns true when the result should be applied.
    /// </summary>
    private async Task<bool> TakeBackAsync(RuntimeAgent agent, RunRecord run, RunCompletion c, CancellationToken ct)
    {
        if (c.Status != RunStatus.Succeeded || !LeaseExpired(run)) return false;
        var retry = (await runs.QueryAsync(new RunQuery { PipelineId = run.PipelineId, Take = 50 }, ct)).FirstOrDefault(r => r.RetryOfRunId == run.Id);
        if (retry is not null && retry.Status != RunStatus.Queued && c.Fenced)
        {
            // The destination recorded this commit in its ledger: the retry finds it there and writes nothing.
            await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning,
                $"Agent {agent.Name} reported after its lease had expired; the load had committed {c.RowsWritten:N0} row(s). Retry {retry.Id:N} had already started, " +
                "but the destination's commit ledger records this load, so the retry writes nothing and no row is loaded twice.")], ct);
            run.Status = RunStatus.Running;
            run.Error = "";
            return true;
        }
        if (retry is not null && retry.Status != RunStatus.Queued)
        {
            await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Error,
                $"Agent {agent.Name} reported after its lease had expired: the load committed {c.RowsWritten:N0} row(s), but retry {retry.Id:N} had already started. " +
                "If the write mode is Append, check the target for rows loaded twice.")], ct);
            return false;
        }
        if (retry is not null)
        {
            retry.Status = RunStatus.Cancelled;
            retry.EndedAt = DateTimeOffset.UtcNow;
            retry.Error = $"Not needed: run {run.Id:N} finished after all.";
            retry.CurrentStep = nameof(RunStatus.Cancelled);
            await runs.SaveAsync(retry, ct);
            await logs.AppendAsync(retry.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Info, retry.Error)], ct);
        }
        await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning,
            $"Agent {agent.Name} reported after its lease had expired; the load had committed, so the run is recorded as it finished" +
            (retry is null ? "." : $" and retry {retry.Id:N} was cancelled."))], ct);
        run.Status = RunStatus.Running;
        run.Error = "";
        return true;
    }

    /// <summary>
    /// A commit found in the destination's ledger that the control plane never recorded (its report was lost): that attempt
    /// is recorded as succeeded with what the ledger says it committed. The ledger, written in the load transaction, is the truth.
    /// </summary>
    private async Task ConfirmCommittedAsync(LedgerCommitInfo info, RunRecord by, CancellationToken ct)
    {
        if (info.AttemptId == by.Id) return;
        var attempt = await runs.GetAsync(info.AttemptId, ct);
        if (attempt is null || attempt.PipelineId != by.PipelineId || attempt.Status == RunStatus.Succeeded) return;
        var was = attempt.Status;
        attempt.Status = RunStatus.Succeeded;
        attempt.Error = "";
        attempt.Fenced = true;
        attempt.RowsInserted = info.Inserted;
        attempt.RowsUpdated = info.Updated;
        attempt.RowsWritten = info.Inserted + info.Updated;
        attempt.WatermarkTo = info.Watermark ?? attempt.WatermarkTo;
        attempt.CurrentStep = nameof(RunStatus.Succeeded);
        attempt.EndedAt ??= new DateTimeOffset(DateTime.SpecifyKind(info.CommittedAt, DateTimeKind.Utc));
        await runs.SaveAsync(attempt, ct);
        await logs.AppendAsync(attempt.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning,
            $"Recorded as succeeded (was {was}): the destination's commit ledger shows this attempt committed at {info.CommittedAt:yyyy-MM-dd HH:mm:ss} UTC " +
            $"({info.Inserted:N0} inserted, {info.Updated:N0} updated, {info.Deleted:N0} deleted{(info.Watermark is null ? "" : $", watermark {info.Watermark}")}). Its own report never arrived; found by run {by.Id:N}.")], ct);
        await logs.AppendAsync(by.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Info, $"Run {attempt.Id:N} was recorded as succeeded from the destination's commit ledger.")], ct);
    }

    /// <summary>Uploaded source file, only for a run this agent holds and only for files that run uses.</summary>
    public async Task<string?> ResolveFileAsync(RuntimeAgent agent, Guid runId, string token, CancellationToken ct = default)
    {
        var run = await runs.GetAsync(runId, ct);
        if (run is null || run.AgentId != agent.Id || run.Status != RunStatus.Running) return null;
        var package = await packages.LoadAsync(run.PipelineId, run.Version, ct);
        if (package is null) return null;
        foreach (var id in ConnectionIdsOf(Compiler.PackageSerializer.Read(package)))
        {
            var c = await connections.GetAsync(id, ct);
            if (c?.Settings.GetValueOrDefault(FileSettings.StoredFile) == token) return files.ResolvePath(token);
        }
        return null;
    }

    /// <summary>Source, target and every connection a lookup or union step of this package version reads.</summary>
    public static IReadOnlyList<Guid> ConnectionIdsOf(DataEngineering.Domain.Ir.IrPackage p) =>
        new[] { p.Pipeline.Source.ConnectionId, p.Pipeline.Target.ConnectionId }
            .Concat((p.Transformations.Steps ?? []).Where(s => s.Enabled && s.Other is not null).Select(s => s.Other!.ConnectionId))
            .Concat((p.Quality?.Rules ?? []).Where(r => r.Enabled && r.Reference is not null).Select(r => r.Reference!.ConnectionId))
            .Concat((p.Branches ?? []).SelectMany(b => b.Steps.Where(s => s.Enabled && s.Other is { BranchId: null }).Select(s => s.Other!.ConnectionId).Append(b.Target.ConnectionId)))
            .Where(id => id != Guid.Empty).Distinct().ToList();

    /// <summary>Why this failed run must not be retried automatically (at-least-once destination), or null.</summary>
    /// <summary>True when the agent's last phase (RunExecutor's state.Step) came before any row reached the target.</summary>
    internal static bool BeforeWrite(string? step) => step is "Starting" || step?.StartsWith("Extract:", StringComparison.Ordinal) == true || step == "Load: preflight";

    internal async Task<string?> UncertainDeliveryAsync(RunRecord run, CancellationToken ct)
    {
        if (await pipelines.GetAsync(run.PipelineId, ct) is not { } p) return null;
        if (await connections.GetAsync(p.Target.ConnectionId, ct) is not { } target) return null;
        var registry = (DataEngineering.Connectors.Abstractions.IConnectorRegistry?)services.GetService(typeof(DataEngineering.Connectors.Abstractions.IConnectorRegistry));
        DataEngineering.Connectors.Abstractions.IConnector? connector = null;
        if (registry is not null && registry.TryGet(target.ConnectorKey, out var c)) connector = c;
        var g = DataEngineering.Connectors.Abstractions.DeliveryGuarantees.For(connector, p.Target.WriteMode);
        return g == DataEngineering.Connectors.Abstractions.DeliveryGuarantee.AtLeastOnce
            ? $"Not retried automatically: {target.Name} ({p.Target.WriteMode}) cannot tell whether it already accepted this load, and a retry could add the rows twice. Check the destination, then run again."
            : null;
    }

    internal async Task FinishAsync(RunRecord run, RunStatus status, string error, CancellationToken ct, RuntimeAgent? agent = null, bool retryable = true, bool beforeWrite = false)
    {
        run.Status = status;
        run.Error = error;
        run.EndedAt = DateTimeOffset.UtcNow;
        if (status != RunStatus.Succeeded && run.CurrentStep.Length > 0 && !Enum.TryParse<RunStatus>(run.CurrentStep, out _)) run.FailedStep = run.CurrentStep;
        run.CurrentStep = status.ToString();
        run.LeaseExpiresAt = null;
        await runs.SaveAsync(run, ct);
        if (status == RunStatus.Succeeded && await pipelines.GetAsync(run.PipelineId, ct) is { StaleAlertedAt: not null } fresh)
        {
            fresh.StaleAlertedAt = null; // re-arms the freshness alert
            await pipelines.SaveAsync(fresh, ct);
        }
        var summary = $"{status}: read {run.RowsRead:N0}, written {run.RowsWritten:N0}, rejected {run.RowsRejected:N0}" +
                      (run.Duration is { } d ? $" in {d.TotalSeconds:N1} s" : "") + (error.Length > 0 ? $". {error}" : ".");
        await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, status == RunStatus.Succeeded ? RunLogLevel.Info : RunLogLevel.Error, summary)], ct);
        var quietCycle = run.Trigger == StreamService.Trigger && status == RunStatus.Succeeded && run.RowsRead == 0;
        Operations.AttentionService.Invalidate();   // the bell shows the finished run at once
        if (!quietCycle) await auditLog.WriteAsync(new AuditEntry
        {
            Actor = agent is null ? "system" : $"agent:{agent.Name}", Action = "run.finish", Target = run.PipelineName,
            Details = $"run {run.Id:N} {summary}", Success = status == RunStatus.Succeeded, CorrelationId = run.Id.ToString("N")[..12]
        }, ct);

        var retryQueued = false;
        // A retry is automatic only where it cannot load rows twice: an at-least-once destination (Append to a target without
        // a commit ledger, a create-only API) may already have accepted this load before the failure, so a person decides.
        // A failure in a phase before the load began (opening the source, preflight) wrote nothing, so it is safe to retry.
        string? uncertain = null;
        if (status == RunStatus.Failed && retryable && !beforeWrite && run.Attempt < run.MaxAttempts) uncertain = await UncertainDeliveryAsync(run, ct);
        if (uncertain is not null)
            await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning, uncertain)], ct);
        else if (status == RunStatus.Failed && retryable && run.Attempt < run.MaxAttempts)
        {
            var delay = (await settings.GetAsync(ct)).Runtime.RetryDelaySeconds;
            var next = new RunRecord
            {
                PipelineId = run.PipelineId, PipelineName = run.PipelineName, Version = run.Version, RequestedBy = run.RequestedBy,
                Trigger = $"Automatic retry {run.Attempt + 1}/{run.MaxAttempts}", Attempt = run.Attempt + 1, MaxAttempts = run.MaxAttempts,
                RetryOfRunId = run.Id, LoadKey = run.EffectiveLoadKey, NotBefore = DateTimeOffset.UtcNow.AddSeconds(delay), WatermarkColumn = run.WatermarkColumn, Pool = run.Pool,
                BackfillId = run.BackfillId, PartitionColumn = run.PartitionColumn, PartitionFrom = run.PartitionFrom, PartitionTo = run.PartitionTo, MaxParallel = run.MaxParallel,
                AggregateId = run.AggregateId, ScenarioId = run.ScenarioId, Params = run.Params,
            };
            await runs.SaveAsync(next, ct);
            retryQueued = true;
            await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning, $"Retry {next.Attempt} of {next.MaxAttempts} queued as run {next.Id:N}, starting in {delay} s.")], ct);
            await logs.AppendAsync(next.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Info, $"Automatic retry of run {run.Id:N} after: {error}")], ct);
        }
        else if (status == RunStatus.Failed && !retryable && run.Attempt < run.MaxAttempts)
        {
            await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning, "Not retried: this failure needs a design or data fix, not another attempt.")], ct);
        }
        if (run.ScenarioId is { } scenarioId)
            Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Operations.ScenarioNotifications>(services)?.Notify(scenarioId);
        if (run.BackfillId is { } bf)
        {
            await Operations.BackfillAppService.RollUpAsync(backfills, runs, bf, ct);
            if (await backfills.GetAsync(bf, ct) is { Status: BackfillStatus.Succeeded } done && done.EndedAt > DateTimeOffset.UtcNow.AddMinutes(-1)
                && await pipelines.GetAsync(run.PipelineId, ct) is { } bw)
                await QueueDependentsAsync(bw, run, ct);
        }
        if (run.AggregateId is { } ag) await Operations.AggregateLayerService.OnRunFinishedAsync(aggregates, run, status, ct);
        // Dependents: aggregates that read the table this run wrote recompute the periods it changed.
        if (status == RunStatus.Succeeded && run.AggregateId is null && await pipelines.GetAsync(run.PipelineId, ct) is { } writer)
            await Operations.AggregateLayerService.OnSourceChangedAsync(aggregates, logs, writer, run, ct);
        // Streams continue (or pause) after each cycle.
        if (Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<StreamService>(services) is { } stream)
        {
            try { await stream.OnRunFinishedAsync(run, status, retryQueued, ct); }
            catch (AppException ex) { await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Warning, $"Streaming could not queue the next cycle: {ex.Message} The scheduler will try again.")], ct); }
        }
        // Lineage to an OpenLineage endpoint, when one is set (quiet stream cycles change nothing and are not sent).
        if (!quietCycle && Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Governance.LineageExportService>(services) is { } lineage)
            await lineage.OnRunFinishedAsync(run, status, ct);
        // Rolling aggregates refresh every few minutes, streams every few seconds: only their failures alert.
        var quietSuccess = status == RunStatus.Succeeded && (run.AggregateId is not null || run.Trigger == StreamService.Trigger);
        if (run.BackfillId is null && !quietSuccess) await alerts.RunFinishedAsync(run, retryQueued, ct);
    }

    private Task Audit(RuntimeAgent agent, string action, string target, string details, bool ok, CancellationToken ct) =>
        auditLog.WriteAsync(new AuditEntry { Actor = $"agent:{agent.Name}", Action = action, Target = target, Details = details, Success = ok }, ct);

    private static string Trunc(string? s, int max) => s is null ? "" : s.Length <= max ? s : s[..max];
}

/// <summary>Fails runs whose agent stopped reporting, so a crashed agent never leaves a run "Running" forever.</summary>
public sealed class RunLeaseSweeper(IServiceProvider services, ILogger<RunLeaseSweeper> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = DateTimeOffset.UtcNow;
        while (!stoppingToken.IsCancellationRequested)
        {
            IReadOnlyList<Tenant> tenants = [new(TenantContext.Default, "", "", true)];
            try { tenants = await ((ITenantDirectory)services.GetService(typeof(ITenantDirectory))!).ListAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Could not list tenants"); }
            foreach (var tenant in tenants.Where(t => t.IsActive))
            using (TenantContext.Use(tenant.Id))
            try
            {
                using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(services);
                var sp = scope.ServiceProvider;
                var runs = (IRunRepository)sp.GetService(typeof(IRunRepository))!;
                var gateway = (AgentGateway)sp.GetService(typeof(AgentGateway))!;
                var alerts = (Operations.RunAlerts)sp.GetService(typeof(Operations.RunAlerts))!;
                await alerts.CheckAgentsAsync((IAgentRepository)sp.GetService(typeof(IAgentRepository))!, stoppingToken);
                // After a restart agents get one lease period to report again: while this server was down they could not.
                if (DateTimeOffset.UtcNow - started < AgentGateway.LeaseDuration) continue;
                foreach (var run in (await runs.QueryAsync(new RunQuery { Statuses = [RunStatus.Running] }, stoppingToken)).Where(r => r.LeaseExpiresAt < DateTimeOffset.UtcNow))
                {
                    log.LogWarning("Run {RunId} lease expired on agent {Agent}", run.Id, run.AgentName);
                    await gateway.FinishAsync(run, RunStatus.Failed, AgentGateway.LeaseExpiredError(run.AgentName), stoppingToken);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Run lease sweep failed");
            }
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
    }
}
