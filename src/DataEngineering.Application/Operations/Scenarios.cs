using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using DataEngineering.Domain.Scheduling;

namespace DataEngineering.Application.Operations;

public sealed record ScenarioInput(Guid? Id, string Name, string Description, IReadOnlyList<ScenarioStep> Steps, string Cron, string TimeZone,
    bool Enabled, ScenarioAlert Alert, string AlertRecipients);

public sealed class ScenarioAppService(IScenarioRepository scenarios, IPipelineRepository pipelines, ISettingsStore settings, ScenarioRunner runner, IScheduleRepository scheduleRepo,
    AccessGuard guard, AuditWriter audit, Platform.ProjectService projectService)
{
    public const int MaxSteps = 30;

    public async Task<IReadOnlyList<Scenario>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projectService.ScopeAsync(ct);
        return (await scenarios.ListAsync(ct)).Where(s => scope.Sees(s.ProjectId)).ToList();
    }

    public async Task<Scenario?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var s = await scenarios.GetAsync(id, ct);
        return s is not null && (await projectService.ScopeAsync(ct)).CanOpen(s.ProjectId) ? s : null;
    }

    public Task<Scenario> SaveAsync(ScenarioInput input, CancellationToken ct = default) => SaveCoreAsync(input, false, ct);

    private async Task<Scenario> SaveCoreAsync(ScenarioInput input, bool governedWarehouse, CancellationToken ct)
    {
        var user = await guard.RequireAsync(Permission.ManageSchedules, ct);
        var errors = new List<string>();
        var name = Text.Clean(input.Name);
        if (name.Length is 0 or > 120) errors.Add("Give the scenario a name (up to 120 characters).");
        if (input.Steps.Count == 0) errors.Add("Add at least one pipeline.");
        if (!governedWarehouse && input.Steps.Count > MaxSteps) errors.Add($"A scenario can have at most {MaxSteps} steps.");
        var scope = await projectService.ScopeAsync(ct);
        var byId = (await pipelines.ListAsync(ct)).Where(p => scope.CanOpen(p.ProjectId)).ToDictionary(p => p.Id);
        var steps = new List<ScenarioStep>();
        foreach (var (s, i) in input.Steps.Select((s, i) => (s, i)))
        {
            if (!byId.TryGetValue(s.PipelineId, out var p)) { errors.Add($"Step {i + 1}: choose a pipeline."); continue; }
            steps.Add(new ScenarioStep { PipelineId = p.Id, ApprovedVersion = s.ApprovedVersion, PipelineName = p.Name, Condition = i == 0 ? ScenarioCondition.Always : s.Condition, WithPrevious = i > 0 && s.WithPrevious });
        }
        string cron = "";
        TimeZoneInfo zone = TimeZoneInfo.Utc;
        if (!string.IsNullOrWhiteSpace(input.Cron))
        {
            if (!Cron.TryParse(input.Cron.Trim(), out var c, out var error)) errors.Add(error);
            else
            {
                cron = c!.Expression;
                try { zone = ScheduleAppService.Zone(string.IsNullOrWhiteSpace(input.TimeZone) ? (await settings.GetAsync(ct)).Application.TimeZone : input.TimeZone.Trim()); }
                catch (ValidationException ex) { errors.Add(ex.Message); }
                var next = c.NextN(DateTimeOffset.UtcNow, zone, 2);
                if (next.Count == 0) errors.Add("This schedule never fires.");
                else if (next.Count == 2 && next[1] - next[0] < TimeSpan.FromMinutes(5)) errors.Add("Scenarios can start at most every 5 minutes.");
            }
        }
        var recipients = Text.SplitList(input.AlertRecipients);
        if (recipients.Any(r => !r.Contains('@'))) errors.Add("Alert recipients must be email addresses, separated by commas.");
        if (errors.Count > 0) throw new ValidationException(string.Join(" ", errors));

        var s2 = input.Id is { } id ? await scenarios.GetAsync(id, ct) ?? throw new NotFoundException("The scenario no longer exists.") : new Scenario { CreatedBy = user.UserName, ProjectId = (await projectService.ScopeAsync(ct)).Focus };
        await projectService.RequireEditAsync(s2.ProjectId, ct);
        if (s2.LastStatus == ScenarioStatus.Running) throw new ValidationException("The scenario is running. Stop it or wait until it ends before changing it.");
        var isNew = input.Id is null;
        s2.Name = name;
        s2.Description = Text.Clean(input.Description);
        s2.Steps = steps;
        s2.Cron = cron;
        s2.TimeZone = zone.Id;
        s2.Enabled = input.Enabled;
        s2.Alert = input.Alert;
        s2.AlertRecipients = string.Join(", ", recipients);
        s2.NextRunAt = s2.Enabled && cron.Length > 0 ? Cron.Parse(cron).Next(DateTimeOffset.UtcNow, zone) : null;
        s2.UpdatedAt = DateTimeOffset.UtcNow;
        await scenarios.SaveAsync(s2, ct);
        await audit.WriteAsync(user.UserName, isNew ? "scenario.create" : "scenario.update", s2.Name, $"{steps.Count} step(s){(cron.Length > 0 ? $", {cron} ({zone.Id})" : ", on demand")}", ct: ct);
        return s2;
    }

    /// <summary>
    /// Run order from the designs: a pipeline that reads another's destination table runs after it; within a level,
    /// dimensions and references load before facts, facts before aggregates. Cycles are reported and placed last.
    /// </summary>
    public static (List<PipelineDefinition> Order, List<string> Notes) Order(IReadOnlyList<PipelineDefinition> list) => Order(list, null);

    private static (List<PipelineDefinition> Order, List<string> Notes) Order(IReadOnlyList<PipelineDefinition> list, HashSet<Guid>? parallelSteps)
    {
        static string N(string p) => p.Replace("[", "").Replace("]", "").Replace("\"", "").Trim().ToLowerInvariant();
        static string TargetPath(PipelineDefinition p) => N(string.IsNullOrWhiteSpace(p.Target.Schema) ? p.Target.Table : DataEngineering.Connectors.Abstractions.ConnectorExtensions.JoinObjectPath(p.Target.Schema, p.Target.Table));
        IEnumerable<(Guid Conn, string Path)> Reads(PipelineDefinition p)
        {
            if (p.WarehouseSemantics is { } semantics)
                foreach (var link in semantics.Relationships.Where(r => !r.Recursive && !string.IsNullOrWhiteSpace(r.PublishedTarget)))
                    yield return (p.Target.ConnectionId, N(link.PublishedTarget!));
            if (!p.Source.IsQuery) yield return (p.Source.ConnectionId, N(p.Source.ObjectPath));
            foreach (var s in p.Steps.Where(s => s.Enabled && s.Other is not null)) yield return (s.Other!.ConnectionId, N(s.Other.ObjectPath));
        }
        static int Rank(PipelineDefinition p)
        {
            var t = p.Target.Table.ToLowerInvariant();
            return t.StartsWith("stg_") || t.StartsWith("raw_") ? 0 : t.StartsWith("ref_") || t.StartsWith("dim_") ? 1 : t.StartsWith("bridge_") ? 2
                 : t.StartsWith("fact_") || t.StartsWith("wide_") ? 3 : t.StartsWith("agg_") ? 4 : 2;
        }
        var deps = list.ToDictionary(p => p.Id, p => new HashSet<Guid>());
        foreach (var b in list)
            foreach (var (conn, path) in Reads(b))
                foreach (var a in list.Where(a => a.Id != b.Id && TargetPath(a) == path
                                              && (a.Target.ConnectionId == conn || path.Contains('.') && !Path.HasExtension(path))))
                    deps[b.Id].Add(a.Id);
        var notes = new List<string>();
        var order = new List<PipelineDefinition>();
        var done = new HashSet<Guid>();
        while (order.Count < list.Count)
        {
            var ready = list.Where(p => !done.Contains(p.Id) && deps[p.Id].All(done.Contains)).OrderBy(Rank).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (ready.Count == 0)
            {
                var rest = list.Where(p => !done.Contains(p.Id)).ToList();
                notes.Add($"Circular dependency between {string.Join(", ", rest.Select(r => r.Name))}; they run last in name order.");
                order.AddRange(rest.OrderBy(Rank).ThenBy(p => p.Name));
                break;
            }
            // Bound a parallel group to four independent writers in the same rank. The first
            // writer creates shared destination bookkeeping before any sibling can use it.
            foreach (var rank in ready.GroupBy(Rank))
            {
                var groupSize = 0;
                foreach (var p in rank)
                {
                    if (groupSize > 0) parallelSteps?.Add(p.Id);
                    groupSize = order.Count == 0 ? 0 : (groupSize + 1) % 4;
                    order.Add(p);
                    done.Add(p.Id);
                }
            }
        }
        foreach (var p in order.Where(p => deps[p.Id].Count > 0))
            notes.Add($"{p.Name} runs after {string.Join(", ", deps[p.Id].Select(id => list.First(x => x.Id == id).Name))} (it reads their tables).");
        return (order, notes);
    }

    /// <summary>One scenario with the pipelines in dependency order; optionally turns off their own schedules so nothing runs twice.</summary>
    public async Task<(Scenario Scenario, IReadOnlyList<string> Notes)> BuildFromDependenciesAsync(string name, IReadOnlyList<Guid> pipelineIds, string cron, string timeZone,
        bool replaceOwnSchedules, CancellationToken ct = default, bool requireAcyclic = false)
    {
        var user = await guard.RequireAsync(Permission.ManageSchedules, ct);
        var scope = await projectService.ScopeAsync(ct);
        var all = (await pipelines.ListAsync(ct)).Where(p => scope.CanOpen(p.ProjectId)).ToList();
        var chosen = (pipelineIds.Count == 0 ? all.Where(p => !p.IsDisabled) : all.Where(p => pipelineIds.Contains(p.Id))).ToList();
        if (chosen.Count == 0) throw new ValidationException("Choose at least one pipeline.");
        if (!requireAcyclic && chosen.Count > MaxSteps) throw new ValidationException($"A scenario can have at most {MaxSteps} steps; choose fewer pipelines.");
        if (requireAcyclic && chosen.Any(p => p.DeployedVersion == null)) throw new ValidationException("Every governed step needs an approved deployment.");
        var parallelSteps = new HashSet<Guid>();
        var staged = requireAcyclic && chosen.All(p => p.WarehouseSemantics != null && p.Target.Schema.StartsWith("dx_stage_", StringComparison.Ordinal)) &&
            chosen.Select(p => (p.Target.ConnectionId, p.Target.Schema)).Distinct().Count() == 1 &&
            chosen.Select(p => p.Target.Table).Distinct(StringComparer.OrdinalIgnoreCase).Count() == chosen.Count;
        var (order, notes) = Order(chosen, staged ? parallelSteps : null);
        if (requireAcyclic && notes.Any(n => n.StartsWith("Circular dependency", StringComparison.Ordinal)))
            throw new ValidationException("Review the circular destination dependencies before publishing.");
        var existing = (await scenarios.ListAsync(ct)).FirstOrDefault(x => string.Equals(x.Name, Text.Clean(name), StringComparison.OrdinalIgnoreCase));
        var sc = await SaveCoreAsync(new ScenarioInput(existing?.Id, name, "Built automatically from pipeline dependencies.",
            order.Select(p => new ScenarioStep { PipelineId = p.Id, ApprovedVersion = requireAcyclic ? p.DeployedVersion : null, WithPrevious = parallelSteps.Contains(p.Id), Condition = ScenarioCondition.AfterSuccess }).ToList(), cron, timeZone, true, ScenarioAlert.OnFailure, ""), requireAcyclic, ct);
        if (replaceOwnSchedules && cron.Length > 0)
        {
            var ids = order.Select(p => p.Id).ToHashSet();
            var off = 0;
            foreach (var s in (await scheduleRepo.ListAsync(ct)).Where(s => s.Enabled && ids.Contains(s.PipelineId)))
            {
                s.Enabled = false; s.NextRunAt = null; s.LastOutcome = $"Disabled: runs inside scenario '{sc.Name}'.";
                await scheduleRepo.SaveAsync(s, ct);
                off++;
            }
            if (off > 0) notes.Add($"{off} individual schedule(s) turned off; the scenario runs those pipelines now.");
        }
        await audit.WriteAsync(user.UserName, "scenario.auto-build", sc.Name, string.Join(" → ", order.Select(p => p.Name)), ct: ct);
        return (sc, notes);
    }

    public async Task<Scenario> RunNowAsync(Guid id, CancellationToken ct = default, Guid? requestId = null)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var s = await scenarios.GetAsync(id, ct) ?? throw new NotFoundException("The scenario no longer exists.");
        var scope = await projectService.ScopeAsync(ct);
        if (!scope.CanOpen(s.ProjectId)) throw new NotFoundException("The scenario no longer exists.");
        if (!scope.CanRun(s.ProjectId)) throw new AccessDeniedException("Running in this project needs the Operator role or higher; ask the project's owner.");
        // A repeated request (double click, two people, the scheduler at the same moment) starts it once: decided under the
        // scheduler's gate on the stored state.
        await SchedulerGate.Lock.WaitAsync(ct);
        try
        {
            s = await scenarios.GetAsync(id, ct) ?? throw new NotFoundException("The scenario no longer exists.");
            if (requestId.HasValue && (s.Current?.Id == requestId || s.History.Any(e => e.Id == requestId))) return s;
            if (s.LastStatus == ScenarioStatus.Running) throw new ValidationException("The scenario is already running.");
            await runner.StartAsync(s, $"Run now by {user.UserName}", scheduled: false, ct, requestId);
        }
        finally { SchedulerGate.Lock.Release(); }
        await audit.WriteAsync(user.UserName, "scenario.run", s.Name, ct: ct);
        return s;
    }

    public async Task StopAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var s = await scenarios.GetAsync(id, ct) ?? throw new NotFoundException("The scenario no longer exists.");
        var scope = await projectService.ScopeAsync(ct);
        if (!scope.CanOpen(s.ProjectId)) throw new NotFoundException("The scenario no longer exists.");
        if (!scope.CanRun(s.ProjectId)) throw new AccessDeniedException("Stopping a run in this project needs the Operator role or higher; ask the project's owner.");
        if (s.LastStatus != ScenarioStatus.Running) return;
        await runner.FinishAsync(s, ScenarioStatus.Stopped, $"Stopped by {user.UserName}; the current pipeline run (if any) continues to its end.", ct);
        await audit.WriteAsync(user.UserName, "scenario.stop", s.Name, ct: ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageSchedules, ct);
        var s = await scenarios.GetAsync(id, ct) ?? throw new NotFoundException("The scenario no longer exists.");
        await projectService.RequireEditAsync(s.ProjectId, ct);
        if (s.LastStatus == ScenarioStatus.Running) throw new ValidationException("Stop the scenario before deleting it.");
        await scenarios.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "scenario.delete", s.Name, ct: ct);
    }
}

