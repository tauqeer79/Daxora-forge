using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Application.Intelligence;

/// <summary>What the Project Intelligence screen shows for one project.</summary>
public sealed record IntelligenceOverview(Guid ProjectId, string ProjectName, Phrase Summary, IReadOnlyList<Finding> Open, IReadOnlyList<Finding> Closed,
    IReadOnlyList<ImprovementPlan> Plans, Investigation? Last, IReadOnlyList<Investigation> Recent, bool CanAct, bool CanChange, bool ReviewedDeploys);

/// <summary>A pipeline drawn as source → steps → destination, with who reads the destination.</summary>
public sealed record PipelineFlowView(Guid PipelineId, string Name, string Source, IReadOnlyList<string> Steps, string Destination, string WriteMode,
    IReadOnlyList<string> Readers, int Version, int? Deployed);

/// <summary>
/// Investigates a project from what is recorded about it (runs, logs, drift, freshness, profiles, models, quality results,
/// contracts, queue times), keeps one finding per problem with its history, and takes an improvement from preview through
/// test, comparison, approval, deploy and verification of the first run. Nothing is learned and no text is generated:
/// findings come from the rules in <see cref="Detectors"/>. Changes are typed (advisor changes, run fixes, key checks),
/// never code, and outside Development they reach production only after a second person approves the deploy.
/// </summary>
public sealed class ProjectIntelligenceService(
    IIntelligenceRepository store, IProjectRepository projects, IPipelineRepository pipelines, IPipelineVersionRepository versions, IRunRepository runs,
    IRunLogStore logs, ISchemaDriftRepository drifts, IDataContractRepository contracts, IProfileStore profiles, IModelRepository models,
    IConnectionRepository connections, IDeploymentRepository deploymentLog, IInboxRepository inbox, IUserRepository users, ISettingsStore settings,
    PipelineAppService pipelineService, PipelineAdvisor advisor, RunFixService fixes, DeploymentAppService deployments,
    AccessGuard guard, Platform.ProjectService projectScope, AuditWriter audit, ILogger<ProjectIntelligenceService> log) : IScheduledTask, IAttentionSource
{
    public const string Actor = "Project Intelligence";
    /// <summary>The scheduler looks for changed facts at most this often per tenant.</summary>
    public static readonly TimeSpan WatchInterval = TimeSpan.FromMinutes(5);
    /// <summary>Every project is analysed in full at least this often, even when nothing changed.</summary>
    public static readonly TimeSpan FullInterval = TimeSpan.FromHours(24);
    public const int KeepInvestigations = 60;

    private static readonly ConcurrentDictionary<string, DateTimeOffset> LastWatch = new();
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ reading

    public async Task<IntelligenceOverview> OverviewAsync(Guid projectId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        await projectScope.RequireOpenAsync(projectId, ct);
        var project = await projects.GetAsync(projectId, ct) ?? throw new NotFoundException("The project no longer exists.");
        await MonitorPlansAsync(DateTimeOffset.UtcNow, projectId, ct);
        var all = await store.FindingsAsync(projectId, ct);
        var open = Rank(all.Where(f => f.IsOpen)).ToList();
        var closed = all.Where(f => !f.IsOpen).OrderByDescending(f => f.History.LastOrDefault()?.At ?? f.LastSeenAt).Take(100).ToList();
        var recent = await store.InvestigationsAsync(projectId, 10, ct);
        var plans = (await store.PlansAsync(projectId, ct)).OrderByDescending(p => p.CreatedAt).ToList();
        var scope = await projectScope.ScopeAsync(ct);
        var user = await guard.CurrentAsync(ct);
        var canChange = user is not null && RolePermissions.Has(user.Role, Permission.ManagePipelines) && scope.CanEdit(projectId);
        var reviewed = !await IsDevelopmentAsync(ct);
        return new(projectId, project.Name, Summarize(open, recent.FirstOrDefault()), open, closed, plans, recent.FirstOrDefault(), recent, scope.CanRun(projectId), canChange, reviewed);
    }

    /// <summary>Problems first (confirmed before possible), then by severity, then the newest.</summary>
    public static IEnumerable<Finding> Rank(IEnumerable<Finding> xs) =>
        xs.OrderBy(f => f.Category switch { FindingCategory.Problem => 0, FindingCategory.Improvement => 1, _ => 2 })
          .ThenBy(f => f.Certainty).ThenBy(f => f.Severity).ThenByDescending(f => f.LastSeenAt);

    public static Phrase Summarize(IReadOnlyList<Finding> open, Investigation? last)
    {
        if (last is null) return new("This project has not been analysed yet. Analyse it to check its pipelines, sources and models.");
        var problems = open.Count(f => f.Category == FindingCategory.Problem && f.Certainty == FindingCertainty.Confirmed);
        var possible = open.Count(f => f.Certainty == FindingCertainty.Possible);
        var improvements = open.Count(f => f.Category == FindingCategory.Improvement && f.Certainty == FindingCertainty.Confirmed);
        if (open.Count == 0) return new("Nothing needs attention. The last analysis checked {0} pipeline(s).", last.PipelinesChecked + last.PipelinesUnchanged);
        return new("{0} confirmed problem(s), {1} possible issue(s) to check and {2} improvement(s) available.", problems, possible, improvements);
    }

    public async Task<Finding> FindingAsync(Guid findingId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var f = await store.FindingAsync(findingId, ct) ?? throw new NotFoundException("The finding no longer exists.");
        await projectScope.RequireOpenAsync(f.ProjectId, ct);
        return f;
    }

    public async Task<PipelineFlowView> FlowAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var p = await pipelineService.GetAsync(pipelineId, ct);
        var conns = (await connections.ListAsync(ct)).ToDictionary(c => c.Id);
        string Name(Guid id) => conns.TryGetValue(id, out var c) ? c.Name : "?";
        var source = p.Source.IsQuery ? $"{Name(p.Source.ConnectionId)} (query)" : $"{Name(p.Source.ConnectionId)} · {p.Source.ObjectPath}";
        var dest = $"{Name(p.Target.ConnectionId)} · {$"{p.Target.Schema}.{p.Target.Table}".Trim('.')}";
        var readers = DriftAppService.Downstream(p, await pipelines.ListAsync(ct)).Where(s => s.Contains(" reads ", StringComparison.Ordinal)).ToList();
        return new(p.Id, p.Name, source, p.Steps.Where(s => s.Enabled).Select(s => string.IsNullOrWhiteSpace(s.Name) ? s.Kind.ToString() : s.Name).ToList(), dest,
            p.Target.WriteMode.ToString(), readers, p.CurrentVersion, p.DeployedVersion);
    }

    // ------------------------------------------------------------------ investigating

    /// <summary>The "Analyze project" button: checks every pipeline of the project now, changed or not.</summary>
    public async Task<Investigation> AnalyzeAsync(Guid projectId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        await projectScope.RequireRunAsync(projectId, ct);
        var project = await projects.GetAsync(projectId, ct) ?? throw new NotFoundException("The project no longer exists.");
        var inv = await InvestigateAsync(project, [new("Analysis requested by {0}", user.UserName)], user.UserName, force: true, DateTimeOffset.UtcNow, ct);
        await audit.WriteAsync(user.UserName, "intel.analyze", project.Name,
            $"investigation {inv.Id:N}: {inv.PipelinesChecked} pipeline(s) checked; {inv.Created} new, {inv.Reopened} reopened, {inv.Updated} updated, {inv.Resolved} resolved", ct: ct);
        return inv;
    }

    /// <summary>Scheduler pass: analyses only what changed (new runs, drift, profiles, freshness state, design), and every project once a day.</summary>
    public async Task<int> TickAsync(DateTimeOffset now, CancellationToken ct)
    {
        var key = TenantContext.Current;
        if (LastWatch.TryGetValue(key, out var last) && now - last < WatchInterval) return 0;
        LastWatch[key] = now;
        try { await WatchAsync(now, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Project Intelligence pass failed");
        }
        return 0;   // starts no runs
    }

    /// <summary>One background pass over every project: plans are monitored, then each project is analysed where its facts changed. Returns the analyses that ran.</summary>
    public async Task<IReadOnlyList<Investigation>> WatchAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var done = new List<Investigation>();
        await MonitorPlansAsync(now, null, ct);
        foreach (var project in await projects.ListAsync(ct))
        {
            var previous = (await store.InvestigationsAsync(project.Id, 1, ct)).FirstOrDefault();
            var daily = previous is null || now - previous.At >= FullInterval;
            var inv = await InvestigateAsync(project, daily ? [new("Daily check")] : [], Actor, force: daily, now, ct);
            if (inv.PipelinesChecked > 0 || inv.Created + inv.Reopened + inv.Updated + inv.Resolved > 0 || daily) done.Add(inv);
        }
        return done;
    }

    private sealed record Gathered(PipelineDefinition Pipeline, string Fingerprint, List<Phrase> Why);

    /// <summary>
    /// One analysis of a project. Pipelines whose facts did not change since the last analysis are skipped (their findings
    /// stay as they are) unless <paramref name="force"/>. Returns the investigation, also when nothing needed checking
    /// (then it is not stored).
    /// </summary>
    internal async Task<Investigation> InvestigateAsync(Project project, List<Phrase> triggers, string by, bool force, DateTimeOffset now, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var watch = Stopwatch.StartNew();
            var inv = new Investigation { ProjectId = project.Id, At = now, By = by, Triggers = triggers };
            var previous = (await store.InvestigationsAsync(project.Id, 1, ct)).FirstOrDefault();
            var allPipelines = await pipelines.ListAsync(ct);
            var mine = allPipelines.Where(p => p.ProjectId == project.Id && !p.IsDisabled).ToList();
            var latest = (await runs.LatestPerPipelineAsync(new RunQuery { FinishedOnly = true }, ct)).ToDictionary(r => r.PipelineId);
            var openDrift = (await drifts.ListAsync(ct)).Where(d => !d.Acknowledged).ToList();
            // Freshness from the runs directly: the board's list follows the viewer's focused project, an analysis must not.
            var lastOk = (await runs.LatestPerPipelineAsync(new RunQuery { Statuses = [RunStatus.Succeeded] }, ct)).ToDictionary(r => r.PipelineId);
            var fresh = mine.ToDictionary(p => p.Id, p =>
            {
                var ok = lastOk.GetValueOrDefault(p.Id);
                var last = latest.GetValueOrDefault(p.Id);
                return new FreshnessRow(p.Id, p.Name, $"{p.Target.Schema}.{p.Target.Table}".Trim('.'), p.FreshnessHours, ok?.EndedAt, ok?.Id, ok?.RowsWritten ?? 0,
                    last?.Status, last?.EndedAt, last?.Id, ok?.ReconcilePassed, FreshnessService.Classify(p.FreshnessHours, ok?.EndedAt, now), "");
            });
            var contractList = await contracts.ListAsync(ct);
            var allProfiles = await profiles.ListAsync(ct);

            // ---- What changed since the last analysis, per pipeline.
            var toCheck = new List<Gathered>();
            foreach (var p in mine)
            {
                var run = latest.GetValueOrDefault(p.Id);
                var drift = openDrift.Where(d => d.PipelineId == p.Id).Select(d => $"{d.Id:N}:{d.Occurrences}").Order().ToList();
                var prof = allProfiles.Where(x => x.ConnectionId == p.Source.ConnectionId && string.Equals(x.ObjectPath, p.Source.ObjectPath, StringComparison.OrdinalIgnoreCase))
                    .MaxBy(x => x.ProfiledAt);
                var state = fresh.GetValueOrDefault(p.Id)?.State;
                var contract = contractList.Any(c => c.PipelineId == p.Id && c.Status == ContractStatus.Active);
                var readers = DriftAppService.Downstream(p, allPipelines).Count(s => s.Contains(" reads ", StringComparison.Ordinal));
                var rules = string.Join(",", p.QualityRules.Where(r => r.Enabled).Select(r => $"{r.Kind}:{string.Join("+", r.Columns)}"));
                var fp = $"{run?.Id:N}|{p.CurrentVersion}|{p.DeployedVersion}|{string.Join(",", drift)}|{prof?.Id:N}:{prof?.ProfiledAt.UtcTicks}|{state}|{contract}|{readers}|{Hash(rules)}";
                var before = previous?.Fingerprints.GetValueOrDefault(p.Id.ToString("N"));
                inv.Fingerprints[p.Id.ToString("N")] = fp;
                if (!force && before == fp) { inv.PipelinesUnchanged++; continue; }
                var why = new List<Phrase>();
                if (before is null) why.Add(new("{0} was not analysed before", p.Name));
                else
                {
                    var b = before.Split('|');
                    var a = fp.Split('|');
                    if (b[0] != a[0]) why.Add(run?.Status == RunStatus.Failed ? new("{0} failed", p.Name) : new("New run of {0}", p.Name));
                    if (b[1] != a[1] || b[2] != a[2]) why.Add(new("{0} has a new version", p.Name));
                    if (b[3] != a[3]) why.Add(new("Schema change in the source of {0}", p.Name));
                    if (b[4] != a[4]) why.Add(new("New profile of the source of {0}", p.Name));
                    if (b[5] != a[5]) why.Add(new("Freshness of {0} is now {1}", p.Name, state?.ToString() ?? "unknown"));
                    if (b.Length > 8 && (b[6] != a[6] || b[7] != a[7] || b[8] != a[8])) why.Add(new("Checks, contract or readers of {0} changed", p.Name));
                }
                toCheck.Add(new(p, fp, why));
            }

            // ---- Project-wide facts are cheap to read: always checked, compared by what they find.
            var projectConns = (await connections.ListAsync(ct)).Where(c => c.ProjectId == project.Id).ToList();
            var connIds = projectConns.Select(c => c.Id).Concat(mine.SelectMany(p => new[] { p.Source.ConnectionId, p.Target.ConnectionId })).ToHashSet();
            var projectModels = (await models.ListAsync(ct)).Where(m => m.Entities.Count > 0 && m.Entities.All(e => connIds.Contains(e.ConnectionId))).ToList();
            var ids = mine.Select(p => p.Id).ToHashSet();
            var recent = ids.Count == 0 ? [] : await runs.QueryAsync(new RunQuery { PipelineIds = ids, QueuedSince = now.AddDays(-7), Take = 2000 }, ct);
            var projectFindings = Detectors.ForProject(new(project.Id, projectConns, mine, allProfiles.Where(x => connIds.Contains(x.ConnectionId)).ToList(), projectModels, recent, now));
            inv.ProjectFingerprint = Hash(string.Join("|", projectFindings.Select(f => f.Signature + "=" + Detectors.HashOf(f)).Order()));
            var projectChanged = force || previous?.ProjectFingerprint != inv.ProjectFingerprint;
            if (!projectChanged && toCheck.Count == 0) return inv;
            if (projectChanged && previous is not null && previous.ProjectFingerprint != inv.ProjectFingerprint)
                inv.Triggers.Add(new("Project-wide facts changed (connections, models or agent wait times)"));
            foreach (var g in toCheck) inv.Triggers.AddRange(g.Why.Take(3));
            if (inv.Triggers.Count > 12) inv.Triggers = [.. inv.Triggers.Take(11), new("and {0} more change(s)", inv.Triggers.Count - 11)];

            // ---- Gather each changed pipeline's facts and run the detectors.
            var detected = new List<Finding>();
            foreach (var g in toCheck)
            {
                var p = g.Pipeline;
                var finished = (await runs.QueryAsync(new RunQuery { PipelineId = p.Id, FinishedOnly = true, Take = 30 }, ct)).ToList();
                var failedMonth = await runs.QueryAsync(new RunQuery { PipelineId = p.Id, Statuses = [RunStatus.Failed], QueuedSince = now.AddDays(-30), Take = 500 }, ct);
                foreach (var r in failedMonth) if (finished.All(x => x.Id != r.Id)) finished.Add(r);
                var latestDecided = finished.Where(r => r.Status is RunStatus.Succeeded or RunStatus.Failed).MaxBy(r => r.EndedAt);
                var failedLog = latestDecided?.Status == RunStatus.Failed ? await logs.ReadAsync(latestDecided.Id, ct) : [];
                var source = await connections.GetAsync(p.Source.ConnectionId, ct);
                var prof = p.Source.IsQuery ? null : allProfiles.Where(x => x.ConnectionId == p.Source.ConnectionId && string.Equals(x.ObjectPath, p.Source.ObjectPath, StringComparison.OrdinalIgnoreCase)).MaxBy(x => x.ProfiledAt);
                var readers = DriftAppService.Downstream(p, allPipelines).Where(s => s.Contains(" reads ", StringComparison.Ordinal))
                    .Select(s => s[..s.IndexOf(" reads ", StringComparison.Ordinal)]).Distinct().ToList();
                var facts = new PipelineFacts(p, source?.ConnectorKey, finished, failedLog, openDrift.Where(d => d.PipelineId == p.Id).ToList(), fresh.GetValueOrDefault(p.Id),
                    readers, contractList.Any(c => c.PipelineId == p.Id && c.Status == ContractStatus.Active), prof, now);
                try { detected.AddRange(Detectors.ForPipeline(facts)); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One pipeline whose facts cannot be read must not stop the analysis of the others; its findings stay as they were.
                    log.LogWarning(ex, "Project Intelligence could not analyse pipeline {Pipeline}", p.Name);
                    inv.Fingerprints.Remove(p.Id.ToString("N"));
                    toCheck = toCheck.Where(x => x != g).ToList();
                }
            }
            inv.PipelinesChecked = toCheck.Count;
            if (projectChanged) detected.AddRange(projectFindings);

            // ---- Merge with what is stored: one finding per signature, with its history.
            var checkedIds = toCheck.Select(g => g.Pipeline.Id).ToHashSet();
            bool Covered(Finding f) => f.PipelineId is { } pid && f.Kind is not (FindingKind.ModelOrphans or FindingKind.AgentWait or FindingKind.NewSource)
                ? checkedIds.Contains(pid) || !ids.Contains(pid)   // a pipeline that left the project or was disabled: its findings close
                : projectChanged;
            var existing = await store.FindingsAsync(project.Id, ct);
            var bySig = existing.GroupBy(f => f.Signature).ToDictionary(g => g.Key, g => g.OrderByDescending(f => f.LastSeenAt).First());
            var seen = new HashSet<string>();
            foreach (var d in detected)
            {
                if (!seen.Add(d.Signature)) continue;
                d.EvidenceHash = Detectors.HashOf(d);
                if (bySig.TryGetValue(d.Signature, out var e))
                {
                    var changed = e.EvidenceHash != d.EvidenceHash;
                    CopyContent(d, e);
                    e.LastSeenAt = now;
                    e.Occurrences++;
                    if (e.Status == FindingStatus.Resolved)
                    {
                        Move(e, FindingStatus.New, Actor, "Detected again.", now);
                        e.NotifiedAt = null;
                        inv.Reopened++;
                    }
                    else if (changed) inv.Updated++;
                    await store.SaveAsync(e, ct);
                }
                else
                {
                    d.History.Add(new() { At = now, By = Actor, To = FindingStatus.New, Note = "Found by an analysis." });
                    await store.SaveAsync(d, ct);
                    inv.Created++;
                }
            }
            foreach (var e in existing.Where(e => e.IsOpen && !seen.Contains(e.Signature) && Covered(e)))
            {
                Move(e, FindingStatus.Resolved, Actor, "No longer detected: the facts it rested on changed.", now);
                await store.SaveAsync(e, ct);
                inv.Resolved++;
            }

            await NotifyAsync(project, now, ct);
            inv.Seconds = Math.Round(watch.Elapsed.TotalSeconds, 2);
            await store.SaveAsync(inv, ct);
            await store.TrimInvestigationsAsync(project.Id, KeepInvestigations, ct);
            AttentionService.Invalidate();
            return inv;
        }
        finally { Gate.Release(); }
    }

    private static void CopyContent(Finding from, Finding to)
    {
        to.PipelineName = from.PipelineName; to.Kind = from.Kind; to.Category = from.Category; to.Certainty = from.Certainty; to.Severity = from.Severity;
        to.Confidence = from.Confidence; to.ConfidenceReason = from.ConfidenceReason; to.Title = from.Title; to.Discovery = from.Discovery; to.Evidence = from.Evidence;
        to.Impact = from.Impact; to.Recommendation = from.Recommendation; to.ExpectedOutcome = from.ExpectedOutcome; to.Action = from.Action; to.Link = from.Link;
        to.EvidenceHash = from.EvidenceHash;
    }

    private static void Move(Finding f, FindingStatus to, string by, string note, DateTimeOffset at)
    {
        f.History.Add(new() { At = at, By = by, From = f.Status, To = to, Note = note });
        f.Status = to;
    }

    /// <summary>One inbox message per confirmed high or medium finding per occurrence, to the project's owners and editors. Possible anomalies are not sent.</summary>
    private async Task NotifyAsync(Project project, DateTimeOffset now, CancellationToken ct)
    {
        var due = (await store.FindingsAsync(project.Id, ct))
            .Where(f => f.Status == FindingStatus.New && f.NotifiedAt is null && f.Certainty == FindingCertainty.Confirmed && f.Severity != FindingSeverity.Low).ToList();
        if (due.Count == 0) return;
        var people = await RecipientsAsync(project, ct);
        foreach (var f in due)
        {
            foreach (var u in people)
                await inbox.SaveAsync(new InboxItem { UserName = u, Kind = "finding", From = Actor, Text = f.Title.ToString(), Link = $"/projects/{project.Id}/intelligence?finding={f.Id}" }, ct);
            f.NotifiedAt = now;
            await store.SaveAsync(f, ct);
        }
    }

    private async Task<List<string>> RecipientsAsync(Project project, CancellationToken ct)
    {
        var all = (await users.ListAsync(ct)).ToDictionary(u => u.Id);
        var people = project.Members.Where(m => m.Role >= ProjectRole.Editor && all.ContainsKey(m.UserId)).Select(m => all[m.UserId].UserName).ToList();
        if (people.Count == 0 && project.CreatedBy.Length > 0) people.Add(project.CreatedBy);
        return people.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ------------------------------------------------------------------ lifecycle

    /// <summary>Marks a finding as known. Nothing about the pipeline changes.</summary>
    public Task<Finding> AcknowledgeAsync(Guid findingId, string? note, CancellationToken ct = default) =>
        ChangeStatusAsync(findingId, FindingStatus.Acknowledged, note, [FindingStatus.New, FindingStatus.UnderReview], "intel.acknowledge", ct);

    public Task<Finding> DismissAsync(Guid findingId, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ValidationException("Say why it is dismissed, so others can see the reason.");
        return ChangeStatusAsync(findingId, FindingStatus.Dismissed, reason, [FindingStatus.New, FindingStatus.UnderReview, FindingStatus.Acknowledged], "intel.dismiss", ct);
    }

    public Task<Finding> ReopenAsync(Guid findingId, CancellationToken ct = default) =>
        ChangeStatusAsync(findingId, FindingStatus.New, "Reopened.", [FindingStatus.Acknowledged, FindingStatus.Dismissed, FindingStatus.Resolved], "intel.reopen", ct);

    private async Task<Finding> ChangeStatusAsync(Guid findingId, FindingStatus to, string? note, FindingStatus[] from, string action, CancellationToken ct)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var f = await store.FindingAsync(findingId, ct) ?? throw new NotFoundException("The finding no longer exists.");
        await projectScope.RequireRunAsync(f.ProjectId, ct);
        if (!from.Contains(f.Status)) throw new ValidationException($"This finding is {Words(f.Status)}; it cannot be {Words(to)} now.");
        Move(f, to, user.UserName, Text.Clean(note), DateTimeOffset.UtcNow);
        await store.SaveAsync(f, ct);
        await audit.WriteAsync(user.UserName, action, f.PipelineName.Length > 0 ? f.PipelineName : "project",
            $"finding {f.Id:N} ({f.Kind}): {f.Title}" + (string.IsNullOrWhiteSpace(note) ? "" : $"; {Text.Clean(note)}"), ct: ct);
        AttentionService.Invalidate();
        return f;
    }

    private static string Words(FindingStatus s) => s switch
    {
        FindingStatus.UnderReview => "under review",
        _ => s.ToString().ToLowerInvariant(),
    };

    // ------------------------------------------------------------------ improvement plans

    /// <summary>
    /// Step 1 (Preview): builds the typed change on a copy of the current design and lists what it changes. Nothing is
    /// saved to the pipeline. The finding moves to Under review.
    /// </summary>
    public async Task<ImprovementPlan> PreviewAsync(Guid findingId, CancellationToken ct = default)
    {
        var user = await RequireChangeAsync(ct);
        var f = await store.FindingAsync(findingId, ct) ?? throw new NotFoundException("The finding no longer exists.");
        await projectScope.RequireEditAsync(f.ProjectId, ct);
        if (f.Action is null) throw new ValidationException("This finding has no change that can be applied automatically; follow its recommendation instead.");
        if (!f.IsOpen) throw new ValidationException("This finding is closed.");
        var existing = (await store.PlansAsync(f.ProjectId, ct)).FirstOrDefault(p => p.FindingId == f.Id && p.State is PlanState.Draft or PlanState.Tested or PlanState.AwaitingApproval);
        if (existing is { State: PlanState.AwaitingApproval }) return existing;
        var p = await pipelineService.GetAsync(f.Action.PipelineId, ct);
        var after = await ChangedAsync(p, f.Action, ct);
        var plan = existing ?? new ImprovementPlan { FindingId = f.Id, ProjectId = f.ProjectId, PipelineId = p.Id, PipelineName = p.Name, CreatedBy = user.UserName };
        plan.Action = f.Action;
        plan.State = PlanState.Draft;
        plan.FromVersion = p.CurrentVersion;
        plan.Steps = [];
        plan.DesignChanges = Describe(p, after, f.Action);
        plan.Measures = await BeforeAsync(p, f, ct);
        plan.Steps.Add(new() { Kind = PlanStepKind.Preview, State = PlanStepState.Passed, At = DateTimeOffset.UtcNow, By = user.UserName, Notes = [new("Built on a copy of version {0}; the pipeline is unchanged.", p.CurrentVersion)] });
        await store.SaveAsync(plan, ct);
        if (f.Status is FindingStatus.New or FindingStatus.Acknowledged) Move(f, FindingStatus.UnderReview, user.UserName, "Change previewed.", DateTimeOffset.UtcNow);
        f.PlanId = plan.Id;
        await store.SaveAsync(f, ct);
        await audit.WriteAsync(user.UserName, "intel.preview", p.Name, $"plan {plan.Id:N} for finding {f.Id:N}: {f.Action.Kind} {f.Action.Ref}", ct: ct);
        return plan;
    }

    /// <summary>
    /// Steps 2–4 (Test, Compare, Validate): runs the current and the changed design on the same sample rows read from the
    /// source, in memory (nothing is written to the destination), compares their output, checks the changed design compiles
    /// and finds out whether anything downstream would see removed or retyped columns.
    /// </summary>
    public async Task<ImprovementPlan> TestAsync(Guid planId, CancellationToken ct = default)
    {
        var user = await RequireChangeAsync(ct);
        var plan = await PlanForChangeAsync(planId, [PlanState.Draft, PlanState.Tested], ct);
        var p = await pipelineService.GetAsync(plan.PipelineId, ct);
        var now = DateTimeOffset.UtcNow;
        plan.Steps.RemoveAll(s => s.Kind is PlanStepKind.Test or PlanStepKind.Compare or PlanStepKind.Validate);
        if (p.CurrentVersion != plan.FromVersion)
        {
            plan.Steps.Add(new() { Kind = PlanStepKind.Validate, State = PlanStepState.Failed, At = now, By = user.UserName, Notes = [new("The pipeline changed since the preview (version {0}, now {1}). Preview again.", plan.FromVersion, p.CurrentVersion)] });
            plan.State = PlanState.Draft;
            await store.SaveAsync(plan, ct);
            return plan;
        }
        PipelineDefinition after;
        try { after = await ChangedAsync(p, plan.Action, ct); }
        catch (ValidationException ex)
        {
            plan.Steps.Add(new() { Kind = PlanStepKind.Validate, State = PlanStepState.Failed, At = now, By = user.UserName, Notes = [new("{0}", ex.Message)] });
            plan.State = PlanState.Draft;
            await store.SaveAsync(plan, ct);
            return plan;
        }

        // Validate: the changed design compiles, and what leaves it.
        var flowBefore = PipelineAppService.AnalyzeFlow(p);
        var flowAfter = PipelineAppService.AnalyzeFlow(after);
        var validate = new PlanStep { Kind = PlanStepKind.Validate, At = now, By = user.UserName };
        var removed = flowBefore.Final.Where(c => flowAfter.Final.All(a => !string.Equals(a.Name, c.Name, StringComparison.OrdinalIgnoreCase))).Select(c => c.Name).ToList();
        var retyped = flowBefore.Final.Select(c => (c, a: flowAfter.Final.FirstOrDefault(a => string.Equals(a.Name, c.Name, StringComparison.OrdinalIgnoreCase))))
            .Where(x => x.a is not null && x.a.Type.Type != x.c.Type.Type).Select(x => x.c.Name).ToList();
        var readers = DriftAppService.Downstream(p, await pipelines.ListAsync(ct)).Where(s => s.Contains(" reads ", StringComparison.Ordinal)).ToList();
        if (!flowAfter.Ok)
        {
            validate.State = PlanStepState.Failed;
            validate.Notes.Add(new("The changed design does not compile: {0}", string.Join(" ", flowAfter.Errors)));
        }
        else
        {
            validate.State = PlanStepState.Passed;
            validate.Notes.Add(new("The changed design compiles. Output columns: {0} before, {1} after.", flowBefore.Final.Count, flowAfter.Final.Count));
            if (removed.Count > 0) validate.Notes.Add(new("Columns no longer written: {0}.", string.Join(", ", removed)));
            if (retyped.Count > 0) validate.Notes.Add(new("Columns with a different type: {0}.", string.Join(", ", retyped)));
            validate.Notes.Add(readers.Count == 0 ? new("No other pipeline reads the destination.") : new("Read downstream by: {0}.", string.Join("; ", readers.Take(5))));
        }
        plan.Breaking = (removed.Count > 0 || retyped.Count > 0) && readers.Count > 0;
        if (plan.Breaking) validate.Notes.Add(new("Downstream pipelines read columns this change removes or retypes. Applying it needs an explicit confirmation."));

        // Test and Compare on the same sample rows.
        var test = new PlanStep { Kind = PlanStepKind.Test, At = now, By = user.UserName };
        var compare = new PlanStep { Kind = PlanStepKind.Compare, At = now, By = user.UserName };
        var comparable = plan.Action.Kind == ImprovementActionKind.Advice
            && (await advisor.AdviseAsync(p.Id, ct)).FirstOrDefault(a => a.Id == plan.Action.Ref) is { Comparable: true };
        if (flowAfter.Ok)
            try
            {
                if (comparable)
                {
                    var c = await pipelineService.CompareAsync(p, after, 1000, ct);
                    test.State = PlanStepState.Passed;
                    test.Notes.Add(new("Both designs ran on the same {0} source rows, in memory. Nothing was written.", c.SourceRows));
                    compare.State = c.Identical ? PlanStepState.Passed : PlanStepState.Failed;
                    compare.Notes.Add(new("Rows out: {0} before, {1} after. Rejected: {2} before, {3} after.", c.BeforeRows, c.AfterRows, c.BeforeRejected, c.AfterRejected));
                    compare.Notes.Add(c.Identical ? new("The output is identical.") : new("The output differs: {0}.", PipelineAdvisor.Describe(c)));
                }
                else
                {
                    var before = await pipelineService.PreviewOutputAsync(p, 200, ct);
                    var outp = await pipelineService.PreviewOutputAsync(after, 200, ct);
                    test.State = PlanStepState.Passed;
                    test.Notes.Add(new("The changed design ran on {0} sample source rows, in memory. Nothing was written.", outp.SourceRowsRead));
                    compare.State = PlanStepState.Passed;
                    compare.Notes.Add(new("Rows out: {0} before, {1} after. Rejected: {2} before, {3} after.", before.Rows.Count, outp.Rows.Count, before.Rejections.Count, outp.Rejections.Count));
                    compare.Notes.Add(new("This change is meant to change the output (or what is checked), so the outputs are not required to match."));
                    foreach (var q in (outp.Quality ?? []).Where(q => plan.Action.Kind == ImprovementActionKind.AddKeyChecks))
                        compare.Notes.Add(new("Rule '{0}': {1} of {2} sample rows fail it.", q.Name, q.Failed, q.Checked));
                }
            }
            catch (AppException ex)
            {
                test.State = PlanStepState.Failed;
                test.Notes.Add(new("The test did not run: {0}", ex.Message));
                compare.State = PlanStepState.Skipped;
            }
        else { test.State = PlanStepState.Skipped; compare.State = PlanStepState.Skipped; }
        plan.Steps.AddRange([test, compare, validate]);
        plan.State = test.State == PlanStepState.Passed && compare.State == PlanStepState.Passed && validate.State == PlanStepState.Passed ? PlanState.Tested : PlanState.Draft;
        await store.SaveAsync(plan, ct);
        await audit.WriteAsync(user.UserName, "intel.test", p.Name, $"plan {plan.Id:N}: test {test.State}, compare {compare.State}, validate {validate.State}{(plan.Breaking ? ", breaking" : "")}", ct: ct);
        return plan;
    }

    /// <summary>
    /// Steps 5–6 (Approve, Apply): the person approving saves the change as a new version, with a note that names the
    /// finding and the plan. Outside Development the version is not deployed: a deploy request waits for a second person.
    /// </summary>
    public async Task<ImprovementPlan> ApplyAsync(Guid planId, bool acceptBreaking = false, CancellationToken ct = default)
    {
        var user = await RequireChangeAsync(ct);
        var plan = await PlanForChangeAsync(planId, [PlanState.Tested], ct);
        if (plan.Breaking && !acceptBreaking) throw new ValidationException("Downstream pipelines read columns this change removes or retypes. Confirm that to apply it.");
        var f = await store.FindingAsync(plan.FindingId, ct) ?? throw new NotFoundException("The finding no longer exists.");
        var p = await pipelineService.GetAsync(plan.PipelineId, ct);
        if (p.CurrentVersion != plan.FromVersion) throw new ValidationException($"The pipeline changed since the test (version {plan.FromVersion}, now {p.CurrentVersion}). Preview and test again.");
        var after = await ChangedAsync(p, plan.Action, ct);
        var deployedBefore = p.DeployedVersion;
        var saved = await pipelineService.SaveAsync(after, ct);
        if (!saved.NewVersion) throw new ValidationException("Nothing changed: the design is already like this.");
        var now = DateTimeOffset.UtcNow;
        var note = $"Project Intelligence: {f.Title} (finding {f.Id:N}, plan {plan.Id:N}; from version {plan.FromVersion}; approved by {user.UserName})";
        if ((await versions.ListAsync(p.Id, ct)).FirstOrDefault(v => v.Version == saved.Version) is { } ver) { ver.ChangeNote = note; await versions.SaveAsync(ver, ct); }
        if (plan.Action.Kind == ImprovementActionKind.RunFix)
            await fixes.AcknowledgeDriftForFixAsync(saved.Pipeline, plan.Action.Ref, user.UserName, $"Reviewed with Project Intelligence plan {plan.Id:N}.", ct);
        plan.ToVersion = saved.Version;
        plan.DeployedBefore = deployedBefore;
        plan.ApprovedBy = user.UserName;
        plan.Steps.Add(new() { Kind = PlanStepKind.Approve, State = PlanStepState.Passed, At = now, By = user.UserName,
            Notes = plan.Breaking ? [new("Approved with downstream column changes confirmed.")] : [new("Approved after the test passed.")] });
        var (deployed, pending) = await deployments.RequestReviewedDeployAsync(p.Id, saved.Version, $"Project Intelligence plan {plan.Id:N}: {plan.Action.Change}", ct);
        if (deployed is not null)
        {
            plan.Steps.Add(new() { Kind = PlanStepKind.Apply, State = PlanStepState.Passed, At = now, By = user.UserName, Notes = [new("Version {0} saved and deployed in {1}.", saved.Version, deployed.Environment)] });
            plan.Steps.Add(new() { Kind = PlanStepKind.Monitor, State = PlanStepState.Waiting, At = now, Notes = [new("Waiting for the first run of version {0}.", saved.Version)] });
            plan.State = PlanState.Applied;
        }
        else
        {
            plan.Steps.Add(new() { Kind = PlanStepKind.Apply, State = PlanStepState.Waiting, At = now, By = user.UserName,
                Notes = [new("Version {0} saved. It is not deployed: a deploy request waits on the Deployments page for a different person to approve.", saved.Version)] });
            plan.State = PlanState.AwaitingApproval;
        }
        await store.SaveAsync(plan, ct);
        if (f.Status != FindingStatus.Applied) Move(f, FindingStatus.Applied, user.UserName, $"Version {saved.Version} saved by plan {plan.Id:N}.", now);
        f.PlanId = plan.Id;
        await store.SaveAsync(f, ct);
        await audit.WriteAsync(user.UserName, "intel.apply", p.Name,
            $"plan {plan.Id:N} for finding {f.Id:N}: {plan.Action.Kind} {plan.Action.Ref}; version {plan.FromVersion} → {saved.Version}; {(deployed is not null ? $"deployed ({deployed.Environment})" : $"deploy requested, waits for approval")}", ct: ct);
        return plan;
    }

    /// <summary>Puts the version that was deployed before the change back into service.</summary>
    public async Task<ImprovementPlan> RollbackAsync(Guid planId, CancellationToken ct = default)
    {
        var user = await RequireChangeAsync(ct);
        var plan = await PlanForChangeAsync(planId, [PlanState.Applied, PlanState.Verified, PlanState.VerificationFailed], ct);
        var p = await pipelineService.GetAsync(plan.PipelineId, ct);
        if (p.DeployedVersion != plan.ToVersion) throw new ValidationException($"Version {plan.ToVersion} is no longer the deployed version, so there is nothing to roll back.");
        if (plan.DeployedBefore is null) throw new ValidationException("No version was deployed before this change, so there is no version to roll back to.");
        var d = await deployments.RollbackAsync(p.Id, ct);
        var now = DateTimeOffset.UtcNow;
        plan.Steps.Add(new() { Kind = PlanStepKind.Rollback, State = PlanStepState.Passed, At = now, By = user.UserName, Notes = [new("Version {0} deployed again (was {1}).", d.Version, plan.ToVersion)] });
        plan.State = PlanState.RolledBack;
        await store.SaveAsync(plan, ct);
        if (await store.FindingAsync(plan.FindingId, ct) is { } f)
        {
            Move(f, FindingStatus.UnderReview, user.UserName, $"Change rolled back to version {d.Version}.", now);
            await store.SaveAsync(f, ct);
        }
        await audit.WriteAsync(user.UserName, "intel.rollback", p.Name, $"plan {plan.Id:N}: version {plan.ToVersion} → {d.Version}", ct: ct);
        return plan;
    }

    public async Task<ImprovementPlan> AbandonAsync(Guid planId, CancellationToken ct = default)
    {
        var user = await RequireChangeAsync(ct);
        var plan = await PlanForChangeAsync(planId, [PlanState.Draft, PlanState.Tested], ct);
        plan.State = PlanState.Abandoned;
        await store.SaveAsync(plan, ct);
        if (await store.FindingAsync(plan.FindingId, ct) is { Status: FindingStatus.UnderReview } f)
        {
            Move(f, FindingStatus.New, user.UserName, "Change not applied.", DateTimeOffset.UtcNow);
            await store.SaveAsync(f, ct);
        }
        await audit.WriteAsync(user.UserName, "intel.abandon", plan.PipelineName, $"plan {plan.Id:N}", ct: ct);
        return plan;
    }

    /// <summary>
    /// Steps 7–8 (Monitor, Verify), from the scheduler and when the screen opens: notices when a requested deploy is approved
    /// (or rejected), then compares the first finished run of the new version with the runs before it. Reads only stored facts.
    /// </summary>
    internal async Task MonitorPlansAsync(DateTimeOffset now, Guid? projectId, CancellationToken ct)
    {
        foreach (var plan in (await store.PlansAsync(projectId, ct)).Where(x => x.State is PlanState.AwaitingApproval or PlanState.Applied))
        {
            var p = await pipelines.GetAsync(plan.PipelineId, ct);
            if (p is null) { plan.State = PlanState.Abandoned; await store.SaveAsync(plan, ct); continue; }
            var changed = false;
            if (plan.State == PlanState.AwaitingApproval)
            {
                var apply = plan.Steps.LastOrDefault(s => s.Kind == PlanStepKind.Apply);
                var dep = (await deploymentLog.ListAsync(p.Id, ct)).Where(d => d.Version == plan.ToVersion).OrderByDescending(d => d.At).FirstOrDefault();
                if (p.DeployedVersion == plan.ToVersion && dep is not null)
                {
                    if (apply is not null) { apply.State = PlanStepState.Passed; apply.At = dep.At; apply.By = dep.By; apply.Notes.Add(new("Deployed by {0} in {1}.", dep.By, dep.Environment)); }
                    plan.DeployedBefore = dep.PreviousVersion;
                    plan.Steps.Add(new() { Kind = PlanStepKind.Monitor, State = PlanStepState.Waiting, At = dep.At, Notes = [new("Waiting for the first run of version {0}.", plan.ToVersion!.Value)] });
                    plan.State = PlanState.Applied;
                    changed = true;
                }
                else if (p.PendingDeploy?.Version != plan.ToVersion)
                {
                    if (apply is not null) { apply.State = PlanStepState.Failed; apply.At = now; apply.Notes.Add(new("The deploy request was rejected or replaced; version {0} was not deployed.", plan.ToVersion!.Value)); }
                    plan.State = PlanState.Abandoned;
                    changed = true;
                }
            }
            if (plan.State == PlanState.Applied && plan.ToVersion is { } v)
            {
                var since = plan.Steps.LastOrDefault(s => s.Kind == PlanStepKind.Apply)?.At ?? plan.CreatedAt;
                var first = (await runs.QueryAsync(new RunQuery { PipelineId = p.Id, FinishedOnly = true, QueuedSince = since.AddMinutes(-1), Take = 50 }, ct))
                    .Where(r => r.Version == v && r.Status is RunStatus.Succeeded or RunStatus.Failed).OrderBy(r => r.EndedAt).FirstOrDefault();
                if (first is not null)
                {
                    Verify(plan, first, now);
                    changed = true;
                    if (plan.State == PlanState.VerificationFailed && await store.FindingAsync(plan.FindingId, ct) is { } f)
                    {
                        Move(f, FindingStatus.UnderReview, Actor, $"The first run of version {v} failed; roll back or fix.", now);
                        await store.SaveAsync(f, ct);
                        await inbox.SaveAsync(new InboxItem { UserName = plan.ApprovedBy ?? plan.CreatedBy, Kind = "finding", From = Actor,
                            Text = $"The first run of {plan.PipelineName} version {v} failed after an improvement. Roll back or fix.", Link = $"/projects/{plan.ProjectId}/intelligence?finding={plan.FindingId}" }, ct);
                    }
                }
            }
            if (changed) { await store.SaveAsync(plan, ct); AttentionService.Invalidate(); }
        }
    }

    /// <summary>Fills the actual values from the first run of the new version and decides whether the change did what it should.</summary>
    public static void Verify(ImprovementPlan plan, RunRecord first, DateTimeOffset now)
    {
        if (plan.Steps.LastOrDefault(s => s.Kind == PlanStepKind.Monitor) is { State: PlanStepState.Waiting } m)
        {
            m.State = PlanStepState.Passed;
            m.At = first.EndedAt;
            m.Notes = [new("First run of version {0}: {1}.", plan.ToVersion ?? 0, first.Status.ToString())];
        }
        foreach (var x in plan.Measures)
            x.Actual = x.Label.Format switch
            {
                "Run time (seconds)" => first.Duration is { } d ? d.TotalSeconds.ToString("N1", Inv) : "",
                "Rows read" => first.RowsRead.ToString("N0", Inv),
                "Rows written" => first.RowsWritten.ToString("N0", Inv),
                "Rows rejected" => first.RowsRejected.ToString("N0", Inv),
                "Run result" => first.Status.ToString(),
                "Quality rules failing" => first.Quality.Count(q => !q.Passed).ToString(Inv),
                _ => x.Actual,
            };
        var ok = first.Status == RunStatus.Succeeded;
        plan.Steps.Add(new() { Kind = PlanStepKind.Verify, State = ok ? PlanStepState.Passed : PlanStepState.Failed, At = now,
            Notes = ok ? [new("The first run of the new version succeeded. Compare the actual values with the values before.")]
                       : [new("The first run of the new version failed: {0}", first.Error.Length > 300 ? first.Error[..300] + "…" : first.Error)] });
        plan.VerifiedRunId = first.Id;
        plan.State = ok ? PlanState.Verified : PlanState.VerificationFailed;
    }

    // ------------------------------------------------------------------ typed changes

    /// <summary>The changed design for a typed action, on a copy. Throws when the change no longer applies.</summary>
    private async Task<PipelineDefinition> ChangedAsync(PipelineDefinition p, ImprovementAction action, CancellationToken ct)
    {
        switch (action.Kind)
        {
            case ImprovementActionKind.Advice:
            {
                var a = (await advisor.AdviseAsync(p.Id, ct)).FirstOrDefault(x => x.Id == action.Ref)
                        ?? throw new ValidationException("That change no longer applies to the pipeline's current design. Analyse the project again.");
                return PipelineAdvisor.Apply(p, a);
            }
            case ImprovementActionKind.RunFix:
                return await fixes.ChangedDesignAsync(action.RunId ?? throw new ValidationException("The fix has no run."), action.Ref, ct);
            case ImprovementActionKind.AddKeyChecks:
                return AddKeyChecks(p, action.Columns);
            default:
                throw new ValidationException("Unknown change.");
        }
    }

    /// <summary>Not-empty rules on each key column and one unique rule over the key, all reporting only (Warn). Existing equivalent rules are kept.</summary>
    public static PipelineDefinition AddKeyChecks(PipelineDefinition p, IReadOnlyList<string> keys)
    {
        if (keys.Count == 0) throw new ValidationException("The pipeline has no key columns.");
        var outCols = PipelineAppService.AnalyzeFlow(p).Final.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (keys.FirstOrDefault(k => !outCols.Contains(k)) is { } missing) throw new ValidationException($"The key column '{missing}' is no longer in the pipeline's output.");
        var copy = PipelineAdvisor.Copy(p);
        foreach (var k in keys)
            if (!copy.QualityRules.Any(r => r.Enabled && r.Kind == QualityRuleKind.NotNull && r.Columns.Contains(k, StringComparer.OrdinalIgnoreCase)))
                copy.QualityRules.Add(new QualityRule { Name = $"{k} is filled", Kind = QualityRuleKind.NotNull, Severity = QualitySeverity.Warn, Columns = [k] });
        if (!copy.QualityRules.Any(r => r.Enabled && r.Kind == QualityRuleKind.Unique && keys.All(k => r.Columns.Contains(k, StringComparer.OrdinalIgnoreCase))))
            copy.QualityRules.Add(new QualityRule { Name = $"{string.Join(" + ", keys)} is unique", Kind = QualityRuleKind.Unique, Severity = QualitySeverity.Warn, Columns = keys.ToList() });
        return copy;
    }

    /// <summary>What differs between the current and the changed design, in words.</summary>
    public static List<Phrase> Describe(PipelineDefinition before, PipelineDefinition after, ImprovementAction action)
    {
        var list = new List<Phrase> { action.Change };
        var a = PipelineAppService.AnalyzeFlow(before).Final;
        var b = PipelineAppService.AnalyzeFlow(after).Final;
        var added = b.Where(c => a.All(x => !string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase))).Select(c => c.Name).ToList();
        var removed = a.Where(c => b.All(x => !string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase))).Select(c => c.Name).ToList();
        if (added.Count > 0) list.Add(new("Output columns added: {0}.", string.Join(", ", added)));
        if (removed.Count > 0) list.Add(new("Output columns removed: {0}.", string.Join(", ", removed)));
        var stepsBefore = before.Steps.Where(s => s.Enabled).Select(s => s.Kind + ":" + s.Name).ToList();
        var stepsAfter = after.Steps.Where(s => s.Enabled).Select(s => s.Kind + ":" + s.Name).ToList();
        if (!stepsBefore.SequenceEqual(stepsAfter)) list.Add(new("Steps: {0} before, {1} after.", stepsBefore.Count, stepsAfter.Count));
        if (before.Target.WriteMode != after.Target.WriteMode) list.Add(new("Write mode: {0} → {1}.", before.Target.WriteMode.ToString(), after.Target.WriteMode.ToString()));
        var rulesAdded = after.QualityRules.Where(r => before.QualityRules.All(x => x.Id != r.Id)).Select(r => r.Name).ToList();
        if (rulesAdded.Count > 0) list.Add(new("Quality rules added: {0}.", string.Join("; ", rulesAdded)));
        var mapped = after.Columns.Where(c => before.Columns.FirstOrDefault(x => x.TargetName == c.TargetName) is { } o && !string.Equals(o.SourceName, c.SourceName, StringComparison.Ordinal))
            .Select(c => $"{before.Columns.First(x => x.TargetName == c.TargetName).SourceName} → {c.SourceName}").ToList();
        if (mapped.Count > 0) list.Add(new("Source columns remapped: {0}.", string.Join(", ", mapped)));
        return list;
    }

    /// <summary>The figures before the change (median of the deployed version's last successful runs), the estimate kept apart, the actual filled after the first run.</summary>
    private async Task<List<PlanMeasure>> BeforeAsync(PipelineDefinition p, Finding f, CancellationToken ct)
    {
        var recent = (await runs.QueryAsync(new RunQuery { PipelineId = p.Id, FinishedOnly = true, Take = 10 }, ct)).ToList();
        var ok = recent.Where(r => r.Status == RunStatus.Succeeded).Take(5).ToList();
        string Med(IEnumerable<double> xs, string fmt) { var l = xs.ToList(); return l.Count == 0 ? "" : Detectors.Median(l).ToString(fmt, Inv); }
        var list = new List<PlanMeasure>
        {
            new() { Label = new("Run result"), Before = recent.FirstOrDefault()?.Status.ToString() ?? "", Estimated = f.Kind is FindingKind.RepeatedFailure or FindingKind.SchemaDrift ? "Succeeded" : "" },
            new() { Label = new("Run time (seconds)"), Before = Med(ok.Where(r => r.Duration is not null).Select(r => r.Duration!.Value.TotalSeconds), "N1") },
            new() { Label = new("Rows read"), Before = Med(ok.Select(r => (double)r.RowsRead), "N0") },
            new() { Label = new("Rows written"), Before = Med(ok.Select(r => (double)r.RowsWritten), "N0") },
            new() { Label = new("Rows rejected"), Before = Med(ok.Select(r => (double)r.RowsRejected), "N0") },
        };
        if (f.Kind is FindingKind.KeyIntegrity or FindingKind.MissingQualityChecks)
            list.Add(new() { Label = new("Quality rules failing"), Before = ok.FirstOrDefault()?.Quality.Count(q => !q.Passed).ToString(Inv) ?? "" });
        if (f.ExpectedOutcome.Format.StartsWith("Estimated:", StringComparison.Ordinal))
            list.Add(new() { Label = new("Expected effect"), Estimated = f.ExpectedOutcome.ToString()["Estimated:".Length..].Trim() });
        return list;
    }

    // ------------------------------------------------------------------ attention

    /// <summary>
    /// Confirmed findings that need a person and that the Needs attention list does not already show (failed runs, stale
    /// tables and schema drift appear there from their own modules), and improvements whose first run failed.
    /// </summary>
    public async Task<IReadOnlyList<AttentionItem>> ItemsAsync(CancellationToken ct)
    {
        var items = new List<AttentionItem>();
        var scope = await projectScope.ScopeAsync(ct);
        foreach (var project in (await projects.ListAsync(ct)).Where(x => scope.Sees(x.Id)))
        {
            foreach (var f in (await store.FindingsAsync(project.Id, ct)).Where(f => f.Status is FindingStatus.New && f.Certainty == FindingCertainty.Confirmed
                         && f.Category == FindingCategory.Problem && f.Severity != FindingSeverity.Low
                         && f.Kind is not (FindingKind.RepeatedFailure or FindingKind.Stale or FindingKind.SchemaDrift)))
                items.Add(new(f.Severity == FindingSeverity.High ? AttentionLevel.Problem : AttentionLevel.Info, "Project Intelligence", f.Title.ToString(), f.Discovery.ToString(),
                    $"/projects/{project.Id}/intelligence?finding={f.Id}", "Review", f.LastSeenAt, f.Discovery.Format, f.Discovery.Args.Cast<object?>().ToArray()));
            foreach (var plan in (await store.PlansAsync(project.Id, ct)).Where(x => x.State == PlanState.VerificationFailed))
                items.Add(new(AttentionLevel.Problem, "Project Intelligence", plan.PipelineName, $"The first run of version {plan.ToVersion} failed after an improvement. Roll back or fix.",
                    $"/projects/{project.Id}/intelligence?finding={plan.FindingId}", "Review", plan.Steps.LastOrDefault()?.At,
                    "The first run of version {0} failed after an improvement. Roll back or fix.", [plan.ToVersion]));
        }
        return items;
    }

    // ------------------------------------------------------------------ helpers

    private async Task<AppUser> RequireChangeAsync(CancellationToken ct) => await guard.RequireAsync(Permission.ManagePipelines, ct);

    private async Task<ImprovementPlan> PlanForChangeAsync(Guid planId, PlanState[] states, CancellationToken ct)
    {
        var plan = await store.PlanAsync(planId, ct) ?? throw new NotFoundException("The plan no longer exists.");
        await projectScope.RequireEditAsync(plan.ProjectId, ct);
        if (!states.Contains(plan.State)) throw new ValidationException($"The plan is {plan.State}; that step is not possible now.");
        return plan;
    }

    private async Task<bool> IsDevelopmentAsync(CancellationToken ct) =>
        string.Equals((await settings.GetAsync(ct)).Application.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase);

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..16];
}
