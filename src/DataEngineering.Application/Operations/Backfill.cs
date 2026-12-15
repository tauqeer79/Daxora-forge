using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

public sealed record BackfillPartitionView(DateTime From, DateTime To, string Label, RunRecord? Run, int Attempts);

public sealed record BackfillView(Backfill Backfill, IReadOnlyList<BackfillPartitionView> Partitions)
{
    public int Done => Partitions.Count(p => p.Run?.Status == RunStatus.Succeeded);
    public int Failed => Partitions.Count(p => p.Run?.Status is RunStatus.Failed or RunStatus.Cancelled);
    public int Running => Partitions.Count(p => p.Run?.Status == RunStatus.Running);
    public long RowsWritten => Partitions.Sum(p => p.Run?.RowsWritten ?? 0);
}

/// <summary>
/// Backfills: reload a date range of a pipeline's output one partition at a time. Each partition is its own run (its own
/// load transaction, log and retries), runs on any agent, and at most MaxParallel of one backfill run at once. With
/// write mode Replace a partition run deletes and reloads only its date range. Backfill runs never move the
/// incremental watermark.
/// </summary>
public sealed class BackfillAppService(IBackfillRepository repo, IRunRepository runs, IRunLogStore logs, IPipelineRepository pipelines,
    IConnectionRepository connections, IPackageStore packages, ISettingsStore settings, AccessGuard guard, AuditWriter audit, Platform.ProjectService projects)
{
    public const int MaxParallelLimit = 8;
    /// <summary>Destinations whose writers can replace one date range in a transaction.</summary>
    public static readonly string[] DatabaseTargets = ["sqlserver", "postgresql", "mysql", "oracle"];

    public async Task<Backfill> StartAsync(Guid pipelineId, DateTime from, DateTime to, PartitionGrain grain, int maxParallel, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projects.RequireRunAsync(p.ProjectId, ct);
        if (string.IsNullOrWhiteSpace(p.PartitionColumn)) throw new ValidationException("Choose the partition column in the pipeline's load policy, save, and try again.");
        if (maxParallel is < 1 or > MaxParallelLimit) throw new ValidationException($"Run 1 to {MaxParallelLimit} partitions at a time.");
        var env = (await settings.GetAsync(ct)).Application.EnvironmentName;
        var version = Pipelines.RunAppService.VersionToRun(p, env, scheduled: false, out var why) ?? throw new ValidationException(why);
        var bytes = await packages.LoadAsync(p.Id, version, ct) ?? throw new ValidationException($"Version {version} has no stored package.");
        var pkg = Compiler.PackageSerializer.Read(bytes);
        var col = p.PartitionColumn.Trim();
        if (!pkg.Transformations.Columns.Any(c => string.Equals(c.TargetName, col, StringComparison.OrdinalIgnoreCase))
            || !(pkg.Transformations.Output ?? []).Any(o => string.Equals(o.Name, col, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"Version {version} does not map and output {col}. Save (and deploy) the pipeline with the partition column first.");
        var target = pkg.Pipeline.Target;
        if (!DatabaseTargets.Contains(target.ConnectorKey))
            throw new ValidationException("Backfills load into a database (SQL Server, PostgreSQL, MySQL or Oracle), where each partition commits on its own.");
        if (target.WriteMode is not (WriteMode.Replace or WriteMode.Append or WriteMode.Upsert))
            throw new ValidationException($"Write mode {target.WriteMode} cannot load one partition at a time; use Replace (reload each range), Append or Upsert.");
        if (pkg.Pipeline.Load.Mode == nameof(LoadMode.ChangeTracking)) throw new ValidationException("Change-tracking pipelines read changes, not date ranges; they cannot be backfilled.");
        if ((await runs.QueryAsync(new RunQuery { PipelineId = p.Id, ActiveOnly = true, Take = 1 }, ct)).Count > 0)
            throw new ValidationException($"'{p.Name}' already has a queued or running run. Wait for it, or cancel it.");
        List<(DateTime From, DateTime To)> parts;
        try { parts = Partitions.Split(from, to, grain); }
        catch (ArgumentException ex) { throw new ValidationException(ex.Message); }

        var b = new Backfill
        {
            PipelineId = p.Id, PipelineName = p.Name, Version = version, PartitionColumn = col, From = from.Date, To = to.Date, Grain = grain,
            MaxParallel = maxParallel, Partitions = parts.Count, CreatedBy = user.UserName,
        };
        await repo.SaveAsync(b, ct);
        var retries = (await settings.GetAsync(ct)).Runtime.MaxRetries;
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < parts.Count; i++)
            await QueuePartitionAsync(p, b, parts[i].From, parts[i].To, $"Backfill {Partitions.Label(parts[i].From, parts[i].To, grain)} ({i + 1}/{parts.Count})",
                user.UserName, retries + 1, now.AddTicks(i), ct);
        var conn = (await connections.GetAsync(target.ConnectionId, ct))?.Name ?? "the destination";
        await audit.WriteAsync(user.UserName, "backfill.start", p.Name,
            $"{parts.Count} {grain.ToString().ToLowerInvariant()} partition(s) of {col} from {b.From:yyyy-MM-dd} to {b.To:yyyy-MM-dd}, {maxParallel} at a time, version {version}, {target.WriteMode} into {conn}", ct: ct);
        return b;
    }

    private async Task QueuePartitionAsync(PipelineDefinition p, Backfill b, DateTime from, DateTime to, string trigger, string by, int attempts, DateTimeOffset queuedAt, CancellationToken ct)
    {
        var run = new RunRecord
        {
            PipelineId = p.Id, PipelineName = p.Name, Version = b.Version, RequestedBy = by, Trigger = trigger, MaxAttempts = attempts, Pool = p.AgentPool.Trim(),
            QueuedAt = queuedAt, BackfillId = b.Id, PartitionColumn = b.PartitionColumn, PartitionFrom = from, PartitionTo = to, MaxParallel = b.MaxParallel,
        };
        await runs.SaveAsync(run, ct);
        await logs.AppendAsync(run.Id, [new(DateTimeOffset.UtcNow, RunLogLevel.Info, $"Queued by {by}: {trigger}, {b.PartitionColumn} from {from:yyyy-MM-dd} up to {to:yyyy-MM-dd}.")], ct);
    }

    public async Task<IReadOnlyList<BackfillView>> ListAsync(Guid? pipelineId = null, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        var defs = (await pipelines.ListAsync(ct)).ToDictionary(p => p.Id);
        var list = new List<BackfillView>();
        foreach (var b in (await repo.ListAsync(ct)).Where(b => (pipelineId is null || b.PipelineId == pipelineId) && (!defs.TryGetValue(b.PipelineId, out var d) ? scope.Focus is null : scope.Sees(d.ProjectId))))
            list.Add(View(b, await runs.QueryAsync(new RunQuery { BackfillId = b.Id }, ct)));
        return list;
    }

    public async Task<BackfillView> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var b = await repo.GetAsync(id, ct) ?? throw new NotFoundException("The backfill no longer exists.");
        if (await pipelines.GetAsync(b.PipelineId, ct) is { } p && !(await projects.ScopeAsync(ct)).CanOpen(p.ProjectId)) throw new NotFoundException("The backfill no longer exists.");
        return View(b, await runs.QueryAsync(new RunQuery { BackfillId = b.Id }, ct));
    }

    private static BackfillView View(Backfill b, IReadOnlyList<RunRecord> all)
    {
        var mine = all.Where(r => r.BackfillId == b.Id && r.PartitionFrom is not null).GroupBy(r => (r.PartitionFrom!.Value, r.PartitionTo!.Value)).ToDictionary(g => g.Key, g => g.ToList());
        var parts = Partitions.Split(b.From, b.To, b.Grain).Select(x =>
        {
            var runsOf = mine.GetValueOrDefault((x.From, x.To)) ?? [];
            return new BackfillPartitionView(x.From, x.To, Partitions.Label(x.From, x.To, b.Grain), runsOf.MaxBy(r => r.QueuedAt), runsOf.Count);
        }).ToList();
        return new(b, parts);
    }

    /// <summary>Queued partitions are cancelled at once; running ones are asked to stop (their transaction rolls back).</summary>
    public async Task CancelAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var view = await GetAsync(id, ct);
        await projects.RequireRunAsync((await pipelines.GetAsync(view.Backfill.PipelineId, ct))?.ProjectId, ct);
        var n = 0;
        foreach (var r in await runs.QueryAsync(new RunQuery { BackfillId = id, ActiveOnly = true }, ct))
        {
            if (r.Status == RunStatus.Queued) { r.Status = RunStatus.Cancelled; r.EndedAt = DateTimeOffset.UtcNow; r.Error = $"Backfill cancelled by {user.UserName}."; r.CurrentStep = "Cancelled"; }
            else r.CancelRequested = true;
            await runs.SaveAsync(r, ct);
            n++;
        }
        await RollUpAsync(repo, runs, id, ct);
        await audit.WriteAsync(user.UserName, "backfill.cancel", view.Backfill.PipelineName, $"{n} unfinished partition run(s)", ct: ct);
    }

    /// <summary>Queues failed and cancelled partitions again (same version and parallelism).</summary>
    public async Task<int> RetryFailedAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var view = await GetAsync(id, ct);
        await projects.RequireRunAsync((await pipelines.GetAsync(view.Backfill.PipelineId, ct))?.ProjectId, ct);
        if (view.Partitions.Any(x => x.Run is { IsFinished: false })) throw new ValidationException("Some partitions are still queued or running; retry when they finish.");
        var p = await pipelines.GetAsync(view.Backfill.PipelineId, ct) ?? throw new NotFoundException("The pipeline was deleted.");
        if (p.IsDisabled) throw new ValidationException($"'{p.Name}' is disabled.");
        var retry = view.Partitions.Where(x => x.Run is null || x.Run.Status is RunStatus.Failed or RunStatus.Cancelled).ToList();
        if (retry.Count == 0) throw new ValidationException("No failed or cancelled partitions to retry.");
        var attempts = (await settings.GetAsync(ct)).Runtime.MaxRetries + 1;
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < retry.Count; i++)
            await QueuePartitionAsync(p, view.Backfill, retry[i].From, retry[i].To, $"Backfill retry {retry[i].Label}", user.UserName, attempts, now.AddTicks(i), ct);
        view.Backfill.Status = BackfillStatus.Running;
        view.Backfill.EndedAt = null;
        await repo.SaveAsync(view.Backfill, ct);
        await audit.WriteAsync(user.UserName, "backfill.retry", p.Name, $"{retry.Count} partition(s)", ct: ct);
        return retry.Count;
    }

    /// <summary>Updates the backfill's status from its latest run per partition (called when a partition run finishes).</summary>
    public static async Task RollUpAsync(IBackfillRepository repo, IRunRepository runs, Guid id, CancellationToken ct)
    {
        var b = await repo.GetAsync(id, ct);
        if (b is null) return;
        var latest = (await runs.QueryAsync(new RunQuery { BackfillId = id }, ct)).GroupBy(r => r.PartitionFrom).Select(g => g.MaxBy(r => r.QueuedAt)!).ToList();
        var status = latest.Count < b.Partitions || latest.Any(r => !r.IsFinished) ? BackfillStatus.Running
            : latest.All(r => r.Status == RunStatus.Succeeded) ? BackfillStatus.Succeeded
            : latest.Any(r => r.Status == RunStatus.Failed) ? BackfillStatus.Failed : BackfillStatus.Cancelled;
        if (status == b.Status) return;
        b.Status = status;
        b.EndedAt = status == BackfillStatus.Running ? null : DateTimeOffset.UtcNow;
        await repo.SaveAsync(b, ct);
    }
}
