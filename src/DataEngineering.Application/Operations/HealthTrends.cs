using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

/// <summary>One trend in a pipeline's recent runs, with the figures it rests on.</summary>
/// <param name="Format">Detail as an English template with <paramref name="Args"/> (figures already formatted), so screens can translate it.</param>
public sealed record HealthTrend(string Kind, string Title, string Detail, Guid LatestRunId, string? Format = null, object?[]? Args = null)
{
    public static HealthTrend Of(string kind, string title, Guid latestRunId, string format, params object?[] args) =>
        new(kind, title, string.Format(System.Globalization.CultureInfo.InvariantCulture, format, args), latestRunId, format, args);
}

/// <summary>
/// Compares a pipeline's latest finished runs with its own earlier runs: longer runs, slower writes, fewer or more rows
/// than usual, a growing share of rejected rows, repeated retries, and agent memory close to its limit. Every trend
/// needs enough history (at least 5 earlier successful runs) and a clear margin, so ordinary noise is not reported.
/// </summary>
public static class HealthTrends
{
    public const int MinHistory = 5;

    public static IReadOnlyList<HealthTrend> Of(IReadOnlyList<RunRecord> finished)
    {
        var trends = new List<HealthTrend>();
        var ordered = finished.Where(r => r.EndedAt is not null).OrderByDescending(r => r.EndedAt).Take(30).ToList();
        var ok = ordered.Where(r => r.Status == RunStatus.Succeeded && r.StartedAt is not null).ToList();
        if (ok.Count < MinHistory + 1) return trends;
        var latest = ok[0];
        var recent = ok.Take(3).ToList();
        var earlier = ok.Skip(3).ToList();
        if (earlier.Count < MinHistory) { recent = ok.Take(1).ToList(); earlier = ok.Skip(1).ToList(); }
        static double Median(IEnumerable<double> xs) { var l = xs.Order().ToList(); return l.Count == 0 ? 0 : l.Count % 2 == 1 ? l[l.Count / 2] : (l[l.Count / 2 - 1] + l[l.Count / 2]) / 2; }
        static double Secs(RunRecord r) => (r.EndedAt!.Value - r.StartedAt!.Value).TotalSeconds;

        // Duration: the recent median is at least 1.5x the usual one and at least 30 s longer.
        var dNow = Median(recent.Select(Secs)); var dUsual = Median(earlier.Select(Secs));
        if (dUsual > 0 && dNow >= dUsual * 1.5 && dNow - dUsual >= 30)
            trends.Add(HealthTrend.Of("duration", "Runs are getting slower", latest.Id,
                "The last {0} successful run(s) took {1} (median), against {2} over the {3} before.", recent.Count, Pipelines.RunMetricsSummary.Secs(dNow), Pipelines.RunMetricsSummary.Secs(dUsual), earlier.Count));

        // Write time, from the measured stages (agents from 1.63 on).
        double? Load(RunRecord r) => r.Metrics?.Stages.Where(s => s.Kind is "Load" or "Commit").Sum(s => s.Seconds);
        var lNow = recent.Select(Load).Where(x => x is not null).Select(x => x!.Value).ToList();
        var lUsual = earlier.Select(Load).Where(x => x is not null).Select(x => x!.Value).ToList();
        if (lNow.Count > 0 && lUsual.Count >= MinHistory && Median(lUsual) > 0 && Median(lNow) >= Median(lUsual) * 1.5 && Median(lNow) - Median(lUsual) >= 15)
            trends.Add(HealthTrend.Of("write-time", "Writing to the destination is slower", latest.Id,
                "Writing and committing took {0} (median of the last {1}), against {2} before.", Pipelines.RunMetricsSummary.Secs(Median(lNow)), lNow.Count, Pipelines.RunMetricsSummary.Secs(Median(lUsual))));

        // Volume: the latest run read far fewer or far more rows than usual (incremental pipelines vary a lot, so they need a bigger margin).
        var usualRows = Median(earlier.Select(r => (double)r.RowsRead));
        var margin = latest.WatermarkColumn is null ? 2.0 : 5.0;
        if (usualRows >= 1000 && (latest.RowsRead <= usualRows / margin || latest.RowsRead >= usualRows * margin))
            trends.Add(HealthTrend.Of("volume", latest.RowsRead < usualRows ? "Far fewer rows than usual" : "Far more rows than usual", latest.Id,
                "The latest run read {0} rows; the median of the {1} runs before is {2}.", latest.RowsRead.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), earlier.Count, usualRows.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));

        // Rejected rows: the share has at least doubled and gained a full percentage point.
        static double Share(RunRecord r) => r.RowsRead == 0 ? 0 : (double)r.RowsRejected / r.RowsRead;
        var rNow = Median(recent.Select(Share)); var rUsual = Median(earlier.Select(Share));
        if (rNow >= 0.01 && rNow >= rUsual * 2 && rNow - rUsual >= 0.01)
            trends.Add(HealthTrend.Of("rejects", "More rows are rejected", latest.Id,
                "{0} of rows were rejected in the last {1} run(s) (median), against {2} before.", Pipelines.RunMetricsSummary.Pct(rNow), recent.Count, Pipelines.RunMetricsSummary.Pct(rUsual)));

        // Retries: several of the last 10 finished runs needed another attempt.
        var retried = ordered.Take(10).Count(r => r.Attempt > 1);
        if (retried >= 3)
            trends.Add(HealthTrend.Of("retries", "Runs often need a retry", ordered[0].Id, "{0} of the last {1} finished runs succeeded or failed only after a retry.", retried, Math.Min(10, ordered.Count)));

        // Memory: the agent's peak came within 20% of the memory it reported.
        if (latest.Metrics is { AgentMemoryMb: > 0 } m && m.AgentPeakMemoryMb >= m.AgentMemoryMb * 0.8)
            trends.Add(m.ConcurrentRuns > 0
                ? HealthTrend.Of("memory", "The agent is close to its memory limit", latest.Id, "The latest run peaked at {0} MB of the {1} MB available to the agent, with {2} other run(s) on the same agent.",
                    m.AgentPeakMemoryMb.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), m.AgentMemoryMb.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), m.ConcurrentRuns)
                : HealthTrend.Of("memory", "The agent is close to its memory limit", latest.Id, "The latest run peaked at {0} MB of the {1} MB available to the agent.",
                    m.AgentPeakMemoryMb.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), m.AgentMemoryMb.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
        return trends;
    }
}
