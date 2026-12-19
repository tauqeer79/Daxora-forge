using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Connections;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using DataEngineering.Domain.Ai;
using DataEngineering.Modeling;
using DataEngineering.Profiling;

namespace DataEngineering.Application.Modeling;

public sealed class ProfilingAppService(
    DataEngineering.Application.Platform.ProjectService profileProjects,
    IProfileStore profiles,
    IConnectionRepository connectionStore,
    ConnectionAppService connections,
    IConnectorRegistry registry,
    AccessGuard guard,
    AuditWriter audit)
{
    internal async Task<List<CompositeLink>> MeasureDeclaredAsync(IReadOnlyList<ObjectProfile> selected, CancellationToken ct)
    {
        var results = new List<CompositeLink>();
        foreach (var group in selected.GroupBy(p => p.ConnectionId))
        {
            var paths = group.Select(p => p.ObjectPath).ToHashSet(StringComparer.Ordinal);
            var candidates = group.SelectMany(p => (p.DeclaredSchema?.ForeignKeys ?? []).Where(f => !f.Disabled && !f.Untrusted
                && f.Columns.Count > 0 && paths.Contains(f.TargetPath)).Select(f => (p.ObjectPath, Key: f))).ToList();
            if (candidates.Count == 0) continue;
            var connection = await connectionStore.GetAsync(group.Key, ct);
            if (connection is null || connection.IsDisabled || !connection.CanRead
                || registry.Get(connection.ConnectorKey) is not ICompositeEvidenceSource source) continue;
            var context = connections.BuildContext(connection, TimeSpan.FromMinutes(5));
            foreach (var candidate in candidates)
                if (await source.MeasureAsync(context, candidate.ObjectPath, candidate.Key, ct) is { } evidence) results.Add(evidence);
        }
        return results;
    }

    internal async Task<List<CompositeLink>> MeasureInferredAsync(IReadOnlyList<ProfiledObject> objects,List<string> concerns,CancellationToken ct,CandidateProgress? progress=null)
    {
        var results=new List<CompositeLink>();
        const int budget=24;
        foreach(var group in objects.GroupBy(o=>o.Profile.ConnectionId))
        {
            var connection=await connectionStore.GetAsync(group.Key,ct);
            if(connection is null || connection.IsDisabled || !connection.CanRead || registry.Get(connection.ConnectorKey) is not ICompositeEvidenceSource source) continue;
            const int candidateAlgorithmVersion = 4;
            var state = progress?.Saved.GetValueOrDefault(group.Key);
            if (state?.AlgorithmVersion != candidateAlgorithmVersion) state = null;
            var checkedCount = state?.Checked ?? 0;
            var findings = state?.Findings.ToList() ?? [];
            var candidates = CompositeRelationships.CatalogCandidates(group.OrderBy(o=>o.Name,StringComparer.Ordinal).ToList()).Skip(checkedCount);
            var context = connections.BuildContext(connection,TimeSpan.FromSeconds(30));
            foreach (var batch in candidates.Chunk(budget))
            {
                if (progress is null && checkedCount >= budget)
                {
                    concerns.Add($"The interactive query budget of {budget} inferred tuples was reached for {connection.Name}. Build a background model to verify the remaining candidates.");
                    break;
                }
                foreach (var candidate in batch)
                {
                    ct.ThrowIfCancellationRequested();
                    var measured = await source.VerifyCandidateAsync(context,candidate.Source,candidate.Target,candidate.Members,ct);
                    if (measured is { DistinctTuples: >=3 } && measured.MatchedTuples >= measured.DistinctTuples * RelationshipEvidence.AcceptCoverage)
                        findings.Add(measured);
                }
                checkedCount += batch.Length;
                if (progress is not null) await progress.Save(group.Key,new(checkedCount,findings.ToList()) { AlgorithmVersion=candidateAlgorithmVersion },ct);
            }
            results.AddRange(findings);
        }
        return results;
    }

    public static readonly long?[] SampleSizes = [10_000, 100_000, 1_000_000, null];

    public async Task<IReadOnlyList<ObjectProfile>> ListAsync(CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await profileProjects.ScopeAsync(ct);
        var sources = (await connectionStore.ListAsync(ct)).ToDictionary(c => c.Id);
        return (await profiles.ListAsync(ct)).Where(p => sources.TryGetValue(p.ConnectionId, out var c)
            ? scope.CanOpen(c.ProjectId) : p.ProfiledBy == user.UserName || user.Role == AppRole.Administrator)
            .OrderByDescending(p => p.ProfiledAt).ToList();
    }

    public async Task<ObjectProfile> GetAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var profile = await profiles.GetAsync(id, ct) ?? throw new NotFoundException("The profile no longer exists.");
        var source = await connectionStore.GetAsync(profile.ConnectionId, ct);
        if (source is null ? profile.ProfiledBy != user.UserName && user.Role != AppRole.Administrator
            : !(await profileProjects.ScopeAsync(ct)).CanOpen(source.ProjectId))
            throw new NotFoundException("The profile no longer exists or is outside your projects.");
        return profile;
    }

    /// <summary>Reads each object through its connector (bounded by maxRows) and stores statistics plus key value sets.</summary>
    public async Task<IReadOnlyList<ObjectProfile>> ProfileAsync(Guid connectionId, IReadOnlyList<string> objectPaths, long? maxRows, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (objectPaths.Count == 0) throw new ValidationException("Choose at least one object to profile.");
        if (objectPaths.Count > 50) throw new ValidationException("Profile at most 50 objects at a time.");
        var c = await connectionStore.GetAsync(connectionId, ct) ?? throw new NotFoundException("The connection no longer exists.");
        if (!(await profileProjects.ScopeAsync(ct)).CanOpen(c.ProjectId))
            throw new NotFoundException("The connection no longer exists or is outside your projects.");
        if (c.IsDisabled || !c.CanRead) throw new ValidationException($"'{c.Name}' is disabled or not a source.");
        if (!registry.TryGet(c.ConnectorKey, out var connector) || connector is not ISourceConnector source)
            throw new ValidationException($"The {c.ConnectorKey} connector cannot read data yet.");

        var result = new List<ObjectProfile>();
        foreach (var path in objectPaths)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(15));
            try
            {
                var ctx = connections.BuildContext(c, TimeSpan.FromMinutes(15));
                string? catalogNote=null;
                DeclaredSchema? declared=null;
                try { declared = connector is IDeclaredSchemaSource metadata
                    ? await metadata.ReadDeclaredSchemaAsync(ctx, path, cts.Token) : null; }
                catch (System.Data.Common.DbException ex) when (!cts.IsCancellationRequested)
                { catalogNote=$"Catalog metadata unavailable ({ex.GetType().Name}, {ex.ErrorCode}). Relationship declarations require independent verification."; }
                await using var reader = await source.OpenReaderAsync(ctx, path, new ReadOptions(maxRows), cts.Token);
                var (profile, sets) = await ProfileEngine.ProfileAsync(reader, maxRows, cts.Token);
                profile.DeclaredSchema = declared;
                profile.CatalogNote = catalogNote;
                profile.ConnectionId = c.Id;
                profile.ConnectionName = c.Name;
                profile.ConnectorKey = c.ConnectorKey;
                profile.ObjectPath = path;
                profile.ProfiledBy = user.UserName;
                await profiles.SaveAsync(profile, sets, ct);
                result.Add(profile);
                await audit.WriteAsync(user.UserName, "profile.run", $"{c.Name} · {path}",
                    $"{profile.RowsScanned:N0} rows{(profile.IsComplete ? " (complete)" : " (sample)")}, {profile.Columns.Count} columns, {profile.Seconds:N1} s", ct: ct);
            }
            catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested)
            {
                await audit.WriteAsync(user.UserName, "profile.run", $"{c.Name} · {path}", ex.Message, false, ct);
                throw new ValidationException($"Profiling {path} failed: {ex.Message}");
            }
        }
        return result;
    }
}

public sealed record DecisionResult(bool Accepted, string Message);

public sealed record ObjectRef(Guid ConnectionId, string ConnectionName, string Path);

/// <summary>One pipeline a model would generate, before it is saved: the entity it loads, the design, and whether it is that entity's aggregate.</summary>
public sealed record PreparationChoice(Guid EntityId,string Source,string Action,long Affected,long Checked,bool Approved,bool Safe,bool Declined=false);
public sealed record GeneratedDesign(ModelEntity Entity, PipelineDefinition Design, bool Aggregate)
{
    public List<string> EditableText {get;init;}=[];
    public SummaryAdvice? Advice { get; init; }
    public List<PreparationChoice> Choices {get;init;}=[];
}

public sealed record WarehouseMappingReview(string Source, string Target, string Type, bool Key, bool Trim);
public sealed record WarehouseLoadReview(string Source, string Schema, string Table, string Role, string Grain,
    string LoadMode, string WriteMode, string? Watermark, IReadOnlyList<WarehouseMappingReview> Columns,
    IReadOnlyList<string> Transformations, IReadOnlyList<string> Checks, IReadOnlyList<WarehouseProfileFinding> Findings,
    IReadOnlyList<WarehouseRelationship> Relationships)
{
    public WarehouseOperationalAdvice? OperationalAdvice { get; init; }
}
public sealed record WarehouseWorkflowReview(int ContractVersion, Guid ModelId, DateTimeOffset Revision, string? Model,
    string Style, IReadOnlyList<WarehouseLoadReview> Loads, IReadOnlyList<string> Dependencies, IReadOnlyList<string> QualityConcerns)
{
    public List<PreparationChoice> Choices {get;init;}=[];
    public Dictionary<Guid,List<string>> EditableText {get;init;}=[];
    public Dictionary<Guid,List<GuidedClean>> Cleaning {get;init;}=[];
    public Dictionary<Guid,WarehouseGraphBinding> GraphBindings {get;init;}=[];
    public Dictionary<Guid,string[]> BranchOutputs {get;init;}=[];
    public string Usage {get;init;}="Both";
    public List<SummaryAdvice> Summaries {get;init;}=[];
}

