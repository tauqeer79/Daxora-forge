using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

/// <summary>What was saved and who will actually receive the e-mails; Ready is false (with the reason) whenever nothing can be sent.</summary>
/// <summary>
/// State is one of: "Not configured" (no mail server or nothing to send), "Failed" (the server did not answer, or the last
/// alert for this pipeline was refused), "Connection verified" (the server answered; no alert sent yet), "Delivery verified"
/// (the server answered and the last alert for this pipeline was accepted by it).
/// </summary>
public sealed record NotificationCheck(bool Ready, IReadOnlyList<string> Recipients, IReadOnlyList<string> Skipped, IReadOnlyList<string> Problems, string Summary, string State = "")
{
    public const string NotConfigured = "Not configured", Failed = "Failed", ConnectionVerified = "Connection verified", DeliveryVerified = "Delivery verified";
}

/// <summary>
/// Saves a pipeline's notification choices (failure, recovery, success; owner, operators, chosen members) on the pipeline itself,
/// where RunAlerts reads them, and checks them against the real SMTP settings and user records. Chosen people must be members
/// of the pipeline's project; free-typed addresses stay in the pipeline's existing alert-recipient list.
/// </summary>
public sealed class PipelineNotificationService(IPipelineRepository pipelines, IProjectRepository projects, IUserRepository users, ISettingsStore settings,
    AccessGuard guard, Platform.ProjectService projectService, AuditWriter audit, IEmailSender email, Platform.SettingsAppService settingsService,
    INotificationLog notificationLog)
{
    public async Task<NotificationCheck> SaveAsync(Guid pipelineId, PipelineNotifications choice, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        var scope = await projectService.ScopeAsync(ct);
        if (!scope.CanOpen(p.ProjectId)) throw new NotFoundException("The pipeline no longer exists or is in a project you are not a member of.");
        if (!Pipelines.PipelineAppService.CanEdit(p, user, scope)) throw new AccessDeniedException($"Only the owner ({p.OwnerName}), an editor of its project or an administrator can change '{p.Name}'.");
        var project = p.ProjectId is { } pid ? await projects.GetAsync(pid, ct) : null;
        var problems = new List<string>();
        if (project is not null)
            foreach (var id in choice.Members.Where(id => project.Members.All(m => m.UserId != id)))
                problems.Add("Only members of the project can be chosen as recipients.");
        if (problems.Count > 0) throw new ValidationException(problems.Distinct().ToList());
        p.Notifications = new PipelineNotifications
        {
            OnFailure = choice.OnFailure, OnRecovery = choice.OnRecovery, OnSuccess = choice.OnSuccess, NotifyOwner = choice.NotifyOwner,
            NotifyOperators = choice.NotifyOperators, Members = choice.Members.Distinct().ToList(), SavedBy = user.UserName, SavedAt = DateTimeOffset.UtcNow,
        };
        await pipelines.SaveAsync(p, ct);
        var check = await CheckAsync(p, project, ct);
        await audit.WriteAsync(user.UserName, "pipeline.notifications", p.Name, check.Summary, check.Ready, ct);
        return check;
    }

    public async Task<NotificationCheck> CheckAsync(Guid pipelineId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectService.RequireOpenAsync(p.ProjectId, ct);
        return await CheckAsync(p, p.ProjectId is { } pid ? await projects.GetAsync(pid, ct) : null, ct);
    }

    async Task<NotificationCheck> CheckAsync(PipelineDefinition p, Project? project, CancellationToken ct)
    {
        var n = p.Notifications;
        if (n is null) return new(false, [], [], ["No notification choices are saved for this pipeline; the platform defaults apply."], "platform defaults", NotificationCheck.NotConfigured);
        var smtp = (await settings.GetAsync(ct)).Smtp;
        var to = RunAlerts.Recipients(n, p, project, await users.ListAsync(ct), out var skipped);
        var problems = new List<string>();
        var state = NotificationCheck.NotConfigured;
        if (!smtp.IsConfigured) problems.Add("E-mail is not configured (Admin › Email Settings), so nothing can be sent yet.");
        else
        {
            // The mail server must answer now; a saved address that no server will accept is not a working alert.
            var probe = await email.ProbeAsync(settingsService.SmtpEndpointFrom(smtp), ct);
            if (!probe.Success) { problems.Add($"The mail server check failed: {probe.Message}"); state = NotificationCheck.Failed; }
            else
            {
                // Delivery is verified only by an alert for this pipeline that the server accepted; a refused one is a failure.
                var last = (await notificationLog.ListAsync(500, ct)).Where(r => r.Target == p.Name).OrderByDescending(r => r.At).FirstOrDefault();
                state = last is null ? NotificationCheck.ConnectionVerified : last.Sent ? NotificationCheck.DeliveryVerified : NotificationCheck.Failed;
                if (last is { Sent: false }) problems.Add($"The last alert ({last.At:yyyy-MM-dd HH:mm} UTC) was not delivered: {last.Error}");
            }
        }
        if (to.Count == 0) problems.Add("Nobody would receive these notifications: choose people with an e-mail address.");
        if (!n.OnFailure && !n.OnRecovery && !n.OnSuccess) problems.Add("No event is chosen, so nothing is sent.");
        var events = string.Join(", ", new[] { n.OnFailure ? "failure" : null, n.OnRecovery ? "recovery" : null, n.OnSuccess ? "success" : null }.Where(x => x is not null));
        var summary = $"{events}; to {(to.Count == 0 ? "nobody" : string.Join(", ", to))}{(skipped.Count > 0 ? $"; skipped {string.Join(", ", skipped)}" : "")}{(problems.Count > 0 ? $"; NOT READY: {problems[0]}" : "")}";
        if (to.Count == 0 || (!n.OnFailure && !n.OnRecovery && !n.OnSuccess)) state = state == NotificationCheck.Failed ? state : NotificationCheck.NotConfigured;
        return new(problems.Count == 0, to, skipped, problems, summary, state);
    }
}
