using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

public enum FreshnessState { Fresh, Due, Stale, Never, NoTarget }

public sealed record FreshnessRow(Guid PipelineId, string Pipeline, string Destination, int? TargetHours, DateTimeOffset? LastSuccessAt, Guid? LastSuccessRunId,
    long LastRowsWritten, RunStatus? LastStatus, DateTimeOffset? LastRunAt, Guid? LastRunId, bool? LastReconcilePassed, FreshnessState State, string Note)
{
    public TimeSpan? Age => LastSuccessAt is null ? null : DateTimeOffset.UtcNow - LastSuccessAt.Value;
}

/// <summary>
/// How current each destination is: the last successful load against the pipeline's freshness target.
/// Fresh: within the target. Due: past 80% of it. Stale: past it. One email per stale period.
/// </summary>
public sealed class FreshnessService(IPipelineRepository pipelines, IRunRepository runs, ISettingsStore settings, RunAlerts alerts, AccessGuard guard, Platform.ProjectService projectScope)
{
    public async Task<IReadOnlyList<FreshnessRow>> BoardAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return await ComputeAsync(DateTimeOffset.UtcNow, ct);
    }

    public static FreshnessState Classify(int? targetHours, DateTimeOffset? lastSuccess, DateTimeOffset now)
    {
        if (targetHours is null) return FreshnessState.NoTarget;
        if (lastSuccess is null) return FreshnessState.Never;
        var age = (now - lastSuccess.Value).TotalHours;
        return age > targetHours ? FreshnessState.Stale : age > targetHours * 0.8 ? FreshnessState.Due : FreshnessState.Fresh;
    }

    internal async Task<List<FreshnessRow>> ComputeAsync(DateTimeOffset now, CancellationToken ct)
    {
        var lastOk = (await runs.LatestPerPipelineAsync(new RunQuery { Statuses = [RunStatus.Succeeded] }, ct)).ToDictionary(r => r.PipelineId);
        var lastDone = (await runs.LatestPerPipelineAsync(new RunQuery { FinishedOnly = true }, ct)).ToDictionary(r => r.PipelineId);
        var activeIds = (await runs.QueryAsync(RunQuery.Active, ct)).Select(r => r.PipelineId).ToHashSet();
        var rows = new List<FreshnessRow>();
        var scope = await projectScope.ScopeAsync(ct);   // background checks have no user and see everything
        foreach (var p in (await pipelines.ListAsync(ct)).Where(p => !p.IsDisabled && scope.Sees(p.ProjectId)))
        {
            var ok = lastOk.GetValueOrDefault(p.Id);
            var last = lastDone.GetValueOrDefault(p.Id);
            var state = Classify(p.FreshnessHours, ok?.EndedAt, now);
            var note = state switch
            {
                FreshnessState.Stale => $"No successful load for {Ago(now - ok!.EndedAt!.Value)} (target: every {Hours(p.FreshnessHours!.Value)}).",
                FreshnessState.Due => $"Next load is due soon (target: every {Hours(p.FreshnessHours!.Value)}).",
                FreshnessState.Never => "Never loaded successfully.",
                FreshnessState.NoTarget => "No freshness target set (pipeline › Load policy).",
                _ => $"Within target (every {Hours(p.FreshnessHours!.Value)}).",
            };
            if (last is not null && last.Status == RunStatus.Failed && state != FreshnessState.NoTarget) note += " The last run failed.";
            if (activeIds.Contains(p.Id)) note += " A run is queued or running.";
            rows.Add(new(p.Id, p.Name, $"{p.Target.Schema}.{p.Target.Table}".Trim('.'), p.FreshnessHours, ok?.EndedAt, ok?.Id, ok?.RowsWritten ?? 0,
                last?.Status, last?.EndedAt, last?.Id, ok?.ReconcilePassed, state, note));
        }
        return rows.OrderBy(r => r.State switch { FreshnessState.Stale => 0, FreshnessState.Never => 1, FreshnessState.Due => 2, FreshnessState.Fresh => 3, _ => 4 })
                   .ThenBy(r => r.Pipeline, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Scheduler pass: one alert per stale period per pipeline; the next successful load re-arms it.</summary>
    public async Task<int> CheckAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var sent = 0;
        var byId = (await pipelines.ListAsync(ct)).ToDictionary(p => p.Id);
        foreach (var row in await ComputeAsync(now, ct))
        {
            var p = byId[row.PipelineId];
            if (row.State is FreshnessState.Stale or FreshnessState.Never && p.FreshnessHours is not null)
            {
                // "Never" alerts only once the pipeline has existed longer than its target.
                if (row.State == FreshnessState.Never && (now - p.CreatedAt).TotalHours <= p.FreshnessHours) continue;
                if (p.StaleAlertedAt is not null) continue;
                p.StaleAlertedAt = now;
                await pipelines.SaveAsync(p, ct);
                await alerts.StaleAsync(p, row, ct);
                sent++;
            }
        }
        return sent;
    }

    public static string Hours(int h) => h % 24 == 0 ? (h == 24 ? "day" : $"{h / 24} days") : h == 1 ? "hour" : $"{h} hours";
    public static string Ago(TimeSpan t) => t.TotalDays >= 2 ? $"{t.TotalDays:0} days" : t.TotalHours >= 2 ? $"{t.TotalHours:0} hours" : $"{Math.Max(1, t.TotalMinutes):0} minutes";
}
