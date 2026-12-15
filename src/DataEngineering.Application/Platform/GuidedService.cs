using System.Text.RegularExpressions;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Compiler;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Platform;

/// <summary>One pipeline of a multi-pipeline task in the Monitor stage: what it is, its last real run.</summary>
public sealed record GuidedItemStatus(GuidedPlanItem Item, PipelineDefinition? Pipeline, RunRecord? LastRun, bool DeployPending);

/// <summary>What the Monitor stage shows: real run records, the saved pipeline(s), the schedule or scenario and (after a failure) the explanation and fixes.</summary>
public sealed record GuidedStatus(PipelineDefinition? Pipeline, RunRecord? LastRun, DateTimeOffset? LastSuccess, PipelineSchedule? Schedule,
    string? DestinationName, string? Explanation, IReadOnlyList<RunFix> Fixes, bool DeployPending)
{
    public IReadOnlyList<GuidedItemStatus> Items { get; init; } = [];
    public Scenario? Scenario { get; init; }
    public NotificationCheck? Notifications { get; init; }
}

/// <summary>A source a person may pick in the Connect stage: a discovered object on a readable connection.</summary>
public sealed record GuidedCatalogEntry(GuidedSource Source, string Kind, long? RowCount, int? ColumnCount, string? Note);

/// <summary>A recommendation shown in the workspace, always with the measured fact or run behind it.</summary>
public sealed record GuidedTip(string Text, string Evidence, string Kind);

