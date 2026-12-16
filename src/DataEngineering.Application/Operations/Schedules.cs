using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using DataEngineering.Domain.Scheduling;

namespace DataEngineering.Application.Operations;

public sealed record ScheduleInput(Guid? Id, Guid PipelineId, string Cron, string TimeZone, bool Enabled, string Note);

public sealed record ScheduleView(PipelineSchedule Schedule, string Description, int? DeployedVersion, bool PipelineDisabled, string? Problem);

public sealed class ScheduleAppService(IScheduleRepository schedules, IPipelineRepository pipelines, ISettingsStore settings, AccessGuard guard, AuditWriter audit, Platform.ProjectService projectScope)
{
    public async Task<IReadOnlyList<ScheduleView>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var byId = (await pipelines.ListAsync(ct)).ToDictionary(p => p.Id);
        var visible = await projectScope.PipelineFilterAsync(ct);
        return (await schedules.ListAsync(ct)).Where(s => visible(s.PipelineId)).OrderBy(s => s.PipelineName, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.NextRunAt).Select(s =>
        {
            var p = byId.GetValueOrDefault(s.PipelineId);
            string? problem = p is null ? "The pipeline was deleted." : p.IsDisabled ? "The pipeline is disabled." : p.DeployedVersion is null ? "Nothing deployed yet: the schedule skips until a version is deployed." : null;
            return new ScheduleView(s, Cron.Describe(s.Cron), p?.DeployedVersion, p?.IsDisabled ?? true, problem);
        }).ToList();
    }

    /// <summary>The next few run times, for the form preview. Throws ValidationException on a bad expression or zone.</summary>
    public static IReadOnlyList<DateTimeOffset> Preview(string cron, string timeZone, int count = 5)
    {
        if (!Cron.TryParse(cron, out var c, out var error)) throw new ValidationException(error);
        return c!.NextN(DateTimeOffset.UtcNow, Zone(timeZone), count);
    }

    public static TimeZoneInfo Zone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { throw new ValidationException($"Unknown time zone '{id}'."); }
    }

    public async Task<PipelineSchedule> SaveAsync(ScheduleInput input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageSchedules, ct);
        var p = await pipelines.GetAsync(input.PipelineId, ct) ?? throw new ValidationException("Choose a pipeline.");
        await projectScope.RequireEditAsync(p.ProjectId, ct);
        if (!Cron.TryParse(input.Cron, out var cron, out var error)) throw new ValidationException(error);
        var zone = Zone(string.IsNullOrWhiteSpace(input.TimeZone) ? (await settings.GetAsync(ct)).Application.TimeZone : input.TimeZone.Trim());
        var next = cron!.NextN(DateTimeOffset.UtcNow, zone, 2);
        if (next.Count == 0) throw new ValidationException("This schedule never fires (for example 30 February).");
        if (next.Count == 2 && next[1] - next[0] < TimeSpan.FromMinutes(5))
            throw new ValidationException("Schedules can fire at most every 5 minutes.");

        var s = input.Id is { } id ? await schedules.GetAsync(id, ct) ?? throw new NotFoundException("The schedule no longer exists.") : new PipelineSchedule { CreatedBy = user.UserName };
        if (input.Id is not null && s.PipelineId != p.Id)
        {
            var original = await pipelines.GetAsync(s.PipelineId, ct) ?? throw new NotFoundException("The original pipeline no longer exists.");
            await projectScope.RequireEditAsync(original.ProjectId, ct);
        }
        var isNew = input.Id is null;
        s.PipelineId = p.Id;
        s.PipelineName = p.Name;
        s.Cron = cron.Expression;
        s.TimeZone = zone.Id;
        s.Enabled = input.Enabled;
        s.Note = Text.Clean(input.Note);
        s.NextRunAt = s.Enabled ? next[0] : null;
        s.UpdatedAt = DateTimeOffset.UtcNow;
        await schedules.SaveAsync(s, ct);
        if (p.FreshnessHours is null && s.Enabled)
        {
            // Smart default: expect a successful load within the longest gap between runs, plus 10% and an hour of grace.
            var times = cron.NextN(DateTimeOffset.UtcNow, zone, 8);
            var gap = times.Zip(times.Skip(1), (a, b) => (b - a).TotalHours).DefaultIfEmpty(24).Max();
            p.FreshnessHours = (int)Math.Clamp(Math.Ceiling(gap * 1.1 + 1), 1, 744);
            await pipelines.SaveAsync(p, ct);
        }
        await audit.WriteAsync(user.UserName, isNew ? "schedule.create" : "schedule.update", p.Name, $"{s.Cron} ({s.TimeZone}){(s.Enabled ? "" : ", disabled")}", ct: ct);
        return s;
    }

    public async Task SetEnabledAsync(Guid id, bool enabled, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageSchedules, ct);
        var s = await schedules.GetAsync(id, ct) ?? throw new NotFoundException("The schedule no longer exists.");
        await projectScope.RequireEditAsync((await pipelines.GetAsync(s.PipelineId, ct))?.ProjectId, ct);
        s.Enabled = enabled;
        s.NextRunAt = enabled ? Cron.Parse(s.Cron).Next(DateTimeOffset.UtcNow, Zone(s.TimeZone)) : null;
        s.UpdatedAt = DateTimeOffset.UtcNow;
        await schedules.SaveAsync(s, ct);
        await audit.WriteAsync(user.UserName, enabled ? "schedule.enable" : "schedule.disable", s.PipelineName, s.Cron, ct: ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageSchedules, ct);
        var s = await schedules.GetAsync(id, ct) ?? throw new NotFoundException("The schedule no longer exists.");
        await projectScope.RequireEditAsync((await pipelines.GetAsync(s.PipelineId, ct))?.ProjectId, ct);
        await schedules.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "schedule.delete", s.PipelineName, s.Cron, ct: ct);
    }
}