/// <summary>
/// Advances scenarios. Called by the scheduler loop every pass: starts due scenarios, and moves running ones to
/// their next step when the active run has finished (following automatic retries of that run).
/// </summary>
public sealed class ScenarioRunner(IScenarioRepository scenarios, IPipelineRepository pipelines, IRunRepository runs, ISettingsStore settings,
    RunAppService runService, RunAlerts alerts, IAuditLog auditLog)
{
    private const int HistoryCap = 25;

    public async Task<int> TickAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await SchedulerGate.Lock.WaitAsync(ct);
        try { return await TickCoreAsync(now, ct); }
        finally { SchedulerGate.Lock.Release(); }
    }

    private async Task<int> TickCoreAsync(DateTimeOffset now, CancellationToken ct)
    {
        var started = 0;
        foreach (var s in await scenarios.ListAsync(ct))
        {
            if (s.LastStatus == ScenarioStatus.Running) { await AdvanceAsync(s, ct); continue; }
            if (!s.Enabled || s.Cron.Length == 0) continue;
            Cron cron; TimeZoneInfo zone;
            try { cron = Cron.Parse(s.Cron); zone = ScheduleAppService.Zone(s.TimeZone); }
            catch (Exception ex) when (ex is FormatException or ValidationException)
            {
                s.Enabled = false; s.NextRunAt = null;
                await scenarios.SaveAsync(s, ct);
                await auditLog.WriteAsync(new AuditEntry { Actor = "scheduler", Action = "scenario.disable", Target = s.Name, Details = ex.Message, Success = false }, ct);
                continue;
            }
            if (s.NextRunAt is null) { s.NextRunAt = cron.Next(now, zone); await scenarios.SaveAsync(s, ct); continue; }
            if (s.NextRunAt > now) continue;
            s.NextRunAt = cron.Next(now, zone);
            await StartAsync(s, "Schedule", scheduled: true, ct);
            started++;
        }
        return started;
    }

    public async Task StartAsync(Scenario s, string trigger, bool scheduled, CancellationToken ct, Guid? requestId = null)
    {
        s.Current = new ScenarioExecution { Id = requestId ?? Guid.NewGuid(), Trigger = scheduled ? "Schedule" : trigger, Scheduled = scheduled };
        s.LastStatus = ScenarioStatus.Running;
        s.CurrentStep = -1;
        s.ActiveRunId = null;
        s.ActiveRunIds = [];
        await QueueStepAsync(s, 0, ct);
    }

    /// <summary>
    /// Queues the step at index together with the steps after it marked WithPrevious (independent branches start at once).
    /// The group is followed until every run in it finished; the next sequential step is judged on the whole group.
    /// </summary>
    private async Task QueueStepAsync(Scenario s, int index, CancellationToken ct)
    {
        while (true)
        {
            if (index >= s.Steps.Count) { await FinishAsync(s, ScenarioStatus.Succeeded, null, ct); return; }
            var group = new List<int> { index };
            for (var j = index + 1; j < s.Steps.Count && s.Steps[j].WithPrevious; j++) group.Add(j);
            s.CurrentStep = group[^1];
            var queued = new List<Guid>();
            string? firstProblem = null; var firstProblemIndex = -1;
            foreach (var i in group)
            {
                var step = s.Steps[i];
                var p = await pipelines.GetAsync(step.PipelineId, ct);
                string? problem = null;
                RunRecord? run = null;
                if (p is null) problem = "the pipeline was deleted";
                else
                {
                    var env = (await settings.GetAsync(ct)).Application.EnvironmentName;
                    var version = RunAppService.VersionToRun(p, env, scheduled: s.Current!.Scheduled || step.ApprovedVersion.HasValue, out var why);
                    if (step.ApprovedVersion.HasValue && p.DeployedVersion != step.ApprovedVersion) problem = "The approved deployment changed. Review the warehouse again.";
                    else if (version is null) problem = why;
                    else
                    {
                        try
                        {
                            var stepKey = System.Text.Encoding.UTF8.GetBytes($"{s.Current.Id:N}/{i}");
                            var runId = new Guid(System.Security.Cryptography.SHA256.HashData(stepKey).AsSpan(0, 16));
                            run = await runService.QueueAsync(p, step.ApprovedVersion ?? version.Value, $"Scenario: {s.Name} (step {i + 1})", "scenario", ct, requestId: runId, scenarioId: s.Id);
                        }
                        catch (ValidationException ex) { problem = ex.Message; }
                    }
                }
                if (run is not null)
                {
                    queued.Add(run.Id);
                    s.Current!.Steps.Add(new ScenarioStepResult { Index = i + 1, Pipeline = step.PipelineName, RunId = run.Id, Outcome = $"Queued version {run.Version}" });
                }
                else
                {
                    s.Current!.Steps.Add(new ScenarioStepResult { Index = i + 1, Pipeline = step.PipelineName, Outcome = $"Could not start: {problem}" });
                    if (firstProblem is null) { firstProblem = problem; firstProblemIndex = i; }
                }
            }
            if (queued.Count > 0)
            {
                s.ActiveRunId = queued[0];
                s.ActiveRunIds = queued;
                s.UpdatedAt = DateTimeOffset.UtcNow;
                await scenarios.SaveAsync(s, ct);
                return;
            }
            // A step that cannot start counts as failed for the next step's condition.
            var next = s.CurrentStep + 1;
            if (next < s.Steps.Count && s.Steps[next].Condition == ScenarioCondition.Always) { index = next; continue; }
            await FinishAsync(s, ScenarioStatus.Failed, $"Step {firstProblemIndex + 1} ({s.Steps[firstProblemIndex].PipelineName}) could not start: {firstProblem}", ct);
            return;
        }
    }

    public async Task AdvanceRunningAsync(Guid id, CancellationToken ct)
    {
        await SchedulerGate.Lock.WaitAsync(ct);
        try
        {
            if (await scenarios.GetAsync(id, ct) is { LastStatus: ScenarioStatus.Running } scenario)
                await AdvanceAsync(scenario, ct);
        }
        finally { SchedulerGate.Lock.Release(); }
    }

    private async Task AdvanceAsync(Scenario s, CancellationToken ct)
    {
        var ids = s.ActiveRunIds.Count > 0 ? s.ActiveRunIds.ToList() : s.ActiveRunId is { } single ? [single] : [];
        if (ids.Count == 0 || s.Current is null) { await FinishAsync(s, ScenarioStatus.Failed, "Lost track of the active run.", ct); return; }
        var finished = new List<RunRecord>();
        var changed = false;
        for (var k = 0; k < ids.Count; k++)
        {
            var run = await runs.GetAsync(ids[k], ct);
            if (run is null) { await FinishAsync(s, ScenarioStatus.Failed, "The active run no longer exists.", ct); return; }
            if (!run.IsFinished) return;
            if (run.Status == RunStatus.Failed)
            {
                // An automatic retry is a new run; follow it instead of moving on.
                var retry = (await runs.QueryAsync(new RunQuery { RetryOf = run.Id, Take = 1 }, ct)).FirstOrDefault();
                if (retry is not null)
                {
                    if (Result(s, run.Id) is { } previous)
                    {
                        previous.Outcome = $"Failed (attempt {run.Attempt}); retrying";
                        s.Current.Steps.Add(new ScenarioStepResult { Index = previous.Index, Pipeline = previous.Pipeline,
                            RunId = retry.Id, Outcome = $"Queued retry {retry.Attempt}" });
                    }
                    ids[k] = retry.Id;
                    changed = true;
                    continue;
                }
            }
            finished.Add(run);
        }
        if (changed)
        {
            s.ActiveRunIds = ids; s.ActiveRunId = ids[0];
            await scenarios.SaveAsync(s, ct);
            return;
        }
        var groupStart = s.CurrentStep;
        while (groupStart > 0 && s.Steps[groupStart].WithPrevious) groupStart--;
        var notStarted = s.Current.Steps.Where(r => r.Index - 1 >= groupStart && r.Index - 1 <= s.CurrentStep && r.RunId is null && r.Outcome.StartsWith("Could not start")).ToList();
        string Outcome(RunRecord run)
        {
            var b = run.Quality.Count(q => !q.Passed);
            return run.Status switch
            {
                RunStatus.Succeeded => $"Succeeded: {run.RowsWritten:N0} rows written" + (b > 0 ? $", {b} quality rule(s) breached" : ""),
                RunStatus.Cancelled => "Cancelled",
                _ => "Failed: " + (run.Error.Length > 200 ? run.Error[..200] + "…" : run.Error)
            };
        }
        foreach (var run in finished)
        {
            var res = Result(s, run.Id);
            if (res is not null) { res.Outcome = Outcome(run); res.At = DateTimeOffset.UtcNow; }
        }
        var bad = finished.FirstOrDefault(r => r.Status != RunStatus.Succeeded);
        var ok = bad is null && notStarted.Count == 0;
        var breaches = finished.Sum(r => r.Quality.Count(q => !q.Passed));
        var blame = bad ?? finished[^1];
        var blameText = bad is not null ? Outcome(bad) : notStarted.Count > 0 ? Lower1(notStarted[0].Outcome) : Outcome(blame);
        var blameIndex = bad is not null ? (Result(s, bad.Id)?.Index ?? s.CurrentStep + 1) : notStarted.Count > 0 ? notStarted[0].Index : s.CurrentStep + 1;
        var blameName = bad is not null ? bad.PipelineName : notStarted.Count > 0 ? notStarted[0].Pipeline : blame.PipelineName;
        var next = s.CurrentStep + 1;
        if (next >= s.Steps.Count)
        {
            await FinishAsync(s, ok ? ScenarioStatus.Succeeded : ScenarioStatus.Failed,
                ok ? null : $"Last step ({blameName}) {Lower1(blameText)}", ct);
            return;
        }
        var condition = s.Steps[next].Condition;
        var go = condition switch
        {
            ScenarioCondition.Always => true,
            ScenarioCondition.AfterCleanQuality => ok && breaches == 0,
            _ => ok
        };
        if (!go)
        {
            var why = condition == ScenarioCondition.AfterCleanQuality && ok
                ? $"stopped before step {next + 1}: step {blameIndex} ({blameName}) breached {breaches} quality rule(s)"
                : $"stopped before step {next + 1}: step {blameIndex} ({blameName}) {Lower1(blameText)}";
            await FinishAsync(s, ScenarioStatus.Failed, char.ToUpperInvariant(why[0]) + why[1..], ct);
            return;
        }
        await QueueStepAsync(s, next, ct);
    }

    private static string Lower1(string t) => t.Length == 0 ? t : char.ToLowerInvariant(t[0]) + t[1..];

    private static ScenarioStepResult? Result(Scenario s, Guid runId) => s.Current?.Steps.LastOrDefault(r => r.RunId == runId);

    public async Task FinishAsync(Scenario s, ScenarioStatus status, string? message, CancellationToken ct)
    {
        var exec = s.Current ?? new ScenarioExecution();
        exec.Status = status;
        exec.EndedAt = DateTimeOffset.UtcNow;
        if (!string.IsNullOrEmpty(message)) exec.Steps.Add(new ScenarioStepResult { Index = 0, Pipeline = "", Outcome = message });
        s.History.Insert(0, exec);
        if (s.History.Count > HistoryCap) s.History.RemoveRange(HistoryCap, s.History.Count - HistoryCap);
        s.Current = null;
        s.ActiveRunId = null;
        s.ActiveRunIds = [];
        s.CurrentStep = -1;
        s.LastStatus = status;
        s.UpdatedAt = DateTimeOffset.UtcNow;
        await scenarios.SaveAsync(s, ct);
        await auditLog.WriteAsync(new AuditEntry { Actor = "scenario", Action = "scenario.finish", Target = s.Name, Details = $"{status}{(message is null ? "" : ": " + message)}", Success = status == ScenarioStatus.Succeeded }, ct);
        if (s.Alert == ScenarioAlert.Always || (s.Alert == ScenarioAlert.OnFailure && status == ScenarioStatus.Failed))
            await alerts.ScenarioFinishedAsync(s, exec, ct);
    }
}

internal static class ScenarioExtensions
{
    public static void Apply<T>(this T value, Action<T> action) => action(value);
}
