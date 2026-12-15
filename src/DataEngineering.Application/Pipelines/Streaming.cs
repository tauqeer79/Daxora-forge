using System.Text.Json;
using DataEngineering.Domain;

namespace DataEngineering.Application.Pipelines;

/// <summary>Running totals of a pipeline's stream (kept in shared state, so every web server shows them).</summary>
public sealed record StreamStats(DateTimeOffset Since, long Cycles, long RowsWritten, DateTimeOffset? LastCycleAt, DateTimeOffset? LastChangeAt, long LastRows);

public sealed record StreamView(bool On, int? Seconds, string PausedReason, StreamStats? Stats, bool Stalled);

/// <summary>
/// Near real-time change capture: a change-tracking pipeline runs again a few seconds after each successful run, so
/// changes land within seconds plus the run time. Each cycle is an ordinary run (same package, transaction and
/// position rules); cycles that found nothing are not kept, and only the latest stream runs stay in history.
/// A failure (after its automatic retries) pauses the stream and alerts as usual. The scheduler restarts a stream that
/// has no run queued (after a restart or a lost hand-off).
/// </summary>
public sealed class StreamService(IPipelineRepository pipelines, IRunRepository runs, IRunLogStore runLogs, RunAppService runService, ISettingsStore settings,
    ISharedState shared, AccessGuard guard, AuditWriter audit, Platform.ProjectService projectScope)
{
    public const string Trigger = "Stream";
    public const int MinSeconds = 5, MaxSeconds = 3600, KeepRuns = 100;
    public static readonly int[] Choices = [5, 10, 30, 60, 300];

    static string Key(Guid id) => "stream:" + id.ToString("N");

    public async Task<StreamStats?> StatsAsync(Guid pipelineId, CancellationToken ct = default) =>
        await shared.GetAsync(Key(pipelineId), ct) is { } json ? JsonSerializer.Deserialize<StreamStats>(json) : null;

    /// <summary>A stream is stalled when it should be running but no cycle finished for ten intervals (at least five minutes).</summary>
    public static bool IsStalled(PipelineDefinition p, StreamStats? s, DateTimeOffset now) =>
        p.StreamSeconds is { } sec && p.StreamPausedReason.Length == 0 && s?.LastCycleAt is { } last
        && now - last > TimeSpan.FromSeconds(Math.Max(300, sec * 10));

    public async Task<StreamView> ViewAsync(Guid pipelineId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireOpenAsync(p.ProjectId, ct);
        var stats = await StatsAsync(p.Id, ct);
        return new(p.StreamSeconds is not null && p.StreamPausedReason.Length == 0, p.StreamSeconds, p.StreamPausedReason, stats, IsStalled(p, stats, DateTimeOffset.UtcNow));
    }

    public async Task StartAsync(Guid pipelineId, int seconds, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireRunAsync(p.ProjectId, ct);
        if (p.LoadMode != LoadMode.ChangeTracking) throw new ValidationException("Streaming reads changes, so the pipeline's load mode must be Change tracking (CDC).");
        if (seconds is < MinSeconds or > MaxSeconds) throw new ValidationException($"Choose an interval between {MinSeconds} seconds and an hour.");
        var version = RunAppService.VersionToRun(p, (await settings.GetAsync(ct)).Application.EnvironmentName, scheduled: true, out var why)
                      ?? throw new ValidationException(why + " Streaming runs the deployed version, like schedules.");
        p.StreamSeconds = seconds;
        p.StreamPausedReason = "";
        await pipelines.SaveAsync(p, ct);
        if (await StatsAsync(p.Id, ct) is null) await SaveStatsAsync(p.Id, new(DateTimeOffset.UtcNow, 0, 0, null, null, 0), ct);
        if ((await runs.QueryAsync(new RunQuery { PipelineId = p.Id, ActiveOnly = true, Take = 1 }, ct)).Count == 0)
            await runService.QueueAsync(p, version, Trigger, user.UserName, ct);
        await audit.WriteAsync(user.UserName, "stream.start", p.Name, $"every {seconds} s, version {version}", ct: ct);
    }

    public async Task StopAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireRunAsync(p.ProjectId, ct);
        p.StreamSeconds = null;
        p.StreamPausedReason = "";
        await pipelines.SaveAsync(p, ct);
        // A cycle waiting to start is cancelled; a running one finishes and is not followed by another.
        foreach (var r in await runs.QueryAsync(new RunQuery { PipelineId = p.Id, Statuses = [RunStatus.Queued], Trigger = Trigger }, ct))
        {
            r.Status = RunStatus.Cancelled; r.EndedAt = DateTimeOffset.UtcNow; r.Error = "Streaming stopped.";
            await runs.SaveAsync(r, ct);
        }
        await audit.WriteAsync(user.UserName, "stream.stop", p.Name, "", ct: ct);
    }

    /// <summary>After every finished run: continue the stream, or pause it; keep history short.</summary>
    internal async Task OnRunFinishedAsync(RunRecord run, RunStatus status, bool retryQueued, CancellationToken ct)
    {
        var p = await pipelines.GetAsync(run.PipelineId, ct);
        if (p?.StreamSeconds is not { } seconds || p.StreamPausedReason.Length > 0) return;
        var now = DateTimeOffset.UtcNow;
        if (status == RunStatus.Succeeded)
        {
            var s = await StatsAsync(p.Id, ct) ?? new(now, 0, 0, null, null, 0);
            await SaveStatsAsync(p.Id, s with
            {
                Cycles = s.Cycles + 1, RowsWritten = s.RowsWritten + run.RowsWritten, LastCycleAt = now,
                LastChangeAt = run.RowsRead > 0 ? now : s.LastChangeAt, LastRows = run.RowsWritten,
            }, ct);
            // Quiet cycles are not kept; at most the latest KeepRuns stream runs stay in history.
            if (run.Trigger == Trigger && run.RowsRead == 0 && run.RowsRejected == 0)
            {
                await runs.RemoveFinishedAsync(r => r.Id == run.Id, ct);
                await runLogs.DeleteAsync(run.Id, ct);
            }
            var old = (await runs.QueryAsync(new RunQuery { PipelineId = p.Id, Trigger = Trigger, FinishedOnly = true, Skip = KeepRuns, Take = 500 }, ct)).Select(r => r.Id).ToHashSet();
            if (old.Count > 0)
            {
                await runs.RemoveFinishedAsync(r => old.Contains(r.Id), ct);
                foreach (var id in old) await runLogs.DeleteAsync(id, ct);
            }
            if (p.IsDisabled || p.LoadMode != LoadMode.ChangeTracking || p.DeployedVersion is not { } v) return;
            var next = await runService.QueueAsync(p, v, Trigger, "stream", ct);
            next.NotBefore = now.AddSeconds(seconds);
            await runs.SaveAsync(next, ct);
        }
        else if (status == RunStatus.Failed && !retryQueued)
        {
            p.StreamPausedReason = run.Error.Length > 0 ? (run.Error.Length > 300 ? run.Error[..300] + "…" : run.Error) : "A run failed.";
            await pipelines.SaveAsync(p, ct);
        }
    }

    /// <summary>Scheduler safety net: a stream with nothing queued or running (server restart, lost hand-off) gets its next cycle.</summary>
    public async Task<int> TickAsync(DateTimeOffset now, CancellationToken ct)
    {
        var started = 0;
        var active = (await runs.QueryAsync(RunQuery.Active, ct)).Select(r => r.PipelineId).ToHashSet();
        foreach (var p in (await pipelines.ListAsync(ct)).Where(p => p.StreamSeconds is not null && p.StreamPausedReason.Length == 0 && !active.Contains(p.Id)))
        {
            if (p.IsDisabled || p.LoadMode != LoadMode.ChangeTracking || p.DeployedVersion is not { } v) continue;
            var s = await StatsAsync(p.Id, ct);
            if (s?.LastCycleAt is { } last && now - last < TimeSpan.FromSeconds(p.StreamSeconds!.Value * 2 + 30)) continue;
            try { await runService.QueueAsync(p, v, Trigger, "stream", ct); started++; }
            catch (ValidationException) { /* a run was queued meanwhile */ }
        }
        return started;
    }

    private Task SaveStatsAsync(Guid id, StreamStats s, CancellationToken ct) => shared.SetAsync(Key(id), JsonSerializer.Serialize(s), null, ct);
}