/// <summary>Heartbeat of the scheduler loop, shown on Monitoring and checked by Diagnostics.</summary>
/// <summary>Serialises scheduler passes and manual scenario starts in this process, so a due item starts once.</summary>
public static class SchedulerGate
{
    public static readonly SemaphoreSlim Lock = new(1, 1);
}

public sealed class SchedulerStatus
{
    public DateTimeOffset? LastTickAt { get; set; }
    public string LastError { get; set; } = "";
    public int FiredTotal { get; set; }
    /// <summary>True on web instances that are not the scheduler leader (multi-instance deployments).</summary>
    public bool Standby { get; set; }
    public bool IsHealthy => LastTickAt is { } t && DateTimeOffset.UtcNow - t < TimeSpan.FromMinutes(2);
}

/// <summary>
/// One pass over due schedules. A due schedule queues its pipeline's deployed version, or records why it skipped
/// (disabled, nothing deployed, previous run still active). Missed times while the server was down fire once, not repeatedly.
/// </summary>
public sealed class ScheduleRunner(IScheduleRepository schedules, IPipelineRepository pipelines, ISettingsStore settings, RunAppService runs, SchedulerStatus status, IAuditLog auditLog, IRunRepository ledger)
{
    public async Task<int> TickAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        // One pass at a time in this process: two overlapping passes (a slow pass and the next one, a restart while a pass
        // runs) would both see the same due schedule and queue it twice. Across web instances the leader lock does this.
        await SchedulerGate.Lock.WaitAsync(ct);
        try { return await TickCoreAsync(now, ct); }
        finally { SchedulerGate.Lock.Release(); }
    }

    private async Task<int> TickCoreAsync(DateTimeOffset now, CancellationToken ct)
    {
        var fired = 0;
        var env = (await settings.GetAsync(ct)).Application.EnvironmentName;
        foreach (var s in await schedules.ListAsync(ct))
        {
            if (!s.Enabled) continue;
            Cron cron;
            TimeZoneInfo zone;
            try { cron = Cron.Parse(s.Cron); zone = ScheduleAppService.Zone(s.TimeZone); }
            catch (Exception ex) when (ex is FormatException or ValidationException)
            {
                s.Enabled = false; s.NextRunAt = null; s.LastOutcome = $"Disabled: {ex.Message}";
                await schedules.SaveAsync(s, ct);
                continue;
            }
            if (s.NextRunAt is null) { s.NextRunAt = cron.Next(now, zone); await schedules.SaveAsync(s, ct); continue; }
            if (s.NextRunAt > now) continue;

            var missed = 0;
            var cursor = s.NextRunAt.Value;
            // Queue persistence and advancing the schedule are separate writes. Replaying a stale
            // cursor must recover the existing delivery even if the worker already finished it.
            var key = System.Text.Encoding.UTF8.GetBytes(FormattableString.Invariant($"schedule:{s.Id:N}:{cursor.UtcTicks}"));
            var deliveryId = new Guid(System.Security.Cryptography.SHA256.HashData(key).AsSpan(0,16));
            while (cron.Next(cursor, zone) is { } n && n <= now && missed < 10_000) { missed++; cursor = n; }

            s.LastFiredAt = now;
            s.NextRunAt = cron.Next(now, zone);
            var p = await pipelines.GetAsync(s.PipelineId, ct);
            if (await ledger.GetAsync(deliveryId, ct) is { } previous)
            {
                if (previous.PipelineId != s.PipelineId || previous.Trigger != "Schedule")
                    throw new InvalidOperationException("Schedule delivery identity conflict.");
                s.LastRunId = previous.Id;
                s.LastOutcome = $"Recovered existing scheduled run {previous.Id} ({previous.Status}).";
            }
            else if (p is null) { s.Enabled = false; s.NextRunAt = null; s.LastOutcome = "Disabled: the pipeline was deleted."; }
            else
            {
                s.PipelineName = p.Name;
                var version = RunAppService.VersionToRun(p, env, scheduled: true, out var why);
                if (version is null) s.LastOutcome = $"Skipped: {why}";
                else
                {
                    try
                    {
                        var run = await runs.QueueAsync(p, version.Value, "Schedule", "scheduler", ct, requestId: deliveryId);
                        s.LastRunId = run.Id;
                        s.LastOutcome = $"Queued version {version}" + (missed > 0 ? $" (caught up after {missed} missed time(s) while the server was down)" : "");
                        fired++;
                    }
                    catch (ValidationException ex) { s.LastOutcome = $"Skipped: {ex.Message}"; }
                }
            }
            if (s.LastOutcome.StartsWith("Skipped") || s.LastOutcome.StartsWith("Disabled"))
                await auditLog.WriteAsync(new AuditEntry { Actor = "scheduler", Action = "schedule.skip", Target = s.PipelineName, Details = s.LastOutcome, Success = false }, ct);
            await schedules.SaveAsync(s, ct);
        }
        status.LastTickAt = now;
        status.FiredTotal += fired;
        status.LastError = "";
        return fired;
    }
}
