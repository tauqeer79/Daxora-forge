using System.Diagnostics;
using DataEngineering.Domain;

namespace DataEngineering.Application.GenAi;

/// <summary>Tags model calls with what asked for them (shown on the AI usage page).</summary>
public static class LlmPurpose
{
    private static readonly AsyncLocal<string?> Value = new();
    public static string Current => Value.Value ?? "other";

    public static IDisposable Begin(string purpose)
    {
        var previous = Value.Value;
        Value.Value = purpose;
        return new Reset(previous);
    }

    private sealed class Reset(string? previous) : IDisposable
    {
        public void Dispose() => Value.Value = previous;
    }
}

/// <summary>
/// The LLM gateway: every model call made by the web app goes through here. It refuses calls once a connection's monthly
/// token budget is used, replaces personal data with placeholders before text leaves the server (and restores it in the
/// answer), and records who called which model for what, with tokens and time. Prompts and answers are not stored.
/// </summary>
public sealed class LlmGateway(ILlmClient client, ILlmUsageRepository usage, ISettingsStore settings, ICurrentUserAccessor current, IUserRepository users) : ILlmChat, ILlmEmbeddings
{
    public static int Estimate(string s) => (s.Length + 3) / 4;

    public async Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        var who = await UserAsync(ct);
        await CheckBudgetAsync(s, endpoint, who, ct);
        var redactor = s.GenAi.RedactPii ? new PiiRedactor() : null;
        var sys = redactor?.Redact(system) ?? system;
        var usr = redactor?.Redact(user) ?? user;
        var sw = Stopwatch.StartNew();
        var record = new LlmUsage { User = who, Purpose = LlmPurpose.Current, Profile = endpoint.Profile, Provider = endpoint.Provider, Model = endpoint.Model, Redactions = redactor?.Count ?? 0 };
        try
        {
            var reply = await client.ChatAsync(endpoint, sys, usr, ct);
            record.InputTokens = reply.InputTokens ?? Estimate(sys) + Estimate(usr);
            record.OutputTokens = reply.OutputTokens ?? Estimate(reply.Text);
            record.Estimated = reply.InputTokens is null || reply.OutputTokens is null;
            record.Milliseconds = sw.ElapsedMilliseconds;
            await usage.AddAsync(record, CancellationToken.None);
            return redactor?.Restore(reply.Text) ?? reply.Text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            record.Ok = false; record.Error = Trunc(ex.Message, 300); record.Milliseconds = sw.ElapsedMilliseconds;
            record.InputTokens = Estimate(sys) + Estimate(usr); record.Estimated = true;
            await usage.AddAsync(record, CancellationToken.None);
            throw;
        }
    }

    public async Task<IReadOnlyList<float[]>> EmbedAsync(LlmEndpoint endpoint, IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        var who = await UserAsync(ct);
        await CheckBudgetAsync(s, endpoint, who, ct);
        var redactor = s.GenAi.RedactPii ? new PiiRedactor() : null;
        var input = redactor is null ? texts : texts.Select(redactor.Redact).ToList();
        var sw = Stopwatch.StartNew();
        var record = new LlmUsage { User = who, Purpose = LlmPurpose.Current, Profile = endpoint.Profile, Provider = endpoint.Provider, Model = endpoint.EmbeddingModel,
            InputTokens = input.Sum(Estimate), Estimated = true, Redactions = redactor?.Count ?? 0 };
        try
        {
            var vectors = await client.EmbedAsync(endpoint, input, ct);
            record.Milliseconds = sw.ElapsedMilliseconds;
            await usage.AddAsync(record, CancellationToken.None);
            return vectors;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            record.Ok = false; record.Error = Trunc(ex.Message, 300); record.Milliseconds = sw.ElapsedMilliseconds;
            await usage.AddAsync(record, CancellationToken.None);
            throw;
        }
    }

    public static LlmSettings? ProfileSettings(PlatformSettings s, string profile) =>
        string.Equals(profile, "Default", StringComparison.OrdinalIgnoreCase) ? s.Llm : s.LlmProfiles.FirstOrDefault(p => string.Equals(p.Name, profile, StringComparison.OrdinalIgnoreCase));

    private async Task CheckBudgetAsync(PlatformSettings s, LlmEndpoint endpoint, string who, CancellationToken ct)
    {
        var budget = ProfileSettings(s, endpoint.Profile)?.MonthlyTokenBudget ?? 0;
        if (budget <= 0) return;
        var used = await usage.MonthTokensAsync(endpoint.Profile, ct);
        if (used < budget) return;
        await usage.AddAsync(new LlmUsage { User = who, Purpose = LlmPurpose.Current, Profile = endpoint.Profile, Provider = endpoint.Provider, Model = endpoint.Model, Calls = 0,
            Ok = false, Error = "monthly token budget used" }, CancellationToken.None);
        throw new ValidationException($"The monthly token budget of '{endpoint.Profile}' ({budget:N0} tokens) is used up ({used:N0} this month). An administrator can raise it in Admin › LLM Settings.");
    }

    private async Task<string> UserAsync(CancellationToken ct)
    {
        try { return await current.GetUserIdAsync() is { } id && await users.GetAsync(id, ct) is { } u ? u.UserName : "system"; }
        catch (InvalidOperationException) { return "system"; }
    }

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n];
}

public static class LlmEndpoints
{
    /// <summary>The endpoint of the Default connection (null id) or a named one; refuses when it is missing or not configured.</summary>
    public static LlmEndpoint For(PlatformSettings s, Guid? profileId, ISecretProtector secrets)
    {
        LlmSettings l; string name;
        if (profileId is null) { l = s.Llm; name = "Default"; }
        else
        {
            var p = s.LlmProfiles.FirstOrDefault(x => x.Id == profileId) ?? throw new ValidationException("The chosen model connection no longer exists. Choose another one.");
            l = p; name = p.Name;
        }
        if (!l.IsConfigured) throw new ValidationException(profileId is null ? "Configure the LLM in Admin › LLM Settings first." : $"Model connection '{name}' has no endpoint or model.");
        return new(l.Endpoint, l.Model, l.ProtectedApiKey is null ? null : secrets.Unprotect(l.ProtectedApiKey), TimeSpan.FromSeconds(Math.Clamp(l.TimeoutSeconds, 10, 900)), l.Provider, name, l.EmbeddingModel);
    }

    public static string Name(PlatformSettings s, Guid? profileId) => profileId is null ? "Default" : s.LlmProfiles.FirstOrDefault(p => p.Id == profileId)?.Name ?? "(deleted)";
}