public sealed class ModelAppService(
    IModelRepository models,
    IConnectionRepository modelConnections,
    DataEngineering.Application.Platform.ProjectService modelProjects,
    IProfileStore profiles,
    ProfilingAppService profiling,
    ISettingsStore settings,
    ISecretProtector secrets,
    ILlmAnalyzer analyzer,
    IServiceProvider services,
    AccessGuard guard,
    AuditWriter audit)
{
    public const int MinOverrideReason = 10;

    /// <summary>
    /// Deterministic pipelines from the model: one load per included entity (friendly column names, dimensions
    /// upserted on their key, facts replaced) and, optionally, a monthly aggregate per fact built from its
    /// foreign keys, first date column and measures with their chosen aggregation. All are saved as drafts.
    /// </summary>
    /// <summary>
    /// Which tables a shape loads separately and which it merges in. Star: a dimension's parent dimensions (only referenced
    /// by dimensions) are merged into it. Denormalized ("one wide table"): every dimension a fact references is merged into the fact.
    /// Anything else (Snowflake, Normalized…): every table on its own.
    /// </summary>
    public static (HashSet<Guid> Absorbed, Dictionary<Guid, List<ModelRelationship>> Merges) ShapePlan(DataModel model, ModelStyle shape)
    {
        var rels = DesignRelationships(model).Where(r => r.Status == RelationshipStatus.Accepted && r.FromEntityId != r.ToEntityId).ToList();
        var byId = model.Entities.ToDictionary(e => e.Id);
        bool Fact(Guid id) => byId.TryGetValue(id, out var e) && e.Role == EntityRole.Fact;
        var absorbed = new HashSet<Guid>();
        var merges = new Dictionary<Guid, List<ModelRelationship>>();
        if (shape == ModelStyle.Star)
        {
            foreach (var parent in model.Entities.Where(e => e.Role != EntityRole.Fact))
            {
                var refs = rels.Where(r => r.ToEntityId == parent.Id).ToList();
                if (refs.Count == 0 || refs.Any(r => Fact(r.FromEntityId))) continue;
                absorbed.Add(parent.Id);
                foreach (var r in refs) (merges.TryGetValue(r.FromEntityId, out var l) ? l : merges[r.FromEntityId] = []).Add(r);
            }
        }
        else if (shape == ModelStyle.Denormalized)
        {
            // One table per fact: every dimension it reaches (directly or through a parent chain such as
            // Agent → Team) is merged in, and so is a child table with at most one row per fact row
            // (e.g. one satisfaction survey per interaction), which can be joined without multiplying rows.
            foreach (var fact in model.Entities.Where(e => e.Role == EntityRole.Fact))
            {
                var list = new List<ModelRelationship>();
                var reached = new HashSet<Guid> { fact.Id };
                var queue = new Queue<Guid>([fact.Id]);
                while (queue.Count > 0)
                {
                    var at = queue.Dequeue();
                    foreach (var r in rels.Where(r => r.FromEntityId == at && !Fact(r.ToEntityId) && reached.Add(r.ToEntityId)))
                    { absorbed.Add(r.ToEntityId); list.Add(r); queue.Enqueue(r.ToEntityId); }
                }
                foreach (var r in rels.Where(r => r.ToEntityId == fact.Id && !Fact(r.FromEntityId) && r.Evidence?.FromUnique == true && reached.Add(r.FromEntityId)))
                { absorbed.Add(r.FromEntityId); list.Add(r); }
                if (list.Count > 0) merges[fact.Id] = list;
            }
        }
        return (absorbed, merges);
    }

    private static bool ReviewableLabel(DataModel model, ModelEntity entity, ModelColumn column, ObjectProfile profile, ColumnProfile observed)
    {
        var catalog = profile.DeclaredSchema;
        var protectedColumn = entity.WatermarkSource == column.SourceName ||
            catalog?.Indexes.Any(i => (i.Primary || i.Unique) && i.Columns.Any(k => !k.Included && k.Name == column.SourceName)) == true ||
            catalog?.ForeignKeys.Any(k => k.Columns.Any(m => m.Source == column.SourceName)) == true;
        bool hasKey = catalog?.PrimaryColumns().Count > 0;
        foreach(var edge in DesignRelationships(model).Where(r=>r.FromEntityId==entity.Id || r.ToEntityId==entity.Id))
        {
            var pairs = edge.JoinColumns.Count>0 ? edge.JoinColumns : [new ForeignKeyMember(edge.FromColumn,edge.ToColumn)];
            if(pairs.Any(p => (edge.FromEntityId==entity.Id && p.Source==column.SourceName) ||
                (edge.ToEntityId==entity.Id && p.Target==column.SourceName))) protectedColumn=true;
            // A proven candidate key can corroborate a descriptive label without approving the join.
            if(edge.ToEntityId==entity.Id && edge.Status!=RelationshipStatus.Rejected &&
                edge.Evidence is {Exact:true, ToUnique:true, TypeCompatible:true, Coverage:1, AmbiguousIdentity:false}) hasKey=true;
        }
        return ModelAdvisor.ReviewableLabel(column, observed, profile, hasKey, protectedColumn);
    }

    private static List<ModelRelationship> DesignRelationships(DataModel model)
    {
        var relationships = model.Relationships.ToList();
        if (model.CompositeCandidates.Count == 0) return relationships;
        var entities = model.Entities.ToDictionary(e => e.ObjectPath);
        foreach (var link in model.CompositeCandidates)
        {
            relationships.Add(new ModelRelationship {
                Id = link.DecisionId, Status = link.Status, FromEntityId = entities[link.Source].Id,
                ToEntityId = entities[link.Target].Id, JoinColumns = link.Columns,
                FromColumn = link.Columns[0].Source, ToColumn = link.Columns[0].Target,
                Evidence = new RelationshipEvidence { DeclaredConstraint = link.DeclaredConstraint, FromUnique = link.SourceUnique, ToUnique = true, TypeCompatible = true,
                    Exact = true, Matched = link.MatchedTuples, ComparedRows = link.ComparedRows, NullRows = link.NullRows, OrphanRows = link.OrphanRows, FromDistinct = link.DistinctTuples,
                    Orphans = link.DistinctTuples - link.MatchedTuples, Coverage = (double)link.MatchedTuples / link.DistinctTuples,
                    Cardinality = link.SourceUnique ? Cardinality.OneToOne : Cardinality.ManyToOne }
            });
        }
        return relationships;
    }

    public async Task<IReadOnlyList<Pipelines.SaveResult>> GeneratePipelinesAsync(Guid modelId, Guid targetConnectionId, string schema,
        bool includeAggregates, CancellationToken ct = default, ModelStyle? shape = null)
    {
        var (user, model) = await LoadForEditAsync(modelId, ct);
        _ = await ((IConnectionRepository)services.GetService(typeof(IConnectionRepository))!).GetAsync(targetConnectionId, ct)
            ?? throw new ValidationException("Choose a destination connection.");
        var pipelinesSvc = (Pipelines.PipelineAppService)services.GetService(typeof(Pipelines.PipelineAppService))!;
        var results = new List<Pipelines.SaveResult>();
        foreach (var g in await ComposeAsync(model, targetConnectionId, schema, includeAggregates, shape, ct))
            results.Add(await pipelinesSvc.SaveAsync(g.Design, ct));
        await audit.WriteAsync(user.UserName, "model.generate-pipelines", model.Name, $"{results.Count} pipelines: {string.Join(", ", results.Select(r => r.Pipeline.Name))}", ct: ct);
        return results;
    }

    /// <summary>
    /// The pipelines <see cref="GeneratePipelinesAsync"/> would save, unsaved, so a design step (Quick load's "Describe the result")
    /// can draft against the exact columns a table will have. With no destination the write mode falls back to replace.
    /// </summary>
    public async Task<IReadOnlyList<GeneratedDesign>> ComposePipelinesAsync(Guid modelId, Guid targetConnectionId, string schema,
        bool includeAggregates, ModelStyle? shape, CancellationToken ct = default)
    {
        var (_, model) = await LoadForEditAsync(modelId, ct);
        return await ComposeAsync(model, targetConnectionId, schema, includeAggregates, shape, ct);
    }

    internal static bool ConfirmedReceipt(ModelColumn measure, ColumnProfile source, ObjectProfile profile,
        ModelEntity entity, HashSet<string> protectedKeys)
    {
        if (!measure.ConfirmedRowAmount || !measure.AggregationReviewed || entity.Role!=EntityRole.Fact ||
            profile.DeclaredSchema?.PrimaryColumns() is not { Count: >0 } key || !profile.IsComplete ||
            key.Any(k=>!entity.Columns.Any(c=>c.SourceName==k && c.Include)) ||
            key.Contains(source.Name) || protectedKeys.Contains(source.Name) || measure.MeasurementContext!=null ||
            source.Type.Type is not (CanonicalType.Decimal or CanonicalType.Int32 or CanonicalType.Int64) ||
            ModelAdvisor.DefaultAggregation(source,ColumnSemantic.Measure)!=AggregationKind.Avg) return false;
        var tokens=ModelAdvisor.FriendlyName(source.Name).Split(' ',StringSplitOptions.RemoveEmptyEntries);
        return tokens.Contains("price",StringComparer.OrdinalIgnoreCase) &&
            !tokens.Intersect(new[]{"unit","per","average","avg","list","score","age"},StringComparer.OrdinalIgnoreCase).Any();
    }

    public async Task<GeneratedDesign> ReviewedPreparationAsync(Guid id, Guid entity, Guid target,
        string schema, DateTimeOffset revision, CancellationToken ct)
    {
        var (user, model)=await LoadForEditAsync(id,ct);
        if(model.UpdatedAt!=revision) throw new ValidationException("Reload the current review.");
        if(model.AiAnalyzedAt.HasValue) await ApplyRecommendationsAsync(model,0.7,true,user.UserName,ct);
        var plans=await ComposeAsync(model,target,schema,false,null,ct);
        return plans.SingleOrDefault(p=>p.Entity.Id==entity && !p.Aggregate)
            ?? throw new ValidationException("Review the selected table.");
    }

    private async Task<List<GeneratedDesign>> ComposeAsync(DataModel model, Guid targetConnectionId, string schema,
        bool includeAggregates, ModelStyle? shape, CancellationToken ct, bool reviewOnly=false)
    {
        bool summaryOnly=model.Analytics?.Usage=="SummaryOnly";
        if(summaryOnly && model.Analytics?.ApproveDetailLoss!=true)
            throw new ValidationException("Confirm that individual records will not be published.");
        if(summaryOnly && !reviewOnly && (!includeAggregates || !schema.StartsWith("dx_stage_",StringComparison.Ordinal)))
            throw new ValidationException("Summary-only output requires an approved atomic warehouse publication.");
        var (absorbed, merges) = ShapePlan(model, shape ?? model.Style);
        shape ??= model.Style;
        var connRepo = (IConnectionRepository)services.GetService(typeof(IConnectionRepository))!;
        var pipelinesSvc = (Pipelines.PipelineAppService)services.GetService(typeof(Pipelines.PipelineAppService))!;
        schema = string.IsNullOrWhiteSpace(schema) ? "dbo" : schema.Trim();
        var targetConn = targetConnectionId == Guid.Empty ? null : await connRepo.GetAsync(targetConnectionId, ct);
        var registry = (IConnectorRegistry)services.GetService(typeof(IConnectorRegistry))!;
        var canUpsert = targetConn is not null && registry.TryGet(targetConn.ConnectorKey, out var tc) && tc.Descriptor.Supports(ConnectorCapabilities.Upsert);
        var canHistory = targetConn is not null && registry.TryGet(targetConn.ConnectorKey, out var th) && th.Descriptor.Supports(ConnectorCapabilities.History);
        var existingNames = (await pipelinesSvc.ListAsync(ct)).Select(p => p.Pipeline.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string Unique(string n) { var c = n; for (var i = 2; existingNames.Contains(c); i++) c = $"{n} ({i})"; existingNames.Add(c); return c; }
        var identifierBytes = targetConn?.ConnectorKey == "postgresql" ? 63 : (int?)null;
        string Table(string prefix, string friendly)
        {
            var clean = DataEngineering.Transformations.TypeInference.SuggestTargetName(friendly, new HashSet<string>());
            var name = prefix + string.Concat(clean.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
            return identifierBytes is int max ? DataEngineering.Transformations.TypeInference.FitIdentifier(name, max) : name;
        }

        var results = new List<GeneratedDesign>();
        foreach (var e in model.Entities)
        {
            if (absorbed.Contains(e.Id)) continue; // merged into the tables that reference it
            var suggestions = await pipelinesSvc.SuggestColumnsAsync(e.ConnectionId, e.ObjectPath, ct);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var columns = new List<ColumnMapping>();
            var choices = new List<PreparationChoice>();
            var editableText = new List<string>();
            var profile = await profiles.GetAsync(e.ProfileId, ct);
            var primaryColumns = profile?.DeclaredSchema?.PrimaryColumns() ?? [];
            var protectedKeys = (profile?.DeclaredSchema?.Indexes ?? []).Where(index=>index.Primary || index.Unique)
                .SelectMany(index=>index.Columns.Where(c=>!c.Included).Select(c=>c.Name)).ToHashSet(StringComparer.Ordinal);
            foreach (var relationship in DesignRelationships(model).Where(r=>r.Status!=RelationshipStatus.Rejected && (r.FromEntityId==e.Id || r.ToEntityId==e.Id)))
            {
                var members=relationship.JoinColumns.Count>0 ? relationship.JoinColumns : [new ForeignKeyMember(relationship.FromColumn,relationship.ToColumn)];
                foreach(var member in members)
                {
                    if(relationship.FromEntityId==e.Id) protectedKeys.Add(member.Source);
                    if(relationship.ToEntityId==e.Id) protectedKeys.Add(member.Target);
                }
            }
            foreach (var sgg in suggestions)
            {
                var mc = e.Columns.FirstOrDefault(c => c.SourceName == sgg.Mapping.SourceName);
                var m = sgg.Mapping;
                m.Include = mc?.Include ?? true;
                m.TargetName = DataEngineering.Transformations.TypeInference.SuggestTargetName(mc?.FriendlyName ?? m.SourceName, used, identifierBytes);
                m.IsKey = e.Role != EntityRole.Fact && (primaryColumns.Count > 0
                    ? primaryColumns.Contains(m.SourceName)
                    : mc?.Semantic == ColumnSemantic.Identifier && profile?.Columns.FirstOrDefault(c => c.Name == m.SourceName)?.Is(ColumnFlags.PrimaryKeyCandidate) == true);
                if (m.TargetType.Type == CanonicalType.Decimal)
                {
                    var observedScale = profile?.Columns.FirstOrDefault(c => c.Name == m.SourceName)?.ObservedDecimalScale ?? 0;
                    var scale = Math.Max(m.TargetType.Scale ?? 2, observedScale);
                    m.TargetType = m.TargetType with { Scale = scale, Precision = Math.Max(m.TargetType.Precision ?? 18, scale), RequireExactDecimal = true };
                    m.OnError = OnConversionError.FailRun;
                }
                if (m.TargetType.Type == CanonicalType.String)
                {
                    var identity = protectedKeys.Contains(m.SourceName) || mc?.Semantic is ColumnSemantic.Identifier or ColumnSemantic.ForeignKey or ColumnSemantic.Code;
                    if (identity || model.TextPolicy.HasValue)
                        m.Trim = !identity && model.TextPolicy == WarehouseTextPolicy.TrimDescriptiveText &&
                            mc?.Semantic is ColumnSemantic.Attribute or ColumnSemantic.Text && mc.MeasurementContext is null &&
                            profile?.Columns.Any(c=>c.Name==m.SourceName && c.PaddedTextRows>0)==true;
                }
                if(mc is not null && m.Include)
                {
                    var observed=profile?.Columns.FirstOrDefault(c=>c.Name==m.SourceName);
                    var protectedField=m.IsKey || protectedKeys.Contains(m.SourceName) ||
                        mc.Semantic is ColumnSemantic.Identifier or ColumnSemantic.ForeignKey or ColumnSemantic.Code ||
                        e.WatermarkSource==m.SourceName;
                    var manualLabel=observed!=null && (observed.Is(ColumnFlags.Identifier) || observed.Is(ColumnFlags.PrimaryKeyCandidate)) &&
                        !ModelAdvisor.HasDescriptiveTextEvidence(observed,profile?.DeclaredSchema) &&
                        ReviewableLabel(model,e,mc,profile!,observed);
                    // A reviewable label has already passed the independent key,
                    // AI confidence, semantic role and relationship checks above.
                    var evidencedTrim=manualLabel && ModelAdvisor.SafeUniqueLabel(observed!,profile!);
                    if (manualLabel) m.Trim=false;
                    if(!protectedField && !manualLabel && mc.MeasurementContext is null &&
                        mc.Semantic is ColumnSemantic.Attribute or ColumnSemantic.Text &&
                        observed?.Type.Type==CanonicalType.String && !observed.Is(ColumnFlags.Sensitive) &&
                        m.TargetType.Type==CanonicalType.String && !primaryColumns.Contains(m.SourceName))
                        editableText.Add(m.SourceName);
                    string? option=null;
                    if(!protectedField && profile?.IsComplete==true && observed is {NonNull:>0,BlankTextRows:0} &&
                        observed.Type.Type==CanonicalType.String && m.TargetType.Type==CanonicalType.String)
                    {
                        if (manualLabel && observed.PaddedTextRows>0 && mc.Semantic is ColumnSemantic.Text or ColumnSemantic.Attribute)
                            option="Trim";
                        else if(observed.IntegerTextRows==observed.NonNull && !observed.Is(ColumnFlags.Identifier) &&
                            mc.Semantic is ColumnSemantic.Measure or ColumnSemantic.Attribute or ColumnSemantic.Text) option="Int64";
                        else if(observed.IsoDateTextRows==observed.NonNull && mc.Semantic is ColumnSemantic.Date or ColumnSemantic.Attribute or ColumnSemantic.Text) option="Date";
                        else if(observed.PaddedTextRows>0 && mc.Semantic is ColumnSemantic.Attribute or ColumnSemantic.Text &&
                            mc.MeasurementContext is null && (!observed.Is(ColumnFlags.Identifier) || ModelAdvisor.HasDescriptiveTextEvidence(observed,profile.DeclaredSchema))) option="Trim";
                    }
                    if(option!=null)
                    {
                        choices.Add(new(e.Id,m.SourceName,option,option=="Trim"?observed!.PaddedTextRows:observed!.NonNull,
                            profile!.RowsScanned,mc.ApprovedPreparation==option,option=="Trim" && (!manualLabel || evidencedTrim),mc.DeclinedPreparation==option));
                    }
                    if(mc.DeclinedPreparation=="Trim") m.Trim=false;
                    if(mc.ApprovedPreparation!=null)
                    {
                        if(option!=mc.ApprovedPreparation) throw new ValidationException($"Review changed preparation evidence for {e.ObjectPath}.{m.SourceName}.");
                        m.Trim=option=="Trim";
                        if(!m.Trim)
                        {
                            m.TargetType=new ColumnType(option=="Date"?CanonicalType.Date:CanonicalType.Int64);
                            m.Format=option=="Date"?"yyyy-MM-dd":null;
                            m.OnError=OnConversionError.FailRun;
                        }
                    }
                }
                if (m.IsKey || primaryColumns.Contains(m.SourceName)) m.Nullable = false;
                columns.Add(m);
            }
            if (primaryColumns.Count > 0 && !primaryColumns.All(k => columns.Any(c => c.Include && c.SourceName == k)))
                foreach (var column in columns) column.IsKey = false;
            // Merge related tables in with lookup steps (Star: parent dimensions; one wide table: the fact's dimensions).
            var cleaningSteps = new List<StepDefinition>();
            foreach(var op in e.Cleaning)
            {
                var mapping=columns.SingleOrDefault(c=>c.SourceName==op.Source && c.Include);
                if(!editableText.Contains(op.Source) || mapping?.TargetType.Type!=CanonicalType.String)
                    throw new ValidationException($"Review cleaning for {e.ObjectPath}.{op.Source}. Choose an included descriptive text column.");
                cleaningSteps.Add(new StepDefinition {
                    Id=op.Id, Name=$"{op.Operation} {mapping.TargetName}", Enabled=op.Enabled,
                    Kind=StepKind.Clean, Columns=[mapping.TargetName], Trim=op.Operation=="Trim",
                    Case=op.Operation switch { "Upper"=>TextCase.Upper, "Lower"=>TextCase.Lower, "Title"=>TextCase.Title, _=>TextCase.None },
                    Find=op.Operation=="Replace"?op.Find:null, ReplaceWith=op.Operation=="Replace"?op.Replacement:null
                });
            }
            var mergeSteps = new List<StepDefinition>();
            // Where each source column ended up in this table, so a chained merge (Agent → Team) can join on a merged-in column.
            var placed = columns.Where(c => c.Include).ToDictionary(c => (e.Id, c.SourceName), c => c.TargetName);
            foreach (var r in merges.GetValueOrDefault(e.Id) ?? [])
            {
                // Forward: the table refers to the parent. Reverse: a child table refers to this fact, one row per fact row.
                var reverse = r.ToEntityId == e.Id && shape == ModelStyle.Denormalized;
                var parent = model.Entities.FirstOrDefault(x => x.Id == (reverse ? r.FromEntityId : r.ToEntityId));
                if (parent is null) continue;
                IReadOnlyList<ForeignKeyMember> members = r.JoinColumns.Count > 0 ? r.JoinColumns : [new(r.FromColumn, r.ToColumn)];
                var joinKeys = new List<KeyPair>();
                foreach (var member in members)
                {
                    var left = placed.GetValueOrDefault(reverse ? (e.Id, member.Target) : (r.FromEntityId, member.Source));
                    if (left is null)
                        throw new ValidationException($"Include every join column before generating {e.FriendlyName}: {member.Source} → {member.Target}.");
                    joinKeys.Add(new(left, reverse ? member.Source : member.Target));
                }
                var rightKeys = joinKeys.Select(k => k.Right).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var pconn = await connRepo.GetAsync(parent.ConnectionId, ct);
                var pcols = (await pipelinesSvc.SuggestColumnsAsync(parent.ConnectionId, parent.ObjectPath, ct)).Select(x => x.Mapping).ToList();
                var foreign = pcols.Select(x => new ForeignColumn(x.SourceName, x.TargetType)).ToList();
                var bring = pcols.Where(x => !rightKeys.Contains(x.SourceName) && (parent.Columns.FirstOrDefault(mc => mc.SourceName == x.SourceName)?.Include ?? true))
                    .Select(x => new ForeignColumn(x.SourceName, x.TargetType,
                        DataEngineering.Transformations.TypeInference.SuggestTargetName($"{parent.FriendlyName} {parent.Columns.FirstOrDefault(mc => mc.SourceName == x.SourceName)?.FriendlyName ?? x.SourceName}", used, identifierBytes)))
                    .ToList();
                foreach (var b in bring) placed[(parent.Id, b.Name)] = b.Alias ?? b.Name;
                foreach (var key in joinKeys) placed[(parent.Id, key.Right)] = key.Left;
                mergeSteps.Add(new StepDefinition
                {
                    Kind = StepKind.Lookup, Name = $"Add {parent.FriendlyName}", JoinType = JoinType.Left,
                    Other = new OtherSource { ConnectionId = parent.ConnectionId, ConnectionName = pconn?.Name ?? "", ConnectorKey = pconn?.ConnectorKey ?? "", ObjectPath = parent.ObjectPath, Columns = foreign },
                    Keys = joinKeys, BringColumns = bring, RequireUniqueLookup = true,
                });
            }
            var prefix = shape == ModelStyle.Denormalized && e.Role == EntityRole.Fact && mergeSteps.Count > 0 ? "Wide_"
                : e.Role switch { EntityRole.Fact => "Fact_", EntityRole.Bridge => "Bridge_", EntityRole.Reference => "Ref_", _ => "Dim_" };
            var hasKey = columns.Any(c => c.Include && c.IsKey);
            var def = new PipelineDefinition
            {
                Name = Unique($"{model.Name}: load {e.FriendlyName}"),
                Description = $"Generated from model '{model.Name}' ({e.Role}, grain: {e.Grain}).",
                Source = new() { ConnectionId = e.ConnectionId, ObjectPath = e.ObjectPath },
                Columns = columns,
                Steps = [..cleaningSteps, ..mergeSteps],
                Target = new() { ConnectionId = targetConnectionId, Schema = schema, Table = Table(prefix, e.FriendlyName),
                                 WriteMode = canHistory && hasKey && e.KeepHistory && e.Role == EntityRole.Dimension ? WriteMode.History
                                     : canUpsert && hasKey && e.Role != EntityRole.Fact ? WriteMode.Upsert : WriteMode.Replace },
            };
            if (e.Refresh != WarehouseRefresh.Default)
            {
                if(e.KeepHistory) throw new ValidationException("Select the default refresh strategy for a historical dimension.");
                var keyed = e.Refresh is WarehouseRefresh.Upsert or WarehouseRefresh.IncrementalUpsert or WarehouseRefresh.ChangeCapture;
                if(keyed)
                {
                    if(!canUpsert || primaryColumns.Count==0 || primaryColumns.Any(k=>!columns.Any(c=>c.Include && c.SourceName==k)))
                        throw new ValidationException($"A supported upsert destination and a complete declared key are required for {e.FriendlyName}.");
                    foreach(var c in columns) { c.IsKey=primaryColumns.Contains(c.SourceName); if(c.IsKey) c.Nullable=false; }
                    def.Target.KeyColumns=columns.Where(c=>c.IsKey).Select(c=>c.TargetName).ToList();
                }
                def.Target.WriteMode = keyed ? WriteMode.Upsert : e.Refresh==WarehouseRefresh.IncrementalAppend ? WriteMode.Append : WriteMode.Replace;
                if(e.Refresh is WarehouseRefresh.IncrementalAppend or WarehouseRefresh.IncrementalUpsert)
                {
                    var marker=columns.SingleOrDefault(c=>c.Include && c.SourceName==e.WatermarkSource);
                    if(marker is null || marker.TargetType.Type is not (CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset))
                        throw new ValidationException("Select an included numeric or temporal change marker.");
                    def.LoadMode=LoadMode.Incremental;
                    def.WatermarkColumn=marker.TargetName;
                }
                if(e.Refresh==WarehouseRefresh.ChangeCapture)
                {
                    if(profile is null || !registry.Get(profile.ConnectorKey).Descriptor.Supports(ConnectorCapabilities.Cdc))
                        throw new ValidationException("The source does not advertise native change capture.");
                    def.LoadMode=LoadMode.ChangeTracking;
                }
            }
            if (model.OrphanPolicy is { } policy)
            {
                foreach (var edge in DesignRelationships(model).Where(r => r.FromEntityId == e.Id && r.Status == RelationshipStatus.Accepted))
                {
                    var parent = model.Entities.Single(x => x.Id == edge.ToEntityId);
                    var referenceConnection = await connRepo.GetAsync(parent.ConnectionId, ct)
                        ?? throw new ValidationException("The approved relationship source is unavailable.");
                    IReadOnlyList<ForeignKeyMember> members = edge.JoinColumns.Count > 0 ? edge.JoinColumns : [new(edge.FromColumn, edge.ToColumn)];
                    var mapped = members.Select(k => columns.FirstOrDefault(c => c.Include && c.SourceName == k.Source)?.TargetName).ToList();
                    if (mapped.Any(c => c is null)) throw new ValidationException("Include all approved relationship columns before enforcing the orphan policy.");
                    def.QualityRules.Add(new QualityRule {
                        Name = $"Reference to {parent.FriendlyName}", Kind = QualityRuleKind.ReferenceExists,
                        Severity = policy switch { WarehouseOrphanPolicy.Strict => QualitySeverity.Fail,
                            WarehouseOrphanPolicy.Quarantine => QualitySeverity.Quarantine, _ => QualitySeverity.Warn },
                        Columns = mapped.Select(c => c!).ToList(),
                        Reference = new OtherSource { ConnectionId = parent.ConnectionId, ConnectionName = referenceConnection.Name,
                            ConnectorKey = referenceConnection.ConnectorKey, ObjectPath = parent.ObjectPath },
                        ReferenceColumns = members.Select(k => k.Target).ToList(), ReferenceColumn = members[0].Target
                    });
                }
            }
            var measurementContexts = e.Columns.Where(c => c.MeasurementContext is not null).Select(c => c.SourceName).ToList();
            var snapshotDates = e.Columns.Where(c => e.FactPattern == "Snapshot candidate" && c.Semantic == ColumnSemantic.Date &&
                primaryColumns.Contains(c.SourceName)).Select(c => c.SourceName).ToList();
            var aggregationContexts = measurementContexts.Concat(snapshotDates).Distinct().ToList();
            if (e.Columns.Any(c => c.Include && c.Semantic == ColumnSemantic.Measure) &&
                aggregationContexts.Any(source => !columns.Any(c => c.Include && c.SourceName == source)))
                throw new ValidationException("Include the unit, currency and snapshot date fields needed to interpret the selected measures.");
            var referenceMembers=(profile?.DeclaredSchema?.ForeignKeys ?? [])
                .SelectMany(f=>f.Columns.Select(pair=>pair.Source)).ToHashSet(StringComparer.Ordinal);
            var reviewedRoles=e.Columns.Where(c=>c.SemanticReviewed).Select(c=>c.SourceName).ToHashSet(StringComparer.Ordinal);
            def.WarehouseSemantics = new(model.Id, e.FriendlyName, e.Description, e.Role.ToString(), e.Grain,
                e.Columns.Where(c => c.Include).Select(c => new WarehouseSourceColumn(c.SourceName, c.FriendlyName,
                    c.Description, c.Semantic.ToString(), c.Aggregation.ToString()) { MeasurementContext = c.MeasurementContext, DescriptionSource=c.DescriptionSource,
                    PhysicalName=columns.FirstOrDefault(x=>x.Include && x.SourceName==c.SourceName)?.TargetName,
                    PhysicalType=columns.FirstOrDefault(x=>x.Include && x.SourceName==c.SourceName)?.TargetType.ToString(),
                    RollupConstraint=c.Semantic!=ColumnSemantic.Measure?null:
                        c.Aggregation==AggregationKind.Sum && e.FactPattern?.Contains("snapshot",StringComparison.OrdinalIgnoreCase)!=true
                        ?"Add only at compatible grain within matching currency and unit contexts."
                        :"Recompute from detail at the requested grain. Do not sum across periods.",
                    CurrencyCodeHint = ModelAdvisor.CurrencyCodeHint(profile?.Columns.FirstOrDefault(p => p.Name == c.SourceName), c.Semantic),
                    MeasureIdentity = c.Semantic == ColumnSemantic.Measure ? $"{e.ConnectionId:N}/{e.ObjectPath}/{c.SourceName}" : null,
                    AggregationContextSources = c.Semantic == ColumnSemantic.Measure ? aggregationContexts : [],
                    DateRole = c.Semantic != ColumnSemantic.Date ? null : snapshotDates.Contains(c.SourceName) ? "SnapshotDate"
                        : e.WatermarkSource == c.SourceName ? "ChangeMarker" : "CalendarDate",
                    TextPreparation = columns.FirstOrDefault(m=>m.SourceName==c.SourceName && m.TargetType.Type==CanonicalType.String) is { } mapped ? (mapped.Trim ? "Trim outer whitespace" : "Preserve text") : null,
                    ObservedPaddedRows = profile?.Columns.FirstOrDefault(p=>p.Name==c.SourceName)?.PaddedTextRows }).ToList()) {
                    SourceConstraintCoverage=profile?.DeclaredSchema?.ConstraintCoverage ?? ConstraintCatalogCoverage.Unavailable,
                    OperationalAdvice=e.OperationalAdvice, CatalogNote=profile?.CatalogNote, DescriptionSource = e.DescriptionSource, ProfileFindings=e.ProfileFindings, FactPattern=e.FactPattern, FactPatternEvidence=e.FactPatternEvidence, DeclaredSourceKey = primaryColumns, OrphanPolicy = model.OrphanPolicy,
                    Relationships = DesignRelationships(model).Where(r => r.Status == RelationshipStatus.Accepted && r.FromEntityId == e.Id)
                        .Select(r => new WarehouseRelationship(model.Entities.Single(x => x.Id == r.ToEntityId).ObjectPath,
                            r.JoinColumns.Count > 0 ? r.JoinColumns : [new(r.FromColumn, r.ToColumn)], ModelAdvisor.PublishedCardinality(r,profile?.DeclaredSchema),
                            r.Evidence?.FromDistinct, r.Evidence?.Matched, r.Evidence?.Exact == true) { Recursive = r.FromEntityId == r.ToEntityId, ComparedRows=r.Evidence?.ComparedRows, NullRows=r.Evidence?.NullRows, OrphanRows=r.Evidence?.OrphanRows }).ToList()
                };
            referenceMembers.UnionWith(def.WarehouseSemantics.Relationships.SelectMany(r=>r.Members.Select(m=>m.Source)));
            def.WarehouseSemantics=def.WarehouseSemantics with {
                SourceColumns=def.WarehouseSemantics.SourceColumns
                    .Select(c=>c.ForPublication(referenceMembers,reviewedRoles.Contains(c.SourceName))).ToList()
            };
            if(model.GraphBindings.TryGetValue(e.Id,out var binding))
            {
                var graph=await GraphVersionAsync(binding,ct);
                ApplyGraph(model,e,def,graph,binding,cleaningSteps);

            }
            var advice=e.Role==EntityRole.Fact?SummaryAdvisor.Plan(e,profile,model.Analytics):null;
            def.WarehouseSemantics=def.WarehouseSemantics! with {
                SemanticCandidates=advice?.SuggestedMeasures??[],
                SummaryOnlyApproved=summaryOnly };
            results.Add(new(e, def, false){Choices=choices,Advice=advice,EditableText=editableText});

            if (includeAggregates && e.Role == EntityRole.Fact)
            {
                var included = columns.Where(c => c.Include).ToList();
                string NameOf(string source) => included.First(c => c.SourceName == source).TargetName;
                var compositeKeys = model.CompositeCandidates.Where(c => c.Status == RelationshipStatus.Accepted && c.Source == e.ObjectPath)
                    .SelectMany(c => c.Columns).Select(c => c.Source).Distinct().ToList();
                if (compositeKeys.Any(k => !included.Any(c => c.SourceName == k)))
                    throw new ValidationException("Include every accepted composite key member before generating an aggregate.");
                var fks = model.Relationships.Where(r => r.FromEntityId == e.Id && r.Status == RelationshipStatus.Accepted).Select(r => r.FromColumn).Concat(compositeKeys)
                    .Where(f => included.Any(c => c.SourceName == f)).Distinct().Select(NameOf).ToList();
                var date = e.Columns.FirstOrDefault(c => c.Include && c.Semantic == ColumnSemantic.Date && included.Any(i => i.SourceName == c.SourceName));
                var measures = e.Columns.Where(c => c.Include && c.Semantic == ColumnSemantic.Measure && c.Aggregation != AggregationKind.None && included.Any(i => i.SourceName == c.SourceName)).ToList();
                foreach(var measure in e.Columns.Where(c=>c.AggregationReviewed && c.Include &&
                    c.Semantic==ColumnSemantic.Measure && c.Aggregation!=AggregationKind.None))
                    if(!measures.Contains(measure))
                        throw new ValidationException($"Cannot map the approved measure {e.ObjectPath}.{measure.SourceName}. Review its mapping.");
                foreach(var measure in measures.Where(m=>m.Aggregation==AggregationKind.Sum).ToArray())
                {
                    var source=profile?.Columns.FirstOrDefault(c=>c.Name==measure.SourceName);
                    var mapping=included.Single(c=>c.SourceName==measure.SourceName);
                    var numeric=mapping.TargetType.Type is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double;
                    if(source!=null && numeric && (ModelAdvisor.DefaultAggregation(source,ColumnSemantic.Measure)==AggregationKind.Sum ||
                       ConfirmedReceipt(measure,source,profile!,e,protectedKeys))) continue;
                    if(measure.AggregationReviewed)
                        throw new ValidationException($"Cannot SUM {e.ObjectPath}.{measure.SourceName}. Confirm an exact amount per keyed record, or choose a different aggregation. Unit prices, balances and rates are not additive.");
                    measures.Remove(measure);
                }
                if (model.Analytics is null && measures.Count == 0 && fks.Count == 0) continue;
                var contexts = e.Columns.Where(c => c.MeasurementContext is not null).ToList();
                if (contexts.Any(c => !included.Any(m => m.SourceName == c.SourceName)))
                    throw new ValidationException("Include the unit and currency columns before generating aggregates.");
                // Previously approved designs keep their original grouping until the user opts in.
                string[] levels=model.Analytics is null?[date is null?"all":"month"]:advice!.Levels;
                foreach(var level in levels)
                {
                var steps = new List<StepDefinition>(cleaningSteps);
                var dimensions=model.Analytics is null?fks:advice!.Dimensions.Select(NameOf).ToList();
                if(model.Analytics!=null && level!="all")
                    date=e.Columns.Single(x=>x.SourceName==advice!.Date);
                var groupBy = dimensions.Concat(contexts.Select(c => NameOf(c.SourceName))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var bucket=System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(level);
                if(level!="all")
                {
                    if(date==null)throw new ValidationException("The chosen period requires a date.");
                    if(included.Any(x=>x.TargetName.Equals(bucket,StringComparison.OrdinalIgnoreCase)))bucket="Period_"+bucket;
                    steps.Add(new StepDefinition { Kind=StepKind.Derive,Name=bucket,OutputColumn=bucket,
                        Expression=$"DATE_TRUNC('{level}', [{NameOf(date.SourceName)}])",OutputType=new(CanonicalType.Date) });
                    groupBy.Add(bucket);
                }
                var aggs = measures.Select(m => new AggregateSpec($"{m.Aggregation}_{NameOf(m.SourceName)}", m.Aggregation switch
                {
                    AggregationKind.Avg => AggregateFunction.Avg, AggregationKind.Min => AggregateFunction.Min, AggregationKind.Max => AggregateFunction.Max,
                    AggregationKind.Count => AggregateFunction.Count, AggregationKind.CountDistinct => AggregateFunction.CountDistinct, _ => AggregateFunction.Sum
                }, NameOf(m.SourceName))).ToList();
                var lineage=new List<SummaryMeasure>();
                foreach(var m in measures)
                {
                    var col=NameOf(m.SourceName);
                    var id=$"{e.ConnectionId:N}/{e.ObjectPath}/{m.SourceName}";
                    var operation=m.Aggregation;
                    string? sum=null,count=null;
                    if(operation==AggregationKind.Avg)
                    {
                        sum="ComponentSum_"+col;count="NonNullCount_"+col;
                        aggs.Add(new AggregateSpec(sum,AggregateFunction.Sum,col));
                        aggs.Add(new AggregateSpec(count,AggregateFunction.Count,col));
                    }
                    lineage.Add(new(id,m.SourceName,$"{operation}_{col}",operation.ToString(),operation switch
                    {
                        AggregationKind.Avg=>"SUM(numerator) / NULLIF(SUM(denominator),0)",
                        AggregationKind.CountDistinct=>"Exact grain only", AggregationKind.Count=>"Sum",_=>operation.ToString()
                    },sum,count,col));
                }
                var formulas=model.Analytics?.Selections.SingleOrDefault(s=>s.EntityId==e.Id)?.Formulas??[];
                foreach(var formula in formulas)
                {
                    string Physical(string source)=>included.SingleOrDefault(i=>i.SourceName==source)?.TargetName
                        ??throw new ValidationException("A measure input is missing from the approved fact.");
                    var mapped=formula with {Value=Physical(formula.Value),By=formula.By==null?null:Physical(formula.By)};
                    try {mapped.Validate(n=>included.Single(i=>i.TargetName==n).TargetType.Type);}
                    catch(InvalidOperationException ex){throw new ValidationException(ex.Message);}
                    if(groupBy.Concat(aggs.Select(a=>a.Output)).Append("Row_Count").Contains(mapped.Output,StringComparer.OrdinalIgnoreCase))
                        throw new ValidationException("Choose a unique calculated measure name.");
                    aggs.Add(new AggregateSpec(mapped.Output,AggregateFunction.Calculated,mapped.Value){Calculation=mapped});
                    // Bind only validated physical sums from the same fact and grain.
                    // A ratio is never itself additive. Missing components forbid roll-up.
                    string? SumOf(string? input)=>lineage.FirstOrDefault(x=>x.Function=="Sum" && x.DetailColumn==input)?.Output;
                    // Formula SQL excludes incomplete pairs. Independent sums are equivalent
                    // only when neither input can be null, including on future refreshes.
                    bool ratio=mapped.Kind is CalculationKind.Ratio or CalculationKind.Percentage &&
                        included.Any(x=>x.SourceName==formula.Value && !x.Nullable) &&
                        included.Any(x=>x.SourceName==formula.By && !x.Nullable);
                    var numerator=ratio?SumOf(mapped.Value):null;
                    var denominator=ratio?SumOf(mapped.By):null;
                    var rule=numerator!=null && denominator!=null
                        ? (mapped.Kind==CalculationKind.Percentage?"100 * ":"")+"SUM(numerator) / NULLIF(SUM(denominator),0)"
                        : "Exact grain only. Recompute from detail.";
                    lineage.Add(new SummaryMeasure($"{e.ConnectionId:N}/{e.ObjectPath}/{formula.Output}",formula.Value,
                        mapped.Output,mapped.Kind.ToString(),rule,numerator,denominator,mapped.Value){Calculation=mapped});
                }
                aggs.Add(new AggregateSpec("Row_Count", AggregateFunction.Count, null));
                lineage.Add(new($"{e.ConnectionId:N}/{e.ObjectPath}/#rows","*","Row_Count","Count","Sum"));
                steps.Add(new StepDefinition { Kind = StepKind.Aggregate, Name = level=="all" ? "Aggregate" : bucket+" aggregate", Columns = groupBy, Aggregates = aggs });
                var agg = new PipelineDefinition
                {
                    Name = Unique($"{model.Name}: {e.FriendlyName} {bucket} aggregate"),
                    Description = $"Generated aggregate of '{e.FriendlyName}' by {string.Join(", ", groupBy)}.",
                    Source = new() { ConnectionId = e.ConnectionId, ObjectPath = e.ObjectPath },
                    Columns = columns.Select(c => new ColumnMapping
                    {
                        Include = c.Include, SourceName = c.SourceName, SourceType = c.SourceType, TargetName = c.TargetName, TargetType = c.TargetType,
                        Nullable = c.Nullable, Format = c.Format, Trim = c.Trim, OnError = c.OnError, SourceCanonical = c.SourceCanonical, SourceNullable = c.SourceNullable, SourceLength = c.SourceLength
                    }).ToList(),
                    Steps = steps,
                    Target = new() { ConnectionId = targetConnectionId, Schema = schema, Table = Table("Agg_", e.FriendlyName + (level=="all" ? "" : level=="month"?" Monthly":" "+bucket)), WriteMode = WriteMode.Replace },
                };
                agg.QualityRules = def.QualityRules.ToList();
                agg.WarehouseSemantics = def.WarehouseSemantics with { Role = "Aggregate",
                    SemanticCandidates=[],
                    SourceColumns=def.WarehouseSemantics.SourceColumns.Select(c=>groupBy.Contains(c.PhysicalName??"")?c:
                        c with {PhysicalName=null,PhysicalType=null}).ToList(),
                    Grain = groupBy.Count == 0 ? "one summary row" : "one row per " + string.Join(" + ", groupBy),
                    Summary=new SummaryMapping(1,def.Target.Table,def.WarehouseSemantics.Grain,level,groupBy.ToArray(),
                        groupBy.ToArray(),SummaryAdvisor.Rollups(level),lineage,
                        "Alternative to detail. Never union with detail or sibling summaries. Filter only on retained groups. Keep currency and unit contexts separate.",
                        level=="all"?null:NameOf(date!.SourceName),level=="all"?null:bucket) };
                var customized=!def.Steps.SequenceEqual(cleaningSteps) && model.GraphBindings.ContainsKey(e.Id);
                var staged=schema.StartsWith("dx_stage_",StringComparison.Ordinal);
                if((model.Analytics!=null || customized) && targetConn?.CanRead==true && targetConn.ConnectorKey=="postgresql" &&
                    (staged || ((customized || formulas.Length>0) && reviewOnly)) && model.OrphanPolicy!=WarehouseOrphanPolicy.UnknownMember &&
                    !def.KeepChangeHistory && (customized || def.Steps.SequenceEqual(cleaningSteps)))
                {
                    // The committed detail already contains the approved cleaning and any custom steps.
                    // Keep the original summary untouched if the native planner cannot compile the suffix.
                    var originalSteps=agg.Steps;
                    agg.Steps=originalSteps.Skip(cleaningSteps.Count).ToList();
                    SummaryAdvisor.TryStagePushdown(def,agg);
                    if(!agg.RunInDatabase && agg.WarehouseSemantics?.Summary?.DetailSource==null) agg.Steps=originalSteps;
                }
                if(formulas.Length>0 && !agg.RunInDatabase)
                    throw new ValidationException("Calculated measures require a PostgreSQL staged summary. Review the destination and selected steps.");
                if(customized && (!agg.RunInDatabase || agg.Source.ConnectionId!=def.Target.ConnectionId ||
                    agg.Source.ObjectPath!=schema+"."+def.Target.Table))
                    throw new ValidationException("This edited fact requires a readable PostgreSQL stage and a supported summary. Review the grouping or disable summaries.");
                results.Add(new(e, agg, true));
                }
            }
        }
        results = model.OrphanPolicy == WarehouseOrphanPolicy.UnknownMember && targetConn is not null
            ? UnknownDimensionMembers.Apply(model, results, DesignRelationships(model), targetConn) : results;
        var physicalTargets = results.Where(result => !result.Aggregate).ToDictionary(result => result.Entity.ObjectPath, StringComparer.Ordinal);
        foreach (var plan in results.Where(result => result.Design.WarehouseSemantics?.Relationships.Count > 0))
        {
            var design = plan.Design;
            var semantics = design.WarehouseSemantics!;
            var finalColumns = PipelineAppService.AnalyzeFlow(design).Final.Select(column => column.Name).ToHashSet(StringComparer.Ordinal);
            WarehouseRelationship MapDestination(WarehouseRelationship relation)
            {
                if (relation.PublishedForeignKey is { } resolved && relation.PublishedTargetKey is { } surrogate)
                    return relation with { DestinationMembers = [new(resolved,surrogate)] };
                if (!physicalTargets.TryGetValue(relation.TargetSource,out var parent)) return relation;
                var pairs = new List<ForeignKeyMember>();
                foreach (var member in relation.Members)
                {
                    var left = design.Columns.FirstOrDefault(column => column.Include && column.SourceName == member.Source);
                    var right = parent.Design.Columns.FirstOrDefault(column => column.Include && column.SourceName == member.Target);
                    if (left is null || right is null || !finalColumns.Contains(left.TargetName)) return relation;
                    pairs.Add(new(left.TargetName,right.TargetName));
                }
                return relation with {
                    PublishedTarget = ConnectorExtensions.JoinObjectPath(parent.Design.Target.Schema,parent.Design.Target.Table),
                    DestinationMembers = pairs,
                    PublishedForeignKey = pairs.Count == 1 ? pairs[0].Source : null,
                    PublishedTargetKey = pairs.Count == 1 ? pairs[0].Target : null
                };
            }
            var mapped=semantics.Relationships.Select(MapDestination).ToList();
            if(semantics.Summary!=null)
                mapped.RemoveAll(r=>r.DestinationMembers.Count==0 || r.DestinationMembers.Any(m=>!finalColumns.Contains(m.Source)));
            design.WarehouseSemantics = semantics with { Relationships = mapped };
        }
        var facts=results.Where(p=>!p.Aggregate && p.Design.WarehouseSemantics?.Role=="Fact")
            .ToDictionary(p=>p.Entity.Id,p=>p.Design);
        var factLinks=DesignRelationships(model).Where(r=>r.Status==RelationshipStatus.Accepted &&
            facts.ContainsKey(r.FromEntityId) && facts.ContainsKey(r.ToEntityId)).ToList();
        foreach(var family in results.Where(p=>facts.ContainsKey(p.Entity.Id)).GroupBy(p=>p.Entity.Id))
        {
            var detail=facts[family.Key];
            var related=factLinks.Where(r=>r.FromEntityId==family.Key || r.ToEntityId==family.Key)
                .Select(r=>facts[r.FromEntityId==family.Key?r.ToEntityId:r.FromEntityId].Target.Table)
                .Distinct().Order(StringComparer.Ordinal).ToArray();
            foreach(var member in family)
            {
                var plan=member.Design;
                var others=family.Where(x=>x.Design!=plan).Select(x=>x.Design.Target.Table).Order(StringComparer.Ordinal).ToArray();
                plan.WarehouseSemantics=plan.WarehouseSemantics! with {
                    SourcePolicy=new(1,detail.Target.Table,detail.WarehouseSemantics!.Grain,others,related) };
            }
        }
        var repeatedTarget = results.GroupBy(r => r.Design.Target.Table, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (repeatedTarget is not null)
            throw new ValidationException($"More than one generated load would write {schema}.{repeatedTarget.Key}. Review the business names.");
        if (model.IncludeCalendar)
        {
            var factPlans = results.Where(p => !p.Aggregate && p.Entity.Role == EntityRole.Fact).ToList();
            var table = Table("Calendar_",model.Name);
            if (results.Any(p => string.Equals(p.Design.Target.Table,table,StringComparison.OrdinalIgnoreCase)))
                throw new ValidationException("The generated calendar conflicts with another destination table.");
            if (factPlans.Count > 1 && !canUpsert)
                throw new ValidationException("A shared calendar across facts requires a destination with keyed upserts.");
            foreach (var fact in factPlans)
            {
                var dates = fact.Design.Columns.Where(c => c.Include && c.TargetType.Type is CanonicalType.Date or CanonicalType.DateTime &&
                    fact.Entity.Columns.Any(mc => mc.SourceName==c.SourceName && mc.Semantic==ColumnSemantic.Date)).ToList();
                if (dates.Count == 0) continue;
                var sources = dates.Select(c => c.SourceName).ToHashSet();
                var semantics = fact.Design.WarehouseSemantics!;
                var path = ConnectorExtensions.JoinObjectPath(schema,table);
                fact.Design.WarehouseSemantics = semantics with { SourceColumns = semantics.SourceColumns.Select(c => sources.Contains(c.SourceName)
                    ? c with {CalendarTable=path,CalendarJoin="Local calendar date to Calendar_Date"} : c).ToList() };
                var calendar = new PipelineDefinition {
                    Name = Unique($"{model.Name}: calendar from {fact.Entity.FriendlyName}"),
                    Source = new() { ConnectionId=fact.Entity.ConnectionId,ObjectPath=fact.Entity.ObjectPath },
                    Columns=dates.Select(c=>new ColumnMapping { SourceName=c.SourceName,TargetName=c.TargetName,TargetType=c.TargetType,Nullable=true,Include=true }).ToList(),
                    Steps=[new StepDefinition { Kind=StepKind.CalendarDimension,Name="Generate Gregorian calendar",Columns=dates.Select(c=>c.TargetName).ToList() }],
                    Target=new() { ConnectionId=targetConnectionId,Schema=schema,Table=table,
                        WriteMode=canUpsert ? WriteMode.Upsert : WriteMode.Replace,KeyColumns=["Calendar_Date"] },
                    WarehouseSemantics=new(model.Id,"Calendar","Gregorian calendar with ISO week and week-year.","DateDimension",
                        "one row per calendar date", semantics.SourceColumns.Where(c=>sources.Contains(c.SourceName)).ToList())
                };
                results.Add(new(fact.Entity,calendar,false));
            }
        }
        if(model.GraphBindings.Keys.Any(id=>!results.Any(r=>!r.Aggregate && r.Entity.Id==id)))
            throw new ValidationException("The new model would remove a reviewed pipeline. Restore its table or detach the graph.");
        // Calendar pipelines may intentionally maintain one conformed dimension.
        // A custom branch uses Replace, so it must always own its output exclusively.
        var outputs=results.Select(r=>r.Design.Target.Table).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var branch in results.SelectMany(r=>r.Design.Branches).Where(b=>b.Enabled))
            if(!outputs.Add(branch.Target.Table))
                throw new ValidationException("Each branch needs a distinct warehouse table name.");
        var sourcePaths = model.Entities.Where(e => e.ConnectionId == targetConnectionId)
            .Select(e => e.ObjectPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (outputs.Any(table => sourcePaths.Contains(ConnectorExtensions.JoinObjectPath(schema, table))))
            throw new ValidationException("A generated destination overlaps a selected source table. Choose another destination schema.");
        foreach (var generated in results)
        {
            if (generated.Design.Target.Reconcile) generated.Design.Target.ReconcileFailOnMismatch = true;
            foreach (var step in generated.Design.Steps.Where(s => s.Kind is StepKind.Lookup or StepKind.DimensionMember or StepKind.Aggregate))
                step.PreserveKeyText = true;
            foreach (var rule in generated.Design.QualityRules.Where(r => r.Kind is QualityRuleKind.ReferenceExists or QualityRuleKind.Unique))
                rule.PreserveKeyText = true;
        }
        return results;
    }

    public async Task<IReadOnlyList<DataModel>> ListAsync(CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var visible = await ModelVisibilityAsync(user, ct);
        return (await models.ListAsync(ct)).Where(visible).OrderBy(m => m.Name).ToList();
    }

    public async Task<DataModel> GetAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var model = await models.GetAsync(id, ct);
        if (model is null || !(await ModelVisibilityAsync(user, ct))(model))
            throw new NotFoundException("The model no longer exists or its sources are outside your projects.");
        return model;
    }

    private async Task<Func<DataModel, bool>> ModelVisibilityAsync(AppUser user, CancellationToken ct)
    {
        var scope = await modelProjects.ScopeAsync(ct);
        var connections = (await modelConnections.ListAsync(ct)).ToDictionary(c => c.Id);
        return model => model.Entities.All(entity =>
            connections.TryGetValue(entity.ConnectionId, out var connection)
                ? scope.CanOpen(connection.ProjectId)
                : model.OwnerId == user.Id || user.Role == AppRole.Administrator);
    }

    public async Task<bool> LlmConfiguredAsync(CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        return s.WarehouseProfileId is { } id ? s.LlmProfiles.Any(p => p.Id == id && p.IsConfigured) : s.Llm.IsConfigured;
    }

    /// <summary>Profiles the chosen objects (or reuses fresh profiles), finds relationships with evidence, and drafts roles and style.</summary>
    public Task<DataModel> CreateAsync(string name, string description, IReadOnlyList<ObjectRef> objects,
        long? maxRows, bool reprofile, CancellationToken ct = default) =>
        CreateCoreAsync(name,description,objects,maxRows,reprofile,null,null,ct);

    internal Task<DataModel> CreateCheckpointedAsync(string name,string description,IReadOnlyList<ObjectRef> objects,
        Guid jobId,IReadOnlyList<Guid> profileIds,CancellationToken ct,CandidateProgress? progress=null) =>
        CreateCoreAsync(name,description,objects,null,false,jobId,profileIds,ct,progress);

    private async Task<DataModel> CreateCoreAsync(string name,string description,IReadOnlyList<ObjectRef> objects,
        long? maxRows,bool reprofile,Guid? jobId,IReadOnlyList<Guid>? profileIds,CancellationToken ct,CandidateProgress? progress=null)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        name = Text.Clean(name);
        if (jobId is Guid id && await models.GetAsync(id,ct) is { } existingJobModel && existingJobModel.OwnerId==user.Id)
            return existingJobModel;
        if (name.Length == 0) throw new ValidationException("Model name is required.");
        if ((await models.ListAsync(ct)).Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"A model named '{name}' already exists.");

        if (objects.Count == 0) throw new ValidationException("Add at least one object to the model.");
        if (objects.Count > 50 && jobId is null) throw new ValidationException("Use a background model to profile more than fifty objects.");
        if (objects.Select(o => o.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != objects.Count)
            throw new ValidationException("Two chosen objects have the same name; rename one source so entities stay distinguishable.");
        var objectProfiles = new List<ObjectProfile>();
        if (profileIds is not null)
        {
            for (int i=0; i<objects.Count; i++)
            {
                var pinned=await profiles.GetAsync(profileIds[i],ct);
                if(pinned is null || pinned.ConnectionId!=objects[i].ConnectionId || pinned.ObjectPath!=objects[i].Path)
                    throw new ValidationException("A checkpointed source profile is unavailable.");
                objectProfiles.Add(pinned);
            }
        }
        else foreach (var group in objects.GroupBy(o => o.ConnectionId))
        {
            var toProfile = new List<string>();
            foreach (var o in group)
            {
                var existing = reprofile ? null : await profiles.FindAsync(o.ConnectionId, o.Path, ct);
                if (existing is null) toProfile.Add(o.Path); else objectProfiles.Add(existing);
            }
            if (toProfile.Count > 0) objectProfiles.AddRange(await profiling.ProfileAsync(group.Key, toProfile, maxRows, ct));
        }

        var model = new DataModel { Id=jobId ?? Guid.NewGuid(), OrphanPolicy = WarehouseOrphanPolicy.Defer, TextPolicy=WarehouseTextPolicy.Preserve, Name = name, Description = Text.Clean(description), OwnerId = user.Id, OwnerName = user.UserName };
        var po = new List<ProfiledObject>();
        foreach (var p in objectProfiles) po.Add(await ProfiledAsync(p, ct));
        var byPath = new Dictionary<string, ModelEntity>();
        foreach (var p in objectProfiles)
        {
            var e = new ModelEntity
            {
                ConnectionId = p.ConnectionId, ObjectPath = p.ObjectPath, ProfileId = p.Id,
                FriendlyName = ModelAdvisor.FriendlyName(p.ObjectPath),
                Description = p.DeclaredSchema?.Description ?? "",
            };
            byPath[p.ObjectPath] = e;
            model.Entities.Add(e);
        }

        var measured = await profiling.MeasureDeclaredAsync(objectProfiles, ct);
        measured.AddRange(await profiling.MeasureInferredAsync(po,model.QualityConcerns,ct,progress));
        model.CompositeCandidates = measured.Where(link => link.Columns.Count > 1).ToList();
        var verifiedKeys = new HashSet<(string Source, string Column)>();
        var measuredEndpoints = new HashSet<(string Source,string Column,string Target,string Key)>();
        foreach (var link in measured.Where(link => link.Columns.Count == 1))
        {
            var member = link.Columns[0];
            measuredEndpoints.Add((link.Source,member.Source,link.Target,member.Target));
            if (link.DeclaredConstraint is not null) verifiedKeys.Add((link.Source, member.Source));
            var evidence = new RelationshipEvidence {
                DeclaredConstraint = link.DeclaredConstraint, TypeCompatible = true, TypeNote = link.DeclaredConstraint is null ? "Full database verification of a candidate reference" : "Database-verified foreign key",
                AmbiguousIdentity = link.DeclaredConstraint is null && (link.SourceUnique || measured.Count(m => m.Source == link.Source && m.Columns.Count == 1 && m.Columns[0].Source == member.Source) > 1),
                ComparedRows = link.ComparedRows, NullRows = link.NullRows, OrphanRows = link.OrphanRows, FromDistinct = link.DistinctTuples, Matched = link.MatchedTuples, Orphans = link.DistinctTuples-link.MatchedTuples,
                Coverage = (double)link.MatchedTuples/link.DistinctTuples, ToUnique = true, FromUnique = link.SourceUnique,
                FromNullPct = (double)link.NullRows / (link.NullRows + link.ComparedRows), Exact = true,
                Cardinality = link.SourceUnique ? Cardinality.OneToOne : Cardinality.ManyToOne
            };
            model.Relationships.Add(new ModelRelationship { FromEntityId = byPath[link.Source].Id, ToEntityId = byPath[link.Target].Id,
                FromColumn = member.Source, ToColumn = member.Target, Origin = RelationshipOrigin.Profiling, Evidence = evidence,
                Confidence = RelationshipFinder.Score(evidence) });
        }

        // Physical key order belongs to the catalog. A profile can enumerate the same
        // conjunction in another order, which must not create a second review decision.
        static string Membership(CompositeLink link) => System.Text.Json.JsonSerializer.Serialize(new {
            link.Source, link.Target, Members = link.Columns.OrderBy(m => m.Source, StringComparer.Ordinal).ThenBy(m => m.Target, StringComparer.Ordinal)
        });
        var known = model.CompositeCandidates.Select(Membership).ToHashSet(StringComparer.Ordinal);
        model.CompositeCandidates.AddRange(CompositeRelationships.Find(objectProfiles).Where(link => known.Add(Membership(link))));
        foreach (var link in model.CompositeCandidates)
            model.QualityConcerns.Add($"Review a possible composite relationship from {link.Source} to {link.Target}: {string.Join(", ", link.Columns.Select(c => c.Source + " → " + c.Target))}. {link.MatchedTuples}/{link.DistinctTuples} distinct tuples matched.");

        foreach (var cand in RelationshipFinder.Find(po).Where(c => !verifiedKeys.Contains((c.From.Name,c.FromColumn.Name)) &&
            !measuredEndpoints.Contains((c.From.Name,c.FromColumn.Name,c.To.Name,c.ToColumn.Name))))
        {
            model.Relationships.Add(new ModelRelationship
            {
                FromEntityId = byPath[cand.From.Name].Id, FromColumn = cand.FromColumn.Name,
                ToEntityId = byPath[cand.To.Name].Id, ToColumn = cand.ToColumn.Name,
                Origin = RelationshipOrigin.Profiling, Evidence = cand.Evidence, Confidence = cand.Confidence,
            });
        }

        var designEdges = StructuralRelationships(model);
        foreach (var p in objectProfiles)
        {
            var e = byPath[p.ObjectPath];
            if(p.CatalogNote is not null) model.QualityConcerns.Add($"{p.ObjectPath}: {p.CatalogNote}");
            var outgoing = designEdges.Count(r => r.FromEntityId == e.Id && r.ToEntityId != e.Id);
            var incoming = designEdges.Count(r => r.ToEntityId == e.Id && r.FromEntityId != e.Id);
            (e.Role, e.RoleReason) = ModelAdvisor.SuggestRole(p, outgoing, incoming);
            e.WatermarkSource = ModelAdvisor.CandidateWatermark(p);
            e.RefreshReason = e.WatermarkSource is { } marker
                ? $"Confirm that {marker} advances on every committed change before enabling an incremental load. Earlier business dates can then be loaded safely."
                : "No unambiguous change marker was measured. Use a full read or confirm native change capture.";
            var pk = p.Columns.FirstOrDefault(c => c.Is(ColumnFlags.PrimaryKeyCandidate) && c.Is(ColumnFlags.Identifier));
            e.Grain = pk is not null ? $"one row per {pk.Name}" : p.DuplicatePct > 0 ? "no unique key found (duplicate rows present)" : "no single-column key found";
            if (p.DeclaredSchema?.PrimaryColumns() is { Count: > 0 } primary)
                e.Grain = "one row per " + string.Join(" + ", primary);
            else if (pk is null && p.ObservedCompositeKeys.Count == 1)
                e.Grain = "observed one row per " + string.Join(" + ", p.ObservedCompositeKeys[0]) + " (validate business grain)";
            e.DescriptionSource = string.IsNullOrWhiteSpace(e.Description) ? "Profile" : "Catalog";
            if (string.IsNullOrWhiteSpace(e.Description))
                e.Description = $"{e.FriendlyName}. Recommended role: {e.Role}. Profiled grain: {e.Grain}.";
            var referenced = designEdges.Where(r => r.ToEntityId == e.Id)
                .SelectMany(r => r.JoinColumns.Count > 0 ? r.JoinColumns.Select(k => k.Target) : [r.ToColumn]).ToHashSet();
            var fks = designEdges.Where(r => r.FromEntityId == e.Id)
                .SelectMany(r => r.JoinColumns.Count > 0 ? r.JoinColumns.Select(k=>k.Source) : [r.FromColumn]).ToHashSet();
            foreach (var c in p.Columns)
            {
                var declaredIdentity = p.DeclaredSchema?.PrimaryColumns().Contains(c.Name) == true &&
                    !p.DeclaredSchema.ForeignKeys.Any(k => !k.Disabled && !k.Untrusted && k.Columns.Any(m => m.Source == c.Name));
                // Membership in a composite grain does not erase a physical date's analytical role.
                // The declared key still protects the value from cleansing and remains the write key.
                var temporalGrain = declaredIdentity && p.DeclaredSchema!.PrimaryColumns().Count > 1 &&
                    c.Type.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset;
                var sem = temporalGrain ? ColumnSemantic.Date : declaredIdentity ? ColumnSemantic.Identifier : fks.Contains(c.Name) ? ColumnSemantic.ForeignKey
                    : c.Is(ColumnFlags.Date) ? ColumnSemantic.Date
                    : p.DeclaredSchema?.PrimaryColumns().Contains(c.Name) == true ? ColumnSemantic.Identifier
                    : ModelAdvisor.HasDescriptiveTextEvidence(c,p.DeclaredSchema) ? ColumnSemantic.Text
                    : ModelAdvisor.Semantic(c, false);
                var context = ModelAdvisor.MeasurementContext(c);
                if (context is not null && sem != ColumnSemantic.ForeignKey &&
                    p.DeclaredSchema?.PrimaryColumns().Contains(c.Name) != true)
                    sem = ColumnSemantic.Code;
                var catalogDescription = p.DeclaredSchema?.Columns.FirstOrDefault(col => col.Name == c.Name)?.Description;
                e.Columns.Add(new ModelColumn
                {
                    SourceName = c.Name, FriendlyName = ModelAdvisor.FriendlyName(c.Name), Semantic = sem,
                    MeasurementContext = context, Aggregation = ModelAdvisor.DefaultAggregation(c, sem),
                    // A constant in the observed population can still be necessary for lineage or future loads.
                    // Exclusion is an explicit design decision, never a profiling side effect.
                    Include = true,
                    DescriptionSource = string.IsNullOrWhiteSpace(catalogDescription) ? "Profile" : "Catalog",
                    Description = !string.IsNullOrWhiteSpace(catalogDescription) ? catalogDescription : ProfileDescription(c, sem, context, e),
                });
            }
            var declaredKey = p.DeclaredSchema?.PrimaryColumns() ?? [];
            var datedKey = e.Columns.Any(c => c.Semantic == ColumnSemantic.Date && declaredKey.Contains(c.SourceName));
            var repeatingReference = p.Columns.Any(c => fks.Contains(c.Name) && declaredKey.Contains(c.Name) && c.Distinct < c.NonNull);
            if (datedKey && repeatingReference)
            {
                var measures = e.Columns.Where(c => c.Semantic == ColumnSemantic.Measure).ToList();
                e.Role = EntityRole.Fact;
                e.FactPattern = measures.Count == 0 ? "Factless occurrence" : "Snapshot candidate";
                e.FactPatternEvidence = $"A date and a recurring entity reference share the declared grain ({string.Join(", ",declaredKey)}). " +
                    (measures.Count == 0 ? "Count occurrences at this grain." : "Confirm whether these values represent a balance or activity before summing across dates.");
                e.RoleReason = e.FactPatternEvidence;
                if (measures.Count > 0)
                    foreach (var measure in measures.Where(c=>c.Aggregation==AggregationKind.Sum)) measure.Aggregation=AggregationKind.None;
                if (e.DescriptionSource == "Profile")
                    e.Description = $"{e.FriendlyName}. {e.FactPattern}. Profiled grain: {e.Grain}.";
            }
            void Finding(string kind, string[] columns, long count, string unit, string action)
            {
                if (count > 0) e.ProfileFindings.Add(new(kind,columns,count,unit,p.RowsScanned,p.IsComplete,action));
            }
            if (p.DuplicateRows > 0) e.ProfileFindings.Add(new("Repeated complete row",[],p.DuplicateRows,"excess rows",
                p.DuplicateRowsChecked ?? p.RowsScanned, p.IsComplete && (p.DuplicateRowsChecked ?? p.RowsScanned) == p.RowsScanned,
                "Compare transaction identifiers and business dates before approving deduplication."));
            foreach (var c in p.Columns)
            {
                Finding("Category spelling differs by case",[c.Name],c.CategoryCaseVariantRows,"rows belonging to competing spellings",
                    "Review the permitted category labels and their case sensitivity before grouping or changing values.");
                Finding("Missing value",[c.Name],c.Nulls,"rows","Review whether missing values are valid for this business attribute.");
                Finding("Conversion failed",[c.Name],c.Unconvertible,"rows","Review the source format and quarantine rejected values before changing the mapping.");
                Finding("Outer whitespace",[c.Name],c.PaddedTextRows,"rows","Preserve identifiers; approved text preparation may trim descriptive attributes.");
                if(c.Is(ColumnFlags.Identifier) && ModelAdvisor.MeasurementContext(c) is null && !c.DistinctCapped && !fks.Contains(c.Name) && !declaredKey.Contains(c.Name))
                    Finding("Repeated identifier",[c.Name],c.NonNull-c.Distinct,"excess non-null occurrences",
                        "Check transaction grain, composite keys and history before treating repeated identifiers as errors.");
                if (c.PaddedTextRows > 0) model.QualityConcerns.Add($"{p.ObjectPath}.{c.Name}: {c.PaddedTextRows:N0} profiled values contain outer whitespace.");
                if (c.NullPct >= 0.5) model.QualityConcerns.Add($"{p.ObjectPath}.{c.Name}: {c.NullPct:P0} empty.");
                if (c.Unconvertible > 0) model.QualityConcerns.Add($"{p.ObjectPath}.{c.Name}: {c.Unconvertible:N0} values do not convert to {c.Type}.");
            }
            if (p.DuplicateRows > 0) model.QualityConcerns.Add($"{p.ObjectPath}: {p.DuplicateRows:N0} repeated rows observed among {p.DuplicateRowsChecked ?? p.RowsScanned:N0} checked rows.");
        }
        foreach (var r in model.Relationships.Where(r => r.Evidence is { Orphans: > 0 } ev && ev.Coverage < 1))
            model.QualityConcerns.Add($"{Describe(model, r)}: {r.Evidence!.Orphans:N0} values have no match ({r.Evidence.Coverage:P1} integrity).");

        foreach (var p in objectProfiles)
        {
            var e = byPath[p.ObjectPath];
            var facts = designEdges.Where(r => r.ToEntityId == e.Id).Select(r => model.Entities.First(x => x.Id == r.FromEntityId))
                .Where(x => x.Role == EntityRole.Fact).Select(x => x.FriendlyName).Distinct().ToList();
            e.HistoryReason = ModelAdvisor.SuggestHistory(p, e.Role, facts) ?? "";
        }
        (model.Style, model.StyleReason) = ModelAdvisor.SuggestStyle(model.Entities, designEdges);
        await models.SaveAsync(model, ct);
        await audit.WriteAsync(user.UserName, "model.create", model.Name,
            $"{model.Entities.Count} entities, {model.Relationships.Count} measured relationships, style {model.Style}", ct: ct);
        return model;
    }

    /// <summary>Saves editable design fields only. Relationship decisions go through Accept/Reject so they are evidence-checked and audited.</summary>
    public Task<DataModel> SaveDesignAsync(DataModel input, CancellationToken ct = default, DateTimeOffset? expectedRevision = null)
        => SaveDesignCoreAsync(input,ct,expectedRevision,false);

    private async Task<DataModel> SaveDesignCoreAsync(DataModel input, CancellationToken ct, DateTimeOffset? expectedRevision, bool cleaningEdit)
    {
        var (user, model) = await LoadForEditAsync(input.Id, ct);
        var name = Text.Clean(input.Name);
        if (name.Length == 0) throw new ValidationException("Model name is required.");
        if ((await models.ListAsync(ct)).Any(m => m.Id != model.Id && string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"A model named '{name}' already exists.");
        model.Name = name;
        model.Description = Text.Clean(input.Description);
        model.Style = input.Style;
        model.OrphanPolicy = input.OrphanPolicy;
        model.IncludeCalendar = input.IncludeCalendar;
        model.TextPolicy = input.TextPolicy;
        foreach (var e in model.Entities)
        {
            var src = input.Entities.FirstOrDefault(x => x.Id == e.Id);
            if (src is null) continue;
            var friendlyName = Text.Clean(src.FriendlyName) is { Length: > 0 } fn ? fn : e.FriendlyName;
            if (friendlyName != e.FriendlyName) e.BusinessNameReviewed = true;
            if (src.Role != e.Role) e.RoleReviewed = true;
            if (Text.Clean(src.Grain) != e.Grain) e.GrainReviewed = true;
            e.FriendlyName = friendlyName;
            e.Role = src.Role;
            e.Refresh = src.Refresh;
            e.WatermarkSource = src.WatermarkSource;
            e.KeepHistory = src.KeepHistory && src.Role == EntityRole.Dimension;
            if(cleaningEdit) e.Cleaning=src.Cleaning;
            e.Grain = Text.Clean(src.Grain);
            if (e.Description != Text.Clean(src.Description)) e.DescriptionSource = "User";
            e.Description = Text.Clean(src.Description);
            foreach (var c in e.Columns)
            {
                var sc = src.Columns.FirstOrDefault(x => x.SourceName == c.SourceName);
                if (sc is null) continue;
                var columnName = Text.Clean(sc.FriendlyName) is { Length: > 0 } cf ? cf : c.FriendlyName;
                if (c.FriendlyName != columnName) c.NameReviewed = true;
                if (c.Semantic != sc.Semantic) c.SemanticReviewed = true;
                if (c.Aggregation != sc.Aggregation || sc.ConfirmedRowAmount) c.AggregationReviewed = true;
                c.ConfirmedRowAmount = sc.ConfirmedRowAmount && sc.Include &&
                    sc.Semantic == ColumnSemantic.Measure && sc.Aggregation == AggregationKind.Sum;
                c.FriendlyName = columnName;
                c.Semantic = sc.Semantic;
                c.Aggregation = sc.Aggregation;
                c.Include = sc.Include;
                c.ApprovedPreparation=sc.ApprovedPreparation;
                c.DeclinedPreparation=sc.DeclinedPreparation;
                if (c.Description != Text.Clean(sc.Description)) c.DescriptionSource = "User";
                c.Description = Text.Clean(sc.Description);
            }
        }
        model.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveReviewedRevisionAsync(model, expectedRevision, ct);
        await audit.WriteAsync(user.UserName, "model.update", model.Name, "design saved", ct: ct);
        return model;
    }

    /// <summary>
    /// Accept needs sufficient deterministic evidence (compatible types, unique target, ≥90% coverage), or an
    /// explicit override reason that is recorded. An AI suggestion alone is never enough.
    /// </summary>
    public async Task<DecisionResult> DecideAsync(Guid modelId, Guid relationshipId, bool accept, string? overrideReason, CancellationToken ct = default, DateTimeOffset? expectedRevision = null)
    {
        var (user, model) = await LoadForEditAsync(modelId, ct);
        var composite = model.CompositeCandidates.FirstOrDefault(c => c.DecisionId == relationshipId);
        if (composite is not null)
        {
            await DecideCompositeAsync(modelId, composite, accept, ct, expectedRevision);
            return new(accept, $"Composite relationship {(accept ? "accepted" : "rejected")}.");
        }
        var r = model.Relationships.FirstOrDefault(x => x.Id == relationshipId) ?? throw new NotFoundException("The relationship no longer exists.");
        var label = Describe(model, r);
        if (accept)
        {
            if (model.CompositeCandidates.Any(c => c.Status == RelationshipStatus.Accepted
                && c.Source == model.Entities.Single(e => e.Id == r.FromEntityId).ObjectPath
                && c.Target == model.Entities.Single(e => e.Id == r.ToEntityId).ObjectPath))
                return new(false, "Review the accepted composite relationship before accepting a different join between these tables.");
            if (r.Evidence is null || !r.Evidence.TypeCompatible || r.Evidence.Matched == 0)
                return new(false, "Approval requires compatible columns and observed matching values. Profile both objects or choose different columns.");
            var sufficient = r.Evidence.Sufficient;
            overrideReason = Text.Clean(overrideReason);
            if (!sufficient && overrideReason.Length < MinOverrideReason)
                return new(false, $"Evidence is insufficient ({r.Evidence.Summary}). Give an override reason of at least 10 characters to accept anyway.");
            r.Status = RelationshipStatus.Accepted;
            r.OverrideReason = sufficient ? null : overrideReason;
        }
        else
        {
            r.Status = RelationshipStatus.Rejected;
            r.OverrideReason = null;
        }
        r.DecidedBy = user.UserName;
        r.DecidedAt = DateTimeOffset.UtcNow;
        model.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveReviewedRevisionAsync(model, expectedRevision, ct);
        await audit.WriteAsync(user.UserName, accept ? "model.relationship-accept" : "model.relationship-reject", model.Name,
            $"{label}{(r.OverrideReason is null ? "" : $"; OVERRIDE: {r.OverrideReason}")}{(r.Evidence is null ? "; no evidence" : $"; {r.Evidence.Summary}")}", ct: ct);
        return new(accept, accept ? $"Accepted {label}{(r.OverrideReason is null ? "" : " (override recorded)")}." : $"Rejected {label}.");
    }

    public async Task DecideCompositeAsync(Guid modelId, CompositeLink selection, bool accept, CancellationToken ct = default, DateTimeOffset? expectedRevision = null)
    {
        var (user, model) = await LoadForEditAsync(modelId, ct);
        var link = model.CompositeCandidates.SingleOrDefault(c => c.Source == selection.Source && c.Target == selection.Target
            && c.Columns.SequenceEqual(selection.Columns)) ?? throw new ValidationException("The measured candidate has changed. Reload the model.");
        if (accept && !link.CanAccept)
            throw new ValidationException("All measured non-null tuples must match before generating a composite lookup.");
        if (accept && (model.CompositeCandidates.Any(c => c != link && c.Status == RelationshipStatus.Accepted
                && c.Source == link.Source && c.Target == link.Target)
            || model.Relationships.Any(r => r.Status == RelationshipStatus.Accepted
                && model.Entities.Any(e => e.Id == r.FromEntityId && e.ObjectPath == link.Source)
                && model.Entities.Any(e => e.Id == r.ToEntityId && e.ObjectPath == link.Target))))
            throw new ValidationException("Review the accepted relationship between these tables before selecting another.");
        link.Status = accept ? RelationshipStatus.Accepted : RelationshipStatus.Rejected;
        model.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveReviewedRevisionAsync(model, expectedRevision, ct);
        await audit.WriteAsync(user.UserName, "model.composite-decision", model.Name,
            $"{link.Status}: {link.Source} → {link.Target} ({string.Join(", ", link.Columns.Select(c => c.Source + " → " + c.Target))})", ct: ct);
    }

    public async Task<ModelRelationship> AddRelationshipAsync(Guid modelId, Guid fromEntity, string fromColumn, Guid toEntity, string toColumn, CancellationToken ct = default, DateTimeOffset? expectedRevision = null)
    {
        var (user, model) = await LoadForEditAsync(modelId, ct);
        var from = model.Entities.FirstOrDefault(e => e.Id == fromEntity) ?? throw new ValidationException("Choose the 'from' object.");
        var to = model.Entities.FirstOrDefault(e => e.Id == toEntity) ?? throw new ValidationException("Choose the 'to' object.");
        if (from.Columns.All(c => c.SourceName != fromColumn) || to.Columns.All(c => c.SourceName != toColumn))
            throw new ValidationException("Choose columns that exist on both objects.");
        if (from.Id == to.Id && fromColumn == toColumn) throw new ValidationException("A column cannot relate to itself.");
        if (model.Relationships.Any(r => r.FromEntityId == from.Id && r.FromColumn == fromColumn && r.ToEntityId == to.Id && r.ToColumn == toColumn))
            throw new ValidationException("That relationship already exists.");
        var rel = new ModelRelationship { FromEntityId = from.Id, FromColumn = fromColumn, ToEntityId = to.Id, ToColumn = toColumn, Origin = RelationshipOrigin.Manual };
        await ComputeEvidenceAsync(model, rel, ct);
        model.Relationships.Add(rel);
        model.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveReviewedRevisionAsync(model, expectedRevision, ct);
        await audit.WriteAsync(user.UserName, "model.relationship-add", model.Name, $"{Describe(model, rel)}; {rel.Evidence?.Summary ?? "no evidence"}", ct: ct);
        return rel;
    }

    /// <summary>Edits the columns of a relationship; evidence is recomputed and the decision reset to Proposed.</summary>
    public async Task EditRelationshipAsync(Guid modelId, Guid relationshipId, string fromColumn, Guid toEntity, string toColumn, CancellationToken ct = default, DateTimeOffset? expectedRevision = null)
    {
        var (user, model) = await LoadForEditAsync(modelId, ct);
        var r = model.Relationships.FirstOrDefault(x => x.Id == relationshipId) ?? throw new NotFoundException("The relationship no longer exists.");
        var from = model.Entities.First(e => e.Id == r.FromEntityId);
        var to = model.Entities.FirstOrDefault(e => e.Id == toEntity) ?? throw new ValidationException("Choose the 'to' object.");
        if (from.Columns.All(c => c.SourceName != fromColumn) || to.Columns.All(c => c.SourceName != toColumn))
            throw new ValidationException("Choose columns that exist on both objects.");
        var before = Describe(model, r);
        r.FromColumn = fromColumn; r.ToEntityId = to.Id; r.ToColumn = toColumn;
        r.Status = RelationshipStatus.Proposed; r.OverrideReason = null; r.DecidedBy = null; r.DecidedAt = null;
        await ComputeEvidenceAsync(model, r, ct);
        model.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveReviewedRevisionAsync(model, expectedRevision, ct);
        await audit.WriteAsync(user.UserName, "model.relationship-edit", model.Name, $"{before} -> {Describe(model, r)}", ct: ct);
    }

    public async Task DeleteRelationshipAsync(Guid modelId, Guid relationshipId, CancellationToken ct = default, DateTimeOffset? expectedRevision = null)
    {
        var (user, model) = await LoadForEditAsync(modelId, ct);
        var r = model.Relationships.FirstOrDefault(x => x.Id == relationshipId) ?? throw new NotFoundException("The relationship no longer exists.");
        if (r.Origin != RelationshipOrigin.Manual) throw new ValidationException("Only manual relationships can be deleted; reject measured or AI ones instead so the decision is kept.");
        model.Relationships.Remove(r);
        await SaveReviewedRevisionAsync(model, expectedRevision, ct);
        await audit.WriteAsync(user.UserName, "model.relationship-delete", model.Name, Describe(model, r), ct: ct);
    }

    /// <summary>
    /// Sends the Data Intelligence Package to the configured LLM. Validated suggestions are stored beside
    /// the current design; nothing is applied until the user applies it. New AI relationships get measured evidence.
    /// </summary>
    public async Task<AiAnalysis> AnalyzeWithAiAsync(Guid modelId, bool includeSampleValues, CancellationToken ct = default, Guid? jobId = null)
    {
        var (user, model) = await LoadForEditAsync(modelId, ct);
        var s = await settings.GetAsync(ct);
        var endpoint = GenAi.LlmEndpoints.For(s, s.WarehouseProfileId, secrets) with { EnableThinking = false };

        var objectProfiles = new Dictionary<Guid, ObjectProfile>();
        foreach (var e in model.Entities)
            if (await profiles.GetAsync(e.ProfileId, ct) is { } p) objectProfiles[e.Id] = p;
        if (objectProfiles.Count != model.Entities.Count)
            throw new ValidationException("A selected object is missing its profile. Re-profile the source before requesting recommendations.");
        var package = BuildPackage(model, objectProfiles, includeSampleValues);
        var catalog = model.Entities.Where(e => objectProfiles.ContainsKey(e.Id))
            .Select(e => new KnownObject(e.ObjectPath, objectProfiles[e.Id].Columns.Select(c => c.Name).ToList())).ToList();

        AiAnalysis ai;
        try { using (GenAi.LlmPurpose.Begin("model recommendation")) ai = await analyzer.AnalyzeAsync(endpoint, package, catalog, ct); }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested)
        {
            await audit.WriteAsync(user.UserName, "model.ai-analyze", model.Name, ex.Message, false, ct);
            throw new ValidationException($"AI analysis failed: {ex.Message}");
        }

        var byPath = model.Entities.ToDictionary(e => e.ObjectPath);
        // Each completed analysis replaces its own evidence; never offer omitted suggestions from an earlier run.
        foreach (var entity in model.Entities)
        {
            entity.SuggestedMeasures=[];
            entity.OperationalAdvice = null;
            entity.AiRole = null; entity.AiName = entity.AiGrain = entity.AiDescription = entity.AiReasoning = null;
            entity.AiConfidence = null;
            foreach (var column in entity.Columns)
            {
                column.AiFriendlyName = column.AiReasoning = null;
                column.AiConfidence = null; column.AiSemantic = null; column.AiAggregation = null;
            }
        }
        model.QualityConcerns.RemoveAll(note => note.StartsWith("AI: ", StringComparison.Ordinal));
        foreach (var t in ai.Tables)
        {
            var e = byPath[t.Object];
            e.SuggestedMeasures=t.SuggestedMeasures;
            e.OperationalAdvice = t.OperationalAdvice;
            e.AiRole = Enum.Parse<EntityRole>(t.Role);
            e.AiName = t.BusinessName.Length > 0 ? t.BusinessName : null;
            e.AiGrain = t.Grain.Length > 0 ? t.Grain : null;
            e.AiConfidence = t.Confidence;
            e.AiReasoning = t.Reasoning;
            e.AiDescription = string.IsNullOrWhiteSpace(t.Description) ? null : t.Description;
        }
        foreach (var c in ai.Columns)
        {
            var col = byPath[c.Object].Columns.FirstOrDefault(x => x.SourceName == c.Column);
            if (col is null) continue;
            col.AiFriendlyName = c.FriendlyName.Length > 0 ? c.FriendlyName : null;
            col.AiSemantic = Enum.Parse<ColumnSemantic>(c.Semantic);
            col.AiAggregation = Enum.Parse<AggregationKind>(c.Aggregation);
            col.AiConfidence = c.Confidence;
            col.AiReasoning = c.Reasoning;
        }
        var added = 0;
        var deferredTupleMembers = new List<string>();
        foreach (var r in ai.Relationships)
        {
            var from = byPath[r.FromObject]; var to = byPath[r.ToObject];
            var existing = model.Relationships.FirstOrDefault(x =>
                (x.FromEntityId == from.Id && x.FromColumn == r.FromColumn && x.ToEntityId == to.Id && x.ToColumn == r.ToColumn)
                || (x.FromEntityId == to.Id && x.FromColumn == r.ToColumn && x.ToEntityId == from.Id && x.ToColumn == r.FromColumn));
            if (existing is not null)
            {
                existing.AiConfidence = r.Confidence;
                existing.AiReasoning = r.Reasoning;
                continue;
            }
            var rel = new ModelRelationship
            {
                FromEntityId = from.Id, FromColumn = r.FromColumn, ToEntityId = to.Id, ToColumn = r.ToColumn,
                Origin = RelationshipOrigin.AI, AiConfidence = r.Confidence, AiReasoning = r.Reasoning,
            };
            await ComputeEvidenceAsync(model, rel, ct);
            // An AI scalar suggestion cannot stand in for a verified compound identity.
            // Preserve independently unique scalar targets as legitimate alternative joins.
            if (rel.Evidence?.ToUnique != true && model.CompositeCandidates.Any(link =>
                link.Status != RelationshipStatus.Rejected && link.Columns.Count > 1 &&
                (link.Source == from.ObjectPath && link.Target == to.ObjectPath && link.Columns.Contains(new(r.FromColumn, r.ToColumn))
                || link.Source == to.ObjectPath && link.Target == from.ObjectPath && link.Columns.Contains(new(r.ToColumn, r.FromColumn)))))
            {
                deferredTupleMembers.Add($"Review the complete composite relationship for {r.FromObject}.{r.FromColumn} and {r.ToObject}.{r.ToColumn}.");
                continue;
            }
            model.Relationships.Add(rel);
            added++;
        }
        model.AiStyle = ai.ModelStyle;
        model.AiStyleReasoning = ai.ModelStyleReasoning;
        foreach (var q in ai.QualityConcerns) if (!model.QualityConcerns.Contains("AI: " + q)) model.QualityConcerns.Add("AI: " + q);
        model.AiNotes = ai.ValidationNotes.Concat(deferredTupleMembers).Distinct().ToList();
        var revision = model.UpdatedAt;
        model.LastAnalysisJob = jobId;
        model.AiAnalyzedAt = DateTimeOffset.UtcNow;
        model.AiModel = ai.Model;
        model.AiSampleValuesShared = includeSampleValues;
        model.UpdatedAt = DateTimeOffset.UtcNow;
        if (!await models.TrySaveRevisionAsync(model, revision, ct)) throw new ValidationException("The model changed during AI analysis. Review the current design before retrying.");
        await audit.WriteAsync(user.UserName, "model.ai-analyze", model.Name,
            $"model {ai.Model}, {ai.Seconds:N1} s; {ai.Tables.Count} tables, {ai.Columns.Count} columns, {ai.Relationships.Count} relationships ({added} new); " +
            $"{ai.ValidationNotes.Count} items dropped by validation; sample values {(includeSampleValues ? "shared" : "withheld")}", ct: ct);
        return ai;
    }

    /// <summary>Applies AI names, roles, grains and column semantics at or above the confidence threshold. Relationships are not touched.</summary>
    public async Task<int> ApplyAiSuggestionsAsync(Guid modelId, double minConfidence, CancellationToken ct = default, DateTimeOffset? reviewedRevision = null, bool approveDeclared = false) =>
        (await ApplyReviewedSuggestionsAsync(modelId, minConfidence, ct, reviewedRevision, approveDeclared)).Changed;

    internal async Task<(int Changed, DateTimeOffset Revision)> ApplyReviewedSuggestionsAsync(Guid modelId, double minConfidence, CancellationToken ct = default, DateTimeOffset? reviewedRevision = null, bool approveDeclared = false)
    {
        var (user, model) = await LoadForEditAsync(modelId, ct);
        if (reviewedRevision.HasValue && model.UpdatedAt != reviewedRevision)
            throw new ValidationException("The model changed since it was reviewed. Reload its recommendations before approving.");
        if (approveDeclared && model.AiAnalyzedAt is null)
            throw new ValidationException("Warehouse recommendations must complete before approval.");
        var revision = model.UpdatedAt;
        var n = await ApplyRecommendationsAsync(model, minConfidence, approveDeclared, user.UserName, ct);
        if (n > 0) model.UpdatedAt = DateTimeOffset.UtcNow;
        if (!await models.TrySaveRevisionAsync(model, revision, ct)) throw new ValidationException("The model changed during approval. Reload the recommendations.");
        await audit.WriteAsync(user.UserName, "model.ai-apply", model.Name, $"{n} changes at confidence ≥ {minConfidence:P0}", ct: ct);
        return (n, model.UpdatedAt);
    }

    private async Task<int> ApplyRecommendationsAsync(DataModel model, double minConfidence, bool approveDeclared,
        string approvedBy, CancellationToken ct)
    {
        var n = 0;
        var evidenceByEntity = new Dictionary<Guid,ObjectProfile>();
        foreach (var e in model.Entities)
        {
            var profile = await profiles.GetAsync(e.ProfileId, ct);
            if (profile!=null) evidenceByEntity[e.Id]=profile;
            if (e.AiConfidence >= minConfidence)
            {
                if (!e.RoleReviewed && e.AiRole is { } role && role != e.Role) { e.Role = role; e.RoleReason = $"AI ({e.AiConfidence:P0}): {e.AiReasoning}"; n++; }
                if (!e.BusinessNameReviewed && e.AiName is { } nm && nm != e.FriendlyName) { e.FriendlyName = nm; n++; }
                if (!e.GrainReviewed && e.AiGrain is { } g && g != e.Grain && profile?.DeclaredSchema?.PrimaryColumns().Count is not > 0)
                { e.Grain = g; n++; }
                if (e.AiDescription is { } description && description != e.Description &&
                    (e.DescriptionSource == "Profile" || e.Description.Length == 0))
                { e.Description = description; e.DescriptionSource = "Approved AI suggestion"; n++; }
            }

            var primary = profile?.DeclaredSchema?.PrimaryColumns() ?? [];
            var foreign = (profile?.DeclaredSchema?.ForeignKeys ?? []).Where(k => !k.Disabled && !k.Untrusted)
                .SelectMany(k => k.Columns).Select(m => m.Source).ToHashSet(StringComparer.Ordinal);
            var profileColumns = profile?.Columns.ToDictionary(c => c.Name, StringComparer.Ordinal);
            foreach (var c in e.Columns)
            {
                var evidence = profileColumns?.GetValueOrDefault(c.SourceName);
                if (c.Semantic==ColumnSemantic.Identifier && evidence!=null && c.AiConfidence>=minConfidence &&
                    ReviewableLabel(model,e,c,profile!,evidence))
                { c.Semantic=ColumnSemantic.Text; c.Aggregation=AggregationKind.None; n++; }
                if(!c.SemanticReviewed && c.Semantic==ColumnSemantic.Identifier && c.AiSemantic==ColumnSemantic.Attribute &&
                    c.AiConfidence>=minConfidence && evidence!=null && !foreign.Contains(c.SourceName) &&
                    ModelAdvisor.HasDescriptiveTextEvidence(evidence,profile?.DeclaredSchema) &&
                    !model.Relationships.Any(r=>(r.FromEntityId==e.Id && r.FromColumn==c.SourceName)||(r.ToEntityId==e.Id && r.ToColumn==c.SourceName)))
                { c.Semantic=ColumnSemantic.Attribute; c.Aggregation=AggregationKind.None; n++; }
                var dateMember = primary.Count>1 && primary.Contains(c.SourceName) &&
                    evidence?.Type.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset;
                if(dateMember && !c.SemanticReviewed)
                {
                    if(c.Semantic!=ColumnSemantic.Date){ c.Semantic=ColumnSemantic.Date; n++; }
                    if(!c.AggregationReviewed && c.Aggregation!=AggregationKind.None){ c.Aggregation=AggregationKind.None; n++; }
                    continue;
                }
                var declaredIdentity = primary.Contains(c.SourceName) && !foreign.Contains(c.SourceName);
                if (declaredIdentity && !c.SemanticReviewed && c.Semantic != ColumnSemantic.Identifier)
                { c.Semantic = ColumnSemantic.Identifier; n++; }
                if (declaredIdentity && !c.AggregationReviewed && c.Semantic == ColumnSemantic.Identifier && c.Aggregation != AggregationKind.CountDistinct)
                { c.Aggregation = AggregationKind.CountDistinct; n++; }
                if(!c.SemanticReviewed && !c.AggregationReviewed && c.Semantic==ColumnSemantic.Identifier &&
                    c.AiSemantic==ColumnSemantic.Measure && c.AiConfidence>=.90 && profile?.IsComplete==true &&
                    e.Role==EntityRole.Fact && primary.Count>0 && !declaredIdentity && !foreign.Contains(c.SourceName) &&
                    evidence?.Type.Type is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal &&
                    e.WatermarkSource!=c.SourceName && c.MeasurementContext==null &&
                    !profile.DeclaredSchema!.Indexes.Any(k=>k.Unique && k.Columns.Any(x=>x.Name==c.SourceName && !x.Included)) &&
                    !DesignRelationships(model).Any(r=>(r.FromEntityId==e.Id && (r.FromColumn==c.SourceName || r.JoinColumns.Any(x=>x.Source==c.SourceName))) ||
                        (r.ToEntityId==e.Id && (r.ToColumn==c.SourceName || r.JoinColumns.Any(x=>x.Target==c.SourceName)))) &&
                    !System.Text.RegularExpressions.Regex.IsMatch(ModelAdvisor.FriendlyName(c.SourceName),@"\b(id|key|number|ref|code|revision|version|sequence)\b",System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                {
                    c.Semantic=ColumnSemantic.Measure;
                    c.Aggregation=e.FactPattern==null && c.AiAggregation==AggregationKind.Sum &&
                        ModelAdvisor.DefaultAggregation(evidence,ColumnSemantic.Measure)==AggregationKind.Sum?AggregationKind.Sum:AggregationKind.None;
                    n++;
                }
                // A profiled integer can start as an attribute. Promote both fields together
                // only when independent transaction, context and key evidence agree.
                if(c.Semantic is ColumnSemantic.Attribute or ColumnSemantic.Measure && c.Aggregation==AggregationKind.None &&
                    profile!=null && evidence!=null && e.WatermarkSource!=c.SourceName &&
                    !foreign.Contains(c.SourceName) && !primary.Contains(c.SourceName) &&
                    ModelAdvisor.SupportedFlow(e,profile,c,evidence))
                {
                    c.Semantic=ColumnSemantic.Measure;
                    c.Aggregation=AggregationKind.Sum;
                    n++;
                    continue;
                }
                var signedPosting = c.Semantic == ColumnSemantic.Measure && profile is not null && evidence is not null &&
                    ModelAdvisor.HasSignedPostingEvidence(e, profile, evidence);
                if (signedPosting && !c.AggregationReviewed && c.Aggregation != AggregationKind.Sum)
                { c.Aggregation = AggregationKind.Sum; n++; }

                if (c.AiConfidence is null || c.AiConfidence < minConfidence) continue;
                if (!c.NameReviewed && c.AiFriendlyName is { } f && f != c.FriendlyName) { c.FriendlyName = f; n++; }
                if (c.Semantic is ColumnSemantic.ForeignKey or ColumnSemantic.Identifier || c.MeasurementContext is not null ||
                    signedPosting || (c.Semantic == ColumnSemantic.Measure && c.Aggregation == AggregationKind.None) ||
                    (profile!=null && evidence!=null && c.AiAggregation==AggregationKind.None &&
                        (ModelAdvisor.SupportedFlow(e,profile,c,evidence) ||
                         ModelAdvisor.PreserveReviewedFlow(e,profile,c,evidence)))) continue;
                if (!c.SemanticReviewed && c.AiSemantic is { } s && s != c.Semantic) { c.Semantic = s; n++; }
                // Changing a non-additive measure to SUM requires an explicit grain and unit decision.
                if (!c.AggregationReviewed && c.AiAggregation is { } a && a != c.Aggregation && a != AggregationKind.Sum) { c.Aggregation = a; n++; }
            }
        }

        if (approveDeclared)
        {
            foreach (var composite in model.CompositeCandidates.Where(c => c.Status == RelationshipStatus.Proposed &&
                c.DeclaredConstraint is not null && c.DistinctTuples > 0 && c.MatchedTuples == c.DistinctTuples && c.OrphanRows == 0))
            {
                composite.Status = RelationshipStatus.Accepted;
                n++;
            }
            foreach (var edge in model.Relationships.Where(r => r.Status == RelationshipStatus.Proposed &&
                (r.Evidence is { Exact: true, Sufficient: true, Coverage: 1, Matched: > 0, DeclaredConstraint: not null } ||
                 ModelAdvisor.VerifiedReference(model,r,evidenceByEntity))))
            {
                var source = model.Entities.Single(e => e.Id == edge.FromEntityId).ObjectPath;
                var target = model.Entities.Single(e => e.Id == edge.ToEntityId).ObjectPath;
                if (model.CompositeCandidates.Any(c => c.Source == source && c.Target == target && c.Status != RelationshipStatus.Rejected))
                    continue;
                edge.Status = RelationshipStatus.Accepted;
                edge.DecidedBy = approvedBy; edge.DecidedAt = DateTimeOffset.UtcNow; n++;
            }
        }
        return n;
    }

    private async Task<PipelineDefinition> GraphVersionAsync(WarehouseGraphBinding pin,CancellationToken ct)
    {
        var pipelines=(PipelineAppService)services.GetService(typeof(PipelineAppService))!;
        await pipelines.GetAsync(pin.PipelineId,ct);
        var repo=(IPipelineVersionRepository)services.GetService(typeof(IPipelineVersionRepository))!;
        var version=(await repo.ListAsync(pin.PipelineId,ct)).SingleOrDefault(x=>x.Version==pin.Version && x.Sha256==pin.PackageHash);
        if(version?.DesignJson==null)throw new ValidationException("The reviewed pipeline version is unavailable. Select a saved version again.");
        return System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(version.DesignJson,Operations.DesignJson.Options)
            ?? throw new ValidationException("Cannot read the reviewed pipeline version.");
    }

    public async Task BindGraphAsync(Guid id,Guid entity,DateTimeOffset revision,Guid target,string schema,
        Guid? pipelineId,int version,CancellationToken ct)
    {
        var (user,model)=await LoadForEditAsync(id,ct);
        if(model.UpdatedAt!=revision)throw new ValidationException("Reload this review before changing its graph.");
        var e=model.Entities.SingleOrDefault(x=>x.Id==entity)??throw new ValidationException("Choose a current entity.");
        if(pipelineId is Guid pid)
        {
            var svc=(PipelineAppService)services.GetService(typeof(PipelineAppService))!;
            var current=await svc.GetAsync(pid,ct);
            if(current.CurrentVersion!=version || version<1)throw new ValidationException("Reload the latest saved pipeline before linking.");
            var repo=(IPipelineVersionRepository)services.GetService(typeof(IPipelineVersionRepository))!;
            var v=(await repo.ListAsync(pid,ct)).SingleOrDefault(x=>x.Version==version)
                ??throw new ValidationException("The pipeline version is unavailable.");
            // Relinking explicitly chooses the saved revision. Read its supported cleans back
            // into the checklist before composing, or a stale checkbox can undo an editor change.
            var binding=new WarehouseGraphBinding(pid,version,v.Sha256,[]);
            var saved=await GraphVersionAsync(binding,ct);
            model.GraphBindings.Remove(entity);
            var plan=(await ComposeAsync(model,target,schema,false,null,ct)).Single(p=>p.Entity.Id==entity && !p.Aggregate);
            var synced=new List<GuidedClean>();
            foreach(var step in saved.Steps)
            {
                // Combined operations, derived columns and side branches stay in the visual graph.
                if(step.Kind!=StepKind.Clean || step.GroupId!=null || step.Columns.Count!=1 ||
                   step.CleanOptions.Count!=0 || step.Id==Guid.Empty || synced.Count>=100) continue;
                var field=saved.Columns.SingleOrDefault(c=>c.Include && c.TargetName==step.Columns[0]);
                if(field==null || !plan.EditableText.Contains(field.SourceName)) continue;
                var op=(step.Trim,step.Case,step.Find) switch {
                    (true,TextCase.None,null)=>"Trim",
                    (false,TextCase.Upper,null)=>"Upper",
                    (false,TextCase.Lower,null)=>"Lower",
                    (false,TextCase.Title,null)=>"Title",
                    (false,TextCase.None,{Length:>0 and <=256}) when step.ReplaceWith is {Length:<=256}=>"Replace",
                    _=>null
                };
                if(op!=null) synced.Add(new(step.Id,field.SourceName,op,step.Find,op=="Replace"?step.ReplaceWith:null,step.Enabled));
            }
            e.Cleaning=synced;
            model.GraphBindings[entity]=binding with {GuidedSteps=synced.Select(c=>c.Id).ToArray()};
            await ComposeAsync(model,target,schema,false,null,ct);
        }
        else model.GraphBindings.Remove(entity);
        model.UpdatedAt=DateTimeOffset.UtcNow;
        await SaveReviewedRevisionAsync(model,revision,ct);
    }

    internal static void ApplyGraph(DataModel model,ModelEntity entity,PipelineDefinition design,
        PipelineDefinition saved,WarehouseGraphBinding pin,List<StepDefinition> cleaning)
    {
        if(saved.WarehouseSemantics?.ModelId!=model.Id || saved.Source.IsQuery ||
           saved.Source.ConnectionId!=entity.ConnectionId || saved.Source.ObjectPath!=entity.ObjectPath ||
           saved.Target.ConnectionId!=design.Target.ConnectionId || saved.Target.Table!=design.Target.Table ||
           saved.Target.Schema.Length==0 || saved.Inputs.Count!=0)
            throw new ValidationException("Link a generated detail pipeline for the same source, model and destination.");
        var approved = saved.Columns.Where(c => c.Include).Select(c => (c.SourceName,c.TargetName,c.TargetType)).ToArray();
        var proposed = design.Columns.Where(c => c.Include).Select(c => (c.SourceName,c.TargetName,c.TargetType)).ToArray();
        // A field appended after approval cannot change projections or grouping in a row-local graph.
        // Keep blocking destructive changes, including key changes with identical names and types.
        var oldColumns=saved.Columns.Where(c=>c.Include).ToArray();
        var nextColumns=design.Columns.Where(c=>c.Include).ToArray();
        var stable=oldColumns.Length<=nextColumns.Length && approved.SequenceEqual(proposed.Take(approved.Length))
            && oldColumns.Zip(nextColumns).All(pair=>pair.First.IsKey==pair.Second.IsKey &&
                pair.First.Nullable==pair.Second.Nullable && pair.First.SourceNullable==pair.Second.SourceNullable);
        var compatible=stable && proposed.Length>approved.Length &&
            saved.Branches.Count==0 && saved.Inputs.Count==0 &&
            saved.Steps.All(s=>s.Kind is StepKind.Filter or StepKind.Clean) &&
            nextColumns.Skip(approved.Length).All(c=>c.SourceNullable==true && c.Nullable && !c.IsKey &&
                c.SourceCanonical==c.TargetType.Type && c.TargetName!=design.WatermarkColumn &&
                !saved.Columns.Any(old=>old.SourceName==c.SourceName || old.TargetName==c.TargetName)) &&
            nextColumns.Select(c=>c.TargetName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==nextColumns.Length;
        if (!stable || (approved.Length!=proposed.Length && !compatible))
        {
            var added = proposed.Except(approved).Select(c => c.SourceName).Take(3);
            var removed = approved.Except(proposed).Select(c => c.SourceName).Take(3);
            var reason = approved.Length > proposed.Length ? "Missing or changed mappings include " + string.Join(", ",removed)
                : approved.Length < proposed.Length ? "New or changed mappings include " + string.Join(", ",added)
                : "Column order, keys, names, nullability or types have changed";
            throw new ValidationException($"Refresh stopped for {design.Target.Table}. {reason}. " +
                $"Review the column mappings against pipeline version {pin.Version}, then approve the updated design before retrying.");
        }
        if(design.Steps.Any(s=>!cleaning.Contains(s)))
            throw new ValidationException("Model-generated merges must be reviewed separately before linking a custom graph.");
        var guided=pin.GuidedSteps.ToHashSet();
        var edits=cleaning.ToDictionary(c=>c.Id);
        var steps=saved.Steps.Select(s=>guided.Contains(s.Id)?edits.GetValueOrDefault(s.Id):s).OfType<StepDefinition>().ToList();
        design.Steps=[..cleaning.Where(c=>!guided.Contains(c.Id)),..steps];
        design.Branches=saved.Branches;
        // Model-owned references are regenerated against the current approved source.
        // Never import arbitrary SQL or a new connection through a pinned graph.
        foreach(var rule in saved.QualityRules.Where(r=>r.Enabled))
        {
            if(rule.Kind==QualityRuleKind.ReferenceExists && design.QualityRules.Any(r=>
                r.Kind==rule.Kind && r.Name==rule.Name && r.Columns.SequenceEqual(rule.Columns) &&
                r.Reference?.ConnectionId==rule.Reference?.ConnectionId &&
                r.Reference?.ObjectPath==rule.Reference?.ObjectPath &&
                r.ReferenceColumns.SequenceEqual(rule.ReferenceColumns) && r.Severity==rule.Severity))
                continue;
            if(rule.Kind is QualityRuleKind.SqlCheck or QualityRuleKind.ReferenceExists ||
               design.QualityRules.Any(r=>r.Id==rule.Id))
                throw new ValidationException($"Review quality rule '{rule.Name}' before linking. External checks and conflicting rules require separate approval.");
            design.QualityRules.Add(rule);
        }
        if(saved.LookbackMinutes!=0 && (design.LoadMode!=LoadMode.Incremental ||
            saved.WatermarkColumn!=design.WatermarkColumn || design.Target.WriteMode!=WriteMode.Upsert))
            throw new ValidationException("Restore the approved incremental watermark and Upsert before linking.");
        design.LookbackMinutes=saved.LookbackMinutes;
        if(design.Branches.Any(b=>b.Enabled) && design.LoadMode!=LoadMode.Full)
            throw new ValidationException("Branched warehouse outputs require a full refresh so every branch receives all rows.");
        foreach(var branch in design.Branches)
        {
            if(branch.Target.ConnectionId!=design.Target.ConnectionId || branch.Target.WriteMode!=WriteMode.Replace ||
               string.IsNullOrWhiteSpace(branch.Target.Table))
                throw new ValidationException("Each warehouse branch must replace a named table on the warehouse connection.");
            branch.Target.Schema=design.Target.Schema;
            branch.Target.Reconcile=branch.Target.ReconcileFailOnMismatch=true;
        }
        foreach(var op in design.Steps.Concat(design.Branches.SelectMany(b=>b.Steps)))
            if(op.Other is {BranchId:null} other && other.ConnectionId==design.Target.ConnectionId &&
               other.ObjectPath.StartsWith(saved.Target.Schema+".",StringComparison.OrdinalIgnoreCase))
                throw new ValidationException("Use a branch input instead of a prior staging table.");
        design.RunInDatabase=false;
        var flow=PipelineAppService.AnalyzeFlow(design);
        if(!flow.Ok)throw new ValidationException(flow.Errors);
        var branches=DataEngineering.Compiler.PipelineCompiler.Branches(design,flow,o=>o.ObjectPath);
        if(branches.Errors.Count>0)throw new ValidationException(branches.Errors);
        if(design.Columns.Where(c=>c.Include).Any(c=>!flow.Final.Any(x=>x.Name==c.TargetName && x.Type==c.TargetType)))
            throw new ValidationException("The graph removes or changes a published column. Preserve the detail contract.");
    }

    public async Task SavePreparationAsync(Guid id, DateTimeOffset revision, Guid target, string schema,
        IReadOnlyList<PreparationChoice> selected, CancellationToken ct, Dictionary<Guid,List<GuidedClean>>? cleaning=null)
    {
        var review=await ReviewWarehouseAsync(id,target,schema,false,ct);
        var model=await GetAsync(id,ct);
        if(review.Revision!=revision || model.UpdatedAt!=revision) throw new ValidationException("Review the current model before applying changes.");
        if(selected.Any(s=>!review.Choices.Any(c=>c.EntityId==s.EntityId && c.Source==s.Source && c.Action==s.Action)))
            throw new ValidationException("This preparation is not supported by full-column evidence.");
        foreach(var e in model.Entities)
            foreach(var c in e.Columns)
            {
                var choice=review.Choices.SingleOrDefault(s=>s.EntityId==e.Id && s.Source==c.SourceName);
                if(choice is null) continue;
                var enabled=selected.Any(s=>s.EntityId==e.Id && s.Source==c.SourceName);
                c.ApprovedPreparation=enabled ? choice.Action : null;
                c.DeclinedPreparation=enabled ? null : choice.Action;
            }
        if(cleaning!=null)
        {
            var ids=new HashSet<Guid>();
            foreach(var (key,ops) in cleaning)
            {
                if(!review.EditableText.TryGetValue(key,out var fields) || ops is null || ops.Count>100)
                    throw new ValidationException("Review the table and its cleaning steps.");
                foreach(var op in ops)
                    if(op is null || op.Id==Guid.Empty || !ids.Add(op.Id) || !fields.Contains(op.Source) ||
                       op.Operation is not ("Trim" or "Upper" or "Lower" or "Title" or "Replace") ||
                       op.Find?.Length>256 || op.Replacement?.Length>256 ||
                       op.Operation=="Replace" && (string.IsNullOrEmpty(op.Find) || op.Replacement is null))
                        throw new ValidationException("Check the cleaning operation, column and replacement text.");
                model.Entities.Single(e=>e.Id==key).Cleaning=ops;
            }
            // Validate against the already composed review. Raw profiles may classify numeric or
            // ISO text as codes before the reviewed semantic recommendations are applied.
            if(cleaning.Any(pair=>pair.Value.Any(op=>selected.Any(s=>s.EntityId==pair.Key &&
                s.Source==op.Source && s.Action!="Trim"))))
                throw new ValidationException("Remove text steps before converting this column to a date or number.");
        }
        await SaveDesignCoreAsync(model,ct,revision,true);
    }

    public async Task SaveAnalyticsAsync(Guid id,DateTimeOffset revision,AnalyticalPreferences input,CancellationToken ct)
    {
        var (user,model)=await LoadForEditAsync(id,ct);
        if(model.UpdatedAt!=revision)throw new ValidationException("Reload the current warehouse before changing summaries.");
        if(input==null || !SummaryAdvisor.Usages.Contains(input.Usage) || input.Selections==null ||
            input.Selections.Any(s=>s==null || s.Dimensions==null || s.Levels==null || !model.Entities.Any(e=>e.Id==s.EntityId)) ||
            input.Selections.Select(s=>s.EntityId).Distinct().Count()!=input.Selections.Count)
            throw new ValidationException("Invalid analytical selections.");
        if(model.AiAnalyzedAt.HasValue)await ApplyRecommendationsAsync(model,0.7,true,user.UserName,ct);
        foreach(var selection in input.Selections)
        {
            var fact=model.Entities.Single(e=>e.Id==selection.EntityId);
            if(fact.Role!=EntityRole.Fact)throw new ValidationException("Only facts can be summarized.");
            if(selection.Formulas==null || selection.Formulas.Any(f=>f==null) ||
                (selection.Formulas.Length>0 && (input.Usage=="Detail" || selection.Levels.Length==0)))
                throw new ValidationException("Choose a summary level before approving calculations.");
            var profile=await profiles.GetAsync(fact.ProfileId,ct);
            var advice=SummaryAdvisor.Plan(fact,profile,input);
            var outputs=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"Row_Count"};
            foreach(var f in selection.Formulas)
            {
                if(!outputs.Add(f.Output) || !(f.Distinct?advice.DistinctInputs:advice.NumericInputs).Contains(f.Value)
                    || (f.Snapshot && f.By!=advice.Date) || (!f.Snapshot && !f.Distinct && !advice.NumericInputs.Contains(f.By)))
                    throw new ValidationException("Choose distinct output names and fields from this fact.");
                try { f.Validate(name=>profile!.Columns.Single(c=>c.Name==name).Type.Type); }
                catch(InvalidOperationException ex){ throw new ValidationException(ex.Message); }
            }
        }
        if(input.Usage=="SummaryOnly")
        {
            if(!input.ApproveDetailLoss) throw new ValidationException("Confirm the loss of drill-through before publishing summaries alone.");
            var facts=model.Entities.Where(e=>e.Role==EntityRole.Fact).ToList();
            if(facts.Count==0 || facts.Any(e=>!input.Selections.Any(s=>s.EntityId==e.Id && s.Levels.Length>0)))
                throw new ValidationException("Select at least one summary for every fact.");
        }
        model.Analytics=input;
        model.UpdatedAt=DateTimeOffset.UtcNow;
        await SaveReviewedRevisionAsync(model,revision,ct);
        await audit.WriteAsync(user.UserName,"model.analytics",model.Name,input.Usage,ct:ct);
    }

    public async Task<WarehouseWorkflowReview> ReviewWarehouseAsync(Guid id, Guid target, string schema,
        bool aggregates, CancellationToken ct = default)
    {
        var (user, model) = await LoadForEditAsync(id, ct);
        if (target == Guid.Empty) throw new ValidationException("Select a destination to preview the warehouse.");
        var connectionService = (DataEngineering.Application.Connections.ConnectionAppService)services.GetService(typeof(DataEngineering.Application.Connections.ConnectionAppService))!;
        if (!(await connectionService.GetAsync(target, ct)).CanWrite) throw new ValidationException("A writable destination is required.");
        if (model.AiAnalyzedAt.HasValue) await ApplyRecommendationsAsync(model, 0.7, true, user.UserName, ct);
        var plans = await ComposeAsync(model, target, schema, aggregates, null, ct,reviewOnly:true);
        var (order, notes) = DataEngineering.Application.Operations.ScenarioAppService.Order(plans.Select(p => p.Design).ToList());
        return new(1, id, model.UpdatedAt, model.AiModel, model.Style.ToString(), order.Select(design =>
        {
            var semantics = design.WarehouseSemantics;
            return new WarehouseLoadReview(design.Source.ObjectPath, design.Target.Schema, design.Target.Table,
                semantics?.Role ?? "", semantics?.Grain ?? "", design.LoadMode.ToString(), design.Target.WriteMode.ToString(),
                design.WatermarkColumn, design.Columns.Where(c => c.Include).Select(c =>
                    new WarehouseMappingReview(c.SourceName, c.TargetName, c.TargetType.ToString(), c.IsKey, c.Trim && c.TargetType.Type == CanonicalType.String)).ToList(),
                design.Steps.Where(s => s.Enabled).Select(s => s.Name).ToList(),
                design.QualityRules.Select(r => r.Name).ToList(), semantics?.ProfileFindings ?? [],
                semantics?.Relationships ?? []) { OperationalAdvice = semantics?.OperationalAdvice };
        }).ToList(), notes, model.QualityConcerns){
            EditableText=plans.Where(p=>!p.Aggregate).ToDictionary(p=>p.Entity.Id,p=>p.EditableText),
            GraphBindings=model.GraphBindings,
            BranchOutputs=plans.Where(p=>p.Design.Branches.Any(b=>b.Enabled)).ToDictionary(p=>p.Entity.Id,p=>p.Design.Branches.Where(b=>b.Enabled).Select(b=>b.Target.Table).ToArray()),
            Cleaning=plans.Where(p=>!p.Aggregate).ToDictionary(p=>p.Entity.Id,p=>p.Entity.Cleaning),
            Choices=plans.SelectMany(p=>p.Choices).ToList(),Usage=model.Analytics?.Usage??"Both",
            Summaries=plans.Select(p=>p.Advice).OfType<SummaryAdvice>().ToList()};
    }

    private static string ProfileDescription(ColumnProfile column, ColumnSemantic role, string? context, ModelEntity entity)
    {
        var display = ModelAdvisor.FriendlyName(column.Name);
        if (context is not null)
            return $"{display} qualifies measures on {entity.FriendlyName}. Group measures by this {context} unless an approved conversion is available.";
        if (role == ColumnSemantic.ForeignKey)
            return $"{display} is a candidate reference on {entity.FriendlyName}. Use the approved relationship for its target and cardinality.";
        if (role == ColumnSemantic.Measure)
            return $"{display} is a numeric measure at the grain of {entity.FriendlyName}.";
        if (role == ColumnSemantic.Date)
            return $"{display} is a {column.Type} temporal attribute of {entity.FriendlyName}.";
        return $"{display} is a {column.Type} {role.ToString().ToLowerInvariant()} from {entity.ObjectPath}.{column.Name}.";
    }
    private static List<ModelRelationship> StructuralRelationships(DataModel model)
    {
        var allEdges = DesignRelationships(model);
        return allEdges.Where(r => r.Evidence?.AmbiguousIdentity != true &&
            (r.JoinColumns.Count > 0 || !allEdges.Any(other => other.Id != r.Id && other.FromEntityId == r.FromEntityId &&
                other.FromColumn == r.FromColumn && other.ToEntityId != r.ToEntityId))).ToList();
    }

    public static (ModelStyle Style, string Reason) RecommendCurrentStyle(DataModel model) =>
        ModelAdvisor.SuggestStyle(model.Entities, StructuralRelationships(model));

    public async Task<DataModel> RecomputeStyleAsync(Guid modelId, CancellationToken ct = default, DateTimeOffset? expectedRevision = null)
    {
        var (_, model) = await LoadForEditAsync(modelId, ct);
        (model.Style, model.StyleReason) = RecommendCurrentStyle(model);
        model.UpdatedAt = DateTimeOffset.UtcNow;
        await SaveReviewedRevisionAsync(model, expectedRevision, ct);
        return model;
    }

    public async Task DeleteAsync(Guid modelId, CancellationToken ct = default)
    {
        var (user, model) = await LoadForEditAsync(modelId, ct);
        await models.DeleteAsync(model.Id, ct);
        await audit.WriteAsync(user.UserName, "model.delete", model.Name, ct: ct);
    }

    public static DataIntelligencePackage BuildPackage(DataModel model, IReadOnlyDictionary<Guid, ObjectProfile> profilesByEntity, bool includeSamples)
    {
        static string Trunc(string s, int n) => s.Length <= n ? s : s[..n] + "…";
        var objects = model.Entities.Where(e => profilesByEntity.ContainsKey(e.Id)).Select(e =>
        {
            var p = profilesByEntity[e.Id];
            var declared = p.DeclaredSchema?.Columns.ToDictionary(column => column.Name, StringComparer.Ordinal);
            var cols = p.Columns.Select(c =>
            {
                var sensitive = c.Is(ColumnFlags.Sensitive);
                return new DipColumn(c.Name, c.Type.ToString(), Math.Round(c.NullPct, 4), c.Distinct, c.Unique,
                    sensitive ? null : c.Min, sensitive ? null : c.Max, sensitive ? null : c.Mean,
                    Enum.GetValues<ColumnFlags>().Where(f => f != ColumnFlags.None && c.Is(f)).Select(f => f.ToString()).ToList(),
                    includeSamples && !sensitive ? c.TopValues.Take(3).Select(v => Trunc(v.Value, 40)).ToList() : null)
                {
                    CatalogDescription = !sensitive && declared?.GetValueOrDefault(c.Name)?.Description is { Length: > 0 } description
                        ? Trunc(description, 500) : null
                };
            }).ToList();
            return new DipObject(p.ObjectPath, p.RowsScanned, p.IsComplete, Math.Round(p.DuplicatePct, 4), cols) { RefreshEvidence = e.RefreshReason, ChangeMarker = e.WatermarkSource, QualityEvidence = e.ProfileFindings, DeclaredPrimaryKey = p.DeclaredSchema?.PrimaryColumns() ?? [], CatalogDescription = p.DeclaredSchema?.Description is { Length: > 0 } text ? Trunc(text, 500) : null };
        }).ToList();
        var names = model.Entities.ToDictionary(e => e.Id, e => e.ObjectPath);
        var rels = DesignRelationships(model).Where(r => r.Status != RelationshipStatus.Rejected && r.Evidence is not null)
            .Select(r => new DipRelationship($"{names[r.FromEntityId]}.{r.FromColumn}", $"{names[r.ToEntityId]}.{r.ToColumn}",
                r.Evidence!.Coverage, r.Evidence.Cardinality.ToString(), r.Evidence.ToUnique) {
                    Members = r.JoinColumns.Count > 0 ? r.JoinColumns : [new(r.FromColumn,r.ToColumn)],
                    DeclaredConstraint = r.Evidence.DeclaredConstraint, Exact = r.Evidence.Exact,
                    OrphanRows = r.Evidence.OrphanRows, NullRows = r.Evidence.NullRows, ReviewStatus = r.Status.ToString()
                }).ToList();
        var purpose = string.IsNullOrWhiteSpace(model.Description)
            ? "Recommend an analytics model (facts, dimensions, keys, measures, friendly names) for these source objects."
            : Trunc(model.Description, 2000);
        return new(purpose, objects, rels, includeSamples);
    }

    public static string Describe(DataModel m, ModelRelationship r)
    {
        var f = m.Entities.FirstOrDefault(e => e.Id == r.FromEntityId)?.ObjectPath ?? "?";
        var t = m.Entities.FirstOrDefault(e => e.Id == r.ToEntityId)?.ObjectPath ?? "?";
        return $"{f}.{r.FromColumn} → {t}.{r.ToColumn}";
    }

    private async Task ComputeEvidenceAsync(DataModel model, ModelRelationship r, CancellationToken ct)
    {
        r.Evidence = null;
        r.Confidence = 0;
        var from = model.Entities.First(e => e.Id == r.FromEntityId);
        var to = model.Entities.First(e => e.Id == r.ToEntityId);
        var fp = await profiles.GetAsync(from.ProfileId, ct);
        var tp = await profiles.GetAsync(to.ProfileId, ct);
        var fc = fp?.Columns.FirstOrDefault(c => c.Name == r.FromColumn);
        var tc = tp?.Columns.FirstOrDefault(c => c.Name == r.ToColumn);
        if (fp is null || tp is null || fc is null || tc is null || !fc.HasValueSet || !tc.HasValueSet) return;
        var fs = await profiles.LoadValueSetAsync(fp.Id, fc.Name, ct);
        var ts = await profiles.LoadValueSetAsync(tp.Id, tc.Name, ct);
        if (fs is null || ts is null) return;
        var po = new ProfiledObject(fp, _ => null);
        var pt = new ProfiledObject(tp, _ => null);
        r.Evidence = RelationshipFinder.Evidence(fp, fc, fs, tp, tc, ts, RelationshipFinder.NameScore(po, fc, pt, tc));
        r.Confidence = RelationshipFinder.Score(r.Evidence);
    }

    private async Task<ProfiledObject> ProfiledAsync(ObjectProfile p, CancellationToken ct)
    {
        var sets = new Dictionary<string, ulong[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in p.Columns.Where(c => c.HasValueSet))
            if (await profiles.LoadValueSetAsync(p.Id, c.Name, ct) is { } set) sets[c.Name] = set;
        return new(p, col => sets.GetValueOrDefault(col));
    }

    private async Task SaveReviewedRevisionAsync(DataModel model, DateTimeOffset? expectedRevision, CancellationToken ct)
    {
        if (expectedRevision is { } revision)
        {
            if (!await models.TrySaveRevisionAsync(model, revision, ct))
                throw new ValidationException("The model changed. Reload before saving your edits.");
        }
        else await models.SaveAsync(model, ct);
    }

    private async Task<(AppUser User, DataModel Model)> LoadForEditAsync(Guid id, CancellationToken ct)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var model = await GetAsync(id, ct);
        if (model.OwnerId != user.Id && !RolePermissions.Has(user.Role, Permission.ManageAllConnections))
            throw new AccessDeniedException($"Only the owner ({model.OwnerName}) or an administrator can change '{model.Name}'.");
        return (user, model);
    }
}
