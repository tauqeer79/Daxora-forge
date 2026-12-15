using System.Security.Cryptography;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

public sealed record TriggerIssued(TriggerToken Token, string Secret);

public sealed record TriggerResult(Guid RunId, string Pipeline, int Version, string Status, string? Message);

/// <summary>
/// API triggers: an external system POSTs to /api/trigger/{pipelineId} with a bearer token issued for that pipeline.
/// The run uses the deployed version (like a schedule), never the unreviewed design.
/// </summary>
public sealed class TriggerAppService(ITriggerTokenRepository tokens, IPipelineRepository pipelines, IRunRepository runs, ISettingsStore settings,
    RunAppService runService, AccessGuard guard, AuditWriter audit, IAuditLog auditLog, Platform.ProjectService projectScope)
{
    public const string Prefix = "detrig_";

    public async Task<IReadOnlyList<TriggerToken>> ListAsync(Guid pipelineId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        await projectScope.RequireOpenAsync((await pipelines.GetAsync(pipelineId, ct))?.ProjectId, ct);
        return (await tokens.ListAsync(ct)).Where(t => t.PipelineId == pipelineId).OrderByDescending(t => t.CreatedAt).ToList();
    }

    public async Task<TriggerIssued> CreateAsync(Guid pipelineId, string name, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageSchedules, ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireEditAsync(p.ProjectId, ct);
        var secret = Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var t = new TriggerToken { PipelineId = p.Id, Name = string.IsNullOrWhiteSpace(name) ? "API trigger" : name.Trim(), TokenHash = AgentGateway.Hash(secret), Hint = secret[^4..], CreatedBy = user.UserName };
        await tokens.SaveAsync(t, ct);
        await audit.WriteAsync(user.UserName, "trigger.create", p.Name, t.Name, ct: ct);
        return new(t, secret);
    }

    public async Task RevokeAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageSchedules, ct);
        var t = (await tokens.ListAsync(ct)).FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("The trigger no longer exists.");
        await projectScope.RequireEditAsync((await pipelines.GetAsync(t.PipelineId, ct))?.ProjectId, ct);
        t.Revoked = true;
        await tokens.SaveAsync(t, ct);
        await audit.WriteAsync(user.UserName, "trigger.revoke", t.Name, ct: ct);
    }

    private async Task<TriggerToken?> MatchAsync(Guid pipelineId, string? bearer, CancellationToken ct)
    {
        if (bearer is null || !bearer.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var hash = AgentGateway.Hash(bearer);
        var t = (await tokens.ListAsync(ct)).FirstOrDefault(x => x.PipelineId == pipelineId && !x.Revoked
                    && CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(x.TokenHash), System.Text.Encoding.ASCII.GetBytes(hash)));
        if (t is not null) { t.LastUsedAt = DateTimeOffset.UtcNow; await tokens.SaveAsync(t, ct); }
        return t;
    }

    /// <summary>Null when the token is not valid for this pipeline (the caller answers 401 without detail).</summary>
    public async Task<TriggerResult?> FireAsync(Guid pipelineId, string? bearer, string? reason, CancellationToken ct = default)
    {
        var t = await MatchAsync(pipelineId, bearer, ct);
        if (t is null)
        {
            await auditLog.WriteAsync(new AuditEntry { Actor = "api", Action = "trigger.denied", Target = pipelineId.ToString(), Success = false }, ct);
            return null;
        }
        var p = await pipelines.GetAsync(pipelineId, ct);
        if (p is null) return new(Guid.Empty, "", 0, "Rejected", "The pipeline no longer exists.");
        var env = (await settings.GetAsync(ct)).Application.EnvironmentName;
        var version = RunAppService.VersionToRun(p, env, scheduled: true, out var why);
        if (version is null) return new(Guid.Empty, p.Name, 0, "Rejected", why);
        try
        {
            var trigger = $"API: {t.Name}" + (string.IsNullOrWhiteSpace(reason) ? "" : $" ({Text.Clean(reason)[..Math.Min(80, Text.Clean(reason).Length)]})");
            var run = await runService.QueueAsync(p, version.Value, trigger, $"trigger:{t.Name}", ct);
            return new(run.Id, p.Name, version.Value, run.Status.ToString(), null);
        }
        catch (ValidationException ex) { return new(Guid.Empty, p.Name, version.Value, "Rejected", ex.Message); }
    }

    /// <summary>Status of a run the same token's pipeline owns.</summary>
    public async Task<RunRecord?> StatusAsync(Guid pipelineId, Guid runId, string? bearer, CancellationToken ct = default)
    {
        if (await MatchAsync(pipelineId, bearer, ct) is null) return null;
        var run = await runs.GetAsync(runId, ct);
        return run?.PipelineId == pipelineId ? run : null;
    }
}
