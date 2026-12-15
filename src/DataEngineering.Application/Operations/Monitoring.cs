using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

public sealed record AgentStatusRow(RuntimeAgent Agent, RunRecord? CurrentRun);

public sealed record PipelineHealth(PipelineDefinition Pipeline, int Runs, int Succeeded, int Failed, TimeSpan? AverageDuration, TimeSpan? LongestDuration,
    RunRecord? LastRun, DateTimeOffset? NextScheduled)
{
    public double? SuccessRate => Succeeded + Failed == 0 ? null : 100.0 * Succeeded / (Succeeded + Failed);
}

public sealed record MonitoringView(
    DateTimeOffset At,
    IReadOnlyList<RunRecord> Active,
    IReadOnlyList<AgentStatusRow> Agents,
    IReadOnlyList<PipelineHealth> Health,
    IReadOnlyList<PipelineSchedule> Upcoming,
    IReadOnlyList<RunRecord> RecentFailures,
    SchedulerStatus Scheduler,
    int QueuedWaitingForAgent);

public sealed class MonitoringService(IRunRepository runs, IAgentRepository agents, IPipelineRepository pipelines, IScheduleRepository schedules,
    SchedulerStatus scheduler, AccessGuard guard, Platform.ProjectService projectScope)
{
    public async Task<MonitoringView> GetAsync(int days = 7, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var now = DateTimeOffset.UtcNow;
        var visible = await projectScope.PipelineFilterAsync(ct);
        // The window of days shown, the queue, and each pipeline's latest run — not the whole history.
        var all = (await runs.QueryAsync(new RunQuery { QueuedSince = now.AddDays(-Math.Max(days, 1)) }, ct)).Where(r => visible(r.PipelineId)).ToList();
        var active = (await runs.QueryAsync(RunQuery.Active, ct)).Where(r => visible(r.PipelineId)).OrderBy(r => r.QueuedAt).ToList();
        var latest = (await runs.LatestPerPipelineAsync(new RunQuery(), ct)).ToDictionary(r => r.PipelineId);
        var agentList = (await agents.ListAsync(ct)).Where(a => !a.IsRevoked).OrderByDescending(a => a.IsOnline).ThenBy(a => a.Name).ToList();
        var sched = (await schedules.ListAsync(ct)).Where(s => s.Enabled && s.NextRunAt is not null && visible(s.PipelineId)).ToList();
        var window = all.Where(r => r.QueuedAt > now.AddDays(-days)).ToList();

        var health = (await pipelines.ListAsync(ct)).Where(p => visible(p.Id)).Select(p =>
        {
            var mine = window.Where(r => r.PipelineId == p.Id).ToList();
            var durations = mine.Where(r => r.Status == RunStatus.Succeeded && r.Duration is not null).Select(r => r.Duration!.Value).ToList();
            return new PipelineHealth(p, mine.Count, mine.Count(r => r.Status == RunStatus.Succeeded), mine.Count(r => r.Status == RunStatus.Failed),
                durations.Count == 0 ? null : TimeSpan.FromTicks((long)durations.Average(d => d.Ticks)),
                durations.Count == 0 ? null : durations.Max(),
                latest.GetValueOrDefault(p.Id),
                sched.Where(s => s.PipelineId == p.Id).Min(s => s.NextRunAt));
        }).OrderBy(h => h.SuccessRate ?? 101).ThenBy(h => h.Pipeline.Name, StringComparer.OrdinalIgnoreCase).ToList();

        return new(now, active,
            agentList.Select(a => new AgentStatusRow(a, active.FirstOrDefault(r => r.AgentId == a.Id && r.Status == RunStatus.Running))).ToList(),
            health,
            sched.OrderBy(s => s.NextRunAt).Take(10).ToList(),
            all.Where(r => r.Status == RunStatus.Failed).OrderByDescending(r => r.EndedAt ?? r.QueuedAt).Take(10).ToList(),
            scheduler,
            agentList.Any(a => a.IsOnline) ? 0 : active.Count(r => r.Status == RunStatus.Queued));
    }
}