/// <summary>
/// The guided data engineering workflow: Connect → Understand → Prepare → Publish → Automate → Monitor over one saved draft.
/// Every step calls the same services the Advanced pages use (profiling, models, pipeline save, versions, deploy, schedules,
/// scenarios, runs, alerts), so nothing here is a second engine; the draft only remembers where the person is and what they
/// approved. Requests are read by rules, or by the LLM (validated against real metadata) when one is configured.
/// </summary>
public sealed class GuidedService(ProjectService projects, ConnectionAppService connections, AutoLoadService autoload, Modeling.ModelAppService models,
    IProfileStore profiles, PipelineAppService pipelines, DeploymentAppService deployments, ScheduleAppService schedules, IScheduleRepository scheduleRepo,
    RunAppService runs, IRunRepository runStore, RunFixService fixes, ISettingsStore settings, AccessGuard guard, AuditWriter audit, IGuidedDraftRepository drafts,
    IGuidedTermRepository termStore, ILlmChat chat, ISecretProtector secrets, ScenarioAppService scenarios, IScenarioRepository scenarioRepo,
    PipelineNotificationService notifications, PipelineAdvisor advisor)
{
    public static readonly GuidedStage[] Stages = [GuidedStage.Connect, GuidedStage.Understand, GuidedStage.Prepare, GuidedStage.Publish, GuidedStage.Automate, GuidedStage.Monitor];

    // ---- reading -------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<GuidedDraft>> ListAsync(Guid projectId, bool includeDiscarded = false, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        if (!scope.CanOpen(projectId)) return [];
        return (await drafts.ListAsync(ct)).Where(d => d.ProjectId == projectId && (includeDiscarded || !d.Discarded)).OrderByDescending(d => d.UpdatedAt).ToList();
    }

    public async Task<GuidedDraft> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var d = await drafts.GetAsync(id, ct) ?? throw new NotFoundException("This guided task no longer exists.");
        await projects.RequireOpenAsync(d.ProjectId, ct);
        return d;
    }

    /// <summary>Objects a person can pick from: every readable connection the project sees, discovered live (never invented).</summary>
    public async Task<IReadOnlyList<GuidedCatalogEntry>> CatalogAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var list = new List<GuidedCatalogEntry>();
        foreach (var c in (await connections.ListSourcesAsync(ct)).Where(c => !c.IsDisabled))
        {
            try
            {
                var r = await connections.DiscoverAsync(c.Id, ct);
                list.AddRange(r.Objects.Take(500).Select(o => new GuidedCatalogEntry(new GuidedSource { ConnectionId = c.Id, ConnectionName = c.Name, ObjectPath = o.Path }, o.Kind, o.RowCount, o.ColumnCount, r.Truncated ? "More objects exist than are listed." : null)));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                list.Add(new GuidedCatalogEntry(new GuidedSource { ConnectionId = c.Id, ConnectionName = c.Name, ObjectPath = "" }, "error", null, null, ex.Message));
            }
        }
        return list;
    }

    public async Task<IReadOnlyList<ConnectionView>> DestinationsAsync(CancellationToken ct = default) =>
        (await connections.ListAsync(false, ct)).Where(c => c.CanWrite).ToList();

    /// <summary>True when an LLM is configured: requests are then planned by the AI (validated), and Arabic requests are understood.</summary>
    public async Task<bool> AiReadyAsync(CancellationToken ct = default) => (await settings.GetAsync(ct)).Llm.IsConfigured;

    /// <summary>The project's pipelines the person may open in the workspace to change.</summary>
    public async Task<IReadOnlyList<PipelineSummary>> EditableAsync(Guid projectId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        await projects.RequireOpenAsync(projectId, ct);
        return (await pipelines.ListAsync(ct)).Where(p => p.Pipeline.ProjectId == projectId).ToList();
    }

    // ---- business definitions ------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<GuidedTerm>> TermsAsync(Guid projectId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        await projects.RequireOpenAsync(projectId, ct);
        return (await termStore.ListAsync(ct)).Where(t => t.ProjectId == projectId).OrderBy(t => t.Term).ToList();
    }

    /// <summary>Saves a business definition after checking that the object and column really exist in a connection the project sees.</summary>
    public async Task<GuidedTerm> SaveTermAsync(Guid projectId, GuidedTerm input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        await projects.RequireEditAsync(projectId, ct);
        var term = Text.Clean(input.Term).ToLowerInvariant();
        if (term.Length is < 2 or > 60) throw new ValidationException("Name the business word (2 to 60 characters).");
        if (input.Kind is not ("Measure" or "Attribute" or "Key" or "Rule")) throw new ValidationException("A definition is a Measure, Attribute, Key or Rule.");
        if (input.Kind == "Rule" && !GuidedAiPlanner.Operators.Contains(input.Operator)) throw new ValidationException($"A rule uses one of: {string.Join(", ", GuidedAiPlanner.Operators)}.");
        var catalog = (await CatalogAsync(ct)).Where(e => e.Kind != "error").ToList();
        var obj = catalog.FirstOrDefault(e => GuidedPlanner.Same(input.Object, e.Source)) ?? throw new ValidationException($"No table or file named \"{input.Object}\" is visible in this project.");
        var cols = await pipelines.SuggestColumnsAsync(obj.Source.ConnectionId, obj.Source.ObjectPath, ct);
        var col = cols.FirstOrDefault(c => c.Mapping.SourceName.Equals(input.Column, StringComparison.OrdinalIgnoreCase))?.Mapping.SourceName
            ?? throw new ValidationException($"{obj.Source.Name} has no column \"{input.Column}\".");
        var existing = (await termStore.ListAsync(ct)).FirstOrDefault(t => t.ProjectId == projectId && t.Term == term && t.Kind == input.Kind);
        var t = existing ?? new GuidedTerm { ProjectId = projectId };
        t.Term = term; t.Kind = input.Kind; t.Object = obj.Source.Name; t.Column = col; t.Operator = input.Kind == "Rule" ? input.Operator : ""; t.Value = input.Kind == "Rule" ? Text.Clean(input.Value) : "";
        t.Description = Text.Clean(input.Description); t.ApprovedBy = user.DisplayName; t.ApprovedAt = DateTimeOffset.UtcNow;
        await termStore.SaveAsync(t, ct);
        await audit.WriteAsync(user.UserName, "guided.term", term, $"{t.Kind} = {t.Object}.{t.Column}{(t.Kind == "Rule" ? $" {t.Operator} {t.Value}" : "")}", true, ct);
        return t;
    }

    public async Task DeleteTermAsync(Guid termId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var t = (await termStore.ListAsync(ct)).FirstOrDefault(x => x.Id == termId) ?? throw new NotFoundException("The definition no longer exists.");
        await projects.RequireEditAsync(t.ProjectId, ct);
        await termStore.DeleteAsync(termId, ct);
        await audit.WriteAsync(user.UserName, "guided.term-delete", t.Term, $"{t.Object}.{t.Column}", true, ct);
    }

    // ---- Connect ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Starts a task from plain words. With an LLM configured the request is planned by the AI over the real metadata and
    /// validated; otherwise (and as a fallback) the rule-based reader is used, for English only. A maintenance request
    /// ("update my monthly sales pipeline to include customer region") opens that pipeline with the change proposed.
    /// </summary>
    public async Task<GuidedDraft> StartAsync(Guid projectId, string request, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        await projects.RequireEditAsync(projectId, ct);
        request = Text.Clean(request);
        if (request.Length < 3) throw new ValidationException("Describe what you want to do with your data.");
        if (request.Length > 2000) throw new ValidationException("Keep the request under 2,000 characters.");
        var arabic = GuidedLanguage.IsArabic(request);
        var ai = await AiReadyAsync(ct);
        if (arabic && !ai)
            throw new ValidationException("Arabic requests are understood by the AI model, and no model is configured (Admin › LLM Settings). Write the request in English, or ask an administrator to configure the model.");
        var d = new GuidedDraft { ProjectId = projectId, OwnerId = user.Id, OwnerName = user.DisplayName, Request = request, Intent = GuidedInterpreter.Interpret(request), UpdatedBy = user.UserName };
        var terms = await TermsAsync(projectId, ct);
        if (d.Intent.Maintenance && !arabic && await MatchPipelineAsync(projectId, d.Intent.PipelineWords, ct) is { } target)
            return await MaintainAsync(d, target, user, ct);

        var catalog = (await CatalogAsync(ct)).Where(e => e.Kind != "error").ToList();
        var dests = await DestinationsAsync(ct);
        GuidedAiPlan? plan = null;
        if (ai)
        {
            try
            {
                var meta = await MetadataAsync(catalog, d.Intent, ct);
                var s = await settings.GetAsync(ct);
                var endpoint = GenAi.LlmEndpoints.For(s, null, secrets);
                string raw;
                using (GenAi.LlmPurpose.Begin("guided plan")) raw = await chat.CompleteAsync(endpoint, GuidedAiPlanner.SystemPrompt, GuidedAiPlanner.BuildPrompt(request, meta, dests, terms), ct);
                plan = GuidedAiPlanner.Validate(raw, meta, dests);
                if (arabic) d.Intent = new GuidedIntent { Language = "ar" };
                GuidedAiPlanner.Apply(plan, d);
                d.Decisions.Add($"Planned by the AI model over {meta.Count} real object(s); {plan.Dropped.Count} item(s) it named were not found and were dropped.");
                if (plan.Destination is not null) { d.PlanNotes.Add("destination:" + plan.Destination.Id); d.Decisions.Add($"Destination: {plan.Destination.Display}."); }
                if (plan.Schema is not null) d.PlanNotes.Add("schema:" + plan.Schema);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not AccessDeniedException)
            {
                if (arabic) throw new ValidationException($"The AI model could not plan this Arabic request ({ex.Message}). Try again, or write it in English.");
                d.Decisions.Add($"The AI model did not answer usefully ({ex.Message}); the built-in reader was used instead.");
                plan = null;
            }
        }
        ApplyTerms(d, terms);
        d.Title = MakeTitle(d.Intent, request);
        d.Refresh = d.Intent.Refresh;
        if (d.Intent.RefreshTime is { } rt) d.RefreshTime = rt;
        if (plan is null)
        {
            foreach (var (word, src) in GuidedInterpreter.MatchSources(d.Intent, catalog.Select(e => e.Source).ToList()))
            {
                if (d.Sources.Any(s => s.ConnectionId == src.ConnectionId && s.ObjectPath == src.ObjectPath)) continue;
                d.Sources.Add(src);
                d.Decisions.Add($"\"{word}\" matched {src.ConnectionName} › {src.Name}.");
            }
        }
        if (RememberedDestination(d) is null)
        {
            var destNote = GuidedInterpreter.MatchDestination(d.Intent, dests, out var dest);
            if (dest is not null) { d.Decisions.Add($"Destination \"{d.Intent.DestinationWord ?? dest.Name}\" matched {dest.Display}."); d.PlanNotes.Add("destination:" + dest.Id); }
            if (destNote is not null) d.Warnings.Add(destNote);
        }
        if (d.Sources.Count >= 3 && d.Intent.Aggregate && d.Intent.Join) d.Intent.Warehouse = true;
        Requestion(d, dests.Count);
        await drafts.SaveAsync(d, ct);
        await audit.WriteAsync(user.UserName, "guided.start", d.Id.ToString(), $"{d.Intent.Planner}/{d.Intent.Language}: {request}", true, ct);
        return d;
    }

    /// <summary>Column metadata for the AI: the objects the request names first, then the rest, up to the limit. Names and types only.</summary>
    async Task<List<GuidedObjectMeta>> MetadataAsync(IReadOnlyList<GuidedCatalogEntry> catalog, GuidedIntent intent, CancellationToken ct)
    {
        var named = GuidedInterpreter.MatchSources(intent, catalog.Select(c => c.Source).ToList()).Select(m => m.Source.ObjectPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<GuidedObjectMeta>();
        foreach (var e in catalog.OrderByDescending(e => named.Contains(e.Source.ObjectPath)).Take(GuidedAiPlanner.MaxObjects))
        {
            try
            {
                var cols = await pipelines.SuggestColumnsAsync(e.Source.ConnectionId, e.Source.ObjectPath, ct);
                list.Add(new GuidedObjectMeta(e.Source, cols.Select(c => (c.Mapping.SourceName, c.Mapping.TargetType.Type.ToString())).ToList(), e.RowCount));
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { /* unreadable object: not offered to the AI */ }
        }
        return list;
    }

    /// <summary>Approved business definitions turn words into exact columns: "revenue" → sales.NetAmount; "location" → customers.Area.</summary>
    static void ApplyTerms(GuidedDraft d, IReadOnlyList<GuidedTerm> terms)
    {
        var i = d.Intent;
        foreach (var t in terms)
        {
            var mentioned = Regex.IsMatch(d.Request, $@"\b{Regex.Escape(t.Term)}s?\b", RegexOptions.IgnoreCase) || i.MeasureWords.Contains(t.Term) || i.ByWords.Contains(t.Term);
            if (!mentioned) continue;
            var reference = $"{t.Object}.{t.Column}";
            switch (t.Kind)
            {
                case "Measure" when !i.MeasureColumns.Any(m => m.EndsWith("." + t.Column, StringComparison.OrdinalIgnoreCase)):
                    i.MeasureColumns.Add(reference); i.Aggregate = true; d.Decisions.Add($"\"{t.Term}\" means {reference} (business definition approved by {t.ApprovedBy})."); break;
                case "Attribute" when !i.GroupColumns.Contains(reference):
                    i.GroupColumns.Add(reference); d.Decisions.Add($"\"{t.Term}\" means {reference} (business definition approved by {t.ApprovedBy})."); break;
                case "Rule":
                    i.Filters.Add(new GuidedFilter { Object = t.Object, Column = t.Column, Operator = t.Operator, Values = Text.SplitList(t.Value).ToList(), Reason = $"Business rule \"{t.Term}\"" });
                    d.Decisions.Add($"\"{t.Term}\" applies the rule {t.Column} {t.Operator} {t.Value} (approved by {t.ApprovedBy})."); break;
            }
        }
    }

    public async Task<GuidedDraft> SetSourcesAsync(Guid id, int version, IReadOnlyList<GuidedSource> sources, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        if (sources.Count is 0 or > 30) throw new ValidationException("Choose 1 to 30 tables or files.");
        foreach (var s in sources) { var c = await connections.GetAsync(s.ConnectionId, ct); if (!c.CanRead) throw new ValidationException($"{c.Name} cannot be read from."); s.ConnectionName = c.Name; }
        var changed = !sources.Select(Key).OrderBy(k => k).SequenceEqual(d.Sources.Select(Key).OrderBy(k => k));
        d.Sources = sources.ToList();
        if (changed) { d.ModelId = null; d.Findings.Clear(); d.Relationships.Clear(); d.Understood = false; ResetPlan(d); d.Stage = GuidedStage.Connect; }
        if (d.Sources.Count >= 3 && d.Intent.Aggregate && d.Intent.Join) d.Intent.Warehouse = true;
        Requestion(d, (await DestinationsAsync(ct)).Count);
        return await SaveAsync(d, user, ct);
    }

    public async Task<GuidedDraft> SetShapeAsync(Guid id, int version, bool warehouse, string shape, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        if (d.EditingPipelineId is not null) throw new ValidationException("An existing pipeline is changed as one pipeline.");
        d.Intent.Warehouse = warehouse;
        d.Shape = shape.Equals("Snowflake", StringComparison.OrdinalIgnoreCase) ? "Snowflake" : "Star";
        ResetPlan(d);
        if (d.Stage > GuidedStage.Understand) d.Stage = GuidedStage.Understand;
        return await SaveAsync(d, user, ct);
    }

    // ---- Understand ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Profiles the chosen objects and looks for relationships between them through the same model service the Modeling page
    /// uses. Only Strong, unambiguous evidence is accepted without a person; every relationship carries its reasons.
    /// </summary>
    public async Task<GuidedDraft> UnderstandAsync(Guid id, int version, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        if (d.Sources.Count == 0) throw new ValidationException("Choose the data first.");
        var shape = await autoload.AnalyzeShapeAsync(d.Sources.Select(s => (s.ConnectionId, s.ObjectPath)).ToList(), ct);
        d.ModelId = shape.ModelId;
        await LoadUnderstandingAsync(d, ct);
        d.Understood = true;
        ResetPlan(d);
        d.Stage = GuidedStage.Understand;
        d.Clarifications = GuidedQuestions.Compute(d, await InfosAsync(d, ct), await TermsAsync(d.ProjectId, ct));
        d.Decisions.Add($"Profiled {d.Findings.Count} object(s); {d.Relationships.Count(r => r.Status == "Accepted")} relationship(s) accepted on strong evidence, {d.Relationships.Count(r => r.Status == "Proposed")} waiting for a person.");
        await audit.WriteAsync(user.UserName, "guided.understand", d.Id.ToString(), $"model {shape.ModelName}", true, ct);
        return await SaveAsync(d, user, ct);
    }

    async Task LoadUnderstandingAsync(GuidedDraft d, CancellationToken ct)
    {
        var model = await models.GetAsync(d.ModelId!.Value, ct);
        var names = model.Entities.ToDictionary(e => e.Id, e => e.ObjectPath);
        d.Findings.Clear();
        foreach (var e in model.Entities)
        {
            var p = await profiles.GetAsync(e.ProfileId, ct);
            if (p is null) continue;
            d.Findings.Add(new GuidedFinding
            {
                Object = e.ObjectPath, ProfileId = p.Id, Rows = p.RowCountEstimate ?? p.RowsScanned, Columns = p.Columns.Count, DuplicatePct = p.DuplicatePct,
                Key = p.Columns.FirstOrDefault(c => c.Unique && c.NullPct == 0 && !c.Is(ColumnFlags.Measure))?.Name,
                EmptyColumns = p.Columns.Where(c => c.NullPct >= 0.999).Select(c => c.Name).ToList(),
                DateColumn = p.Columns.FirstOrDefault(c => c.Type.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset)?.Name,
                MeasureColumns = p.Columns.Where(c => c.Is(ColumnFlags.Measure)).Select(c => c.Name).ToList(),
            });
        }
        d.Relationships = model.Relationships.Select(r =>
        {
            var (verdict, reasons) = Modeling.RelationshipSafety.Assess(r, model.Relationships);
            var from = names.GetValueOrDefault(r.FromEntityId, ""); var to = names.GetValueOrDefault(r.ToEntityId, "");
            if (d.Intent.RelationshipHints.Any(h => h.Equals($"{from}.{r.FromColumn}>{to}.{r.ToColumn}", StringComparison.OrdinalIgnoreCase)))
                reasons.Add("The request (as the AI read it) names this join; it still needs the evidence above or a person's approval.");
            if (r.OverrideReason is { } o) reasons.Add($"Accepted by a person despite the evidence: {o}");
            return new GuidedRelationship
            {
                Id = r.Id, FromObject = from, FromColumn = r.FromColumn, ToObject = to, ToColumn = r.ToColumn,
                Coverage = r.Evidence?.Coverage, Matched = r.Evidence?.Matched, Orphans = r.Evidence?.Orphans, ToUnique = r.Evidence?.ToUnique ?? false, Status = r.Status.ToString(),
                Verdict = verdict.ToString(), Reasons = reasons, FromNullPct = r.Evidence?.FromNullPct, TypeCompatible = r.Evidence?.TypeCompatible ?? false, Exact = r.Evidence?.Exact ?? false,
                Cardinality = r.Evidence?.Cardinality.ToString() ?? "",
            };
        }).ToList();
        foreach (var link in model.CompositeCandidates)
        {
            d.Relationships.Add(new GuidedRelationship {
                Id = link.DecisionId, FromObject = link.Source, ToObject = link.Target, Columns = link.Columns,
                FromColumn = string.Join(" + ", link.Columns.Select(c => c.Source)),
                ToColumn = string.Join(" + ", link.Columns.Select(c => c.Target)),
                Status = link.Status.ToString(), Exact = true, ToUnique = true, Matched = link.MatchedTuples,
                Coverage = (double)link.MatchedTuples / link.DistinctTuples, Orphans = link.DistinctTuples - link.MatchedTuples,
                FromNullPct = (double)link.NullRows / (link.ComparedRows + link.NullRows),
                Cardinality = link.SourceUnique ? "OneToOne" : "ManyToOne", Verdict = "Ambiguous",
                Reasons = [$"{link.MatchedTuples} of {link.DistinctTuples} distinct tuples matched. Confirm the business meaning of the full key."]
            });
        }
    }

    /// <summary>A person accepts or rejects a relationship. Accepting one whose evidence is not sufficient needs a reason, which is recorded.</summary>
    public async Task<(GuidedDraft Draft, string Message)> DecideRelationshipAsync(Guid id, int version, Guid relationshipId, bool accept, CancellationToken ct = default, string? reason = null)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        if (d.ModelId is null) throw new ValidationException("Understand the data first.");
        var r = await models.DecideAsync(d.ModelId.Value, relationshipId, accept, accept ? reason ?? "Approved in the guided workspace." : null, ct);
        await LoadUnderstandingAsync(d, ct);
        ResetPlan(d);
        var rel = d.Relationships.FirstOrDefault(x => x.Id == relationshipId);
        if (rel is not null) d.Decisions.Add($"Relationship {rel.FromObject}.{rel.FromColumn} → {rel.ToObject}.{rel.ToColumn}: {rel.Status} by {user.DisplayName}.");
        d.Clarifications = GuidedQuestions.Compute(d, await InfosAsync(d, ct), await TermsAsync(d.ProjectId, ct));
        return (await SaveAsync(d, user, ct), r.Message);
    }

    /// <summary>
    /// Answers a question (which amount, exclude cancelled rows, which identifier, update or replace). The answer must be one
    /// of the offered options; "remember" saves it as a project business definition so the next request does not ask again.
    /// </summary>
    public async Task<GuidedDraft> AnswerAsync(Guid id, int version, string questionId, string answer, bool remember, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        var q = d.Clarifications.FirstOrDefault(x => x.Id == questionId) ?? throw new NotFoundException("That question is no longer open.");
        if (!q.Options.Contains(answer)) throw new ValidationException($"Choose one of: {string.Join(", ", q.Options)}.");
        q.Answer = answer; q.Remember = remember && q.CanRemember;
        d.Decisions.Add($"{q.Text} → {answer} ({user.DisplayName}).");
        if (q.Kind == "key" && d.ModelId is { } modelId)
        {
            var chosen = d.Relationships.FirstOrDefault(r => $"{GuidedPlanner.Stem(r.FromObject)}.{r.FromColumn} → {GuidedPlanner.Stem(r.ToObject)}.{r.ToColumn}" == answer);
            var group = d.Relationships.Where(r => string.Join("|", new[] { r.FromObject, r.ToObject }.Order(StringComparer.OrdinalIgnoreCase)) == q.Subject).ToList();
            foreach (var r in group)
            {
                var accept = r == chosen;
                if (accept == (r.Status == "Accepted") && (accept || r.Status == "Rejected")) continue;
                var res = await models.DecideAsync(modelId, r.Id, accept, accept ? $"Chosen by {user.DisplayName} as the identifier between these tables in the guided workspace." : null, ct);
                if (accept && !res.Accepted) throw new ValidationException(res.Message);
            }
            await LoadUnderstandingAsync(d, ct);
        }
        if (q.Remember)
        {
            var obj = d.Sources.FirstOrDefault(s => GuidedPlanner.Same(q.Subject, s))?.Name ?? GuidedPlanner.Stem(q.Subject);
            if (q.Kind == "measure")
                await termStore.SaveAsync(new GuidedTerm { ProjectId = d.ProjectId, Term = q.Column.ToLowerInvariant(), Kind = "Measure", Object = obj, Column = answer, ApprovedBy = user.DisplayName, Description = "Saved from a guided question." }, ct);
            else if (q.Kind == "exclude" && answer == "Exclude them")
                await termStore.SaveAsync(new GuidedTerm { ProjectId = d.ProjectId, Term = GuidedPlanner.Stem(obj).ToLowerInvariant(), Kind = "Rule", Object = obj, Column = q.Column, Operator = "not in", Value = string.Join(", ", q.Values), ApprovedBy = user.DisplayName, Description = $"{string.Join("/", q.Values)} rows are excluded." }, ct);
            await audit.WriteAsync(user.UserName, "guided.term", q.Column, $"saved from question: {q.Text} → {answer}", true, ct);
        }
        ResetPlan(d);
        if (d.Stage > GuidedStage.Prepare && d.PipelineId is null && d.EditingPipelineId is null) d.Stage = GuidedStage.Prepare;
        return await SaveAsync(d, user, ct);
    }

    // ---- Prepare ---------------------------------------------------------------------------------------------------

    async Task<List<GuidedPlanner.SourceInfo>> InfosAsync(GuidedDraft d, CancellationToken ct)
    {
        var infos = new List<GuidedPlanner.SourceInfo>();
        foreach (var s in d.Sources)
        {
            var cols = (await pipelines.SuggestColumnsAsync(s.ConnectionId, s.ObjectPath, ct)).Select(c => c.Mapping).ToList();
            var other = await pipelines.DescribeOtherAsync(s.ConnectionId, s.ObjectPath, ct);
            var finding = d.Findings.FirstOrDefault(f => f.Object.Equals(s.ObjectPath, StringComparison.OrdinalIgnoreCase));
            var prof = finding is null ? await profiles.FindAsync(s.ConnectionId, s.ObjectPath, ct) : await profiles.GetAsync(finding.ProfileId, ct);
            infos.Add(new(s, prof, cols, other));
        }
        return infos;
    }

    /// <summary>
    /// Builds the proposed plan from real columns, profiles, approved relationships and answered questions: one pipeline, or
    /// for a warehouse request several (dimensions, fact, summary) with their dependencies. Nothing is saved as a pipeline yet.
    /// </summary>
    public async Task<GuidedDraft> ProposeAsync(Guid id, int version, Guid? destinationId = null, string? schema = null, string? table = null, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        if (d.EditingPipelineId is not null) throw new ValidationException("This task changes an existing pipeline; edit its steps instead of proposing a new plan.");
        if (d.Sources.Count == 0) throw new ValidationException("Choose the data first.");
        var infos = await InfosAsync(d, ct);
        ApplyTerms(d, await TermsAsync(d.ProjectId, ct));
        d.Clarifications = GuidedQuestions.Compute(d, infos, await TermsAsync(d.ProjectId, ct));
        Guid? destId = destinationId ?? (d.Design?.Target.ConnectionId is { } t && t != Guid.Empty ? t : RememberedDestination(d));
        ConnectionView? dest = null;
        if (destId is { } did && did != Guid.Empty) { dest = await connections.GetAsync(did, ct); if (!dest.CanWrite) throw new ValidationException($"{dest.Name} is not a destination."); }
        var sch = schema ?? d.Design?.Target.Schema ?? RememberedSchema(d) ?? "dbo";
        d.Warnings.Clear();
        if (d.Intent.Warehouse)
        {
            var r = GuidedWarehouse.Build(d, infos, dest is null ? null : new GuidedDestination(dest.Id, dest.Capabilities.HasFlag(ConnectorCapabilities.Upsert), dest.CanRead, sch));
            d.Plan = r.Items;
            d.Design = null;
            d.PlanNotes = r.Notes.ToList();
            d.Warnings = r.Warnings.ToList();
        }
        else
        {
            var proposal = GuidedPlanner.Build(d, infos, dest?.Id, dest?.Capabilities.HasFlag(ConnectorCapabilities.Upsert) ?? false, sch, table ?? d.Design?.Target.Table);
            d.Plan.Clear();
            d.Design = proposal.Design;
            d.Design.ProjectId = d.ProjectId;
            d.PlanNotes = proposal.Notes.ToList();
            d.Warnings = proposal.Warnings.ToList();
        }
        if (dest is not null) d.PlanNotes.Insert(0, "destination:" + dest.Id);
        d.PlanNotes.Insert(0, "schema:" + sch);
        if (dest is null) d.Warnings.Insert(0, "Choose where the result is saved.");
        d.PlanApproved = false; d.DestinationConfirmed = false;
        d.Stage = GuidedStage.Prepare;
        Requestion(d, (await DestinationsAsync(ct)).Count);
        return await SaveAsync(d, user, ct);
    }

    /// <summary>Applies an edit made in the workspace (a step removed, a join changed, a column dropped) to the plan or one plan item, and re-validates. Approval is reset.</summary>
    public async Task<GuidedDraft> UpdateDesignAsync(Guid id, int version, PipelineDefinition design, CancellationToken ct = default, Guid? itemId = null)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        design.ProjectId = d.ProjectId;
        if (design.Steps.Any(s => s.Enabled && s.Kind is StepKind.Sql or StepKind.Python))
            throw new ValidationException("Free SQL and Python steps are not allowed in the guided workspace. Use the designer with the right permission.");
        if (itemId is { } iid)
        {
            var item = d.Plan.FirstOrDefault(i => i.Id == iid) ?? throw new NotFoundException("That part of the plan no longer exists.");
            if (item.PipelineId is not null) throw new ValidationException("This pipeline was already created; open it from the Monitor stage to change it.");
            item.Design = design;
            item.Warnings = PipelineCompiler.Validate(design).Select(e => "Check: " + e).ToList();
        }
        else
        {
            if (d.PipelineId is not null && d.EditingPipelineId is null) throw new ValidationException("This pipeline was already created. Open it again in the workspace to change it as a new version.");
            d.Design = design;
            d.Warnings = PipelineCompiler.Validate(design).Select(e => "Check: " + e).ToList();
            if (d.EditingPipelineId is not null) d.Impact = await ImpactAsync(d, ct);
        }
        d.PlanApproved = false; d.DestinationConfirmed = false;
        if (d.Stage > GuidedStage.Prepare && (d.PipelineId is null || d.EditingPipelineId is not null)) d.Stage = GuidedStage.Prepare;
        return await SaveAsync(d, user, ct);
    }

    /// <summary>Runs the real preview engine over the proposed design (or a plan item, or its first N steps) with up to 200 rows.</summary>
    public async Task<OutputPreview> PreviewAsync(Guid id, int rows = 100, int? steps = null, CancellationToken ct = default, Guid? itemId = null)
    {
        var d = await GetAsync(id, ct);
        var source = itemId is { } iid ? d.Plan.FirstOrDefault(i => i.Id == iid)?.Design : d.Design;
        if (source is null) throw new ValidationException("Nothing to preview yet.");
        var def = Clone(source);
        if (steps is { } n) def.Steps = def.Steps.Take(n).ToList();
        try { return await pipelines.PreviewOutputAsync(def, Math.Clamp(rows, 1, 200), ct); }
        catch (AppException ex) when (itemId is not null && d.Plan.First(i => i.Id == itemId).DependsOn.Count > 0 && d.Plan.First(i => i.Id == itemId).Role == GuidedRole.Aggregate)
        {
            throw new ValidationException($"This summary reads the fact and dimension tables after they are loaded, so it can be previewed after the first run. ({ex.Message})");
        }
    }

    public async Task<GuidedDraft> ApprovePlanAsync(Guid id, int version, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        if (d.Design is null && d.Plan.Count == 0) throw new ValidationException("There is no plan to approve yet.");
        var open = d.Clarifications.Where(q => q.Answer is null && q.Kind is "measure" or "exclude" or "key").ToList();
        if (open.Count > 0) throw new ValidationException(open.Select(q => "Answer first: " + q.Text).ToList());
        // The plan is the steps; the destination is chosen and approved separately under Publish, so only its errors are deferred here.
        static bool Deferred(string e) => e == "Choose a destination connection." || e.StartsWith("Target table name") || e.StartsWith("Target schema");
        var errors = Designs(d).SelectMany(x => PipelineCompiler.Validate(x.Design).Where(e => !Deferred(e)).Select(e => d.Plan.Count > 0 ? $"{x.Name}: {e}" : e)).ToList();
        if (errors.Count > 0) throw new ValidationException(errors);
        d.PlanApproved = true;
        d.Stage = GuidedStage.Publish;
        d.Decisions.Add(d.Plan.Count > 0 ? $"Plan approved by {user.DisplayName}: {d.Plan.Count} pipelines ({string.Join(", ", d.Plan.Select(i => i.Name))})."
            : $"Plan approved by {user.DisplayName}: {d.Design!.Steps.Count(s => s.Enabled)} step(s).");
        await audit.WriteAsync(user.UserName, "guided.approve-plan", d.Id.ToString(), d.Title, true, ct);
        return await SaveAsync(d, user, ct);
    }

    // ---- Publish ---------------------------------------------------------------------------------------------------

    public async Task<GuidedDraft> SetDestinationAsync(Guid id, int version, Guid connectionId, string schema, string table, WriteMode mode, IReadOnlyList<string> keyColumns,
        bool incremental, string? watermark, IReadOnlyList<QualityRule>? rules, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        if (d.Design is null) throw new ValidationException(d.Plan.Count > 0 ? "Choose the warehouse destination for all its tables at once." : "Prepare the data first.");
        var c = await connections.GetAsync(connectionId, ct);
        if (!c.CanWrite) throw new ValidationException($"{c.Name} is not a destination.");
        if (mode is WriteMode.Upsert or WriteMode.History && !c.Capabilities.HasFlag(ConnectorCapabilities.Upsert)) throw new ValidationException($"{c.Name} cannot update rows in place; choose Replace or Append.");
        if (mode is WriteMode.Upsert or WriteMode.History && keyColumns.Count == 0) throw new ValidationException("Updating records needs at least one key column.");
        if (string.IsNullOrWhiteSpace(table)) throw new ValidationException("Name the output table.");
        var before = d.Design.Target;
        d.Design.Target = new PipelineTarget { ConnectionId = c.Id, Schema = string.IsNullOrWhiteSpace(schema) ? "dbo" : schema.Trim(), Table = Text.Clean(table), WriteMode = mode, CreateIfMissing = true, KeyColumns = keyColumns.ToList(),
            Reconcile = before.Reconcile, ReconcileColumns = before.ReconcileColumns };
        foreach (var col in d.Design.Columns) col.IsKey = keyColumns.Contains(col.TargetName, StringComparer.OrdinalIgnoreCase);
        d.Design.LoadMode = incremental ? LoadMode.Incremental : LoadMode.Full;
        d.Design.WatermarkColumn = incremental ? watermark ?? "" : "";
        if (incremental && string.IsNullOrWhiteSpace(watermark)) throw new ValidationException("Processing only new and changed records needs a last-changed date column.");
        if (rules is not null) d.Design.QualityRules = rules.ToList();
        d.PlanNotes.RemoveAll(n => n.StartsWith("destination:") || n.StartsWith("schema:")); d.PlanNotes.Insert(0, "destination:" + c.Id); d.PlanNotes.Insert(0, "schema:" + d.Design.Target.Schema);
        d.Warnings = PipelineCompiler.Validate(d.Design).Select(e => "Check: " + e).ToList();
        await AskWriteAsync(d, c, d.Design.Target.Schema, d.Design.Target.Table, keyColumns.Count > 0 || GuidedPlanner.KeyColumn((await InfosAsync(d, ct)).FirstOrDefault(i => i.Source.ObjectPath == d.Design.Source.ObjectPath) ?? (await InfosAsync(d, ct))[0]) is not null, ct);
        d.DestinationConfirmed = false;
        d.Stage = GuidedStage.Publish;
        Requestion(d, 1);
        return await SaveAsync(d, user, ct);
    }

    /// <summary>
    /// Warehouse: one destination and schema for all its tables; table names and write modes per pipeline may be changed.
    /// The plan is rebuilt for the destination (a readable destination lets the summary read the loaded tables back).
    /// </summary>
    public async Task<GuidedDraft> SetWarehouseDestinationAsync(Guid id, int version, Guid connectionId, string schema, IReadOnlyDictionary<Guid, (string Table, WriteMode Mode)>? overrides, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        if (d.Plan.Count == 0) throw new ValidationException("Prepare the warehouse plan first.");
        var c = await connections.GetAsync(connectionId, ct);
        if (!c.CanWrite) throw new ValidationException($"{c.Name} is not a destination.");
        schema = string.IsNullOrWhiteSpace(schema) ? "dbo" : schema.Trim();
        if (!Regex.IsMatch(schema, @"^[A-Za-z_][A-Za-z0-9_]{0,63}$")) throw new ValidationException("A schema name uses letters, digits and underscores.");
        var edits = d.Plan.ToDictionary(i => i.Name, i => i.Design.Steps.Select(s => s.Name).ToList());
        var infos = await InfosAsync(d, ct);
        var upserts = c.Capabilities.HasFlag(ConnectorCapabilities.Upsert);
        var r = GuidedWarehouse.Build(d, infos, new GuidedDestination(c.Id, upserts, c.CanRead, schema));
        var idMap = new Dictionary<Guid, Guid>();
        foreach (var item in r.Items)
        {
            var old = d.Plan.FirstOrDefault(o => o.Name == item.Name);
            if (old is null) continue;
            // Keep the person's edits to the steps when the plan is rebuilt for the destination, and the item's id.
            if (!old.Design.Steps.Select(s => s.Name).SequenceEqual(item.Design.Steps.Select(s => s.Name)) && old.Design.Source.ObjectPath == item.Design.Source.ObjectPath) item.Design.Steps = old.Design.Steps;
            idMap[item.Id] = old.Id;
            item.Id = old.Id;
        }
        foreach (var item in r.Items) item.DependsOn = item.DependsOn.Select(dep => idMap.GetValueOrDefault(dep, dep)).ToList();
        if (overrides is not null)
            foreach (var (itemId, (table, mode)) in overrides)
            {
                var item = r.Items.FirstOrDefault(i => i.Id == itemId) ?? throw new NotFoundException("That part of the plan no longer exists.");
                if (!string.IsNullOrWhiteSpace(table)) item.Design.Target.Table = Regex.Replace(Text.Clean(table), @"[^A-Za-z0-9_]", "_");
                if (mode is WriteMode.Upsert && (!upserts || item.Design.Target.KeyColumns.Count == 0)) throw new ValidationException($"{item.Name} cannot update records in place here; choose Replace.");
                if (mode is WriteMode.Upsert or WriteMode.Replace or WriteMode.Append) item.Design.Target.WriteMode = mode;
                if (mode != WriteMode.Upsert) { item.Design.Target.KeyColumns = []; item.Design.LoadMode = LoadMode.Full; item.Design.WatermarkColumn = ""; }
            }
        // A summary that reads the loaded tables must point at their final names.
        foreach (var agg in r.Items.Where(i => i.Role == GuidedRole.Aggregate && c.CanRead))
        {
            foreach (var dep in agg.DependsOn.Select(x => r.Items.First(i => i.Id == x)))
            {
                var path = ConnectorExtensions.JoinObjectPath(schema, dep.Design.Target.Table);
                if (dep.Role == GuidedRole.Fact) agg.Design.Source.ObjectPath = path;
                foreach (var st in agg.Design.Steps.Where(s => s.Other is not null && s.Other.ConnectionId == c.Id && s.Name == $"Add {GuidedPlanner.Stem(s.Other.ObjectPath)}"))
                    if (GuidedPlanner.Stem(st.Other!.ObjectPath).Equals(dep.Name, StringComparison.OrdinalIgnoreCase)) { st.Other.ObjectPath = path; st.Name = $"Add {dep.Design.Target.Table}"; }
            }
        }
        d.Plan = r.Items;
        d.PlanNotes = r.Notes.ToList();
        d.PlanNotes.Insert(0, "destination:" + c.Id); d.PlanNotes.Insert(0, "schema:" + schema);
        d.Warnings = r.Warnings.ToList();
        foreach (var item in d.Plan) item.Warnings = PipelineCompiler.Validate(item.Design).Select(e => "Check: " + e).ToList();
        d.DestinationConfirmed = false;
        d.PlanApproved = false;
        d.Stage = GuidedStage.Prepare;
        d.Decisions.Add($"Warehouse destination: {c.Display}, schema {schema}; plan rebuilt for it (approve it again).");
        Requestion(d, 1);
        return await SaveAsync(d, user, ct);
    }

    /// <summary>When the output table already exists and could be either updated or replaced, ask (once) instead of choosing silently.</summary>
    async Task AskWriteAsync(GuidedDraft d, ConnectionView c, string schema, string table, bool keyed, CancellationToken ct)
    {
        d.Clarifications.RemoveAll(q => q.Kind == "write" && q.Answer is null);
        if (!keyed || !c.Capabilities.HasFlag(ConnectorCapabilities.Upsert) || d.Intent.WriteMode is not null || d.Intent.Aggregate) return;
        bool exists;
        try
        {
            var found = await connections.DiscoverAsync(c.Id, ct);
            exists = found.Objects.Any(o => o.Path.Equals(ConnectorExtensions.JoinObjectPath(schema, table), StringComparison.OrdinalIgnoreCase) || o.Path.Equals(table, StringComparison.OrdinalIgnoreCase) || GuidedPlanner.Stem(o.Path).Equals(table, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return; }
        if (!exists || d.Clarifications.Any(q => q.Kind == "write" && q.Subject == table && q.Answer is not null)) return;
        d.Clarifications.Add(new GuidedQuestion
        {
            Id = $"write:{table}", Kind = "write", Subject = table, Text = $"{table} already exists in {c.Name}. Should it be updated or replaced?",
            Options = ["Update existing records", "Replace the table"],
        });
    }

    /// <summary>The person confirms the destination table(s) may be created or changed. Required before anything is written.</summary>
    public async Task<GuidedDraft> ConfirmDestinationAsync(Guid id, int version, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        if ((d.Design is null && d.Plan.Count == 0) || !d.PlanApproved) throw new ValidationException("Approve the plan first.");
        if (d.Clarifications.FirstOrDefault(q => q.Kind == "write" && q.Answer is null) is { } wq) throw new ValidationException("Answer first: " + wq.Text);
        if (d.Clarifications.FirstOrDefault(q => q.Kind == "write" && q.Answer is not null) is { } answered && d.Design is not null)
        {
            var update = answered.Answer!.StartsWith("Update");
            if (!update && d.Design.Target.WriteMode == WriteMode.Upsert) { d.Design.Target.WriteMode = WriteMode.Replace; d.Design.Target.KeyColumns = []; d.Design.LoadMode = LoadMode.Full; d.Design.WatermarkColumn = ""; }
        }
        foreach (var (name, def) in Designs(d))
        {
            if (def.Target.ConnectionId == Guid.Empty || string.IsNullOrWhiteSpace(def.Target.Table)) throw new ValidationException($"Choose the destination and table first{(d.Plan.Count > 0 ? $" ({name})" : "")}.");
            var errors = PipelineCompiler.Validate(def);
            if (errors.Count > 0) throw new ValidationException(errors.Select(e => d.Plan.Count > 0 ? $"{name}: {e}" : e).ToList());
        }
        d.DestinationConfirmed = true;
        d.Stage = GuidedStage.Automate;
        var summary = string.Join("; ", Designs(d).Select(x => $"{x.Design.Target.Schema}.{x.Design.Target.Table} ({Plain(x.Design.Target.WriteMode)})"));
        d.Decisions.Add($"Destination confirmed by {user.DisplayName}: {summary}.");
        await audit.WriteAsync(user.UserName, "guided.confirm-destination", d.Id.ToString(), summary, true, ct);
        return await SaveAsync(d, user, ct);
    }

    static string Plain(WriteMode m) => m switch { WriteMode.Upsert => "update existing records", WriteMode.Append => "add rows", WriteMode.History => "keep history", _ => "rebuild" };

    // ---- Automate --------------------------------------------------------------------------------------------------

    public async Task<GuidedDraft> SetScheduleAsync(Guid id, int version, GuidedRefresh refresh, string time, string? cron, bool notifyOnFailure, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        d.Refresh = refresh;
        d.RefreshTime = string.IsNullOrWhiteSpace(time) ? "02:00" : time.Trim();
        d.NotifyOnFailure = notifyOnFailure;
        d.Notify.OnFailure = notifyOnFailure;
        d.RefreshCron = CronFor(refresh, d.RefreshTime, cron);
        if (refresh != GuidedRefresh.None && !Domain.Scheduling.Cron.TryParse(d.RefreshCron, out _, out var error)) throw new ValidationException(error);
        d.ScheduleConfirmed = true;
        d.Stage = GuidedStage.Automate;
        d.Decisions.Add(refresh == GuidedRefresh.None ? "Refresh: only when someone runs it." : $"Refresh: {Domain.Scheduling.Cron.Describe(d.RefreshCron)}.");
        return await SaveAsync(d, user, ct);
    }

    /// <summary>Who hears about failures, recoveries and successes. Saved on every pipeline the task created (or now) and checked against SMTP and the users.</summary>
    public async Task<(GuidedDraft Draft, IReadOnlyList<NotificationCheck> Checks)> SetNotificationsAsync(Guid id, int version, PipelineNotifications choice, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        var project = await projects.GetAsync(d.ProjectId, ct);
        if (choice.Members.Any(m => project.Members.All(x => x.UserId != m))) throw new ValidationException("Only members of the project can be chosen as recipients.");
        d.Notify = new PipelineNotifications { OnFailure = choice.OnFailure, OnRecovery = choice.OnRecovery, OnSuccess = choice.OnSuccess, NotifyOwner = choice.NotifyOwner, NotifyOperators = choice.NotifyOperators, Members = choice.Members.Distinct().ToList() };
        d.NotifyOnFailure = choice.OnFailure;
        var checks = new List<NotificationCheck>();
        foreach (var pid in CreatedPipelines(d)) checks.Add(await notifications.SaveAsync(pid, d.Notify, ct));
        d.Decisions.Add(checks.Count == 0 ? "Notifications chosen; they are saved on the pipelines when they are created."
            : checks.All(c => c.Ready) ? $"Notifications saved and checked: {checks[0].Summary}." : $"Notifications saved but NOT ready: {checks.First(c => !c.Ready).Problems.FirstOrDefault()}");
        return (await SaveAsync(d, user, ct), checks);
    }

    public static string CronFor(GuidedRefresh refresh, string time, string? custom)
    {
        var parts = time.Split(':');
        var h = parts.Length > 0 && int.TryParse(parts[0], out var hh) ? Math.Clamp(hh, 0, 23) : 2;
        var m = parts.Length > 1 && int.TryParse(parts[1], out var mm) ? Math.Clamp(mm, 0, 59) : 0;
        return refresh switch
        {
            GuidedRefresh.Nightly => $"{m} {h} * * *",
            GuidedRefresh.Weekly => $"{m} {h} * * 1",
            GuidedRefresh.Hourly => $"{m} * * * *",
            GuidedRefresh.Custom => (custom ?? "").Trim(),
            _ => "",
        };
    }

    /// <summary>
    /// Creates the real pipeline(s) (versioned, in the project), deploys them or requests the deploy approval the environment
    /// demands, saves the notifications, and schedules them: one schedule for a single pipeline, one scenario (dependency
    /// order, independent pipelines together) for a warehouse. For an edit: a new version of the existing pipeline, never
    /// deployed silently. Only after the plan and the destination were approved by a person.
    /// </summary>
    public async Task<GuidedDraft> BuildAsync(Guid id, int version, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        if ((d.Design is null && d.Plan.Count == 0) || !d.PlanApproved) throw new ValidationException("Approve the plan first.");
        if (!d.DestinationConfirmed) throw new ValidationException("Confirm the destination first.");
        if (d.EditingPipelineId is not null) return await SaveVersionAsync(d, user, ct);
        if (d.PipelineId is not null || d.Plan.Any(i => i.PipelineId is not null)) throw new ValidationException("This task already created its pipelines.");
        var taken = (await pipelines.ListAsync(ct)).Select(p => p.Pipeline.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tz = (await settings.GetAsync(ct)).Application.TimeZone;
        d.Warnings.Clear();
        async Task<SaveResult> SaveOne(PipelineDefinition design)
        {
            var def = Clone(design);
            def.Id = Guid.NewGuid();
            def.ProjectId = d.ProjectId;
            def.Description = string.IsNullOrWhiteSpace(def.Description) ? $"Created in the guided workspace from: \"{d.Request}\"" : def.Description;
            var baseName = def.Name.Length > 0 ? def.Name : d.Title; def.Name = baseName;
            for (var n = 2; taken.Contains(def.Name); n++) def.Name = $"{baseName} {n}";
            taken.Add(def.Name);
            var saved = await pipelines.SaveAsync(def, ct);
            d.Decisions.Add($"Pipeline \"{saved.Pipeline.Name}\" created (version {saved.Version}).");
            try
            {
                var (deployed, pending) = await deployments.RequestDeployAsync(saved.Pipeline.Id, saved.Version, "Guided workspace", ct);
                d.Decisions.Add(deployed is not null ? $"{saved.Pipeline.Name}: version {saved.Version} deployed." : pending is not null ? $"{saved.Pipeline.Name}: deploy of version {saved.Version} waits for approval by a second person." : "Deploy recorded.");
            }
            catch (AppException ex) { d.Warnings.Add($"Deploy {saved.Pipeline.Name}: {ex.Message}"); }
            try { var chk = await notifications.SaveAsync(saved.Pipeline.Id, d.Notify, ct); if (!chk.Ready) d.Warnings.Add($"Notifications for {saved.Pipeline.Name} are saved but not ready: {chk.Problems.FirstOrDefault()}"); }
            catch (AppException ex) { d.Warnings.Add($"Notifications for {saved.Pipeline.Name}: {ex.Message}"); }
            return saved;
        }
        if (d.Plan.Count == 0)
        {
            var saved = await SaveOne(d.Design!);
            d.PipelineId = saved.Pipeline.Id;
            if (d.Refresh != GuidedRefresh.None && !string.IsNullOrWhiteSpace(d.RefreshCron))
            {
                try
                {
                    var s = await schedules.SaveAsync(new ScheduleInput(null, saved.Pipeline.Id, d.RefreshCron, tz, true, "Guided workspace"), ct);
                    d.ScheduleId = s.Id;
                    d.Decisions.Add($"Schedule saved: {Domain.Scheduling.Cron.Describe(s.Cron)} ({s.TimeZone}).");
                }
                catch (AppException ex) { d.Warnings.Add("Schedule: " + ex.Message); }
            }
        }
        else
        {
            // Dependency order: dimensions, then the fact, then summaries.
            foreach (var item in d.Plan.OrderBy(i => i.Level))
            {
                var saved = await SaveOne(item.Design);
                item.PipelineId = saved.Pipeline.Id;
            }
            d.PipelineId = d.Plan.OrderByDescending(i => i.Level).First().PipelineId;
            try
            {
                var steps = new List<ScenarioStep>();
                foreach (var g in d.Plan.GroupBy(i => i.Level).OrderBy(g => g.Key))
                    foreach (var (item, k) in g.Select((x, k) => (x, k)))
                        steps.Add(new ScenarioStep { PipelineId = item.PipelineId!.Value, Condition = ScenarioCondition.AfterSuccess, WithPrevious = k > 0 });
                var cron = d.Refresh != GuidedRefresh.None ? d.RefreshCron : "";
                var name = d.Title; var existingNames = (await scenarios.ListAsync(ct)).Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                for (var n = 2; existingNames.Contains(name); n++) name = $"{d.Title} {n}";
                var sc = await scenarios.SaveAsync(new ScenarioInput(null, name, $"Created in the guided workspace from: \"{d.Request}\"", steps, cron, tz, true,
                    d.Notify.OnFailure ? ScenarioAlert.OnFailure : ScenarioAlert.Never, ""), ct);
                if (sc.ProjectId != d.ProjectId) { sc.ProjectId = d.ProjectId; await scenarioRepo.SaveAsync(sc, ct); }
                d.ScenarioId = sc.Id;
                d.Decisions.Add($"Scenario \"{sc.Name}\" created: {string.Join(" → ", d.Plan.GroupBy(i => i.Level).OrderBy(g => g.Key).Select(g => string.Join(" + ", g.Select(i => i.Name))))}" +
                    (cron.Length > 0 ? $", {Domain.Scheduling.Cron.Describe(cron)} ({tz})." : ", run on demand."));
            }
            catch (AppException ex) { d.Warnings.Add("Scenario: " + ex.Message); }
        }
        d.Stage = GuidedStage.Monitor;
        await audit.WriteAsync(user.UserName, "guided.build", d.Id.ToString(), string.Join(", ", CreatedPipelines(d)), true, ct);
        return await SaveAsync(d, user, ct);
    }

    /// <summary>An edited pipeline becomes a new version; deployment follows the environment's approval rules and production keeps the old version until then.</summary>
    async Task<GuidedDraft> SaveVersionAsync(GuidedDraft d, AppUser user, CancellationToken ct)
    {
        var current = await pipelines.GetAsync(d.EditingPipelineId!.Value, ct);
        if (d.BaseVersion is { } bv && current.CurrentVersion != bv && d.SavedVersion != current.CurrentVersion)
            throw new ConcurrencyException($"{current.Name} was changed (version {current.CurrentVersion}) after this edit started from version {bv}. Open it again to start from the latest version.");
        var def = Clone(d.Design!);
        def.Id = current.Id; def.Name = current.Name; def.ProjectId = current.ProjectId;
        var saved = await pipelines.SaveAsync(def, ct);
        if (!saved.NewVersion) throw new ValidationException($"Nothing changed: the design is the same as version {saved.Version}.");
        d.SavedVersion = saved.Version;
        d.PipelineId = current.Id;
        d.Warnings.Clear();
        d.Decisions.Add($"{current.Name}: saved as version {saved.Version} by {user.DisplayName} (deployed version stays {current.DeployedVersion?.ToString() ?? "none"} until the deploy is approved).");
        try
        {
            var (deployed, pending) = await deployments.RequestDeployAsync(current.Id, saved.Version, $"Guided edit: {d.Request}", ct);
            d.Decisions.Add(deployed is not null ? $"Version {saved.Version} deployed." : pending is not null ? $"Deploy of version {saved.Version} waits for approval by a second person." : "Deploy recorded.");
        }
        catch (AppException ex) { d.Warnings.Add("Deploy: " + ex.Message); }
        if (d.ScheduleConfirmed && d.Refresh != GuidedRefresh.None && d.RefreshCron.Length > 0)
        {
            var existing = (await scheduleRepo.ListAsync(ct)).FirstOrDefault(s => s.PipelineId == current.Id);
            if (existing is null || existing.Cron != d.RefreshCron)
            {
                try
                {
                    var s = await schedules.SaveAsync(new ScheduleInput(existing?.Id, current.Id, d.RefreshCron, existing?.TimeZone ?? (await settings.GetAsync(ct)).Application.TimeZone, true, "Guided workspace"), ct);
                    d.ScheduleId = s.Id;
                    d.Decisions.Add($"Schedule {(existing is null ? "saved" : "changed")}: {Domain.Scheduling.Cron.Describe(s.Cron)}.");
                }
                catch (AppException ex) { d.Warnings.Add("Schedule: " + ex.Message); }
            }
        }
        d.Stage = GuidedStage.Monitor;
        await audit.WriteAsync(user.UserName, "guided.save-version", d.Id.ToString(), $"pipeline {current.Id} version {saved.Version}", true, ct);
        return await SaveAsync(d, user, ct);
    }

    // ---- existing pipelines: open, change, compare, roll back -------------------------------------------------------

    /// <summary>Opens an existing pipeline in the workspace: its current design becomes the plan to change. Saving makes a new version.</summary>
    public async Task<GuidedDraft> OpenPipelineAsync(Guid projectId, Guid pipelineId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        await projects.RequireEditAsync(projectId, ct);
        if (!await pipelines.CanEditAsync(pipelineId, ct)) throw new AccessDeniedException("You cannot change this pipeline: only its owner, an editor of its project or an administrator can.");
        var p = await pipelines.GetAsync(pipelineId, ct);
        if (p.ProjectId != projectId) throw new NotFoundException("The pipeline is not in this project.");
        var d = new GuidedDraft { ProjectId = projectId, OwnerId = user.Id, OwnerName = user.DisplayName, Request = $"Change {p.Name}", Intent = new GuidedIntent(), UpdatedBy = user.UserName };
        Load(d, p);
        await drafts.SaveAsync(d, ct);
        await audit.WriteAsync(user.UserName, "guided.open-pipeline", d.Id.ToString(), $"{p.Name} v{p.CurrentVersion}", true, ct);
        return d;
    }

    void Load(GuidedDraft d, PipelineDefinition p)
    {
        d.EditingPipelineId = p.Id; d.BaseVersion = p.CurrentVersion; d.PipelineId = p.Id;
        d.Title = $"Change {p.Name}";
        d.Design = Clone(p);
        d.Sources = [new GuidedSource { ConnectionId = p.Source.ConnectionId, ObjectPath = p.Source.ObjectPath }];
        d.Understood = true;
        d.Stage = GuidedStage.Prepare;
        d.Notify = p.Notifications ?? new PipelineNotifications();
        d.Decisions.Add($"Opened {p.Name} at version {p.CurrentVersion} (deployed: {p.DeployedVersion?.ToString() ?? "none"}). Changes become a new version.");
    }

    /// <summary>
    /// "Update my monthly sales pipeline to include customer region": finds the pipeline, finds the column in the tables it
    /// already reads (or in a related table, proven by profiling), proposes the change, shows what it affects. Nothing is saved.
    /// </summary>
    async Task<GuidedDraft> MaintainAsync(GuidedDraft d, PipelineDefinition p, AppUser user, CancellationToken ct)
    {
        if (!await pipelines.CanEditAsync(p.Id, ct)) throw new AccessDeniedException($"You cannot change {p.Name}: only its owner, an editor of its project or an administrator can.");
        Load(d, p);
        d.Title = $"Change {p.Name}";
        var design = d.Design!;
        foreach (var phrase in d.Intent.AddWords)
        {
            var words = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var attr = words.Last(); var qualifier = words.Length > 1 ? words[^2] : null;
            var done = false;
            // 1. A column of the source that is not loaded yet.
            var srcCol = design.Columns.FirstOrDefault(c => !c.Include && GuidedLexicon.AttributeCandidates(attr, [c.SourceName]).Count > 0);
            if (srcCol is not null && (qualifier is null || GuidedPlanner.Stem(design.Source.ObjectPath).Contains(qualifier, StringComparison.OrdinalIgnoreCase)))
            {
                srcCol.Include = true; done = true;
                d.PlanNotes.Add($"{srcCol.SourceName} of {GuidedPlanner.Stem(design.Source.ObjectPath)} is now loaded.");
                AddToTotals(design, srcCol.TargetName, d);
            }
            // 2. A column of a table the pipeline already looks up.
            foreach (var st in design.Steps.Where(s => !done && s.Enabled && s.Kind == StepKind.Lookup && s.Other is not null))
            {
                if (qualifier is not null && !GuidedPlanner.Stem(st.Other!.ObjectPath).Contains(qualifier.TrimEnd('s'), StringComparison.OrdinalIgnoreCase)) continue;
                var cand = GuidedLexicon.AttributeCandidates(attr, st.Other!.Columns.Select(c => c.Name)).FirstOrDefault(c => st.BringColumns.All(b => !b.Name.Equals(c, StringComparison.OrdinalIgnoreCase)));
                var already = GuidedLexicon.AttributeCandidates(attr, st.BringColumns.Select(b => b.Name)).FirstOrDefault();
                if (already is not null) { AddToTotals(design, st.BringColumns.First(b => b.Name == already).OutputName, d); done = true; d.PlanNotes.Add($"{already} is already brought from {GuidedPlanner.Stem(st.Other.ObjectPath)}; it is now also used to split the totals."); break; }
                if (cand is null) continue;
                var fc = st.Other.Columns.First(c => c.Name == cand);
                var used = GuidedPlanner.CurrentColumns(design);
                var alias = used.Contains(fc.Name) ? $"{GuidedPlanner.Stem(st.Other.ObjectPath)}_{fc.Name}" : null;
                st.BringColumns.Add(new ForeignColumn(fc.Name, fc.Type, alias));
                done = true;
                d.PlanNotes.Add($"{fc.Name} is added from {GuidedPlanner.Stem(st.Other.ObjectPath)} (the pipeline already looks it up on {string.Join(", ", st.Keys.Select(k => $"{k.Left} → {k.Right}"))}).");
                AddToTotals(design, alias ?? fc.Name, d);
            }
            // 3. Another table, joined only on measured evidence.
            if (!done && qualifier is not null)
            {
                var catalog = (await CatalogAsync(ct)).Where(e => e.Kind != "error" && GuidedPlanner.Stem(e.Source.Name).Contains(qualifier.TrimEnd('s'), StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var e in catalog)
                {
                    var cols = await pipelines.SuggestColumnsAsync(e.Source.ConnectionId, e.Source.ObjectPath, ct);
                    var cand = GuidedLexicon.AttributeCandidates(attr, cols.Select(c => c.Mapping.SourceName)).FirstOrDefault();
                    if (cand is null) continue;
                    var shape = await autoload.AnalyzeShapeAsync([(design.Source.ConnectionId, design.Source.ObjectPath), (e.Source.ConnectionId, e.Source.ObjectPath)], ct);
                    var model = await models.GetAsync(shape.ModelId, ct);
                    var srcEntity = model.Entities.FirstOrDefault(x => x.ObjectPath.Equals(design.Source.ObjectPath, StringComparison.OrdinalIgnoreCase));
                    var rel = model.Relationships.Where(r => r.FromEntityId == srcEntity?.Id).OrderByDescending(r => r.Evidence?.Coverage ?? 0).FirstOrDefault();
                    if (rel is null) { d.Warnings.Add($"{cand} is in {e.Source.Name}, but no relationship between {GuidedPlanner.Stem(design.Source.ObjectPath)} and {e.Source.Name} could be measured."); continue; }
                    var (verdict, reasons) = Modeling.RelationshipSafety.Assess(rel, model.Relationships);
                    var flow = PipelineAppService.AnalyzeFlow(design);
                    var outName = design.Columns.FirstOrDefault(c => c.SourceName.Equals(rel.FromColumn, StringComparison.OrdinalIgnoreCase))?.TargetName ?? rel.FromColumn;
                    var other = await pipelines.DescribeOtherAsync(e.Source.ConnectionId, e.Source.ObjectPath, ct);
                    var fc = other.Columns.First(c => c.Name.Equals(cand, StringComparison.OrdinalIgnoreCase));
                    var aggIndex = design.Steps.FindIndex(s => s.Enabled && s.Kind == StepKind.Aggregate);
                    var step = new StepDefinition { Kind = StepKind.Lookup, Name = $"Add {GuidedPlanner.Stem(e.Source.Name)}", JoinType = JoinType.Left, Other = other, Keys = [new KeyPair(outName, rel.ToColumn)], BringColumns = [new ForeignColumn(fc.Name, fc.Type)] };
                    if (aggIndex >= 0) design.Steps.Insert(aggIndex, step); else design.Steps.Add(step);
                    d.ModelId = model.Id;
                    d.Relationships = [new GuidedRelationship { Id = rel.Id, FromObject = design.Source.ObjectPath, FromColumn = rel.FromColumn, ToObject = e.Source.ObjectPath, ToColumn = rel.ToColumn, Coverage = rel.Evidence?.Coverage, Orphans = rel.Evidence?.Orphans, ToUnique = rel.Evidence?.ToUnique ?? false, Status = rel.Status.ToString(), Verdict = verdict.ToString(), Reasons = reasons }];
                    d.PlanNotes.Add($"{fc.Name} comes from {e.Source.Name}, joined on {rel.FromColumn} → {rel.ToColumn} ({verdict}: {reasons[0]})");
                    if (verdict != Modeling.RelationshipVerdict.Strong) d.Warnings.Add($"The join to {e.Source.Name} is {verdict.ToString().ToLowerInvariant()}: check the reasons before approving.");
                    AddToTotals(design, fc.Name, d);
                    done = true;
                    break;
                }
            }
            if (!done) d.Warnings.Add($"No column for \"{phrase}\" was found in {p.Name}'s tables or a related table. Nothing was changed for it.");
        }
        d.Warnings.AddRange(PipelineCompiler.Validate(design).Select(e => "Check: " + e));
        d.Impact = await ImpactAsync(d, ct);
        d.Decisions.Add($"Proposed change to {p.Name}: {(d.PlanNotes.Count == 0 ? "nothing found" : string.Join(" ", d.PlanNotes))}");
        await drafts.SaveAsync(d, ct);
        await audit.WriteAsync(user.UserName, "guided.maintain", d.Id.ToString(), $"{p.Name}: {d.Request}", true, ct);
        return d;
    }

    static void AddToTotals(PipelineDefinition design, string column, GuidedDraft d)
    {
        var agg = design.Steps.LastOrDefault(s => s.Enabled && s.Kind == StepKind.Aggregate);
        if (agg is null || agg.Columns.Contains(column, StringComparer.OrdinalIgnoreCase)) return;
        agg.Columns.Add(column);
        d.PlanNotes.Add($"The totals are now split by {column} as well.");
    }

    async Task<PipelineDefinition?> MatchPipelineAsync(Guid projectId, string? words, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(words)) return null;
        var tokens = Regex.Split(words.ToLowerInvariant(), @"[^a-z0-9]+").Where(t => t.Length > 2).Select(t => t.TrimEnd('s')).ToList();
        var list = (await pipelines.ListAsync(ct)).Where(p => p.Pipeline.ProjectId == projectId).Select(p => p.Pipeline).ToList();
        var scored = list.Select(p => (p, Score: tokens.Count(t => p.Name.Contains(t, StringComparison.OrdinalIgnoreCase) || p.Target.Table.Contains(t, StringComparison.OrdinalIgnoreCase)))).Where(x => x.Score > 0).OrderByDescending(x => x.Score).ToList();
        if (scored.Count == 0) return null;
        if (scored.Count > 1 && scored[0].Score == scored[1].Score) return null;
        return scored[0].p;
    }

    /// <summary>What a change to an existing pipeline affects: its table's columns, pipelines that read its table, scenarios that run it.</summary>
    async Task<List<string>> ImpactAsync(GuidedDraft d, CancellationToken ct)
    {
        var list = new List<string>();
        if (d.EditingPipelineId is not { } pid || d.Design is null) return list;
        var current = await pipelines.GetAsync(pid, ct);
        var before = PipelineAppService.AnalyzeFlow(current); var after = PipelineAppService.AnalyzeFlow(d.Design);
        if (before.Ok && after.Ok)
        {
            var added = after.Final.Select(c => c.Name).Except(before.Final.Select(c => c.Name), StringComparer.OrdinalIgnoreCase).ToList();
            var removed = before.Final.Select(c => c.Name).Except(after.Final.Select(c => c.Name), StringComparer.OrdinalIgnoreCase).ToList();
            if (added.Count > 0) list.Add($"{d.Design.Target.Table} gains {string.Join(", ", added)}{(d.Design.Target.WriteMode == WriteMode.Replace ? " (the table is rebuilt on the next run)" : " (the column is added to the existing table on the next run)")}.");
            if (removed.Count > 0) list.Add($"{d.Design.Target.Table} loses {string.Join(", ", removed)}: reports using them will break.");
            if (d.Design.Steps.LastOrDefault(s => s.Enabled && s.Kind == StepKind.Aggregate) is { } ag && current.Steps.LastOrDefault(s => s.Enabled && s.Kind == StepKind.Aggregate) is { } ag0 && !ag.Columns.SequenceEqual(ag0.Columns))
                list.Add($"The totals change grain: one row per {string.Join(" and ", ag.Columns)} instead of per {string.Join(" and ", ag0.Columns)}, so there will be more rows.");
        }
        var all = (await pipelines.ListAsync(ct)).Select(x => x.Pipeline).ToList();
        var (_, notes) = ScenarioAppService.Order(all);
        var readers = all.Where(x => x.Id != pid && (x.Source.ObjectPath.Contains(current.Target.Table, StringComparison.OrdinalIgnoreCase) || x.Steps.Any(s => s.Other?.ObjectPath.Contains(current.Target.Table, StringComparison.OrdinalIgnoreCase) == true))).ToList();
        foreach (var r in readers) list.Add($"{r.Name} reads {current.Target.Table} and will see the change after its next run.");
        foreach (var sc in (await scenarioRepo.ListAsync(ct)).Where(s => s.Steps.Any(x => x.PipelineId == pid))) list.Add($"Scenario {sc.Name} runs this pipeline (step {sc.Steps.FindIndex(x => x.PipelineId == pid) + 1}).");
        if (current.DeployedVersion is { } dv) list.Add($"Production keeps running version {dv} until the new version is deployed.");
        return list;
    }

    /// <summary>The draft's change against the pipeline's deployed (or current) version, on the same source rows.</summary>
    public async Task<DesignComparison> CompareAsync(Guid id, CancellationToken ct = default)
    {
        var d = await GetAsync(id, ct);
        if (d.EditingPipelineId is not { } pid || d.Design is null) throw new ValidationException("Only a change to an existing pipeline can be compared.");
        var before = await pipelines.GetAsync(pid, ct);
        return await pipelines.CompareAsync(before, Clone(d.Design), 500, ct);
    }

    public async Task<IReadOnlyList<PipelineVersion>> VersionsAsync(Guid id, CancellationToken ct = default)
    {
        var d = await GetAsync(id, ct);
        if (d.PipelineId is not { } pid) return [];
        return await pipelines.VersionsAsync(pid, ct);
    }

    /// <summary>Deploys the previous deployed version again (the existing rollback), with its audit and approvals.</summary>
    public async Task<GuidedDraft> RollbackAsync(Guid id, CancellationToken ct = default)
    {
        var d = await GetAsync(id, ct);
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (d.PipelineId is not { } pid) throw new ValidationException("Nothing was created yet.");
        if (!await pipelines.CanEditAsync(pid, ct)) throw new AccessDeniedException("Only the pipeline's owner, an editor of its project or an administrator can change its deployed version.");
        var dep = await deployments.RollbackAsync(pid, ct);
        d.Decisions.Add($"Rolled back to version {dep.Version} by {user.DisplayName}.");
        return await SaveAsync(d, user, ct, bump: false);
    }

    /// <summary>Saves an earlier version's design as the newest version (nothing is deleted); deployment as usual.</summary>
    public async Task<GuidedDraft> RestoreAsync(Guid id, int version, CancellationToken ct = default)
    {
        var d = await GetAsync(id, ct);
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (d.PipelineId is not { } pid) throw new ValidationException("Nothing was created yet.");
        if (!await pipelines.CanEditAsync(pid, ct)) throw new AccessDeniedException("Only the pipeline's owner, an editor of its project or an administrator can change its deployed version.");
        var o = await advisor.RestoreAsync(pid, version, ct);
        d.Decisions.Add(o.Message);
        return await SaveAsync(d, user, ct, bump: false);
    }

    // ---- Monitor ---------------------------------------------------------------------------------------------------

    public async Task<(GuidedDraft Draft, RunNowResult Run)> RunAsync(Guid id, CancellationToken ct = default)
    {
        var d = await GetAsync(id, ct);
        if (d.PipelineId is null) throw new ValidationException("Build the pipeline first.");
        if (d.ScenarioId is not null) throw new ValidationException("This task runs as a scenario; use Run all.");
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var r = await runs.RunNowAsync(d.PipelineId.Value, ct);
        d.LastRunId = r.Run.Id;
        d.Stage = GuidedStage.Monitor;
        d.Decisions.Add($"Run started by {user.DisplayName}.");
        await audit.WriteAsync(user.UserName, "guided.run", d.Id.ToString(), $"run {r.Run.Id}", true, ct);
        return (await SaveAsync(d, user, ct, bump: false), r);
    }

    /// <summary>Runs every pipeline of a warehouse task through its scenario: dependency order, independent pipelines together.</summary>
    public async Task<(GuidedDraft Draft, Scenario Scenario)> RunAllAsync(Guid id, CancellationToken ct = default)
    {
        var d = await GetAsync(id, ct);
        if (d.ScenarioId is not { } sid) throw new ValidationException("This task has no scenario.");
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var sc = await scenarios.RunNowAsync(sid, ct);
        d.LastRunId = sc.ActiveRunId;
        d.Decisions.Add($"All pipelines started by {user.DisplayName} (scenario {sc.Name}).");
        await audit.WriteAsync(user.UserName, "guided.run", d.Id.ToString(), $"scenario {sc.Id}", true, ct);
        return (await SaveAsync(d, user, ct, bump: false), sc);
    }

    public async Task<GuidedStatus> StatusAsync(Guid id, CancellationToken ct = default)
    {
        var d = await GetAsync(id, ct);
        if (d.PipelineId is null) return new GuidedStatus(null, null, null, null, null, null, [], false);
        PipelineDefinition? p = null;
        try { p = await pipelines.GetAsync(d.PipelineId.Value, ct); } catch (NotFoundException) { }
        // One paged query for this pipeline only (the store filters and pages in the database); never the whole run history.
        var history = await runStore.QueryAsync(new RunQuery { PipelineId = d.PipelineId, Take = 50 }, ct);
        var last = history.OrderByDescending(r => r.QueuedAt).FirstOrDefault();
        var lastOk = history.Where(r => r.Status == RunStatus.Succeeded).OrderByDescending(r => r.EndedAt ?? r.QueuedAt).FirstOrDefault();
        var sched = (await scheduleRepo.ListAsync(ct)).FirstOrDefault(s => s.PipelineId == d.PipelineId);
        string? destName = null;
        if (p is not null && p.Target.ConnectionId != Guid.Empty) { try { destName = (await connections.GetAsync(p.Target.ConnectionId, ct)).Name; } catch (AppException) { } }
        string? explanation = null; IReadOnlyList<RunFix> fixList = [];
        var items = new List<GuidedItemStatus>();
        foreach (var item in d.Plan.Where(i => i.PipelineId is not null))
        {
            PipelineDefinition? ip = null;
            try { ip = await pipelines.GetAsync(item.PipelineId!.Value, ct); } catch (NotFoundException) { }
            var ir = (await runStore.QueryAsync(new RunQuery { PipelineId = item.PipelineId, Take = 1 }, ct)).FirstOrDefault();
            items.Add(new GuidedItemStatus(item, ip, ir, ip?.PendingDeploy is not null));
        }
        var failed = last is { Status: RunStatus.Failed } ? last : items.Select(i => i.LastRun).FirstOrDefault(r => r is { Status: RunStatus.Failed });
        if (failed is not null)
        {
            try { explanation = RunExplainer.ToText(await fixes.ExplainAsync(failed.Id, ct)); } catch (AppException) { }
            try { fixList = await fixes.SuggestAsync(failed.Id, ct); } catch (AppException) { }
        }
        Scenario? sc = d.ScenarioId is { } sid ? await scenarioRepo.GetAsync(sid, ct) : null;
        NotificationCheck? nc = null;
        try { nc = await notifications.CheckAsync(d.PipelineId.Value, ct); } catch (AppException) { }
        return new GuidedStatus(p, last, lastOk?.EndedAt, sched, destName, explanation, fixList, p?.PendingDeploy is not null) { Items = items, Scenario = sc, Notifications = nc };
    }

    /// <summary>Applies one of the suggested fixes to the saved pipeline (a new version) and records it in the draft.</summary>
    public async Task<(GuidedDraft Draft, FixOutcome Outcome)> ApplyFixAsync(Guid id, string fixId, CancellationToken ct = default)
    {
        var d = await GetAsync(id, ct);
        var st = await StatusAsync(id, ct);
        var runId = st.LastRun is { Status: RunStatus.Failed } lr ? lr.Id : st.Items.Select(i => i.LastRun).FirstOrDefault(r => r is { Status: RunStatus.Failed })?.Id ?? d.LastRunId;
        if (runId is null) throw new ValidationException("Nothing has run yet.");
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var o = await fixes.ApplyAsync(runId.Value, fixId, ct);
        if (o.RunId is { } rid) d.LastRunId = rid;
        d.Decisions.Add($"Fix applied: {o.Message}");
        return (await SaveAsync(d, user, ct, bump: false), o);
    }

    /// <summary>
    /// Recommendations backed by measured facts or real runs only: duplicates found by profiling, undecided relationships with
    /// their coverage, a full nightly reload that has a last-changed column, a destination that has not been refreshed.
    /// </summary>
    public async Task<IReadOnlyList<GuidedTip>> TipsAsync(Guid id, CancellationToken ct = default)
    {
        var d = await GetAsync(id, ct);
        var tips = new List<GuidedTip>();
        foreach (var f in d.Findings.Where(f => f.DuplicatePct > 0))
            tips.Add(new($"{GuidedPlanner.Stem(f.Object)} has duplicate records.", $"{f.DuplicatePct:0.#}% of the {f.Rows:N0} profiled rows are exact duplicates.", "duplicates"));
        foreach (var f in d.Findings.Where(f => f.Key is null && f.DuplicatePct == 0 && d.Relationships.Any(r => GuidedPlanner.Same(r.ToObject, new GuidedSource { ObjectPath = f.Object }))))
            tips.Add(new($"{GuidedPlanner.Stem(f.Object)} has no unique key.", "No column was unique and complete in the profile, so lookups keep the first row of each value.", "key"));
        foreach (var r in d.Relationships.Where(r => r.Status == "Proposed"))
            tips.Add(new($"{GuidedPlanner.Stem(r.FromObject)} and {GuidedPlanner.Stem(r.ToObject)} may be related.", $"{r.FromColumn} → {r.ToColumn}: {(r.Coverage is { } c ? $"{c:P0} of values matched" : "not measured")}; {r.Verdict.ToLowerInvariant()} evidence.", "relationship"));
        foreach (var pid in CreatedPipelines(d))
        {
            PipelineDefinition p;
            try { p = await pipelines.GetAsync(pid, ct); } catch (NotFoundException) { continue; }
            var hist = await runStore.QueryAsync(new RunQuery { PipelineId = pid, Take = 20 }, ct);
            var ok = hist.Where(r => r.Status == RunStatus.Succeeded).OrderByDescending(r => r.EndedAt).ToList();
            if (p.LoadMode == LoadMode.Full && p.Target.WriteMode == WriteMode.Upsert && ok.Count >= 2)
            {
                var flow = PipelineAppService.AnalyzeFlow(p);
                var wm = p.Columns.FirstOrDefault(c => c.Include && Regex.IsMatch(c.SourceName, "(modif|updat|chang)", RegexOptions.IgnoreCase) && c.TargetType.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset);
                var unchanged = ok.Take(2).All(r => r.RowsUpdated == 0 && r.RowsInserted == 0);
                if (wm is not null) tips.Add(new($"{p.Name} could process only changed records.", $"It reads all {ok[0].RowsRead:N0} rows every run; {wm.SourceName} records when a row changed{(unchanged ? ", and the last two runs changed nothing" : "")}.", "incremental"));
            }
            var sched = (await scheduleRepo.ListAsync(ct)).FirstOrDefault(s => s.PipelineId == pid && s.Enabled);
            var expected = sched is null ? (TimeSpan?)null : Domain.Scheduling.Cron.TryParse(sched.Cron, out var cron, out _) ? IntervalOf(cron!) : null;
            if (expected is { } every && (ok.FirstOrDefault()?.EndedAt is not { } lastOk || DateTimeOffset.UtcNow - lastOk > every * 2) && hist.Count > 0)
                tips.Add(new($"{p.Target.Table} has not been refreshed recently.", ok.Count == 0 ? $"No run of {p.Name} has succeeded yet; the last one ended {hist[0].Status}." : $"Last success {ok[0].EndedAt:yyyy-MM-dd HH:mm} UTC; it should refresh every {every.TotalHours:0.#} h.", "stale"));
        }
        return tips;
    }

    static TimeSpan? IntervalOf(Domain.Scheduling.Cron cron)
    {
        var next = cron.NextN(DateTimeOffset.UtcNow, TimeZoneInfo.Utc, 2);
        return next.Count == 2 ? next[1] - next[0] : null;
    }

    // ---- lifecycle -------------------------------------------------------------------------------------------------

    public async Task<GuidedDraft> DiscardAsync(Guid id, int version, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        d.Discarded = true;
        await audit.WriteAsync(user.UserName, "guided.discard", d.Id.ToString(), d.Title, true, ct);
        return await SaveAsync(d, user, ct);
    }

    public async Task<GuidedDraft> RenameAsync(Guid id, int version, string title, CancellationToken ct = default)
    {
        var (d, user) = await EditableAsync(id, version, ct);
        d.Title = Text.Clean(title);
        if (d.Title.Length == 0) throw new ValidationException("Give the task a name.");
        if (d.Design is not null && d.PipelineId is null) d.Design.Name = d.Title;
        foreach (var i in d.Plan.Where(i => i.PipelineId is null)) i.Design.Name = $"{d.Title} · {i.Name}";
        return await SaveAsync(d, user, ct);
    }

    /// <summary>The one thing to do next, from the real state of the draft. Never a hint about something that already happened.</summary>
    public static string NextAction(GuidedDraft d)
    {
        var hasPlan = d.Design is not null || d.Plan.Count > 0;
        var open = d.Clarifications.FirstOrDefault(q => q.Answer is null);
        if (d.EditingPipelineId is not null)
            return d.SavedVersion is not null ? "Watch the next run; roll back if the new version misbehaves."
                : open is not null ? "Answer: " + open.Text
                : !d.PlanApproved ? "Review the change, preview and compare it, then approve it."
                : !d.DestinationConfirmed ? "Confirm the destination table."
                : "Save it as a new version.";
        return d.PipelineId is not null ? (d.LastRunId is null ? (d.ScenarioId is not null ? "Run all pipelines now to load the first data." : "Run it now to load the first data.") : "Watch the run; open the pipeline for more.")
            : d.Sources.Count == 0 ? "Choose the file or table to start from."
            : !d.Understood ? "Understand the data: profile it and find relationships."
            : d.Relationships.Any(r => r.Status == "Proposed") && !hasPlan ? "Decide the relationships that need a person."
            : open is not null && open.Kind != "write" ? "Answer: " + open.Text
            : !hasPlan ? "Prepare: build the proposed steps."
            : !d.PlanApproved ? "Review the plan, preview the output and approve it."
            : Designs(d).Any(x => x.Design.Target.ConnectionId == Guid.Empty || string.IsNullOrWhiteSpace(x.Design.Target.Table)) ? "Choose where the result is saved."
            : open is not null ? "Answer: " + open.Text
            : !d.DestinationConfirmed ? "Confirm the destination table."
            : !d.ScheduleConfirmed ? "Decide how often it refreshes."
            : d.Plan.Count > 0 ? "Create the pipelines and their scenario." : "Create the pipeline.";
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------

    /// <summary>Every design of the task: the single pipeline, or each plan item.</summary>
    public static IEnumerable<(string Name, PipelineDefinition Design)> Designs(GuidedDraft d) =>
        d.Plan.Count > 0 ? d.Plan.Select(i => (i.Name, i.Design)) : d.Design is null ? [] : [(d.Title, d.Design)];

    static IEnumerable<Guid> CreatedPipelines(GuidedDraft d) =>
        d.Plan.Count > 0 ? d.Plan.Where(i => i.PipelineId is not null).Select(i => i.PipelineId!.Value) : d.PipelineId is { } p ? [p] : [];

    static void ResetPlan(GuidedDraft d)
    {
        if (d.EditingPipelineId is not null) { d.PlanApproved = d.DestinationConfirmed = false; return; }
        d.Design = null; d.Plan.Clear(); d.PlanApproved = d.DestinationConfirmed = false;
    }

    async Task<(GuidedDraft, AppUser)> EditableAsync(Guid id, int version, CancellationToken ct)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var d = await drafts.GetAsync(id, ct) ?? throw new NotFoundException("This guided task no longer exists.");
        await projects.RequireEditAsync(d.ProjectId, ct);
        if (d.Discarded) throw new ValidationException("This task was discarded.");
        if (d.Version != version) throw new ConcurrencyException($"{d.UpdatedBy} changed this task {Ago(d.UpdatedAt)}. Reload to see their version before deciding again.");
        if (d.EditingPipelineId is { } pid && !await pipelines.CanEditAsync(pid, ct)) throw new AccessDeniedException("You cannot change this pipeline: only its owner, an editor of its project or an administrator can.");
        return (d, user);
    }

    async Task<GuidedDraft> SaveAsync(GuidedDraft d, AppUser user, CancellationToken ct, bool bump = true)
    {
        if (bump) d.Version++;
        d.UpdatedAt = DateTimeOffset.UtcNow;
        d.UpdatedBy = user.UserName;
        d.Questions = d.Questions.Distinct().ToList();
        await drafts.SaveAsync(d, ct);
        return d;
    }

    static void Requestion(GuidedDraft d, int destinationCount)
    {
        d.Questions.RemoveAll(q => !q.StartsWith("AI: "));
        var matched = GuidedInterpreter.MatchSources(d.Intent, d.Sources).Select(m => m.Word).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unmatched = d.Intent.TableWords.Where(w => !matched.Contains(w) && !d.Intent.ByWords.Contains(w)).Take(3).ToList();
        if (d.Sources.Count == 0) d.Questions.Add(unmatched.Count > 0 ? $"Which file or table holds the {string.Join(" / ", unmatched)} data? Tick it below." : "Which file or table should this start from?");
        else if (d.Intent.Join && d.Sources.Count < 2) d.Questions.Add(unmatched.Count > 0 ? $"Which file or table holds the {string.Join(" / ", unmatched)} data? Tick it below to combine it." : "Which second table should it be combined with?");
        if (RememberedDestination(d) is null && !Designs(d).Any(x => x.Design.Target.ConnectionId != Guid.Empty))
            d.Questions.Add(destinationCount == 0 ? "No destination connection exists yet. Add one under Data → Connections." : "Where should the result be saved?");
        if (d.Intent.Aggregate && d.Intent.MeasureWords.Count == 0 && d.Intent.MeasureColumns.Count == 0 && d.Design is null && d.Plan.Count == 0) d.Questions.Add("Which amount should be totalled?");
    }

    static Guid? RememberedDestination(GuidedDraft d) =>
        d.PlanNotes.FirstOrDefault(n => n.StartsWith("destination:")) is { } n && Guid.TryParse(n["destination:".Length..], out var g) ? g : null;
    static string? RememberedSchema(GuidedDraft d) => d.PlanNotes.FirstOrDefault(n => n.StartsWith("schema:"))?["schema:".Length..];

    static string Key(GuidedSource s) => $"{s.ConnectionId:N}|{s.ObjectPath}";
    static string Ago(DateTimeOffset t) { var s = DateTimeOffset.UtcNow - t; return s.TotalMinutes < 1 ? "just now" : s.TotalHours < 1 ? $"{(int)s.TotalMinutes} min ago" : s.TotalDays < 1 ? $"{(int)s.TotalHours} h ago" : $"{(int)s.TotalDays} d ago"; }
    static PipelineDefinition Clone(PipelineDefinition d) => System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(System.Text.Json.JsonSerializer.Serialize(d))!;

    public static string MakeTitle(GuidedIntent i, string request)
    {
        var what = i.MeasureWords.FirstOrDefault() is { } m ? Cap(m) : i.TableWords.FirstOrDefault() is { } w ? Cap(w) : "Data";
        var period = i.Period is { } p ? Cap(p) + "ly " : "";
        if (period == "Dayly ") period = "Daily ";
        var t = i.Warehouse ? $"{period}{what} warehouse" : i.Aggregate ? $"{period}{what}" : i.Join ? $"{what} combined" : i.Clean || i.Dedupe ? $"Clean {what}" : $"{what} load";
        return t.Length > 60 ? t[..60] : t;
    }
    static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
