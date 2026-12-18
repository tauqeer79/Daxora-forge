using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Connections;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Application.Modeling;

/// <summary>Trusted service configuration. End users never select a worker or receive its credentials.</summary>
public sealed record WarehouseWorkerOptions(string Pool = "", bool Analysis = true, bool Publication = true, bool External = false)
{
    public bool Accepts(ProfileJob job) =>
        string.Equals(job.WorkerPool, Pool, StringComparison.OrdinalIgnoreCase) &&
        (job.GenerationModelId.HasValue ? Publication : Analysis);
}

public sealed class ProfileJob
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string WorkerPool { get; init; } = "";
    public string? WorkerInstance { get; set; }
    public bool CatalogOnly { get; init; }
    public Guid OwnerId { get; init; }
    public Guid ConnectionId { get; init; }
    public List<string> Paths { get; init; } = [];
    public long? MaxRows { get; init; }
    public Dictionary<Guid,CandidateCheckpoint> CandidateChecks { get; init; } = [];
    public List<Guid> ProfileIds { get; init; } = [];
    public RunStatus Status { get; set; } = RunStatus.Queued;
    public DateTimeOffset Submitted { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LeaseUntil { get; set; }
    public Guid Lease { get; set; }
    public int Attempts { get; set; }
    public Guid? GenerationModelId { get; init; }
    public DateTimeOffset? DesignRevision { get; init; }
    public Guid TargetConnectionId { get; init; }
    public string TargetSchema { get; init; } = "";
    public string? RefreshCron { get; set; }
    public int HistoryHours { get; set; }
    public DateTimeOffset? HistoryDue { get; set; }
    public bool RecentOnly { get; set; }
    public DateTimeOffset? RefreshDue { get; set; }
    public DateTimeOffset? ScheduledFor { get; init; }
    public bool IncludeAggregates { get; init; }
    public bool ActivationStarted { get; set; }
    public Guid? PreviousPublicationId { get; init; }
    public string? StagingSchema { get; set; }
    public bool PublishApproved { get; init; }
    public Guid? ScenarioId { get; set; }
    public PublishedWarehouse? Publication { get; set; }
    public string Progress { get; set; } = "";
    public DateTimeOffset? NextCheck { get; set; }
    public List<PipelineDefinition>? Drafts { get; set; }
    public Dictionary<Guid,WarehouseDeltaAudit> DeltaAudits { get; set; }=[];
    public Dictionary<Guid,long> PlanningInventoryRows { get; set; }=[];
    public Dictionary<Guid,string> DeltaStarts { get; set; } = [];
    public List<Guid> GeneratedPipelines { get; init; } = [];
    public Guid? AnalysisModelId { get; init; }
    public bool ShareAnalysisSamples { get; init; }
    public string? ModelName { get; init; }
    public string ModelDescription { get; init; } = "";
    public List<ObjectRef> ModelObjects { get; init; } = [];
    public bool Reprofile { get; init; }
    public bool AnalyzeAfterDiscovery { get; init; }
    public Guid? ModelId { get; set; }
    public string Error { get; set; } = "";
}

public sealed record CandidateCheckpoint(int Checked, List<CompositeLink> Findings)
{
    public int AlgorithmVersion { get; init; }
}

internal sealed record CandidateProgress(Dictionary<Guid,CandidateCheckpoint> Saved,
    Func<Guid,CandidateCheckpoint,CancellationToken,Task> Save);

public interface IProfileJobStore
{
    Task SaveAsync(ProfileJob job, CancellationToken ct);
    Task<ProfileJob?> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<ProfileJob>> ListAsync(Guid owner, CancellationToken ct);
    Task<ProfileJob?> ChangeAsync(Func<IReadOnlyCollection<ProfileJob>, ProfileJob?> change, CancellationToken ct);
}

public sealed class ProfileJobs(IProfileJobStore jobs, ProfilingAppService profiler, ModelAppService models, IProfileStore profiles, AccessGuard guard, PipelineAppService pipelines, IPipelineRepository pipelineStore, DeploymentAppService deployments, ScenarioAppService scenarios, RunAppService runs, IConnectionRepository connectionStore, ConnectionAppService connections, IConnectorRegistry connectors, IWatermarkRepository watermarks, ISharedState shared, WarehouseWorkerOptions? routing = null)
{
    private readonly WarehouseWorkerOptions worker = routing ?? new();
    private static readonly string Instance = $"{Environment.MachineName}/{Environment.ProcessId}/{Guid.NewGuid():N}";
    public async Task<ProfileJob> SubmitAsync(Guid connectionId, IReadOnlyList<string> paths, long? maxRows, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (paths.Count == 0 || paths.Any(string.IsNullOrWhiteSpace) || maxRows <= 0 || connectionId == Guid.Empty)
            throw new ValidationException("Select a source and one or more objects with a positive sample size or all rows.");
        var job = new ProfileJob { WorkerPool=worker.Pool, OwnerId = user.Id, ConnectionId = connectionId, Paths = paths.Distinct(StringComparer.Ordinal).ToList(), MaxRows = maxRows };
        await jobs.SaveAsync(job, ct);
        return job;
    }

