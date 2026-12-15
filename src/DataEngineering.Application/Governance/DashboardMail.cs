using System.Globalization;
using System.Net;
using System.Text;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Application.Governance;

/// <summary>One dashboard tile as it goes into an e-mail: its chart result, or why it could not be computed.</summary>
public sealed record DigestTile(string Name, ChartType Type, ChartResult? Result, string? Error);

/// <summary>Html refers to Images by "cid:" (the e-mail); PreviewHtml embeds them as data URIs (the in-app preview).</summary>
public sealed record DigestPreview(string Subject, string Html, string Text, int Tiles, int Failed, byte[]? Excel, IReadOnlyList<MailAttachment> Images, string PreviewHtml);

/// <summary>E-mail-safe rendering: tables and inline styles only (Outlook ignores CSS classes, SVG and scripts).</summary>
public static class DigestRenderer
{
    public const int MaxRowsPerTile = 15;
    static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    public static string Format(object? v) => v switch
    {
        null => "",
        decimal d => d.ToString(d == Math.Round(d) ? "N0" : "N2", CultureInfo.InvariantCulture),
        double d => double.IsFinite(d) ? d.ToString(Math.Abs(d - Math.Round(d)) < 1e-9 ? "N0" : "N2", CultureInfo.InvariantCulture) : "",
        float f => ((double)f).ToString("N2", CultureInfo.InvariantCulture),
        int or long or short => Convert.ToDecimal(v).ToString("N0", CultureInfo.InvariantCulture),
        DateTime t => t.TimeOfDay == TimeSpan.Zero ? t.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) : t.ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    static decimal? Number(object? v) => v switch
    {
        decimal d => d, int or long or short or byte => Convert.ToDecimal(v), double d when double.IsFinite(d) => (decimal)d, float f when float.IsFinite(f) => (decimal)f, _ => null,
    };

