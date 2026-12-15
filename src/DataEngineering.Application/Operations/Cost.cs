using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

public sealed record PipelineCost(Guid PipelineId, string Name, string Kind, int Runs, int Failed, double AgentMinutes, double AvgMinutes, long RowsRead, long RowsWritten,
    double SharePercent, double QueueMinutes, LoadMode LoadMode);

public sealed record CostTip(string Pipeline, Guid PipelineId, string Text);

public sealed record CostReport(int Days, double TotalAgentHours, int TotalRuns, int FailedRuns, double FailedAgentHours, long RowsRead,
    IReadOnlyList<PipelineCost> Pipelines, IReadOnlyList<double> MinutesByHour, IReadOnlyList<double> QueueByHour, IReadOnlyList<CostTip> Tips, string TimeZone);

/// <summary>
/// Where the platform's time goes: agent minutes, rows and failures per pipeline over a period, busy hours of the day,
/// and concrete suggestions (switch a heavy full load to incremental, move work out of the busiest hour, stop wasted failures).
/// Computed from run history only.
/// </summary>
public sealed class CostService(IRunRepository runs, IPipelineRepository pipelines, ISettingsStore settings, AccessGuard guard, Platform.ProjectService projects)
{
    public async Task<CostReport> ReportAsync(int days = 30, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        days = Math.Clamp(days, 1, 365);
        var tzId = (await settings.GetAsync(ct)).Application.TimeZone;
        TimeZoneInfo tz; try { tz = TimeZoneInfo.FindSystemTimeZoneById(tzId); } catch { tz = TimeZoneInfo.Utc; }
        var scope = await projects.ScopeAsync(ct);
        var defs = (await pipelines.ListAsync(ct)).Where(p => scope.Sees(p.ProjectId)).ToDictionary(p => p.Id);
        var since = DateTimeOffset.UtcNow.AddDays(-days);
        var list = (await runs.QueryAsync(new RunQuery { FinishedOnly = true, QueuedSince = since.AddDays(-1) }, ct))
            .Where(r => r.StartedAt is not null && r.StartedAt >= since && defs.ContainsKey(r.PipelineId)).ToList();
        return Build(list, defs, days, tz, tzId);
    }

    public static CostReport Build(IReadOnlyList<RunRecord> list, IReadOnlyDictionary<Guid, PipelineDefinition> defs, int days, TimeZoneInfo tz, string tzName)
    {
        static double Min(RunRecord r) => Math.Max(0, ((r.EndedAt ?? r.StartedAt!.Value) - r.StartedAt!.Value).TotalMinutes);
        static double Wait(RunRecord r) => Math.Max(0, (r.StartedAt!.Value - r.QueuedAt).TotalMinutes);
        var total = list.Sum(Min);
        var byHour = new double[24];
        var waitByHour = new double[24];
        foreach (var r in list)
        {
            // Spread each run's minutes over the local hours it covered.
            var start = TimeZoneInfo.ConvertTime(r.StartedAt!.Value, tz);
            var end = TimeZoneInfo.ConvertTime(r.EndedAt ?? r.StartedAt.Value, tz);
            for (var t = start; t < end;)
            {
                var next = new DateTimeOffset(t.Year, t.Month, t.Day, t.Hour, 0, 0, t.Offset).AddHours(1);
                var stop = next < end ? next : end;
                byHour[t.Hour] += (stop - t).TotalMinutes;
                t = stop;
            }
            waitByHour[TimeZoneInfo.ConvertTime(r.QueuedAt, tz).Hour] += Wait(r);
        }
        var rows = list.GroupBy(r => r.PipelineId).Select(g =>
        {
            var p = defs[g.Key];
            var mins = g.Sum(Min);
            return new PipelineCost(g.Key, p.Name, g.Any(r => r.AggregateId is not null) ? "Rolling aggregate" : g.Any(r => r.BackfillId is not null) ? "Backfill" : "Pipeline",
                g.Count(), g.Count(r => r.Status == RunStatus.Failed), mins, mins / g.Count(), g.Sum(r => r.RowsRead), g.Sum(r => r.RowsWritten),
                total > 0 ? 100 * mins / total : 0, g.Sum(Wait), p.LoadMode);
        }).OrderByDescending(x => x.AgentMinutes).ToList();

        var tips = new List<CostTip>();
        foreach (var c in rows.Where(c => c.LoadMode == LoadMode.Full && c.Runs >= 3 && c.RowsRead / Math.Max(1, c.Runs) >= 100_000 && c.Kind == "Pipeline").Take(3))
            tips.Add(new(c.Name, c.PipelineId, $"Reads every row on every run ({c.RowsRead / c.Runs:N0} rows a run, {c.SharePercent:0}% of all agent time). If the source has a last-modified column, switching to an incremental load usually cuts this to a small fraction."));
        foreach (var c in rows.Where(c => c.Failed >= 3 && c.Failed * 2 >= c.Runs).Take(3))
            tips.Add(new(c.Name, c.PipelineId, $"Failed {c.Failed} of {c.Runs} runs: the failed runs used {c.AgentMinutes * c.Failed / c.Runs:N0} agent minutes for nothing. Open its last failed run for the explanation and suggested fixes."));
        var busiest = Enumerable.Range(0, 24).OrderByDescending(h => byHour[h]).First();
        if (total > 0 && byHour[busiest] > total * 0.25 && waitByHour[busiest] > 30)
            tips.Add(new("", Guid.Empty, $"{byHour[busiest] / total:P0} of all agent time falls between {busiest:00}:00 and {(busiest + 1) % 24:00}:00, and runs queued then waited {waitByHour[busiest]:N0} minutes in total for a free agent. Spread some schedules to quieter hours, raise the agents' parallel runs, or add an agent."));
        foreach (var c in rows.Where(c => c.Kind == "Rolling aggregate" && c.Runs > 0 && c.AvgMinutes >= 5).Take(2))
            tips.Add(new(c.Name, c.PipelineId, $"Each refresh takes {c.AvgMinutes:N1} minutes on average. If the dashboards do not need it, a longer refresh interval saves agent time; an index on the source's date column usually makes each refresh faster."));
        return new(days, total / 60, list.Count, list.Count(r => r.Status == RunStatus.Failed), list.Where(r => r.Status == RunStatus.Failed).Sum(Min) / 60,
            list.Sum(r => r.RowsRead), rows, byHour, waitByHour, tips, tzName);
    }
}
