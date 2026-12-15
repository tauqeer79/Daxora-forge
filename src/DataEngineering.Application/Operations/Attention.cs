using System.Text;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

public enum AttentionLevel { Problem, Waiting, Info }

/// <summary>One thing that needs a person, with where to act on it.</summary>
/// <param name="DetailFormat">When set, Detail as an English template with <paramref name="DetailArgs"/>, so screens can translate it.</param>
public sealed record AttentionItem(AttentionLevel Level, string Area, string Title, string Detail, string Link, string Action, DateTimeOffset? At = null,
    string? DetailFormat = null, object?[]? DetailArgs = null);

/// <summary>Adds items from modules outside Application (for example Data IQ models) to the Needs attention list.</summary>
public interface IAttentionSource
{
    Task<IReadOnlyList<AttentionItem>> ItemsAsync(CancellationToken ct);
}

/// <summary>Work the scheduler runs on every pass for each tenant, for modules outside Application. Returns how many things it started.</summary>
public interface IScheduledTask
{
    Task<int> TickAsync(DateTimeOffset now, CancellationToken ct);
}

public sealed record DailySummary(int Succeeded, int Failed, long RowsWritten, IReadOnlyList<AttentionItem> Items);

/// <summary>
/// Everything that needs attention, in one list: pipelines whose latest run failed (with the first suggested fix), stale
/// tables, reconciliation differences, deploys and queries waiting for approval, unacknowledged schema drift, failed
/// scenarios and offline agents. Feeds the "Needs attention" page and the daily summary email.
/// </summary>
public sealed class AttentionService(IPipelineRepository pipelines, IRunRepository runs, IRunLogStore logs, ISchemaDriftRepository drifts,
    IScenarioRepository scenarios, IApprovedQueryRepository queries, IConnectionRepository connections, IAgentRepository agents, FreshnessService freshness, ISettingsStore settings,
    RunAlerts alerts, AccessGuard guard, Platform.ProjectService projectScope, IMetadataHealth metadataHealth, ChangeStreamService changeStreams, IMailLocalizer mail, WebInstanceService webServers, Pipelines.StreamService streams, IEnumerable<IAttentionSource> sources)
{
    // The bell in the top bar asks on every page and every minute; the list is built at most once per user per 20 seconds.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, IReadOnlyList<AttentionItem> Items)> Recent = new();
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(20);

    public async Task<IReadOnlyList<AttentionItem>> ListAsync(CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var key = $"{TenantContext.Current}|{user.Id:N}|{user.FocusProjectId}|{Platform.ProjectScopeVersion.Current}";
        if (Recent.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < Fresh) return hit.Items;
        var items = await CollectAsync(ct);
        Recent[key] = (DateTime.UtcNow, items);
        if (Recent.Count > 500) foreach (var old in Recent.Where(x => DateTime.UtcNow - x.Value.At > Fresh).Select(x => x.Key).ToList()) Recent.TryRemove(old, out _);
        return items;
    }

    /// <summary>Forgets the cached lists (after a run finishes, an approval, or an acknowledgement) so the bell is right at once.</summary>
    public static void Invalidate() => Recent.Clear();

    private async Task<List<AttentionItem>> CollectAsync(CancellationToken ct)
    {
        var items = new List<AttentionItem>();
        var scope = await projectScope.ScopeAsync(ct);
        var all = await pipelines.ListAsync(ct);
        var byProject = all.ToDictionary(p => p.Id, p => p.ProjectId);
        bool Visible(Guid id) => byProject.TryGetValue(id, out var project) ? scope.Sees(project) : scope.CanSeeUnattributedHistory;
        var defs = all.Where(p => !p.IsDisabled && scope.Sees(p.ProjectId)).ToList();
        var byId = defs.ToDictionary(p => p.Id);
        var ids = byId.Keys.ToList();
        var latestFinished = (await runs.LatestPerPipelineAsync(new RunQuery { FinishedOnly = true, PipelineIds = ids }, ct)).ToDictionary(r => r.PipelineId);
        var queuedCount = ids.Count == 0 ? 0 : await runs.CountAsync(new RunQuery { Statuses = [RunStatus.Queued], PipelineIds = ids }, ct);
        foreach (var p in defs)
        {
            if (p.PendingDeploy is { } pd)
                items.Add(new(AttentionLevel.Waiting, "Deploy approval", p.Name, $"Version {pd.Version} requested by {pd.RequestedBy}.", "/deployments", "Review", pd.RequestedAt,
                    "Version {0} requested by {1}.", [pd.Version, pd.RequestedBy]));
            var last = latestFinished.GetValueOrDefault(p.Id);
            if (last is null) continue;
            if (last.Status == RunStatus.Failed)
            {
                var fix = RunFixService.Suggest(last, p, await logs.ReadAsync(last.Id, ct)).FirstOrDefault();
                items.Add(new(AttentionLevel.Problem, "Run failed", p.Name,
                    (last.Error.Length > 220 ? last.Error[..220] + "…" : last.Error) + (fix is null ? "" : $" Suggested fix: {fix.Title}."),
                    $"/runs/{last.Id}", fix is { CanApply: true } ? "Fix it" : "Open run", last.EndedAt));
            }
            else if (last.ReconcilePassed == false)
                items.Add(new(AttentionLevel.Problem, "Reconciliation", p.Name, string.Join(" ", last.Reconciliation?.Where(l => l.Contains("MISMATCH")) ?? []), $"/runs/{last.Id}", "Open run", last.EndedAt));
        }
        foreach (var f in (await freshness.ComputeAsync(DateTimeOffset.UtcNow, ct)).Where(f => f.State is FreshnessState.Stale or FreshnessState.Due && byId.ContainsKey(f.PipelineId)))
            items.Add(f.State == FreshnessState.Stale
                ? new(AttentionLevel.Problem, "Stale data", f.Destination, $"{f.Pipeline}: {f.Note}", "/freshness", "Open board", f.LastSuccessAt)
                : new(AttentionLevel.Info, "Due soon", f.Destination, $"{f.Pipeline}: {f.Note}", "/freshness", "Open board", f.LastSuccessAt));
        // Trends in each pipeline's own recent runs: one item per pipeline, listing every trend found.
        var recentRuns = await runs.QueryAsync(new RunQuery { FinishedOnly = true, QueuedSince = DateTimeOffset.UtcNow.AddDays(-45), PipelineIds = defs.Select(p => p.Id).ToList(), Take = 5000 }, ct);
        foreach (var g in recentRuns.GroupBy(r => r.PipelineId))
        {
            var p = byId.GetValueOrDefault(g.Key);
            if (p is null || latestFinished.GetValueOrDefault(p.Id)?.Status == RunStatus.Failed) continue;   // a failure is already listed
            var trends = HealthTrends.Of(g.ToList());
            if (trends.Count == 0) continue;
            items.Add(new(AttentionLevel.Info, "Trend", p.Name, string.Join(" ", trends.Select(t => $"{t.Title}: {t.Detail}")), $"/runs/{trends[0].LatestRunId}", "Open run",
                g.Max(r => r.EndedAt)));
        }
        foreach (var d in (await drifts.ListAsync(ct)).Where(d => !d.Acknowledged && Visible(d.PipelineId)))
            items.Add(new(AttentionLevel.Waiting, "Schema drift", d.PipelineName, $"{d.ObjectPath}: {string.Join("; ", d.Changes.Take(3))}", "/schema-drift", "Review", d.DetectedAt));
        foreach (var s in (await scenarios.ListAsync(ct)).Where(s => s.LastStatus == ScenarioStatus.Failed && scope.Sees(s.ProjectId)))
            items.Add(new(AttentionLevel.Problem, "Scenario failed", s.Name, s.History.FirstOrDefault()?.Steps.LastOrDefault()?.Outcome ?? "", "/scenarios", "Open", s.History.FirstOrDefault()?.EndedAt));
        var querySources = (await connections.ListAsync(ct)).Where(c => !c.IsDisabled && scope.Sees(c.ProjectId, sharedAlwaysListed: true)).Select(c => c.Id).ToHashSet();
        foreach (var q in (await queries.ListAsync(ct)).Where(q => !q.Approved && (scope.CanSeeUnattributedHistory || querySources.Contains(q.ConnectionId))))
            items.Add(new(AttentionLevel.Waiting, "Query approval", q.Name, $"Written by {q.CreatedBy}; questions cannot use it until approved.", "/ask", "Review", q.UpdatedAt,
                "Written by {0}; questions cannot use it until approved.", [q.CreatedBy]));
        var ag = await agents.ListAsync(ct);
        if (queuedCount > 0 && !ag.Any(a => a.IsOnline))
            items.Add(new(AttentionLevel.Problem, "Runtime", "No agent online", $"{queuedCount} run(s) are waiting in the queue.", "/admin/runtime", "Open", null,
                "{0} run(s) are waiting in the queue.", [queuedCount]));
        foreach (var p in defs.Where(p => p.StreamSeconds is not null))
        {
            if (p.StreamPausedReason.Length > 0)
                items.Add(new(AttentionLevel.Problem, "Stream paused", p.Name, $"Streaming paused after a failed run: {p.StreamPausedReason} Fix the cause, then start streaming again on the pipeline.", $"/pipelines/{p.Id}", "Open", null,
                    "Streaming paused after a failed run: {0} Fix the cause, then start streaming again on the pipeline.", [p.StreamPausedReason]));
            else if (Pipelines.StreamService.IsStalled(p, await streams.StatsAsync(p.Id, ct), DateTimeOffset.UtcNow))
                items.Add(new(AttentionLevel.Problem, "Stream stalled", p.Name, "Streaming is on, but no cycle has finished for a while. Check that an agent is online and the source is reachable.", $"/pipelines/{p.Id}", "Open", null,
                    "Streaming is on, but no cycle has finished for a while. Check that an agent is online and the source is reachable.", []));
        }
        var slotCheck = await changeStreams.LastVisibleAsync(ct);
        foreach (var cs in slotCheck?.Streams.Where(x => x.Orphan || x.Lagging) ?? [])
            items.Add(cs.Orphan
                ? new(AttentionLevel.Problem, "Replication slot", cs.Name,
                    $"{cs.Connection}: no pipeline reads this slot any more{(cs.Pipeline is { } pn ? $" ('{pn}' no longer uses change capture)" : " (its pipeline was deleted)")}, and it holds {ChangeStreamService.Size(cs.RetainedBytes)} of WAL on the source. Drop it.",
                    "/admin/change-streams", "Review", slotCheck!.At,
                    "{0}: no pipeline reads this slot any more, and it holds {1} of WAL on the source. Drop it.", [cs.Connection, ChangeStreamService.Size(cs.RetainedBytes)])
                : new(AttentionLevel.Problem, "Replication slot", cs.Pipeline ?? cs.Name,
                    $"{cs.Connection}: the slot holds {ChangeStreamService.Size(cs.RetainedBytes)} of WAL because the pipeline has not run for a while. Run it, or drop the slot if it is retired.",
                    "/admin/change-streams", "Review", slotCheck!.At,
                    "{0}: the slot holds {1} of WAL because the pipeline has not run for a while. Run it, or drop the slot if it is retired.", [cs.Connection, ChangeStreamService.Size(cs.RetainedBytes)]));
        foreach (var p in WebInstanceService.Problems(await webServers.ListAsync(ct)))
        {
            var detail = p[(p.IndexOf(':') + 1)..];
            items.Add(p.StartsWith("versions:")
                ? new(AttentionLevel.Problem, "Web servers", "Different versions", $"The web servers run different Daxora ETL versions ({detail}). Update them all to the same version.", "/admin/runtime", "Open", null,
                    "The web servers run different Daxora ETL versions ({0}). Update them all to the same version.", [detail])
                : new(AttentionLevel.Problem, "Web servers", "Data folder not shared", $"These web servers do not see the same data folder: {detail}. Uploads, run logs and packages must be on one shared folder (DataEngineering:DataPath).", "/admin/runtime", "Open", null,
                    "These web servers do not see the same data folder: {0}. Uploads, run logs and packages must be on one shared folder (DataEngineering:DataPath).", [detail]));
        }
        foreach (var source in sources)
            try { items.AddRange(await source.ItemsAsync(ct)); }
            catch (Exception ex) when (ex is not OperationCanceledException) { /* one module's problem never hides the rest of the list */ }
        var app = (await settings.GetAsync(ct)).Application;
        if (!metadataHealth.IsSqlServer && app.EnvironmentName == "Production")
            items.Add(new(AttentionLevel.Problem, "Platform", "Production is using the file metadata store",
                "Pipelines, runs and settings are kept in JSON files, which slow down and risk corruption with many users and runs. In the settings file set DataEngineering:MetadataProvider to SqlServer and ConnectionStrings:Metadata to the metadata database, then restart: the files are imported into SQL Server automatically on first start.",
                "/admin/runtime", "See Runtime settings", null, "Pipelines, runs and settings are kept in JSON files, which slow down and risk corruption with many users and runs. In the settings file set DataEngineering:MetadataProvider to SqlServer and ConnectionStrings:Metadata to the metadata database, then restart: the files are imported into SQL Server automatically on first start.", []));
        return items.OrderBy(i => i.Level).ThenByDescending(i => i.At).ToList();
    }

    /// <summary>Scheduler pass: sends the daily summary once a day at the configured local hour.</summary>
    public async Task<bool> DailySummaryAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        if (!s.Smtp.IsConfigured || !s.Smtp.DailySummary) return false;
        TimeZoneInfo zone;
        try { zone = TimeZoneInfo.FindSystemTimeZoneById(s.Application.TimeZone); } catch { zone = TimeZoneInfo.Utc; }
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var today = DateOnly.FromDateTime(local.DateTime);
        if (local.Hour < s.Smtp.DailySummaryHour || s.Smtp.DailySummaryLastSent == today) return false;
        var summary = await BuildAsync(now, ct);
        s.Smtp.DailySummaryLastSent = today;
        await settings.SaveAsync(s, ct);
        string body;
        using (mail.Use(s.Organization.DefaultLanguage)) body = Render(summary, s.Application.EnvironmentName, s.Application.PublicUrl, mail);
        await alerts.DailySummaryAsync(body, summary.Items.Count(i => i.Level == AttentionLevel.Problem), ct);
        return true;
    }

    public async Task<DailySummary> BuildAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var since = now.AddHours(-24);
        // Queued up to a week before and finished in the last day (long runs included).
        var recent = (await runs.QueryAsync(new RunQuery { FinishedOnly = true, QueuedSince = since.AddDays(-7) }, ct)).Where(r => r.EndedAt >= since).ToList();
        return new(recent.Count(r => r.Status == RunStatus.Succeeded), recent.Count(r => r.Status == RunStatus.Failed), recent.Sum(r => r.RowsWritten), await CollectAsync(ct));
    }

    public static string Render(DailySummary d, string env, string publicUrl, IMailLocalizer? m = null)
    {
        m ??= new EnglishMail();
        var baseUrl = publicUrl.Trim().TrimEnd('/');
        var sb = new StringBuilder();
        sb.AppendLine(m.F("Last 24 hours in {0}: {1} run(s) succeeded, {2} failed, {3} row(s) written.", env, d.Succeeded, d.Failed, d.RowsWritten.ToString("N0")));
        sb.AppendLine();
        if (d.Items.Count == 0) sb.AppendLine(m.T("Nothing needs attention."));
        foreach (var g in d.Items.GroupBy(i => i.Level))
        {
            sb.AppendLine(m.T(g.Key switch { AttentionLevel.Problem => "NEEDS FIXING", AttentionLevel.Waiting => "WAITING FOR SOMEONE", _ => "FOR INFORMATION" }));
            foreach (var i in g)
            {
                var detail = i.DetailFormat is { } f ? m.F(f, i.DetailArgs ?? []) : i.Detail;
                sb.AppendLine($"  - [{m.T(i.Area)}] {i.Title}: {detail}" + (baseUrl.Length > 0 ? $"  {baseUrl}{i.Link}" : ""));
            }
            sb.AppendLine();
        }
        if (baseUrl.Length > 0) sb.AppendLine(m.F("Everything in one place: {0}", $"{baseUrl}/attention"));
        return sb.ToString();
    }
}