    public async Task<ProfileJob> SubmitModelAsync(string name, string description, IReadOnlyList<ObjectRef> objects,
        long? maxRows, bool reprofile, CancellationToken ct = default, bool analyzeAfterDiscovery = false, Guid destination = default, string schema = "")
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (string.IsNullOrWhiteSpace(name) || objects.Count == 0 || objects.Any(o => o.ConnectionId == Guid.Empty || string.IsNullOrWhiteSpace(o.Path))
            || objects.Select(o => o.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != objects.Count || maxRows <= 0)
            throw new ValidationException("Choose a model name and one or more distinct objects.");
        if (destination != Guid.Empty && !(await connections.GetAsync(destination, ct)).CanWrite)
            throw new ValidationException("Choose a writable destination connection.");
        if (analyzeAfterDiscovery && !await models.LlmConfiguredAsync(ct)) throw new ValidationException("Configure the warehouse model before requesting AI recommendations.");
        var job = new ProfileJob
        {
            WorkerPool=worker.Pool,
            AnalyzeAfterDiscovery = analyzeAfterDiscovery, TargetConnectionId = destination, TargetSchema = schema.Trim(),
            OwnerId = user.Id,
            ModelName = name.Trim(),
            ModelDescription = description,
            ModelObjects = objects.ToList(),
            Paths = objects.Select(o => o.Path).ToList(),
            MaxRows = maxRows,
            Reprofile = reprofile
        };
        await jobs.SaveAsync(job, ct);
        return job;
    }