    public static string Html(string org, string dashboard, string description, string note, string when, string? link, IReadOnlyList<DigestTile> tiles, bool masked, Func<DigestTile, string?>? image = null, IMailLocalizer? m = null)
    {
        m ??= new EnglishMail();
        var rtl = m.RightToLeft;
        var align = rtl ? "right" : "left";
        var sb = new StringBuilder();
        sb.Append($"<!DOCTYPE html><html{(rtl ? " dir=\"rtl\" lang=\"ar\"" : "")}><body{(rtl ? " dir=\"rtl\"" : "")} style=\"margin:0;padding:0;background:#f4f7fb;font-family:Segoe UI,Arial,sans-serif;color:#10233f\">");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#f4f7fb\"><tr><td align=\"center\" style=\"padding:24px 12px\">");
        sb.Append("<table role=\"presentation\" width=\"680\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:680px;width:100%\">");
        sb.Append($"<tr><td style=\"background:#0a2650;color:#ffffff;padding:22px 26px;border-radius:12px 12px 0 0\"><div style=\"font-size:12px;letter-spacing:1px;text-transform:uppercase;color:#8fd6f5\">{E(org.Length > 0 ? org : "Daxora ETL")} · {E(m.T("dashboard"))}</div>");
        sb.Append($"<div style=\"font-size:22px;font-weight:bold;margin-top:6px\">{E(dashboard)}</div><div style=\"font-size:13px;color:#bcd2ea;margin-top:4px\">{E(when)}</div></td></tr>");
        sb.Append("<tr><td style=\"background:#ffffff;padding:20px 26px;border-radius:0 0 12px 12px\">");
        if (note.Trim().Length > 0) sb.Append($"<p style=\"margin:0 0 16px;font-size:14px;line-height:1.5\">{E(note)}</p>");
        else if (description.Trim().Length > 0) sb.Append($"<p style=\"margin:0 0 16px;font-size:14px;color:#4d6380\">{E(description)}</p>");

        // KPIs first, side by side (three per row).
        var kpis = tiles.Where(t => t.Result?.Kpi is not null || t.Type == ChartType.Kpi).ToList();
        if (kpis.Count > 0)
        {
            sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"8\" style=\"margin:0 -8px 8px\">");
            foreach (var row in kpis.Chunk(3))
            {
                sb.Append("<tr>");
                foreach (var k in row)
                {
                    var value = k.Error is not null ? "—" : Format(k.Result?.Kpi);
                    sb.Append($"<td width=\"33%\" style=\"background:#eef6ff;border-radius:10px;padding:14px 16px;vertical-align:top\"><div style=\"font-size:12px;color:#4d6380\">{E(k.Name)}</div><div style=\"font-size:26px;font-weight:bold;color:#0b4f8c;margin-top:4px\">{E(value)}</div>{(k.Error is not null ? $"<div style=\"font-size:11px;color:#b42318\">{E(k.Error)}</div>" : "")}</td>");
                }
                for (var i = row.Length; i < 3; i++) sb.Append("<td width=\"33%\"></td>");
                sb.Append("</tr>");
            }
            sb.Append("</table>");
        }

        foreach (var t in tiles.Except(kpis))
        {
            sb.Append($"<h3 style=\"font-size:15px;margin:20px 0 8px\">{E(t.Name)}</h3>");
            if (t.Error is not null || t.Result is null) { sb.Append($"<p style=\"font-size:13px;color:#b42318;margin:0\">{E(m.F("Not available: {0}", t.Error ?? m.T("no data")))}</p>"); continue; }
            var r = t.Result;
            if (r.Rows.Count == 0) { sb.Append($"<p style=\"font-size:13px;color:#4d6380;margin:0\">{E(m.T("No data for this period."))}</p>"); continue; }
            var src = image?.Invoke(t);
            if (src is not null) sb.Append($"<img src=\"{E(src)}\" width=\"600\" alt=\"{E(t.Name)}\" style=\"display:block;width:100%;max-width:600px;height:auto;border:0;margin:0 0 8px\" />");
            // The first numeric column after the category drives the bar (not needed under a picture).
            var barCol = src is not null ? -1 : Enumerable.Range(1, Math.Max(0, r.Columns.Count - 1)).FirstOrDefault(i => r.Rows.Any(x => Number(i < x.Length ? x[i] : null) is not null), -1);
            var max = barCol < 0 ? 0 : r.Rows.Max(x => Math.Abs(Number(x[barCol]) ?? 0));
            sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"border-collapse:collapse;font-size:13px\"><tr>");
            foreach (var c in r.Columns) sb.Append($"<th align=\"{align}\" style=\"padding:6px 8px;border-bottom:2px solid #dfe7f1;color:#4d6380;font-weight:600\">{E(c)}</th>");
            if (barCol >= 0) sb.Append("<th style=\"border-bottom:2px solid #dfe7f1\"></th>");
            sb.Append("</tr>");
            foreach (var row in r.Rows.Take(MaxRowsPerTile))
            {
                sb.Append("<tr>");
                for (var i = 0; i < r.Columns.Count; i++)
                {
                    var v = i < row.Length ? row[i] : null;
                    var num = Number(v) is not null;
                    sb.Append($"<td{(num ? $" align=\"{(rtl ? "left" : "right")}\"" : "")} style=\"padding:6px 8px;border-bottom:1px solid #eef3f8;white-space:nowrap\">{E(Format(v))}</td>");
                }
                if (barCol >= 0)
                {
                    var pct = max == 0 ? 0 : (int)Math.Round(Math.Abs(Number(row[barCol]) ?? 0) / max * 100);
                    sb.Append($"<td width=\"40%\" style=\"padding:6px 8px;border-bottom:1px solid #eef3f8\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr>");
                    if (pct > 0) sb.Append($"<td width=\"{pct}%\" style=\"background:#29a3e0;height:10px;border-radius:3px;font-size:0;line-height:0\">&nbsp;</td>");
                    if (pct < 100) sb.Append($"<td width=\"{100 - pct}%\" style=\"font-size:0;line-height:0\">&nbsp;</td>");
                    sb.Append("</tr></table></td>");
                }
                sb.Append("</tr>");
            }
            sb.Append("</table>");
            var more = r.Rows.Count - MaxRowsPerTile;
            var notes = new List<string>();
            if (more > 0) notes.Add(m.F("{0} more row(s) in the attachment or the live dashboard", more.ToString("N0")));
            if (r.Truncated) notes.Add(m.T("computed on the first rows of a large table"));
            if (notes.Count > 0) sb.Append($"<div style=\"font-size:11px;color:#7a8ca5;margin-top:4px\">{E(string.Join("; ", notes))}.</div>");
        }

        if (link is not null) sb.Append($"<p style=\"margin:24px 0 0\"><a href=\"{E(link)}\" style=\"display:inline-block;background:#0b6fd1;color:#ffffff;text-decoration:none;padding:10px 18px;border-radius:8px;font-weight:600\">{E(m.T("Open the live dashboard"))}</a></p>");
        sb.Append($"<p style=\"font-size:11px;color:#7a8ca5;margin:22px 0 0\">{E(m.T(masked ? "Sent by Daxora ETL. Sensitive columns are masked in e-mails. Figures are as of the time above." : "Sent by Daxora ETL. Figures are as of the time above."))}</p>");
        sb.Append("</td></tr></table></td></tr></table></body></html>");
        return sb.ToString();
    }

    public static string Text(string dashboard, string note, string when, string? link, IReadOnlyList<DigestTile> tiles, IMailLocalizer? m = null)
    {
        m ??= new EnglishMail();
        var sb = new StringBuilder($"{dashboard}\n{when}\n");
        if (note.Trim().Length > 0) sb.Append('\n').Append(note.Trim()).Append('\n');
        foreach (var t in tiles)
        {
            sb.Append($"\n{t.Name}\n");
            if (t.Error is not null || t.Result is null) { sb.Append("  " + m.F("Not available: {0}", t.Error ?? m.T("no data")) + "\n"); continue; }
            if (t.Result.Kpi is { } k) { sb.Append($"  {Format(k)}\n"); continue; }
            foreach (var row in t.Result.Rows.Take(MaxRowsPerTile)) sb.Append("  ").Append(string.Join(" | ", row.Select(Format))).Append('\n');
        }
        if (link is not null) sb.Append("\n" + m.F("Open the live dashboard: {0}", link) + "\n");
        return sb.ToString();
    }
}

