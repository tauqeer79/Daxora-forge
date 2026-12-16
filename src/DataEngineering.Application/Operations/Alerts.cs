using DataEngineering.Application.Platform;
using DataEngineering.Domain;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Application.Operations;

/// <summary>
/// Sends run and agent alerts through the configured SMTP server and records every attempt.
/// Alerting never fails the caller: a run's outcome is already stored before an alert is tried.
/// </summary>
public sealed class RunAlerts(ISettingsStore settings, SettingsAppService settingsService, IEmailSender email, INotificationLog log,
    IPipelineRepository pipelines, ILogger<RunAlerts> logger, IRunLogStore runLogs, IRunRepository runHistory, IMailLocalizer m,
    IUserRepository users, IProjectRepository projectRepo)
{
    /// <summary>
    /// With a pipeline's own notification choices: alert on failure, on the first success after a failure (recovery) and,
    /// if chosen, on every success. SMTP must still be configured; the platform-wide switches do not apply to such a pipeline.
    /// </summary>
    public static NotificationKind? PipelineKind(PipelineNotifications n, RunRecord run, bool retryQueued, bool previousFailed, int notifyAfterRetries) => run.Status switch
    {
        RunStatus.Failed when n.OnFailure && (!retryQueued || (notifyAfterRetries > 0 && run.Attempt - 1 >= notifyAfterRetries)) => NotificationKind.RunFailed,
        RunStatus.Succeeded when n.OnRecovery && previousFailed => NotificationKind.RunRecovered,
        RunStatus.Succeeded when n.OnSuccess => NotificationKind.RunSucceeded,
        _ => null,
    };

    /// <summary>
    /// The people a pipeline's notifications go to: the owner, the project's operators (Operator, Editor, Owner) and chosen
    /// members, each only while active, still a member of the project and with an e-mail address; plus the extra addresses.
    /// </summary>
    public static List<string> Recipients(PipelineNotifications n, PipelineDefinition p, Project? project, IReadOnlyList<AppUser> all, out List<string> skipped)
    {
        skipped = [];
        var byId = all.ToDictionary(u => u.Id);
        var ids = new List<Guid>();
        if (n.NotifyOwner) ids.Add(p.OwnerId);
        if (n.NotifyOperators && project is not null) ids.AddRange(project.Members.Where(x => x.Role >= ProjectRole.Operator).Select(x => x.UserId));
        ids.AddRange(n.Members);
        var to = new List<string>();
        foreach (var id in ids.Distinct())
        {
            if (!byId.TryGetValue(id, out var u)) { skipped.Add("a user who no longer exists"); continue; }
            if (u.IsDisabled) { skipped.Add($"{u.UserName} (disabled)"); continue; }
            var member = project is null || project.Members.Any(x => x.UserId == id) || u.Role == AppRole.Administrator;
            if (!member) { skipped.Add($"{u.UserName} (not a member of the project)"); continue; }
            if (!System.Net.Mail.MailAddress.TryCreate(u.Email, out _)) { skipped.Add($"{u.UserName} (no e-mail address)"); continue; }
            to.Add(u.Email);
        }
        to.AddRange(Text.SplitList(p.AlertRecipients));
        return to.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>True when this outcome should alert under the current settings.</summary>
    public static bool ShouldAlert(SmtpSettings smtp, RunRecord run, bool retryQueued)
    {
        if (!smtp.IsConfigured) return false;
        return run.Status switch
        {
            RunStatus.Failed => smtp.NotifyOnFailure && (!retryQueued || (smtp.NotifyAfterRetries > 0 && run.Attempt - 1 >= smtp.NotifyAfterRetries)),
            RunStatus.Succeeded => smtp.NotifyOnSuccess,
            _ => false,
        };
    }

    public async Task RunFinishedAsync(RunRecord run, bool retryQueued, CancellationToken ct)
    {
        try
        {
            var s = await settings.GetAsync(ct);
            var pipeline = await pipelines.GetAsync(run.PipelineId, ct);
            List<string> to;
            var kind = run.Status == RunStatus.Failed ? NotificationKind.RunFailed : NotificationKind.RunSucceeded;
            if (pipeline?.Notifications is { } own)
            {
                if (!s.Smtp.IsConfigured) return;
                var previousFailed = false;
                if (run.Status == RunStatus.Succeeded && own.OnRecovery)
                {
                    var before = (await runHistory.QueryAsync(new RunQuery { PipelineId = run.PipelineId, FinishedOnly = true, Take = 5 }, ct))
                        .Where(r => r.Id != run.Id && r.Status is RunStatus.Succeeded or RunStatus.Failed && (r.EndedAt ?? r.QueuedAt) <= (run.EndedAt ?? DateTimeOffset.UtcNow))
                        .OrderByDescending(r => r.EndedAt ?? r.QueuedAt).FirstOrDefault();
                    previousFailed = before?.Status == RunStatus.Failed;
                }
                if (PipelineKind(own, run, retryQueued, previousFailed, s.Smtp.NotifyAfterRetries) is not { } k) return;
                kind = k;
                var project = pipeline.ProjectId is { } pid ? await projectRepo.GetAsync(pid, ct) : null;
                to = Recipients(own, pipeline, project, await users.ListAsync(ct), out _);
            }
            else
            {
                if (!ShouldAlert(s.Smtp, run, retryQueued)) return;
                to = Text.SplitList(s.Smtp.Recipients).Concat(Text.SplitList(pipeline?.AlertRecipients)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
            if (to.Count == 0) return;
            using var lang = m.Use(s.Organization.DefaultLanguage);
            var env = s.Application.EnvironmentName;
            var failed = run.Status == RunStatus.Failed;
            var subject = "[" + env + "] " + (failed ? m.F("FAILED: {0} v{1}", run.PipelineName, run.Version)
                : kind == NotificationKind.RunRecovered ? m.F("Recovered: {0} v{1}", run.PipelineName, run.Version) : m.F("Succeeded: {0} v{1}", run.PipelineName, run.Version))
                + (failed && retryQueued ? " " + m.F("(attempt {0} of {1}, retrying)", run.Attempt, run.MaxAttempts) : "");
            var problems = failed ? (await runLogs.ReadAsync(run.Id, ct)).Where(l => l.Level != RunLogLevel.Info).TakeLast(5).ToList() : [];
            var link = s.Application.PublicUrl.Trim().TrimEnd('/') is { Length: > 0 } baseUrl ? $"{baseUrl}/runs/{run.Id}" : null;
            string explained;
            try
            {
                var e = Pipelines.RunExplainer.Explain(run, (await runHistory.QueryAsync(new RunQuery { PipelineId = run.PipelineId, Take = 200 }, ct)).ToList(), await runLogs.ReadAsync(run.Id, ct));
                explained = m.Sentence(e.Head) + "\n" + string.Join("\n", e.Points.Select(p => "  • " + m.Sentence(p)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { explained = ""; }
            var body = string.Join("\n", new[]
            {
                explained.Length > 0 ? m.T("What happened:") + "\n" + explained + "\n" : "",
                m.F("Pipeline: {0} (version {1})", run.PipelineName, run.Version),
                m.F("Diagnostics: {0}", run.DiagnosticsRef) + (link is null ? "" : $"  {link}"),
                m.F("Environment: {0}", env),
                m.F("Status: {0}", m.T(run.Status.ToString())) + (failed ? " — " + m.T(retryQueued ? "an automatic retry is queued" : "no further automatic retries") : ""),
                m.F("Trigger: {0} by {1}", m.T(run.Trigger.ToString()), run.RequestedBy),
                m.F("Agent: {0}", run.AgentName.Length > 0 ? run.AgentName : "—"),
                m.F("Started: {0}", run.StartedAt?.ToString("u")),
                m.F("Ended: {0}", run.EndedAt?.ToString("u")) + (run.Duration is { } d ? $" ({d.TotalSeconds:N0} s)" : ""),
                m.F("Rows: read {0}, written {1}, rejected {2}", run.RowsRead.ToString("N0"), run.RowsWritten.ToString("N0"), run.RowsRejected.ToString("N0")),
                m.F("Attempt: {0} of {1}", run.Attempt, run.MaxAttempts),
                m.F("Run id: {0}", run.Id),
                failed && run.FailedStep.Length > 0 ? m.F("Failed step: {0}", run.FailedStep) : "",
                failed ? "\n" + m.T("Error:") + "\n" + run.Error : "",
                problems.Count > 0 ? "\n" + m.T("Last warnings and errors:") + "\n" + string.Join("\n", problems.Select(l => $"  {l.At:HH:mm:ss} {l.Level}: {(l.Message.Length > 300 ? l.Message[..300] + "…" : l.Message)}")) : "",
                "\n" + m.T("Open Runs in Daxora ETL for the full log."),
            });
            if (kind == NotificationKind.RunRecovered) body = m.T("The pipeline succeeded again after a failed run.") + "\n\n" + body;
            await SendAsync(kind, s.Smtp, to, subject, body, run.PipelineName, run.Id, ct, pipeline is not null, pipeline?.ProjectId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Run alert for {RunId} failed", run.Id);
        }
    }

    /// <summary>
    /// Schema drift and quality breaches. When the run failed because of them, the failure alert already says so,
    /// so these go out only for runs that continued (warnings) or when failure alerts are off.
    /// </summary>
    public async Task GovernanceAsync(RunRecord run, SchemaDriftEvent? drift, CancellationToken ct)
    {
        try
        {
            var s = await settings.GetAsync(ct);
            if (!s.Smtp.IsConfigured) return;
            if (run.Status == RunStatus.Failed && s.Smtp.NotifyOnFailure) return;
            var pipeline = await pipelines.GetAsync(run.PipelineId, ct);
            var to = Text.SplitList(s.Smtp.Recipients).Concat(Text.SplitList(pipeline?.AlertRecipients)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (to.Count == 0) return;
            using var lang = m.Use(s.Organization.DefaultLanguage);
            var env = s.Application.EnvironmentName;
            if (drift is not null && s.Smtp.NotifyOnSchemaDrift)
            {
                var lines = drift.Changes.Select(c => $"  - {c}");
                await SendAsync(NotificationKind.SchemaDrift, s.Smtp, to, $"[{env}] " + m.F("Schema drift: {0} {1} ({2})", drift.ConnectionName, drift.ObjectPath, run.PipelineName),
                    m.F("The source of {0} v{1} changed since the design was compiled:", run.PipelineName, run.Version) + $"\n{string.Join("\n", lines)}\n\n" +
                    m.T(drift.StoppedRun ? "The drift policy stopped the run; nothing was written." : "The run continued under the drift policy.") +
                    "\n" + m.T("Review it on the Schema Drift page, refresh the pipeline's columns if needed, and acknowledge it."), run.PipelineName, run.Id, ct, pipeline is not null, pipeline?.ProjectId);
            }
            var breaches = run.Quality.Where(q => !q.Passed).ToList();
            if (breaches.Count > 0 && s.Smtp.NotifyOnQualityThreshold)
            {
                var lines = breaches.Select(b => $"  - {b.Name} [{b.Severity}]: {b.Detail}" + (b.Samples.Count > 0 ? $" e.g. {string.Join("; ", b.Samples.Take(3))}" : ""));
                await SendAsync(NotificationKind.QualityBreach, s.Smtp, to, $"[{env}] " + m.F("Data quality: {0} rule(s) breached in {1} (score {2}%)", breaches.Count, run.PipelineName, run.QualityScore?.ToString("0")),
                    m.F("Run {0} of {1} v{2} ({3}):", run.Id, run.PipelineName, run.Version, m.T(run.Status.ToString())) + $"\n{string.Join("\n", lines)}\n\n" + m.T("See Data Quality for the history."), run.PipelineName, run.Id, ct, pipeline is not null, pipeline?.ProjectId);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Governance alert for {RunId} failed", run.Id);
        }
    }

    /// <summary>The daily summary to the alert recipients.</summary>
    public async Task DailySummaryAsync(string body, int problems, CancellationToken ct)
    {
        try
        {
            var s = await settings.GetAsync(ct);
            var to = Text.SplitList(s.Smtp.Recipients);
            if (!s.Smtp.IsConfigured || to.Count == 0) return;
            using var lang = m.Use(s.Organization.DefaultLanguage);
            await SendAsync(NotificationKind.DailySummary, s.Smtp, to,
                $"[{s.Application.EnvironmentName}] " + (problems == 0 ? m.T("Daily summary: all good") : m.F("Daily summary: {0} problem(s)", problems)), body, "daily summary", null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Daily summary failed"); }
    }

    /// <summary>Freshness: a destination has not been loaded successfully within its target.</summary>
    public async Task StaleAsync(PipelineDefinition p, FreshnessRow row, CancellationToken ct)
    {
        try
        {
            var s = await settings.GetAsync(ct);
            if (!s.Smtp.IsConfigured) return;
            var to = Text.SplitList(s.Smtp.Recipients).Concat(Text.SplitList(p.AlertRecipients)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (to.Count == 0) return;
            var env = s.Application.EnvironmentName;
            var link = s.Application.PublicUrl.Trim().TrimEnd('/') is { Length: > 0 } baseUrl ? $"\n{baseUrl}/freshness" : "";
            using var lang = m.Use(s.Organization.DefaultLanguage);
            await SendAsync(NotificationKind.Stale, s.Smtp, to, $"[{env}] " + m.F("Stale data: {0} ({1})", row.Destination, p.Name),
                m.F("Pipeline: {0}", p.Name) + "\n" + m.F("Destination: {0}", row.Destination) + "\n" + m.F("Target: loaded every {0}", FreshnessService.Hours(p.FreshnessHours ?? 0)) + "\n" +
                m.F("Last success: {0}", row.LastSuccessAt is { } t ? t.ToString("u") : m.T("never")) + "\n" + m.F("Last run: {0}", row.LastStatus is { } ls ? m.T(ls.ToString()) : m.T("none")) + $"\n\n{row.Note}\n" +
                m.T("Check the schedule, the Runtime agent and the last run's log. This alert is sent once; the next successful load re-arms it.") + link,
                p.Name, row.LastRunId, ct, true, p.ProjectId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Stale alert for {Pipeline} failed", p.Name);
        }
    }

    /// <summary>Model monitoring and retraining (Data IQ): drift found, a retrained version promoted or waiting for review. Never throws.</summary>
    public async Task ModelAsync(string subject, string body, string target, CancellationToken ct)
    {
        try
        {
            var s = await settings.GetAsync(ct);
            if (!s.Smtp.IsConfigured) return;
            var to = Text.SplitList(s.Smtp.Recipients).ToList();
            if (to.Count == 0) return;
            var link = s.Application.PublicUrl.Trim().TrimEnd('/') is { Length: > 0 } baseUrl ? $"\n\n{baseUrl}/predictions" : "";
            using var lang = m.Use(s.Organization.DefaultLanguage);
            await SendAsync(NotificationKind.Model, s.Smtp, to, $"[{s.Application.EnvironmentName}] " + subject, body + link, target, null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Model alert for {Model} failed", target);
        }
    }

    /// <summary>End-of-scenario email: every step with its outcome. Never throws.</summary>
    public async Task ScenarioFinishedAsync(Scenario scenario, ScenarioExecution exec, CancellationToken ct)
    {
        try
        {
            var s = await settings.GetAsync(ct);
            if (!s.Smtp.IsConfigured) return;
            var to = Text.SplitList(s.Smtp.Recipients).Concat(Text.SplitList(scenario.AlertRecipients)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (to.Count == 0) return;
            var env = s.Application.EnvironmentName;
            var lines = exec.Steps.Select(r => r.Index > 0 ? $"  {r.Index}. {r.Pipeline}: {r.Outcome}" : $"  {r.Outcome}");
            var link = s.Application.PublicUrl.Trim().TrimEnd('/') is { Length: > 0 } baseUrl ? $"\n{baseUrl}/scenarios" : "";
            using var lang = m.Use(s.Organization.DefaultLanguage);
            await SendAsync(NotificationKind.Scenario, s.Smtp, to, $"[{env}] " + m.F("Scenario {0}: {1}", m.T(exec.Status.ToString()).ToUpperInvariant(), scenario.Name),
                m.F("Scenario: {0}", scenario.Name) + "\n" + m.F("Status: {0}", m.T(exec.Status.ToString())) + "\n" + m.F("Trigger: {0}", m.T(exec.Trigger.ToString())) + "\n" +
                m.F("Started: {0}", exec.StartedAt.ToString("u")) + "\n" + m.F("Ended: {0}", exec.EndedAt?.ToString("u")) + "\n\n" + m.T("Steps:") + $"\n{string.Join("\n", lines)}{link}",
                scenario.Name, null, ct, true, scenario.ProjectId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Scenario alert for {Scenario} failed", scenario.Name);
        }
    }

    /// <summary>One alert per outage: agents that stopped reporting and have not been alerted since they were last seen.</summary>
    public async Task CheckAgentsAsync(IAgentRepository agents, CancellationToken ct)
    {
        try
        {
            var s = await settings.GetAsync(ct);
            foreach (var a in await agents.ListAsync(ct))
            {
                if (a.IsRevoked || a.LastSeenAt is null) continue;
                if (a.IsOnline)
                {
                    if (a.OfflineAlertedAt is not null) { a.OfflineAlertedAt = null; await agents.UpdateAsync(a.Id, current => current.OfflineAlertedAt = a.OfflineAlertedAt, ct); }
                    continue;
                }
                // Grace period beyond the online window, so a restart does not page anyone.
                if (DateTimeOffset.UtcNow - a.LastSeenAt.Value < TimeSpan.FromMinutes(3) || a.OfflineAlertedAt is not null) continue;
                a.OfflineAlertedAt = DateTimeOffset.UtcNow;
                await agents.UpdateAsync(a.Id, current => current.OfflineAlertedAt = a.OfflineAlertedAt, ct);
                if (!s.Smtp.IsConfigured || !s.Smtp.NotifyOnRuntimeOffline) continue;
                var to = Text.SplitList(s.Smtp.Recipients);
                if (to.Count == 0) continue;
                var env = s.Application.EnvironmentName;
                using var lang = m.Use(s.Organization.DefaultLanguage);
                await SendAsync(NotificationKind.AgentOffline, s.Smtp, to, $"[{env}] " + m.F("Runtime agent offline: {0}", a.Name),
                    m.F("Runtime agent {0} on {1} has not reported since {2}.", a.Name, a.Host, a.LastSeenAt?.ToString("u")) + "\n" + m.T("Queued runs wait until an agent is online.") + "\n" +
                    m.T("Check the service on that server, its network path to the control plane, and its token."),
                    a.Name, null, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Agent offline check failed");
        }
    }

    /// <summary>Emails the report the agent built for a successful run to the pipeline's report recipients.</summary>
    public async Task RunReportAsync(RunRecord run, DataEngineering.Domain.Agents.RunReportFile file, CancellationToken ct)
    {
        try
        {
            var s = await settings.GetAsync(ct);
            var pipeline = await pipelines.GetAsync(run.PipelineId, ct);
            if (pipeline is not { Report.Enabled: true }) return;
            var to = Text.SplitList(pipeline.Report.Recipients).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var title = string.IsNullOrWhiteSpace(pipeline.Report.Title) ? pipeline.Name : pipeline.Report.Title.Trim();
            var subject = $"[{s.Application.EnvironmentName}] {title} · {DateTime.UtcNow:yyyy-MM-dd}";
            var record = new NotificationRecord { Kind = NotificationKind.RunReport, Subject = subject, Recipients = string.Join(", ", to), RunId = run.Id, Target = run.PipelineName, ScopeRecorded = true, ProjectId = pipeline.ProjectId };
            if (!s.Smtp.IsConfigured || to.Count == 0)
            {
                record.Error = !s.Smtp.IsConfigured ? "Email (SMTP) is not configured; the report was not sent." : "The report has no recipients.";
                await log.AddAsync(record, ct);
                return;
            }
            var link = s.Application.PublicUrl.Trim().TrimEnd('/') is { Length: > 0 } baseUrl ? $"{baseUrl}/runs/{run.Id}" : null;
            var text = $"{title}\n\nPipeline {run.PipelineName} v{run.Version} finished at {run.EndedAt:yyyy-MM-dd HH:mm} UTC: {run.RowsWritten:N0} row(s) loaded, {run.RowsRejected:N0} rejected.\n"
                       + $"The report is attached ({file.FileName}).{(link is null ? "" : $"\nRun details: {link}")}";
            var html = $"<h2 style=\"color:#087a3b;font-family:Segoe UI,Arial\">{System.Net.WebUtility.HtmlEncode(title)}</h2>"
                       + $"<p style=\"font-family:Segoe UI,Arial\">Pipeline <b>{System.Net.WebUtility.HtmlEncode(run.PipelineName)}</b> v{run.Version} finished at {run.EndedAt:yyyy-MM-dd HH:mm} UTC: "
                       + $"<b>{run.RowsWritten:N0}</b> row(s) loaded, {run.RowsRejected:N0} rejected. The report is attached.</p>"
                       + (link is null ? "" : $"<p><a href=\"{System.Net.WebUtility.HtmlEncode(link)}\">Open the run</a></p>");
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                await email.SendRichAsync(settingsService.SmtpEndpointFrom(s.Smtp), to, subject, text, html,
                    [new MailAttachment(file.FileName, file.ContentType, Convert.FromBase64String(file.Base64))], timeout.Token);
                record.Sent = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { record.Error = ex.Message; }
            await log.AddAsync(record, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Run report for {RunId} failed", run.Id);
        }
    }

    private async Task SendAsync(NotificationKind kind, SmtpSettings smtp, IReadOnlyList<string> to, string subject, string body, string target, Guid? runId, CancellationToken ct, bool scopeRecorded = false, Guid? projectId = null)
    {
        var record = new NotificationRecord { Kind = kind, Subject = subject, Recipients = string.Join(", ", to), RunId = runId, Target = target, ScopeRecorded = scopeRecorded, ProjectId = projectId };
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            await email.SendAsync(settingsService.SmtpEndpointFrom(smtp), to, subject, body, timeout.Token);
            record.Sent = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            record.Error = ex.Message;
            logger.LogWarning("Alert '{Subject}' not sent: {Error}", subject, ex.Message);
        }
        await log.AddAsync(record, ct);
    }
}

public sealed class NotificationAppService(INotificationLog log, AccessGuard guard, Platform.ProjectService projects, IRunRepository runs, IPipelineRepository pipelines)
{
    public async Task<IReadOnlyList<NotificationRecord>> ListAsync(int take = 500, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        var limit = Math.Clamp(take, 1, INotificationLog.RetainedLimit);
        if (user.Role == AppRole.Administrator && scope.Focus is null) return await log.ListAsync(limit, ct);
        var records = await log.ListAsync(INotificationLog.RetainedLimit, ct);

        var visible = new List<NotificationRecord>();
        var pipelineScopes = new Dictionary<Guid, Guid?>();
        foreach (var entry in records)
        {
            if (visible.Count == limit) break;
            if (entry.ScopeRecorded)
            {
                if (scope.Sees(entry.ProjectId)) visible.Add(entry);
                continue;
            }
            // Legacy records can be linked safely by immutable run/pipeline ids.
            // A display name alone cannot identify the owning project.
            if (entry.RunId is not {} runId || await runs.GetAsync(runId, ct) is not {} run) continue;
            if (!pipelineScopes.TryGetValue(run.PipelineId, out var owner))
            {
                if (await pipelines.GetAsync(run.PipelineId, ct) is not {} pipeline) continue;
                pipelineScopes[run.PipelineId] = owner = pipeline.ProjectId;
            }
            if (scope.Sees(owner)) visible.Add(entry);
        }
        return visible;
    }
}