    public async Task<ProfileJob> ApproveWarehouseAsync(Guid modelId, DateTimeOffset revision, Guid target, string schema, bool aggregates, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManageSchedules, ct);
        await guard.RequireAsync(Permission.RunPipelines, ct);
        var applied = await models.ApplyReviewedSuggestionsAsync(modelId, 0.7, ct, revision, approveDeclared: true);
        return await SubmitGenerationAsync(modelId, target, schema, aggregates, ct, publishApproved: true, reviewedRevision: applied.Revision);
    }

    public async Task<ProfileJob> RefreshPublishedAsync(Guid publicationId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var approved = await jobs.GetAsync(publicationId, ct);
        if (approved?.OwnerId != user.Id || approved.Status != RunStatus.Succeeded || approved.Publication is null ||
            approved.StagingSchema is null || approved.GenerationModelId is not Guid model)
            throw new ValidationException("Select a completed versioned warehouse publication to refresh.");
        return await SubmitGenerationAsync(model, approved.TargetConnectionId, approved.TargetSchema, approved.IncludeAggregates,
            ct, publishApproved: true, reviewedRevision: approved.DesignRevision, previousPublicationId: publicationId);
    }

    public async Task<ProfileJob> SubmitGenerationAsync(Guid modelId, Guid target, string schema, bool aggregates, CancellationToken ct=default, bool publishApproved = false, DateTimeOffset? reviewedRevision = null, Guid? previousPublicationId = null)
    {
        var user=await guard.RequireAsync(Permission.ManagePipelines,ct);
        var model=await models.GetAsync(modelId,ct);
        if (reviewedRevision.HasValue && reviewedRevision != model.UpdatedAt) throw new ValidationException("The approved model revision changed. Review it again.");
        if (publishApproved)
        {
            await guard.RequireAsync(Permission.ManageSchedules, ct);
            await guard.RequireAsync(Permission.RunPipelines, ct);
            if (model.AiAnalyzedAt is null) throw new ValidationException("Review a complete warehouse analysis before publishing.");
        }
        if (target == Guid.Empty || !(await connections.GetAsync(target, ct)).CanWrite) throw new ValidationException("Choose a writable destination connection.");
        var job=new ProfileJob { WorkerPool=worker.Pool, PreviousPublicationId=previousPublicationId,OwnerId=user.Id,GenerationModelId=model.Id,DesignRevision=model.UpdatedAt,ModelName=model.Name,
            TargetConnectionId=target,TargetSchema=schema.Trim(),IncludeAggregates=aggregates,PublishApproved=publishApproved };
        if (publishApproved)
        {
            var destination = await connectionStore.GetAsync(target, ct) ?? throw new NotFoundException("Destination unavailable.");
            if (connectors.Get(destination.ConnectorKey) is IAtomicWarehousePublisher)
                job.StagingSchema = "dx_stage_" + job.Id.ToString("N");
            else if (model.Entities.Count > 1 || aggregates || model.IncludeCalendar)
                throw new ValidationException("This destination cannot atomically activate a multi-table warehouse. Choose a PostgreSQL or SQL Server publication destination.");
        }
        return (await jobs.ChangeAsync(all =>
        {
            if (publishApproved && all.Any(j => (j.AnalysisModelId == modelId || j.AnalyzeAfterDiscovery && j.ModelId == modelId) &&
                    j.Status != RunStatus.Succeeded && j.Submitted >= model.AiAnalyzedAt))
                throw new ValidationException("The latest requested warehouse analysis is pending or unsuccessful. Complete it before approving publication.");
            if(previousPublicationId is Guid previous)
            {
                var root=all.Single(x=>x.Id==previous);
                job.RefreshCron=root.RefreshCron;
                // A manual run is a complete history check, not a request to reset the policy.
                job.HistoryHours=root.HistoryHours;
                job.HistoryDue=root.HistoryDue;
                if (all.Any(x=>SameWarehouse(x,root) && x.Status is RunStatus.Queued or RunStatus.Running &&
                    (x.OwnerId!=user.Id || x.PreviousPublicationId!=previous)))
                    throw new ValidationException("A publication is already using this warehouse. Open its progress before retrying.");
                if(all.Any(x=>SameWarehouse(x,root) && x.Publication?.ValidatedAt>root.Publication?.ValidatedAt))
                    throw new ValidationException("Open the latest successful version before refreshing.");
            }
            return all.FirstOrDefault(j => j.OwnerId == user.Id && j.GenerationModelId == modelId &&
                j.DesignRevision == job.DesignRevision && j.TargetConnectionId == target && j.TargetSchema == job.TargetSchema &&
                j.IncludeAggregates == aggregates && j.PublishApproved == publishApproved && j.PreviousPublicationId == previousPublicationId &&
                (j.Status is RunStatus.Queued or RunStatus.Running || publishApproved && j.Status == RunStatus.Succeeded)) ?? job;
        }, ct))!;
    }
    public async Task<ProfileJob> SubmitAnalysisAsync(Guid modelId, bool shareSamples, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines,ct);
        var model = await models.GetAsync(modelId,ct);
        if (!await models.LlmConfiguredAsync(ct)) throw new ValidationException("Configure the analysis provider first.");
        var job = new ProfileJob { WorkerPool=worker.Pool, OwnerId=user.Id, AnalysisModelId=modelId, ModelName=model.Name,
            ShareAnalysisSamples=shareSamples };
        var saved = await jobs.ChangeAsync(all => all.FirstOrDefault(j=>j.OwnerId==user.Id && j.AnalysisModelId==modelId &&
            j.ShareAnalysisSamples==shareSamples && j.Status is RunStatus.Queued or RunStatus.Running) ?? job,ct);
        return saved!;
    }
    // Keep the existing object-list response while the connector runs outside Kestrel.
    // A lost browser request never cancels a claim. Reconnecting clients can join an active scan.
    public async Task<DiscoveryResult> DiscoverObjectsAsync(Guid connectionId, CancellationToken ct)
    {
        if (!worker.External) return await connections.DiscoverAsync(connectionId, ct);
        var user = await guard.RequireAsync(Permission.TestConnections, ct);
        var source = await connections.GetAsync(connectionId,ct);
        if (!source.CanRead || source.IsDisabled) throw new ValidationException("Select an enabled readable source.");
        var job = await jobs.ChangeAsync(all => all.FirstOrDefault(x=>x.CatalogOnly && x.ConnectionId==connectionId &&
            x.OwnerId==user.Id && x.WorkerPool==worker.Pool && x.Status is RunStatus.Queued or RunStatus.Running)
            ?? new ProfileJob { CatalogOnly=true, OwnerId=user.Id, ConnectionId=connectionId, WorkerPool=worker.Pool },ct);
        var until = DateTimeOffset.UtcNow.AddMinutes(6);
        while (job != null && job.Status is RunStatus.Queued or RunStatus.Running)
        {
            if (DateTimeOffset.UtcNow >= until)
                throw new ValidationException("Discovery is still queued or running. Check the analysis service and retry.");
            await Task.Delay(500,ct);
            job = await jobs.GetAsync(job.Id,ct);
        }
        if (job?.Status!=RunStatus.Succeeded || job.OwnerId!=user.Id)
            throw new ValidationException(job?.Error is {Length:>0} reason ? reason : "Discovery did not complete.");
        await guard.RequireAsync(Permission.TestConnections,ct);
        var current = await connections.GetAsync(connectionId,ct);
        if (!current.CanRead || current.IsDisabled) throw new ValidationException("Source access changed during discovery.");
        var json=await shared.GetAsync("catalog-result:"+job.Id.ToString("N"),ct);
        return (json==null ? null : System.Text.Json.JsonSerializer.Deserialize<DiscoveryResult>(json))
            ?? throw new ValidationException("Discovery result expired. Please refresh.");
    }

    public async Task<IReadOnlyList<ProfileJob>> MineAsync(CancellationToken ct = default, Guid? includeJob = null)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var recent = await jobs.ListAsync(user.Id, ct);
        if (includeJob is not Guid id || recent.Any(j => j.Id == id)) return recent;
        var older = await jobs.GetAsync(id, ct);
        return older is { CatalogOnly: false } && older.OwnerId == user.Id ? [.. recent, older] : recent;
    }

    public async Task<PublishedWarehouse> PublicationAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var job = await jobs.GetAsync(id, ct);
        if (job?.Status != RunStatus.Succeeded || job.Publication is not { } publication)
            throw new NotFoundException("The verified warehouse publication is unavailable.");
        foreach (var table in publication.Tables) await runs.GetAsync(table.RunId, ct);
        return publication;
    }

    private async Task<long?> DeltaAsync(ProfileJob job, PipelineDefinition d, Guid? previous, string? high, CancellationToken ct, WarehouseDeltaAudit? audit=null)
    {
        if(job.StagingSchema is null || d.LoadMode!=LoadMode.Incremental || d.Target.WriteMode!=WriteMode.Upsert ||
           !WarehouseDeltaAudit.CanCompareTrimSteps(d) || !d.Columns.Any(c=>c.Include && c.IsKey) || d.WatermarkColumn is null) return null;
        var keys=d.Columns.Where(c=>c.Include && c.IsKey).ToArray();
        var marker=d.Columns.Single(c=>c.Include && c.TargetName==d.WatermarkColumn);
        if(keys.Contains(marker) || keys.Any(k=>k.TargetType.Type is not (CanonicalType.Int32 or CanonicalType.Int64)) ||
            marker.TargetType.Type is not (CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.DateTime)) return null;
        if(high!=null)
        {
            try { _ = DataEngineering.Transformations.Watermarks.Parse(high,marker.TargetType.Type); }
            catch(Exception ex) when(ex is FormatException or OverflowException) { return null; }
        }
        var view=await connections.GetAsync(d.Source.ConnectionId,ct);
        if(!view.CanRead || !(await connections.GetAsync(job.TargetConnectionId,ct)).CanWrite)
            throw new ValidationException("Refresh access unavailable.");
        var src=await connectionStore.GetAsync(d.Source.ConnectionId,ct);
        var dst=await connectionStore.GetAsync(job.TargetConnectionId,ct);
        if(src==null || dst==null || connectors.Get(dst.ConnectorKey) is not IWarehouseDelta engine) return null;
        if(d.Steps.Any(s=>s.Enabled) && (src.ConnectorKey!="postgresql" || dst.ConnectorKey!="postgresql")) return null;
        return await engine.CheckDeltaFromAsync(connectors.Get(src.ConnectorKey),connections.BuildContext(src,TimeSpan.FromMinutes(5)),
            connections.BuildContext(dst,TimeSpan.FromMinutes(5)),d,job.Id,previous,high,ct,audit);
    }

    private async Task<PublishedWarehouse> VerifyPublicationAsync(ProfileJob job, ScenarioExecution execution, CancellationToken ct)
    {
        var manifests = new List<PublishedWarehouseManifest>();
        var checks = new List<PublishedReferenceCheck>();
        var byStep = execution.Steps.GroupBy(step => step.Index).Select(group => group.Last()).ToList();
        foreach (var step in byStep)
        {
            if (step.RunId is not Guid runId) throw new ValidationException("A warehouse load has no execution receipt.");
            var table = await runs.WarehouseManifestAsync(runId, ct);
            if (table.Reconciled != true) throw new ValidationException($"A passing reconciliation receipt is required for {table.DestinationTable}.");
            if (table.RowsRejected != table.QuarantinedRows) throw new ValidationException($"Unaccounted rejected rows prevent publication of {table.DestinationTable}.");
            if(job.DeltaStarts.TryGetValue(table.PipelineId,out var start))
            {
                var d=job.Drafts!.Single(p=>p.Id==table.PipelineId);
                var audit=job.DeltaAudits.GetValueOrDefault(table.PipelineId);
                var complete=await DeltaAsync(job,d,null,null,ct,audit) ?? throw new ValidationException("Incremental validation unavailable.");
                table=table with { PatchDepth=audit?.SparseStage==true ? 1 : 0, DeltaWrites=table.RowsWritten, RowsWritten=complete, ControlMeasure=audit?.ControlMeasure,PeriodControls=audit?.PeriodControls,RecentOnly=audit?.FilteredAfter!=null, HistoricalRepairRows=audit?.RepairedRows, StagingCopyRows=audit?.StagedRows,
                    InventoryRowsScanned=job.PlanningInventoryRows.TryGetValue(table.PipelineId,out var scanned) ? scanned+(audit is {SparseStage:true} or {FilteredAfter:not null} ? audit.VerifiedInventoryRows : complete) : null, StartedAfter=start,
                    Watermark=string.IsNullOrEmpty(table.Watermark)?start:table.Watermark };
            }
            var plan=job.Drafts?.SingleOrDefault(p=>p.Id==table.PipelineId);
            if(job.Drafts?.Count==1 && plan?.LoadMode==LoadMode.Incremental && plan.Target.WriteMode==WriteMode.Upsert &&
                plan.WatermarkColumn!=null && !plan.Branches.Any(x=>x.Enabled) && !plan.Steps.Any(x=>x.Enabled))
                table=table with {SnapshotKeys=plan.Columns.Where(c=>c.Include && c.IsKey).Select(c=>c.TargetName).ToArray()};
            manifests.Add(table);
            var draft=plan;
            if(draft!=null && draft.Branches.Any(b=>b.Enabled))
            {
                if(job.StagingSchema==null || draft.Target.Schema!=job.StagingSchema)
                    throw new ValidationException("Branch outputs require an atomic warehouse destination.");
                var run=(await runs.GetAsync(runId,ct)).Run;
                var flow=PipelineAppService.AnalyzeFlow(draft);
                var analysis=DataEngineering.Compiler.PipelineCompiler.Branches(draft,flow,o=>o.ObjectPath);
                if(analysis.Errors.Count>0)throw new ValidationException(analysis.Errors);
                foreach(var b in draft.Branches.Where(b=>b.Enabled))
                {
                    var receipt=run.Metrics?.BranchReceipts.SingleOrDefault(x=>x.Id==b.Id);
                    if(receipt?.Reconciled!=true || b.Target.ConnectionId!=job.TargetConnectionId || b.Target.Schema!=job.StagingSchema)
                        throw new ValidationException($"Missing verified staged output for branch {b.Name}.");
                    var output=analysis.Ordered.Single(x=>x.Branch.Id==b.Id).Flow.Final;
                    var semantics=new WarehouseDatasetSemantics(job.GenerationModelId!.Value,b.Name,
                        $"Derived from {table.DestinationTable}. Do not combine with the detail total.","Derived",
                        "Review the branch output grain before aggregation",[]);
                    manifests.Add(new PublishedWarehouseManifest(1,runId,table.PipelineId,table.PipelineVersion,
                        table.PackageSha256,table.CompletedAt,table.SourceObject,b.Target.Schema,b.Target.Table,semantics,
                        output.Select(c=>new PublishedWarehouseColumn(c.Name,c.Type.ToString(),c.Nullable,c.Sources,c.Ops)).ToList(),
                        run.RowsRead,receipt.Rows,receipt.Rejected,null,true){BranchId=b.Id});
                }
            }
        }
        if (!job.GeneratedPipelines.ToHashSet().SetEquals(manifests.Select(m => m.PipelineId)))
            throw new ValidationException("The loaded pipelines differ from the approved warehouse.");
        var connection = await connectionStore.GetAsync(job.TargetConnectionId, ct) ?? throw new NotFoundException("Destination connection unavailable.");
        foreach (var table in manifests)
        {
            var path = ConnectorExtensions.JoinObjectPath(table.DestinationSchema, table.DestinationTable);
            foreach (var edge in table.Semantics.Relationships.Where(r => r.PublishedTarget != null && r.DestinationMembers.Count > 0))
            {
                if (connectors.Get(connection.ConnectorKey) is not ICompositeEvidenceSource verifier)
                    throw new ValidationException($"Destination relationship verification is unavailable for {connection.ConnectorKey}.");
                var evidence = await verifier.VerifyCandidateAsync(connections.BuildContext(connection, TimeSpan.FromMinutes(5)),
                    path, edge.PublishedTarget!, edge.DestinationMembers.ToList(), ct, includeEmpty: true);
                if (evidence is null)
                    throw new ValidationException($"Cannot verify a unique target for {path} to {edge.PublishedTarget}.");
                if (evidence.OrphanRows > 0 && table.Semantics.OrphanPolicy != WarehouseOrphanPolicy.Defer)
                    throw new ValidationException($"{path} has {evidence.OrphanRows} unresolved rows for {edge.PublishedTarget}.");
                checks.Add(new(path, edge.PublishedTarget!, edge.DestinationMembers, evidence.ComparedRows,
                    evidence.OrphanRows, evidence.NullRows, evidence.DistinctTuples, evidence.MatchedTuples));
            }
        }
        var publication = new PublishedWarehouse(1, job.Id, job.GenerationModelId!.Value, execution.Id, DateTimeOffset.UtcNow, manifests, checks) { RequestedAt = job.Submitted, PreviousPublicationId = job.PreviousPublicationId };
        if (job.StagingSchema is not null && connectors.Get(connection.ConnectorKey) is IAtomicWarehousePublisher publisher)
            return await publisher.ActivateAsync(connections.BuildContext(connection, TimeSpan.FromMinutes(10)),
                string.IsNullOrWhiteSpace(job.TargetSchema) ? "dbo" : job.TargetSchema, publication, ct);
        if (connectors.Get(connection.ConnectorKey) is IWarehousePublicationSink sink)
            return await sink.StorePublicationAsync(connections.BuildContext(connection, TimeSpan.FromMinutes(2)),
                manifests.Select(m => m.DestinationSchema).Distinct(StringComparer.Ordinal).Single(), publication, ct);
        return publication;
    }

    public async Task CancelAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var cancelled = await jobs.ChangeAsync(all =>
        {
            var job = all.SingleOrDefault(j => j.Id == id && j.OwnerId == user.Id) ?? throw new NotFoundException("Profiling job unavailable.");
            if (job.ActivationStarted) throw new ValidationException("Activation has started. Check the publication result.");
            if (job.Status is RunStatus.Queued or RunStatus.Running) job.Status = RunStatus.Cancelled;
            return job;
        }, ct);
        if (cancelled?.Status == RunStatus.Cancelled && cancelled.ScenarioId is Guid sid &&
            await scenarios.GetAsync(sid, ct) is { Current: { } current } scenario && current.Id == cancelled.Id)
        {
            var active = scenario.ActiveRunIds.ToList();
            await scenarios.StopAsync(sid, ct);
            foreach (var runId in active)
            {
                if (!(await runs.GetAsync(runId, ct)).Run.IsFinished)
                    await runs.CancelAsync(runId, ct);
            }
        }

    }

    private static DateTimeOffset? NextRefresh(string? expression, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(expression)) return null;
        if (expression.Length > 100 || !Domain.Scheduling.Cron.TryParse(expression,out var cron,out _))
            throw new ValidationException("Enter a valid five-field cron schedule in UTC.");
        return cron!.Next(now,TimeZoneInfo.Utc) ?? throw new ValidationException("No future refresh time.");
    }
    private static bool SameWarehouse(ProfileJob a, ProfileJob b) =>
        a.PublishApproved && b.PublishApproved && a.TargetConnectionId == b.TargetConnectionId &&
        string.Equals(a.TargetSchema,b.TargetSchema,StringComparison.OrdinalIgnoreCase);

    public async Task<ProfileJob> ScheduleAsync(Guid id, string? expression, CancellationToken ct,int historyHours=0)
    {
        var user = await guard.RequireAsync(Permission.ManageSchedules,ct);
        await guard.RequireAsync(Permission.ManagePipelines,ct);
        await guard.RequireAsync(Permission.RunPipelines,ct);
        if(historyHours is <0 or >168) throw new ValidationException("Choose 0 to 168 hours between complete checks.");
        var due=NextRefresh(expression,DateTimeOffset.UtcNow);
        return (await jobs.ChangeAsync(all=>{
            var root=all.SingleOrDefault(x=>x.Id==id && x.OwnerId==user.Id && x.Status==RunStatus.Succeeded && x.Publication!=null && x.StagingSchema!=null && x.PublishApproved)
                ?? throw new ValidationException("Choose a completed versioned warehouse.");
            if(all.Any(x=>x.Id!=root.Id && SameWarehouse(x,root) &&
               (x.Status is RunStatus.Running or RunStatus.Queued || x.Publication?.ValidatedAt>root.Publication!.ValidatedAt)))
                throw new ValidationException("Wait for any running publication and open the latest successful version.");
            root.RefreshCron=due.HasValue ? expression : null;
            root.RefreshDue=due;
            if(root.HistoryHours!=historyHours || !due.HasValue)
                root.HistoryDue=due.HasValue && historyHours>0 ? DateTimeOffset.UtcNow : null;
            root.HistoryHours=due.HasValue ? historyHours : 0;
            return root;
        },ct))!;
    }

    // The existing job-store mutation serializes creation across workers. The active receipt
    // remains the schedule owner until a successor has passed validation and activation.
    private ProfileJob? DueRefresh(IReadOnlyCollection<ProfileJob> all, DateTimeOffset now)
    {
        foreach(var root in all.Where(j=>worker.Accepts(j) && j.RefreshDue<=now && j.Status==RunStatus.Succeeded && j.Publication!=null && j.StagingSchema!=null && j.PublishApproved).OrderBy(j=>j.RefreshDue))
        {
            if(all.Any(j=>SameWarehouse(j,root) && (j.Status is RunStatus.Queued or RunStatus.Running ||
                j.Publication?.ValidatedAt>root.Publication!.ValidatedAt))) continue;
            var last=all.Where(j=>j.PreviousPublicationId==root.Id && j.ScheduledFor>=root.RefreshDue).Max(j=>j.ScheduledFor);
            var due=last.HasValue ? NextRefresh(root.RefreshCron,last.Value) : root.RefreshDue;
            if(!due.HasValue || due>now) continue;
            var id=Guid.NewGuid();
            return new ProfileJob { WorkerPool=root.WorkerPool,Id=id, OwnerId=root.OwnerId, PreviousPublicationId=root.Id,
                HistoryHours=root.HistoryHours,HistoryDue=root.HistoryDue,
                RecentOnly=root.HistoryHours>0 && root.HistoryDue>now,
                ScheduledFor=now, RefreshCron=root.RefreshCron, GenerationModelId=root.GenerationModelId,
                TargetConnectionId=root.TargetConnectionId, TargetSchema=root.TargetSchema,
                IncludeAggregates=root.IncludeAggregates, DesignRevision=root.DesignRevision,
                PublishApproved=true, ModelName=root.ModelName, StagingSchema="dx_stage_"+id.ToString("N")};
        }
        return null;
    }

    internal async Task<bool> ProcessNextAsync(DateTimeOffset now, CancellationToken ct)
    {
        var job = await jobs.ChangeAsync(all =>
        {
            var j = all.Where(worker.Accepts).Where(x => (x.Status == RunStatus.Queued && (x.NextCheck == null || x.NextCheck <= now)) || x.Status == RunStatus.Running && x.LeaseUntil <= now)
                .OrderBy(x => x.Submitted).FirstOrDefault();
            j ??= DueRefresh(all,now);
            if (j is null) return null;
            if (j.Attempts >= 3) { j.Status = RunStatus.Failed; j.Error = "The profiling worker lost three consecutive leases."; return j; }
            j.Status = RunStatus.Running;
            j.WorkerInstance = Instance;
            j.Lease = Guid.NewGuid();
            j.LeaseUntil = now.AddMinutes(1);
            j.Attempts++;
            return j;
        }, ct);
        if (job is null) return false;
        if (job.Status == RunStatus.Failed) return true;
        async Task<ProfileJob?> Update(Action<ProfileJob> change, CancellationToken token) =>
            await jobs.ChangeAsync(all =>
            {
                var current = all.SingleOrDefault(x => x.Id == job.Id && x.Status == RunStatus.Running && x.Lease == job.Lease);
                if (current is null) return null;
                change(current);
                return current;
            }, token);
        using var work = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var watch = CancellationTokenSource.CreateLinkedTokenSource(ct);
        async Task Monitor()
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
                while (await timer.WaitForNextTickAsync(watch.Token))
                    if (await Update(j => j.LeaseUntil = DateTimeOffset.UtcNow.AddMinutes(1), watch.Token) is null) { work.Cancel(); break; }
            }
            catch (OperationCanceledException) when (watch.IsCancellationRequested) { }
            catch { work.Cancel(); throw; }
        }
        var monitor = Monitor();
        try
        {
            using var actor = ActingUser.Use(job.OwnerId, false);
            if (job.CatalogOnly)
            {
                var result = await connections.DiscoverAsync(job.ConnectionId,work.Token);
                await shared.SetAsync("catalog-result:"+job.Id.ToString("N"),
                    System.Text.Json.JsonSerializer.Serialize(result),TimeSpan.FromMinutes(10),work.Token);
                await Update(j=>{j.Status=RunStatus.Succeeded; j.LeaseUntil=null; j.Error="";},ct);
                return true;
            }
            if (job.GenerationModelId is Guid generationId)
            {
                if(job.ScheduledFor.HasValue)
                {
                    await guard.RequireAsync(Permission.ManageSchedules,work.Token);
                    await guard.RequireAsync(Permission.RunPipelines,work.Token);
                    await guard.RequireAsync(Permission.ManagePipelines,work.Token);
                    if(!(await connections.GetAsync(job.TargetConnectionId,work.Token)).CanWrite)
                        throw new ValidationException("Scheduled destination no longer writable.");
                }
                if (job.PublishApproved && job.StagingSchema is null && job.Drafts is { Count: > 1 })
                    throw new ValidationException("This legacy multi-table load requires a new versioned publication approval.");
                if (job.Drafts is null)
                {
                    if ((await models.GetAsync(generationId,work.Token)).UpdatedAt != job.DesignRevision)
                        throw new ValidationException("The model changed since generation was requested. Review the new design.");
                    var composed=await models.ComposePipelinesAsync(generationId,job.TargetConnectionId,job.StagingSchema ?? job.TargetSchema,job.IncludeAggregates,null,work.Token);
                    if (job.PublishApproved && job.StagingSchema is null && (composed.Count > 1 || composed.Any(p=>p.Design.Branches.Any(b=>b.Enabled))))
                        throw new ValidationException("This destination cannot atomically activate the generated tables.");
                    if ((await models.GetAsync(generationId,work.Token)).UpdatedAt != job.DesignRevision)
                        throw new ValidationException("The model changed while drafting pipelines. Review the new design.");
                    var audits=new Dictionary<Guid,WarehouseDeltaAudit>();
                    var starts=new Dictionary<Guid,string>();
                    var inventory=new Dictionary<Guid,long>();
                    if(job.PreviousPublicationId is Guid previousId && job.StagingSchema!=null)
                    {
                        var previous=await jobs.GetAsync(previousId,work.Token);
                        if(previous?.Publication is null || previous.DesignRevision!=job.DesignRevision ||
                           previous.OwnerId!=job.OwnerId || !SameWarehouse(previous,job))
                            throw new ValidationException("The approved baseline changed.");
                        foreach(var summary in composed.Where(p=>p.Aggregate))
                            SummaryAdvisor.BindSnapshot(summary.Design,previous.Publication);
                        foreach(var plan in composed.Where(p=>!p.Aggregate && p.Design.LoadMode==LoadMode.Incremental))
                        {
                            var d=plan.Design;
                            var prior=previous.Publication.Tables.SingleOrDefault(t=>t.DestinationTable==d.Target.Table &&
                                t.SourceObject==d.Source.ObjectPath && t.WatermarkColumn==d.WatermarkColumn);
                            var audit=new WarehouseDeltaAudit {
                                // A downstream step needs the complete stage. Compact dependent graphs normally.
                                SparseStage=composed.Count==1 && d.Target.WriteMode==WriteMode.Upsert && prior != null &&
                                    prior.PatchDepth < 8 && d.LookbackMinutes==0 &&
                                    !d.Source.IsQuery && !d.Branches.Any(x=>x.Enabled) && WarehouseDeltaAudit.CanCompareTrimSteps(d) &&
                                    d.QualityRules.Count==0 && prior.SnapshotKeys.Length>0 &&
                                    prior.SnapshotKeys.SequenceEqual(d.Columns.Where(c=>c.Include && c.IsKey).Select(c=>c.TargetName)),
                                FilteredAfter=job.RecentOnly && d.LookbackMinutes==0 ? prior?.Watermark : null
                            };
                            if(prior?.Watermark is string mark &&
                               await DeltaAsync(job,d,previousId,mark,work.Token,audit) is long scanned)
                            {
                                starts[d.Id]=mark;
                                inventory[d.Id]=scanned;
                                audits[d.Id]=audit;
                            }
                        }
                    }
                    await Update(j=> { j.DeltaAudits=audits; j.PlanningInventoryRows=inventory; j.DeltaStarts=starts; j.Drafts=composed.Select(d=>d.Design).ToList(); j.Status=RunStatus.Queued; j.LeaseUntil=null; j.Attempts=0; },ct);
                    return true;
                }
                if (job.GeneratedPipelines.Count < job.Drafts.Count)
                {
                    var draft=job.Drafts[job.GeneratedPipelines.Count];
                    // Draft IDs were committed before saving. On recovery, reuse the exact saved pipeline and preserve edits.
                    if (await pipelineStore.GetAsync(draft.Id,work.Token) is null)
                        await pipelines.SaveAsync(draft,work.Token);
                    if(job.DeltaStarts.TryGetValue(draft.Id,out var mark))
                    {
                        var marker=draft.Columns.Single(c=>c.TargetName==draft.WatermarkColumn);
                        await watermarks.SaveAsync(new PipelineWatermark {PipelineId=draft.Id,Column=marker.TargetName,
                            Type=marker.TargetType.Type,Value=mark,RunId=job.PreviousPublicationId!.Value},work.Token);
                    }
                    await Update(j=> { j.GeneratedPipelines.Add(draft.Id); j.Status=RunStatus.Queued; j.LeaseUntil=null; j.Attempts=0; },ct);
                    return true;
                }
                if (job.PublishApproved)
                {
                    if (job.GeneratedPipelines.Count == 0) throw new ValidationException("The approved warehouse contains no pipelines.");
                    async Task WaitFor(string progress)
                    {
                        await Update(j => { j.Progress = progress; j.Status = RunStatus.Queued; j.NextCheck = now.AddSeconds(5);
                            j.Attempts = 0; j.LeaseUntil = null; }, ct);
                    }
                    if (job.ScenarioId is not Guid scenarioId)
                    {
                        var waiting = false;
                        foreach (var id in job.GeneratedPipelines)
                        {
                            var design = await pipelines.GetAsync(id, work.Token);
                            if (design.CurrentVersion != 1) throw new ValidationException("A generated pipeline was edited; review its new version before publication.");
                            if (design.DeployedVersion == 1) continue;
                            if (design.PendingDeploy?.Version == 1) { waiting = true; continue; }
                            var deploy = await deployments.RequestDeployAsync(id, 1, "Approved warehouse workflow", work.Token);
                            waiting |= deploy.Pending is not null;
                        }
                        if (waiting) { await WaitFor("Waiting for deployment approval"); return true; }
                        var name = $"Warehouse {job.Id:N}";
                        var (scenario, _) = await scenarios.BuildFromDependenciesAsync(name, job.GeneratedPipelines, "", "UTC",
                            false, work.Token, requireAcyclic: true);
                        await Update(j => { j.ScenarioId = scenario.Id; j.Progress = "Pipelines deployed"; j.Status = RunStatus.Queued;
                            j.Attempts = 0; j.LeaseUntil = null; }, ct);
                        return true;
                    }
                    var running = await scenarios.RunNowAsync(scenarioId, work.Token, requestId: job.Id);
                    var execution = running.History.FirstOrDefault(e => e.Id == job.Id);
                    if (execution is null) { await WaitFor("Loading warehouse in dependency order"); return true; }
                    if (execution.Status != ScenarioStatus.Succeeded)
                        throw new ValidationException($"Warehouse scenario ended with {execution.Status}. Review the pipeline run evidence.");
                    if (job.StagingSchema is not null &&
                        await Update(j => { j.ActivationStarted = true; j.Progress = "Activating verified warehouse"; }, work.Token) is null)
                        throw new OperationCanceledException("Approval was cancelled before activation.", work.Token);
                    var verified = await VerifyPublicationAsync(job, execution, work.Token);
                    await Update(j => { if(j.HistoryHours>0 && !j.RecentOnly) j.HistoryDue=DateTimeOffset.UtcNow.AddHours(j.HistoryHours);
                        j.RefreshDue=NextRefresh(j.RefreshCron,DateTimeOffset.UtcNow); j.Publication = verified; j.ModelId = generationId; j.Status = RunStatus.Succeeded;
                        j.Progress = "Warehouse verified and published"; j.Drafts = null; j.Error = ""; j.LeaseUntil = null; }, ct);
                    return true;
                }
                await Update(j=> { j.Progress = job.PublishApproved ? "Warehouse loads completed" : "Drafts ready"; j.ModelId=generationId; j.Status=RunStatus.Succeeded; j.Drafts=null; j.LeaseUntil=null; },ct);
                return true;
            }
            if ((job.AnalysisModelId ?? (job.AnalyzeAfterDiscovery ? job.ModelId : null)) is Guid analysisId)
            {
                var existing = await models.GetAsync(analysisId,work.Token);
                if (existing.LastAnalysisJob != job.Id)
                    await models.AnalyzeWithAiAsync(analysisId,job.ShareAnalysisSamples,work.Token,job.Id);
                await Update(j=> { j.Status=RunStatus.Succeeded; j.ModelId=analysisId; j.LeaseUntil=null; j.Error=""; },ct);
                return true;
            }
            if (job.ModelName is not null && job.ProfileIds.Count == job.Paths.Count)
            {
                var progress = new CandidateProgress(job.CandidateChecks, async (connectionId, checkpoint, token) => {
                    if (await Update(j => j.CandidateChecks[connectionId] = checkpoint, token) is null)
                        throw new OperationCanceledException("Discovery lease no longer active.", token);
                });
                var model = await models.CreateCheckpointedAsync(job.ModelName, job.ModelDescription, job.ModelObjects, job.Id, job.ProfileIds, work.Token, progress);
                await Update(j => { j.Status = job.AnalyzeAfterDiscovery ? RunStatus.Queued : RunStatus.Succeeded; j.ModelId = model.Id; j.Attempts = 0; j.LeaseUntil = null; j.Error = ""; }, ct);
                return true;
            }
            var index = job.ProfileIds.Count;
            var path = job.Paths[index];
            var connection = job.ModelName is null ? job.ConnectionId : job.ModelObjects[index].ConnectionId;
            var profile = job.ModelName is not null && !job.Reprofile ? await profiles.FindAsync(connection, path, work.Token) : null;
            profile ??= (await profiler.ProfileAsync(connection, [path], job.MaxRows, work.Token)).Single();
            await Update(j =>
            {
                j.ProfileIds.Add(profile.Id);
                j.Status = j.ProfileIds.Count == j.Paths.Count && j.ModelName is null ? RunStatus.Succeeded : RunStatus.Queued;
                j.Attempts = 0;
                j.LeaseUntil = null;
                j.Error = "";
            }, ct);
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested) { ct.ThrowIfCancellationRequested(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            await Update(j =>
            {
                j.Status = j.Attempts >= 3 || ex is AccessDeniedException or NotFoundException ? RunStatus.Failed : RunStatus.Queued;
                j.Error = ex.Message;
                j.LeaseUntil = null;
            }, ct);
        }
        finally { watch.Cancel(); await monitor; }
        return true;
    }
}

public sealed class ProfileJobWorker(IServiceScopeFactory scopes, ITenantDirectory tenants, ILogger<ProfileJobWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            bool processed = false;
            try
            {
                foreach (var tenant in (await tenants.ListAsync(stoppingToken)).Where(t => t.IsActive))
                    using (TenantContext.Use(tenant.Id))
                    using (var scope = scopes.CreateScope())
                        processed |= await scope.ServiceProvider.GetRequiredService<ProfileJobs>().ProcessNextAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Profiling queue unavailable"); }
            if (!processed) await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }
}
