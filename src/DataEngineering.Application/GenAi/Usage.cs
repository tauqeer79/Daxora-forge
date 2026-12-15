using DataEngineering.Domain;

namespace DataEngineering.Application.GenAi;

public sealed record UsageGroup(string Key, int Calls, long InputTokens, long OutputTokens, decimal Cost, int Failures, int Redactions);

public sealed record ConnectionUsage(string Profile, string Provider, string Model, long MonthTokens, long Budget, decimal MonthCost, bool Priced);

public sealed record UsageView(int Days, int Calls, long Tokens, decimal Cost, int Failures, int Redactions, bool AnyEstimated,
    IReadOnlyList<ConnectionUsage> Connections, IReadOnlyList<UsageGroup> ByPurpose, IReadOnlyList<UsageGroup> ByUser, IReadOnlyList<UsageGroup> ByDay, IReadOnlyList<LlmUsage> Recent);

/// <summary>The AI usage page: calls, tokens and estimated cost per model connection, purpose, user and day; budgets for this month.</summary>
public sealed class AiUsageService(ILlmUsageRepository usage, ISettingsStore settings, AccessGuard guard)
{
    public async Task<UsageView> SummaryAsync(int days = 30, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManageSettings, ct);
        days = Math.Clamp(days, 1, 400);
        var s = await settings.GetAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var since = now.AddDays(-days) < monthStart ? now.AddDays(-days) : monthStart;
        var all = await usage.ListAsync(since, ct);
        var rows = all.Where(u => u.At >= now.AddDays(-days)).ToList();
        decimal Cost(LlmUsage u) => LlmGateway.ProfileSettings(s, u.Profile) is { } p ? (u.InputTokens * p.InputPricePer1M + u.OutputTokens * p.OutputPricePer1M) / 1_000_000m : 0;
        List<UsageGroup> Group(Func<LlmUsage, string> key) => rows.GroupBy(key).Select(g => new UsageGroup(g.Key, g.Sum(u => u.Calls), g.Sum(u => u.InputTokens), g.Sum(u => u.OutputTokens),
            Math.Round(g.Sum(Cost), 4), g.Count(u => !u.Ok), g.Sum(u => u.Redactions))).OrderByDescending(g => g.InputTokens + g.OutputTokens).ToList();
        var month = all.Where(u => u.At >= monthStart).ToList();
        var connections = new List<(string Name, LlmSettings L)> { ("Default", s.Llm) }.Concat(s.LlmProfiles.Select(p => (Name: p.Name, L: (LlmSettings)p)))
            .Where(c => c.L.IsConfigured || month.Any(u => u.Profile == c.Name))
            .Select(c =>
            {
                var m = month.Where(u => string.Equals(u.Profile, c.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                return new ConnectionUsage(c.Name, LlmProviders.Label(c.L.Provider), c.L.Model, m.Sum(u => u.InputTokens + u.OutputTokens), c.L.MonthlyTokenBudget,
                    Math.Round(m.Sum(Cost), 4), c.L.InputPricePer1M > 0 || c.L.OutputPricePer1M > 0);
            }).ToList();
        return new(days, rows.Sum(u => u.Calls), rows.Sum(u => u.InputTokens + u.OutputTokens), Math.Round(rows.Sum(Cost), 4), rows.Count(u => !u.Ok), rows.Sum(u => u.Redactions),
            rows.Any(u => u.Estimated), connections, Group(u => u.Purpose), Group(u => u.User), Group(u => u.At.UtcDateTime.ToString("yyyy-MM-dd")).OrderBy(g => g.Key).ToList(), rows.Take(5000).ToList());
    }
}