/// <summary>Scheduled dashboard e-mails: subscriptions, previews, "send now" and the scheduler tick.</summary>
public sealed class DashboardMailService(IDashboardRepository dashboards, IChartRepository charts, ChartService chartService, ISettingsStore settings,
    SettingsAppService settingsService, IEmailSender email, INotificationLog log, IUserRepository users, AccessGuard guard, AuditWriter audit,
    ILogger<DashboardMailService> logger, IMailLocalizer m)
{
    public const int MaxRecipients = 50;
    public const int MaxSubscriptions = 10;

    /// <summary>Whether e-mail is set up, and the time zone schedules use (no secrets; for the schedule form).</summary>
    public async Task<(bool SmtpReady, string TimeZone)> StatusAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var s = await settings.GetAsync(ct);
        return (s.Smtp.IsConfigured, s.Application.TimeZone);
    }

    public async Task<DashboardSubscription> SaveSubscriptionAsync(Guid dashboardId, DashboardSubscription input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var d = await dashboards.GetAsync(dashboardId, ct) ?? throw new NotFoundException("The dashboard no longer exists.");
        if (!await chartService.CanEditAsync(d.ProjectId, ct)) throw new AccessDeniedException("You cannot change this dashboard's project.");
        var to = Validate(input);
        var existing = d.Subscriptions.FirstOrDefault(s => s.Id == input.Id);
        if (existing is null && d.Subscriptions.Count >= MaxSubscriptions) throw new ValidationException($"A dashboard can have at most {MaxSubscriptions} schedules.");
        var s = existing ?? new DashboardSubscription { Id = input.Id };
        s.Recipients = string.Join(", ", to);
        s.Frequency = input.Frequency; s.Hour = input.Hour; s.Minute = input.Minute; s.WeekDay = input.WeekDay; s.MonthDay = input.MonthDay;
        s.SkipDays = input.Frequency == DigestFrequency.Daily ? input.SkipDays.Distinct().ToList() : [];
        s.AttachExcel = input.AttachExcel; s.ChartImages = input.ChartImages; s.Note = Text.Clean(input.Note); s.Enabled = input.Enabled;
        // Whoever saves it owns it: the e-mail shows what this person may see (sensitive columns masked regardless).
        s.OwnerId = user.Id; s.OwnerName = user.UserName;
        if (existing is null)
        {
            d.Subscriptions.Add(s);
            // Do not send an occurrence that already passed today; start from the next one.
            s.LastDueAt = await LocalLastDueUtcAsync(s, DateTimeOffset.UtcNow, ct);
        }
        await dashboards.SaveAsync(d, ct);
        await audit.WriteAsync(user.UserName, existing is null ? "dashboard.mail.create" : "dashboard.mail.update", d.Name, $"{DigestSchedule.Describe(s)} to {s.Recipients}", ct: ct);
        return s;
    }

    public async Task DeleteSubscriptionAsync(Guid dashboardId, Guid subscriptionId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var d = await dashboards.GetAsync(dashboardId, ct) ?? throw new NotFoundException("The dashboard no longer exists.");
        if (!await chartService.CanEditAsync(d.ProjectId, ct)) throw new AccessDeniedException("You cannot change this dashboard's project.");
        if (d.Subscriptions.RemoveAll(s => s.Id == subscriptionId) == 0) throw new NotFoundException("That schedule no longer exists.");
        await dashboards.SaveAsync(d, ct);
        await audit.WriteAsync(user.UserName, "dashboard.mail.delete", d.Name, ct: ct);
    }

    /// <summary>Builds the e-mail as the current user (masked) without sending it.</summary>
    public async Task<DigestPreview> PreviewAsync(Guid dashboardId, DashboardSubscription s, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var d = await chartService.DashboardAsync(dashboardId, ct) ?? throw new NotFoundException("The dashboard no longer exists.");
        using (ActingUser.Use(user.Id, maskSensitive: true)) return await BuildAsync(d, s, DateTimeOffset.UtcNow, ct);
    }

    /// <summary>Sends one schedule now (to its recipients), as its owner.</summary>
    public async Task<string> SendNowAsync(Guid dashboardId, Guid subscriptionId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var d = await dashboards.GetAsync(dashboardId, ct) ?? throw new NotFoundException("The dashboard no longer exists.");
        if (!await chartService.CanEditAsync(d.ProjectId, ct)) throw new AccessDeniedException("You cannot change this dashboard's project.");
        var s = d.Subscriptions.FirstOrDefault(x => x.Id == subscriptionId) ?? throw new NotFoundException("That schedule no longer exists.");
        var smtp = (await settings.GetAsync(ct)).Smtp;
        if (!smtp.IsConfigured) throw new ValidationException("Set up e-mail first (Admin › Email Settings).");
        var result = await DeliverAsync(d, s, DateTimeOffset.UtcNow, null, ct);
        await audit.WriteAsync(user.UserName, "dashboard.mail.send", d.Name, result, !s.LastFailed, ct);
        if (s.LastFailed) throw new ValidationException(result);
        return result;
    }

    /// <summary>Scheduler: sends every subscription whose latest occurrence has not been tried yet. Returns the number sent.</summary>
    public async Task<int> TickAsync(DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        if (!s.Smtp.IsConfigured) return 0;
        var sent = 0;
        foreach (var d in await dashboards.ListAsync(ct))
            foreach (var sub in d.Subscriptions.Where(x => x.Enabled).ToList())
            {
                var due = await LocalLastDueUtcAsync(sub, utcNow, ct);
                if (due is null || (sub.LastDueAt is { } last && last >= due)) continue;
                // An occurrence missed by more than 6 hours (server down) is skipped, not sent late.
                if (utcNow - due.Value > TimeSpan.FromHours(6)) { sub.LastDueAt = due; sub.LastResult = $"Skipped the {due:u} e-mail: the server was not running then."; await dashboards.SaveAsync(d, ct); continue; }
                await DeliverAsync(d, sub, utcNow, due, ct);
                if (!sub.LastFailed) sent++;
            }
        return sent;
    }

    private async Task<string> DeliverAsync(Dashboard d, DashboardSubscription sub, DateTimeOffset utcNow, DateTimeOffset? due, CancellationToken ct)
    {
        var settingsNow = await settings.GetAsync(ct);
        var to = Text.SplitList(sub.Recipients);
        var record = new NotificationRecord { Kind = NotificationKind.DashboardDigest, Subject = d.Name, Recipients = string.Join(", ", to), Target = d.Name, ScopeRecorded = true, ProjectId = d.ProjectId };
        string result;
        try
        {
            var owner = await users.GetAsync(sub.OwnerId, ct);
            if (owner is null || owner.IsDisabled) throw new InvalidOperationException($"The schedule's owner ({sub.OwnerName}) is disabled or deleted; someone who can edit the dashboard must save the schedule again.");
            DigestPreview mail;
            using (ActingUser.Use(owner.Id, maskSensitive: true))
            {
                // The owner must still be allowed to open this dashboard.
                if (await chartService.DashboardAsync(d.Id, ct) is null) throw new InvalidOperationException($"{owner.UserName} can no longer open this dashboard.");
                mail = await BuildAsync(d, sub, utcNow, ct);
            }
            record.Subject = mail.Subject;
            var attachments = mail.Images.ToList();
            if (mail.Excel is { } x) attachments.Add(new MailAttachment($"{FileName(d.Name)} {utcNow:yyyy-MM-dd}.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", x));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            await email.SendRichAsync(settingsService.SmtpEndpointFrom(settingsNow.Smtp), to, mail.Subject, mail.Text, mail.Html, attachments, timeout.Token);
            record.Sent = true;
            result = $"Sent to {to.Count} recipient(s): {mail.Tiles} tile(s){(mail.Failed > 0 ? $", {mail.Failed} not available" : "")}.";
            sub.LastSentAt = utcNow; sub.LastFailed = false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            record.Error = ex.Message;
            result = $"Not sent: {ex.Message}";
            sub.LastFailed = true;
            logger.LogWarning("Dashboard e-mail '{Dashboard}' not sent: {Error}", d.Name, ex.Message);
        }
        if (due is not null) sub.LastDueAt = due;
        sub.LastResult = result;
        await dashboards.SaveAsync(d, ct);
        await log.AddAsync(record, ct);
        return result;
    }

    private async Task<DigestPreview> BuildAsync(Dashboard d, DashboardSubscription sub, DateTimeOffset utcNow, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        using var lang = m.Use(s.Organization.DefaultLanguage);
        var tz = Zone(s.Application.TimeZone);
        var local = TimeZoneInfo.ConvertTime(utcNow, tz);
        var tiles = new List<DigestTile>();
        foreach (var t in d.Tiles)
        {
            var chart = await charts.GetAsync(t.ChartId, ct);
            if (chart is null) { tiles.Add(new(m.T("(deleted chart)"), ChartType.Table, null, m.T("the chart was deleted"))); continue; }
            try { tiles.Add(new(chart.Name, chart.Type, await chartService.RunAsync(chart, null, refresh: true, ct), null)); }
            catch (Exception ex) when (ex is not OperationCanceledException) { tiles.Add(new(chart.Name, chart.Type, null, ex is AppException ? ex.Message : m.T("the data could not be read"))); }
        }
        var when = $"{local.ToString(s.Organization.DateFormat is { Length: > 0 } f ? f : "dd MMM yyyy", CultureInfo.InvariantCulture)} {local:HH:mm} ({s.Application.TimeZone})";
        var link = s.Application.PublicUrl.Trim().TrimEnd('/') is { Length: > 0 } b ? $"{b}/dashboards/{d.Id}" : null;
        // Charts as pictures: referenced by content id in the e-mail, embedded as data URIs in the preview.
        var images = new Dictionary<DigestTile, MailAttachment>();
        if (sub.ChartImages)
            foreach (var (t, i) in tiles.Select((t, i) => (t, i)))
                if (ChartImage.Render(t.Type, t.Result) is { } png) images[t] = new MailAttachment($"chart{i + 1}.png", "image/png", png, $"chart{i + 1}@dataforge");
        var html = DigestRenderer.Html(s.Organization.Name, d.Name, d.Description, sub.Note, when, link, tiles, masked: true, t => images.TryGetValue(t, out var a) ? "cid:" + a.ContentId : null, m);
        var previewHtml = DigestRenderer.Html(s.Organization.Name, d.Name, d.Description, sub.Note, when, link, tiles, masked: true, t => images.TryGetValue(t, out var a) ? "data:image/png;base64," + Convert.ToBase64String(a.Content) : null, m);
        var text = DigestRenderer.Text(d.Name, sub.Note, when, link, tiles, m);
        byte[]? excel = null;
        if (sub.AttachExcel)
        {
            var sheets = tiles.Where(x => x.Result is { Rows.Count: > 0 }).Select(x => new Connectors.Files.XlsxSheet(x.Name, x.Result!.Columns, x.Result.Rows)).ToList();
            if (sheets.Count > 0) excel = await Connectors.Files.XlsxWorkbook.BuildAsync(sheets, ct);
        }
        var env = s.Application.EnvironmentName;
        var subject = $"{(env == "Production" ? "" : $"[{env}] ")}{d.Name} · {local.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}";
        return new DigestPreview(subject, html, text, tiles.Count, tiles.Count(x => x.Error is not null), excel, images.Values.ToList(), previewHtml);
    }

    private async Task<DateTimeOffset?> LocalLastDueUtcAsync(DashboardSubscription sub, DateTimeOffset utcNow, CancellationToken ct)
    {
        var tz = Zone((await settings.GetAsync(ct)).Application.TimeZone);
        var local = TimeZoneInfo.ConvertTime(utcNow, tz).DateTime;
        return DigestSchedule.LastDue(sub, local) is { } at ? new DateTimeOffset(at, tz.GetUtcOffset(at)) : null;
    }

    public async Task<DateTimeOffset?> NextAsync(DashboardSubscription sub, CancellationToken ct = default)
    {
        var tz = Zone((await settings.GetAsync(ct)).Application.TimeZone);
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz).DateTime;
        return DigestSchedule.Next(sub, local) is { } at ? new DateTimeOffset(at, tz.GetUtcOffset(at)) : null;
    }

    private static TimeZoneInfo Zone(string id) { try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { return TimeZoneInfo.Utc; } }

    private static string FileName(string s) => new string(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();

    private static List<string> Validate(DashboardSubscription s)
    {
        var errors = new List<string>();
        var to = Text.SplitList(s.Recipients).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (to.Count == 0) errors.Add("Add at least one recipient.");
        if (to.Count > MaxRecipients) errors.Add($"At most {MaxRecipients} recipients; use a distribution list for more.");
        var bad = to.Where(a => !System.Text.RegularExpressions.Regex.IsMatch(a, @"^[^@\s,;]+@[^@\s,;]+\.[^@\s,;]+$")).ToList();
        if (bad.Count > 0) errors.Add($"Not valid e-mail addresses: {string.Join(", ", bad)}.");
        if (s.Hour is < 0 or > 23 || s.Minute is < 0 or > 59) errors.Add("Choose a time between 00:00 and 23:59.");
        if (s.Frequency == DigestFrequency.Monthly && s.MonthDay is < 1 or > 28) errors.Add("Day of the month: 1 to 28.");
        if (s.Frequency == DigestFrequency.Daily && s.SkipDays.Distinct().Count() >= 7) errors.Add("A daily e-mail cannot skip every day.");
        if ((s.Note ?? "").Length > 500) errors.Add("Message: at most 500 characters.");
        if (errors.Count > 0) throw new ValidationException(errors);
        return to;
    }
}
