using DataEngineering.Application;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Modeling;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Operations;
using DataEngineering.Compiler;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

public static class DesignerEndpoints
{
    public sealed record ReadDraft(Guid ConnectionId, string ObjectPath, string? Query, IReadOnlyList<ColumnMapping>? Existing);
    public sealed record ColumnEdit(DateTimeOffset Revision, string Source, string Name, string Description, ColumnSemantic Semantic, AggregationKind Aggregation, bool Include, bool ConfirmedRowAmount = false);
    public sealed record PreparationInput(DateTimeOffset Revision, Guid Target, string Schema,List<PreparationChoice> Selected,Dictionary<Guid,List<GuidedClean>>? Cleaning=null);
    public sealed record GraphInput(DateTimeOffset Revision,Guid Target,string Schema,Guid? PipelineId,int Version);
    public sealed record WarehousePolicy(DateTimeOffset Revision, ModelStyle Style, WarehouseOrphanPolicy? Orphans, WarehouseTextPolicy? TextPolicy, bool Calendar);
    public sealed record RefreshPolicy(DateTimeOffset Revision, WarehouseRefresh Refresh, string? Watermark, bool KeepHistory);
    public sealed record Revision(DateTimeOffset Expected);
    public sealed record OtherObject(Guid ConnectionId,string Path);
    public sealed record StepPrompt(PipelineDefinition Design,int Index,string Instruction);
    public sealed record DeploymentRequest(int Version, string? Note);
    public sealed record DebugDraft(DateTimeOffset Revision, List<StepDefinition> Steps);
    public sealed record SavePipeline(DateTimeOffset Revision, PipelineDefinition Design);
    public sealed record SaveEntity(DateTimeOffset Revision, string Name, string Description, EntityRole Role, string Grain);
    public sealed record JoinEdit(DateTimeOffset Revision, Guid Source, string SourceColumn, Guid Target, string TargetColumn);
    public sealed record Decision(DateTimeOffset Revision, bool Accept, string? Reason);

    internal static object Document(PipelineDefinition design, bool canEdit, bool canRun = false, bool canDeploy = false, bool canSchedule = false, bool canReset = false) => new {
        design, canEdit, canRun, canDeploy, canSchedule, canReset, defaults = new StepDefinition(), loadModes = Enum.GetNames<LoadMode>(), writeModes = Enum.GetNames<WriteMode>(),
        options = new Dictionary<string,string[]> {
            ["canonical"]=Enum.GetNames<CanonicalType>(), ["aggregate"]=Enum.GetNames<AggregateFunction>(),
            ["window"]=Enum.GetNames<WindowFunction>(), ["textCase"]=Enum.GetNames<TextCase>(),
            ["nullAction"]=Enum.GetNames<NullAction>(), ["join"]=Enum.GetNames<JoinType>(),
            ["onError"]=Enum.GetNames<OnConversionError>(), ["aiTask"]=Enum.GetNames<AiTask>(),
            ["aiOnFailure"]=Enum.GetNames<AiOnFailure>(), ["promptOutput"]=Enum.GetNames<PromptOutput>(),
            ["qualityKind"]=Enum.GetNames<QualityRuleKind>(), ["severity"]=Enum.GetNames<QualitySeverity>(),
            ["inputType"]=Enum.GetNames<RunInputType>(), ["drift"]=Enum.GetNames<DriftPolicy>()
        },
        kinds = Enum.GetValues<StepKind>().Select(k => new { value = (int)k, name = k.ToString() })
    };

    public static void MapDesignerEndpoints(this RouteGroupBuilder api)
    {
        api.MapDesignCatalog();
        api.MapEngineeringScreens();
        api.MapGet("/designer/pipelines/{id:guid}", async (Guid id, PipelineAppService pipelines, DataEngineering.Application.Platform.ProjectService projects, ISettingsStore settings, HttpContext http, CancellationToken ct) =>
        {
            var design = await pipelines.GetAsync(id, ct);
            var project = await projects.ScopeAsync(ct);
            var environment = (await settings.GetAsync(ct)).Application.EnvironmentName;
            var deployPermission = string.Equals(environment,"Development",StringComparison.OrdinalIgnoreCase)?Permission.ManagePipelines:Permission.DeployPipelines;
            return Results.Ok(Document(design, await pipelines.CanEditAsync(id, ct), http.User.Can(Permission.RunPipelines) && project.CanRun(design.ProjectId), http.User.Can(deployPermission) && project.CanEdit(design.ProjectId), http.User.Can(Permission.ManageSchedules) && project.CanEdit(design.ProjectId), http.User.Can(Permission.ManagePipelines) && (http.User.UserId()==design.OwnerId || http.User.Can(Permission.ManageAllConnections))));
        });
        api.MapPost("/designer/pipelines/{id:guid}/validate", async (Guid id, PipelineDefinition draft, PipelineAppService pipelines, CancellationToken ct) =>
        {
            await pipelines.GetAsync(id, ct);
            if (draft.Id != id) return Results.BadRequest("Pipeline identifier mismatch.");
            return Results.Ok(new { errors = PipelineCompiler.Validate(draft) });
        });
        api.MapPut("/designer/pipelines/{id:guid}", async (Guid id, SavePipeline input, PipelineAppService pipelines, DeploymentAppService deploy, CancellationToken ct) =>
        {
            if (input.Design.Id != id) return Results.BadRequest("Pipeline identifier mismatch.");
            var existing = await pipelines.GetAsync(id, ct);
            if (existing.UpdatedAt != input.Revision) return Results.Conflict("Reload the pipeline to see the newer version.");
            var saved = await pipelines.SaveAsync(input.Design, ct, input.Revision);
            var deployed = await deploy.AutoDeployAsync(saved, "Auto-deployed on save (Development)", ct);
            return Results.Ok(new { saved.Version, saved.NewVersion, deployed, design = await pipelines.GetAsync(id, ct) });
        });
        api.MapPost("/designer/pipelines/{id:guid}/compare-trim", async (Guid id,
            PipelineAppService pipelines, SensitiveDataService sensitive, CancellationToken ct) =>
        {
            var saved = await pipelines.GetAsync(id, ct);
            var mapped = System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(saved))!;
            mapped.Steps.Clear();
            mapped.Branches.Clear();
            var before = System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(mapped))!;
            foreach (var column in before.Columns) column.Trim = false;
            var (diff, original, trimmed) = await pipelines.CompareSamplesAsync(before, mapped, 20, ct);
            var (a, maskA) = await sensitive.ApplyAsync(before, original, ct);
            var (b, maskB) = await sensitive.ApplyAsync(mapped, trimmed, ct);
            return Results.Ok(new { columns = b.Columns.Select(c => c.Name), before = a.Rows, b.Rows,
                diff.SourceRows, diff.BeforeRejected, diff.AfterRejected,
                masked = maskA.Concat(maskB).Distinct() });
        });
        api.MapPost("/designer/pipelines/{id:guid}/preview", async (Guid id, Guid? branch, int? steps,
            PipelineAppService pipelines, SensitiveDataService sensitive, CancellationToken ct) =>
        {
            var design = await pipelines.GetAsync(id, ct);
            return await Sample(design, branch, steps, pipelines, sensitive, ct);
        });
        api.MapPost("/designer/pipelines/{id:guid}/draft-preview", async (Guid id, Guid? branch, int? steps,
            SavePipeline draft, PipelineAppService pipelines, SensitiveDataService sensitive, CancellationToken ct) =>
        {
            if (!await pipelines.CanEditAsync(id, ct)) return Results.Forbid();
            var saved = await pipelines.GetAsync(id, ct);
            if (saved.UpdatedAt != draft.Revision) return Results.Conflict("Reload the pipeline before previewing.");
            var design = draft.Design;
            if (design.Id != id || saved.Source.IsQuery || design.Source.IsQuery ||
                saved.Source.ConnectionId != design.Source.ConnectionId || saved.Source.ObjectPath != design.Source.ObjectPath)
                return Results.BadRequest("Draft previews require the saved table source.");
            if (design.Branches.Count > 16 || design.Steps.Count + design.Branches.Sum(b => b.Steps.Count) > 100 ||
                design.Steps.Concat(design.Branches.SelectMany(b => b.Steps)).Any(s => s.Enabled &&
                    s.Kind is not (StepKind.Filter or StepKind.Derive or StepKind.Rule or StepKind.Select or StepKind.Rename
                        or StepKind.Convert or StepKind.Clean or StepKind.NullHandling or StepKind.Split or StepKind.Merge
                        or StepKind.Deduplicate or StepKind.Sort or StepKind.Aggregate or StepKind.Window or StepKind.Limit)))
                return Results.BadRequest("Use saved preview for external, scripted or expanding steps and larger graphs.");
            if (design.Columns.Count != saved.Columns.Count || design.Columns.Where((c,i) =>
                c.SourceName != saved.Columns[i].SourceName || (c.Include && !saved.Columns[i].Include)).Any())
                return Results.BadRequest("Save source column changes before previewing.");
            saved.Steps = design.Steps;
            saved.Branches = design.Branches;
            saved.Columns = design.Columns;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            return await Sample(saved, branch, steps, pipelines, sensitive, timeout.Token);
        });
        static async Task<IResult> Sample(PipelineDefinition design, Guid? branch, int? steps,
            PipelineAppService pipelines, SensitiveDataService sensitive, CancellationToken ct)
        {
            var lane = branch.HasValue ? design.Branches.FirstOrDefault(b => b.Id == branch) : null;
            if (branch.HasValue && lane is null) return Results.NotFound();
            var count = lane?.Steps.Count ?? design.Steps.Count;
            if (steps < 0 || steps > count) return Results.BadRequest("Choose a step within the selected branch.");
            if (lane is null && steps.HasValue) design.Steps = design.Steps.Take(steps.Value).ToList();
            // The canvas indexes all nodes. The branch execution chain counts only enabled steps.
            var activeSteps = lane is not null && steps.HasValue
                ? lane.Steps.Take(steps.Value).Count(s=>s.Enabled) : steps;
            var preview = await pipelines.PreviewOutputAsync(design, 20, ct, branch, activeSteps);
            var (result, masked) = await sensitive.ApplyAsync(design, preview, ct);
            return Results.Ok(new { columns = result.Columns.Select(c => c.Name), result.Rows, result.SourceRowsRead,
                rejected = result.Rejections.Count, masked,
                stats = preview.Stats.Select(s=>new {s.Step, input=s.In, output=s.Out, s.Rejected}) });
        }
        api.MapGet("/designer/pipelines/{id:guid}/versions/{version:int}/package", async (Guid id,int version,PipelineAppService pipelines,CancellationToken ct) =>
        {
            var design=await pipelines.GetAsync(id,ct);
            var bytes=await pipelines.DownloadPackageAsync(id,version,ct);
            var name=string.Concat(design.Name.Select(ch=>char.IsLetterOrDigit(ch)?ch:'_'));
            return Results.File(bytes,"application/zip",$"{name}.v{version}.pipeline");
        });
        api.MapGet("/designer/pipelines/{id:guid}/watermark",async(Guid id,PipelineAppService pipelines,CancellationToken ct)=>
        {
            await pipelines.GetAsync(id,ct);
            return Results.Ok(new {watermark=await pipelines.GetWatermarkAsync(id,ct)});
        });
        api.MapPost("/designer/pipelines/{id:guid}/reset-watermark",async(Guid id,PipelineAppService pipelines,CancellationToken ct)=>
        {
            await pipelines.GetAsync(id,ct);
            await pipelines.ResetWatermarkAsync(id,ct);
            return Results.NoContent();
        });
        api.MapPost("/designer/pipelines/{id:guid}/pushdown",async(Guid id,PipelineDefinition draft,PipelineAppService pipelines,CancellationToken ct)=>
        {
            var saved=await pipelines.GetAsync(id,ct);
            if(draft.Id!=id || draft.Source.ConnectionId!=saved.Source.ConnectionId || draft.Target.ConnectionId!=saved.Target.ConnectionId)
                return Results.BadRequest("Save the current connections before checking database execution.");
            if(!await pipelines.CanEditAsync(id,ct))return Results.Forbid();
            var answer=await pipelines.InDatabaseAsync(draft,ct);
            return Results.Ok(new {supported=answer.Plan is not null,answer.Reasons});
        });
        api.MapGet("/designer/pipelines/{id:guid}/advice", async (Guid id, PipelineAppService pipelines, PipelineAdvisor advisor, CancellationToken ct) =>
        {
            await pipelines.GetAsync(id, ct);
            var suggestions = await advisor.AdviseAsync(id, ct);
            return Results.Ok(suggestions.Select(item => new { item.Id, item.Title, item.Evidence, item.Impact, item.Change }));
        });
        api.MapGet("/designer/pipelines/{id:guid}/plan", async (Guid id, PipelineAppService pipelines, ExecutionPlanner planner, CancellationToken ct) =>
            Results.Ok(await planner.PlanAsync(await pipelines.GetAsync(id,ct),ct)));
        api.MapGet("/designer/pipelines/{id:guid}/debug", async (Guid id, PipelineAppService pipelines, PipelineDebugger debugger, SensitiveDataService masking, CancellationToken ct) =>
        {
            return await Trace(await pipelines.GetAsync(id,ct), debugger, masking, ct);
        });
        api.MapPost("/designer/pipelines/{id:guid}/debug", async (Guid id, DebugDraft draft, PipelineAppService pipelines, PipelineDebugger debugger, SensitiveDataService masking, CancellationToken ct) =>
        {
            var design = await pipelines.GetAsync(id,ct);
            if (!await pipelines.CanEditAsync(id,ct)) return Results.Forbid();
            // Keep the server-authorized source, project, column selection and destination.
            if (design.UpdatedAt != draft.Revision) return Results.Conflict("Reload the pipeline before debugging newer changes.");
            if (draft.Steps is not { Count: > 0 }) return Results.BadRequest("Add a step to debug.");
            design.Steps = draft.Steps;
            return await Trace(design, debugger, masking, ct);
        });
        static async Task<IResult> Trace(PipelineDefinition design, PipelineDebugger debugger, SensitiveDataService masking, CancellationToken ct)
        {
            var result = await debugger.TraceAsync(design,200,ct);
            var reveal = await masking.CanSeeAsync(ct);
            return Results.Ok(new {result.SourceRowsRead,result.SampleRows,result.SourceFailed,result.FirstProblem,result.BranchesNotTraced,failed=result.Failure is not null,
                failure=reveal?result.Failure:null,
                steps=result.Steps.Select(s=>new {s.Index,s.Name,status=s.Status.ToString(),reason=reveal?s.Reason:null,s.In,s.Out,s.Rejected,s.Added,s.Removed,s.Changed})});
        }
        api.MapGet("/designer/pipelines/{id:guid}/history", async (Guid id, PipelineAppService pipelines, IRunRepository runs, CancellationToken ct) =>
        {
            await pipelines.GetAsync(id, ct);
            return Results.Ok(new {
                versions = (await pipelines.VersionsAsync(id, ct)).Select(v => new { v.Version, v.CreatedAt, v.CreatedBy, v.SizeBytes, v.Sha256 }),
                runs = (await runs.QueryAsync(new RunQuery { PipelineId = id, Take = 25 }, ct)).Select(r => new { r.Id, r.Version, status = r.Status.ToString(), r.QueuedAt, r.StartedAt, r.EndedAt, r.RowsWritten })
            });
        });
        api.MapGet("/designer/pipelines/{id:guid}/comparison", async (Guid id,int before,int after,PipelineAppService svc,CancellationToken ct) =>
        {
            await svc.GetAsync(id,ct);
            var versions=await svc.VersionsAsync(id,ct);
            PipelineDefinition? Read(int version) => versions.FirstOrDefault(v=>v.Version==version)?.DesignJson is {} json
                ? System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(json,DesignJson.Options) : null;
            var left=Read(before);var right=Read(after);
            if(left is null||right is null)return Results.BadRequest("The selected version does not contain a stored design.");
            return Results.Ok(await svc.CompareAsync(left,right,200,ct));
        });
        api.MapPost("/designer/pipelines/{id:guid}/versions/{version:int}/restore",async(Guid id,int version,Revision revision,PipelineAdvisor advisor,CancellationToken ct)=>
            Results.Ok(await advisor.RestoreAsync(id,version,ct,revision.Expected)));
        api.MapPost("/designer/pipelines/{id:guid}/draft-steps",async(Guid id,StepPrompt input,PipelineAppService pipelines,StepAssistant assistant,CancellationToken ct)=>{
            var original=await pipelines.GetAsync(id,ct);
            if(!await pipelines.CanEditAsync(id,ct))return Results.Forbid();
            if(input.Design.Id!=id||input.Design.Source.ConnectionId!=original.Source.ConnectionId)return Results.BadRequest("Choose the saved source before requesting suggestions.");
            var draft=await assistant.DraftAsync(input.Design,input.Index,null,null,input.Instruction,false,ct);
            return Results.Ok(new {draft.Steps,draft.Explanation,draft.Problems});
        });
        api.MapPost("/designer/pipelines/source/{operation}", async (string operation, ReadDraft input, PipelineAppService svc, SensitiveDataService masking, CancellationToken ct) =>
        {
            var query = string.IsNullOrWhiteSpace(input.Query) ? null : input.Query;
            if (query is not null) QueryGuard.Validate(query);
            var path = query is null ? input.ObjectPath : "(query)";
            if (string.IsNullOrWhiteSpace(path)) return Results.BadRequest("Choose a source object.");
            if (operation == "preview")
            {
                var preview = await svc.PreviewAsync(input.ConnectionId, path, ct, query);
                var (result, masked) = await masking.ApplyAsync(input.ConnectionId, path, preview, ct);
                if (query is not null && !await masking.CanSeeAsync(ct))
                {
                    // A SQL projection can rename arbitrary source columns and remove lineage.
                    return Results.Ok(new { columns=result.Columns.Select(c=>c.Name), rows=result.Rows.Select(r=>r.Select(x=>x is null?null:SensitiveDataService.Mask)), masked=result.Columns.Select(c=>c.Name) });
                }
                return Results.Ok(new { columns=result.Columns.Select(c=>c.Name), result.Rows, masked });
            }
            if (operation != "columns") return Results.NotFound();
            var native = (await svc.SuggestColumnsAsync(input.ConnectionId,path,ct,query)).Select(s=>s.Mapping).ToList();
            var columns = input.Existing?.ToList() ?? [];
            var known = columns.Select(c=>c.SourceName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var output = columns.Select(c=>c.TargetName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var addition in native.Where(c=>!known.Contains(c.SourceName)))
            {
                if (input.Existing?.Count>0) addition.TargetName=DataEngineering.Transformations.TypeInference.SuggestTargetName(addition.SourceName,output);
                columns.Add(addition);
            }
            var found = native.Select(c=>c.SourceName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Results.Ok(new {columns,missing=columns.Where(c=>!found.Contains(c.SourceName)).Select(c=>c.SourceName)});
        });
        api.MapPost("/designer/pipelines/other",async(OtherObject input,PipelineAppService svc,CancellationToken ct)=>
            Results.Ok(await svc.DescribeOtherAsync(input.ConnectionId,input.Path,ct)));
        api.MapPost("/designer/pipelines/{id:guid}/deploy", async (Guid id, DeploymentRequest input, PipelineAppService pipelines, DeploymentAppService deployments, CancellationToken ct) =>
        {
            await pipelines.GetAsync(id, ct);
            var result = await deployments.RequestDeployAsync(id, input.Version, input.Note, ct);
            return Results.Ok(new { deployed = result.Deployed is not null, pending = result.Pending is not null });
        });
        api.MapPost("/designer/pipelines/{id:guid}/execute", async (Guid id, Dictionary<string,string> inputs, RunAppService runs, CancellationToken ct) =>
        {
            var result = await runs.RunNowAsync(id, inputs, ct);
            return Results.Accepted(value: new { result.Run.Id, result.Warning });
        });

        api.MapGet("/designer/models/{id:guid}", async (Guid id, HttpContext http, ModelAppService models, CancellationToken ct) =>
        {
            var model = await models.GetAsync(id, ct);
            var recommendation = ModelAppService.RecommendCurrentStyle(model);
            return Results.Ok(new { model, currentRecommendation = new { style = recommendation.Style.ToString(), reason = recommendation.Reason },
                canEdit = http.User.Can(Permission.ManagePipelines) && (http.User.UserId() == model.OwnerId || http.User.Can(Permission.ManageAllConnections)),
                styles = Enum.GetNames<ModelStyle>(), orphans = Enum.GetNames<WarehouseOrphanPolicy>(), textPolicies = Enum.GetNames<WarehouseTextPolicy>(), refreshModes = Enum.GetNames<WarehouseRefresh>(), aggregations = Enum.GetNames<AggregationKind>(), semantics = Enum.GetNames<ColumnSemantic>(), roles = Enum.GetNames<EntityRole>(), statuses = Enum.GetNames<RelationshipStatus>(), cardinalities = Enum.GetNames<Cardinality>(),
                composites = model.CompositeCandidates.Select(c => new { id = c.DecisionId, c.Source, c.Target, c.Columns, c.OrphanRows, c.Status, c.ComparedRows, c.DistinctTuples, c.MatchedTuples, c.ReviewBasis, c.CanAccept }) });
        });
        api.MapGet("/designer/models/{id:guid}/entities/{entityId:guid}/physical", async (Guid id, Guid entityId, ModelAppService models, ProfilingAppService profiles, CancellationToken ct) =>
        {
            var model = await models.GetAsync(id,ct);
            var entity = model.Entities.FirstOrDefault(e=>e.Id==entityId);
            if (entity is null) return Results.NotFound();
            var profile = await profiles.GetAsync(entity.ProfileId,ct);
            var declared = profile.DeclaredSchema;
            var primary = declared?.PrimaryColumns().ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            var foreign = declared?.ForeignKeys.Where(f=>!f.Disabled && !f.Untrusted).SelectMany(f=>f.Columns).Select(c=>c.Source).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            return Results.Ok(new { profile.RowsScanned, profile.IsComplete, coverage=declared?.ConstraintCoverage.ToString(),
                columns=profile.Columns.Select(c=>new {c.Name,c.SourceType,type=c.Type.ToString(),primary=primary.Contains(c.Name),foreign=foreign.Contains(c.Name),c.Nulls,c.Distinct,c.DistinctCapped}) });
        });
        api.MapPut("/designer/models/{id:guid}/entities/{entityId:guid}", async (Guid id, Guid entityId, SaveEntity input,
            ModelAppService models, CancellationToken ct) =>
        {
            var model = await models.GetAsync(id, ct);
            if (input.Revision != model.UpdatedAt) return Results.Conflict("Reload the model to see the newer design.");
            var entity = model.Entities.FirstOrDefault(e => e.Id == entityId);
            if (entity is null) return Results.NotFound();
            if (!Enum.IsDefined(input.Role) || string.IsNullOrWhiteSpace(input.Name)) return Results.BadRequest("Choose a valid role and business name.");
            entity.FriendlyName = input.Name;
            entity.Description = input.Description;
            entity.Role = input.Role;
            entity.Grain = input.Grain;
            var saved = await models.SaveDesignAsync(model, ct, input.Revision);
            return Results.Ok(new { revision = saved.UpdatedAt });
        });
        api.MapPost("/designer/models/{id:guid}/style", async (Guid id, Revision revision, ModelAppService models, CancellationToken ct) =>
        {
            var result = await models.RecomputeStyleAsync(id, ct, revision.Expected);
            return Results.Ok(new {result.Style, result.StyleReason});
        });
        api.MapPost("/designer/models/{id:guid}/suggestions", async (Guid id, Revision revision, ModelAppService models, CancellationToken ct) =>
            Results.Ok(new { applied=await models.ApplyAiSuggestionsAsync(id, .7, ct, revision.Expected) }));
        api.MapDelete("/designer/models/{id:guid}", async (Guid id, ModelAppService models, CancellationToken ct) =>
        {
            await models.DeleteAsync(id,ct);
            return Results.NoContent();
        });
        api.MapPut("/designer/models/{id:guid}/graph/{entity:guid}",async(Guid id,Guid entity,GraphInput input,ModelAppService models,CancellationToken ct)=>{
            await models.BindGraphAsync(id,entity,input.Revision,input.Target,input.Schema,input.PipelineId,input.Version,ct);
            return Results.NoContent();
        });
        api.MapPost("/designer/models/{id:guid}/preparation/{entity:guid}/preview", async (Guid id, Guid entity, PreparationInput input,
            ModelAppService models, PipelineAppService pipelines, SensitiveDataService sensitive, CancellationToken ct)=>{
            var plan=await models.ReviewedPreparationAsync(id,entity,input.Target,input.Schema,input.Revision,ct);
            var design=plan.Design;
            var beforeDesign=System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(design))!;
            beforeDesign.Steps.RemoveAll(s=>plan.Entity.Cleaning.Any(op=>op.Id==s.Id));
            foreach(var c in beforeDesign.Columns)
            {
                c.Trim=false;
                if(plan.Entity.Columns.Any(m=>m.SourceName==c.SourceName && m.ApprovedPreparation is "Date" or "Int64"))
                {
                    c.TargetType=ColumnType.Text();
                    c.Format=null;
                }
            }
            var (comparison,original,changed)=await pipelines.CompareSamplesAsync(beforeDesign,design,20,ct);
            async Task<object> Sample(PipelineDefinition pipeline,OutputPreview preview,long rejected)
            {
                var (result,masked)=await sensitive.ApplyAsync(pipeline,preview,ct);
                return new { columns=result.Columns.Select(c=>c.Name),result.Rows,rejected,masked };
            }
            var before=await Sample(beforeDesign,original,comparison.BeforeRejected);
            var after=await Sample(design,changed,comparison.AfterRejected);
            return Results.Ok(new {before,after,comparison});
        });
        api.MapPut("/designer/models/{id:guid}/preparation", async (Guid id, PreparationInput input,ModelAppService models,CancellationToken ct)=>{
            if(input.Selected is null) return Results.BadRequest("Select corrections to apply.");
            await models.SavePreparationAsync(id,input.Revision,input.Target,input.Schema,input.Selected,ct,input.Cleaning);
            return Results.NoContent();
        });
        api.MapPut("/designer/models/{id:guid}/policy", async (Guid id, WarehousePolicy input, ModelAppService models, CancellationToken ct) =>
        {
            var model = await models.GetAsync(id, ct);
            if (input.Revision != model.UpdatedAt) return Results.Conflict("Reload the model before applying policies.");
            if (!Enum.IsDefined(input.Style) || (input.Orphans is {} orphan && !Enum.IsDefined(orphan)) ||
                (input.TextPolicy is {} text && !Enum.IsDefined(text))) return Results.BadRequest("Choose a supported warehouse policy.");
            model.Style = input.Style;
            model.OrphanPolicy = input.Orphans;
            model.TextPolicy = input.TextPolicy;
            model.IncludeCalendar = input.Calendar;
            await models.SaveDesignAsync(model, ct, input.Revision);
            return Results.NoContent();
        });
        api.MapPut("/designer/models/{id:guid}/entities/{entityId:guid}/refresh", async (Guid id, Guid entityId, RefreshPolicy input, ModelAppService models, CancellationToken ct) =>
        {
            var model = await models.GetAsync(id, ct);
            if (input.Revision != model.UpdatedAt) return Results.Conflict("Reload the model before editing refresh.");
            var entity = model.Entities.FirstOrDefault(e => e.Id == entityId);
            if (entity is null) return Results.NotFound();
            if (!Enum.IsDefined(input.Refresh) || (input.Watermark is {} watermark && !entity.Columns.Any(c => c.SourceName == watermark)) ||
                (input.Refresh is WarehouseRefresh.IncrementalUpsert or WarehouseRefresh.IncrementalAppend && input.Watermark is null) ||
                (input.KeepHistory && entity.Role != EntityRole.Dimension)) return Results.BadRequest("Choose a valid refresh policy, watermark and history setting.");
            entity.Refresh = input.Refresh;
            entity.WatermarkSource = input.Watermark;
            entity.KeepHistory = input.KeepHistory;
            await models.SaveDesignAsync(model, ct, input.Revision);
            return Results.NoContent();
        });
        api.MapPut("/designer/models/{id:guid}/entities/{entityId:guid}/column", async (Guid id, Guid entityId, ColumnEdit input, ModelAppService models, CancellationToken ct) =>
        {
            var model = await models.GetAsync(id, ct);
            if (input.Revision != model.UpdatedAt) return Results.Conflict("Reload the model before editing columns.");
            var column = model.Entities.FirstOrDefault(e => e.Id == entityId)?.Columns.FirstOrDefault(c => c.SourceName == input.Source);
            if (column is null) return Results.NotFound();
            if (string.IsNullOrWhiteSpace(input.Name) || !Enum.IsDefined(input.Semantic) || !Enum.IsDefined(input.Aggregation)) return Results.BadRequest("Choose a business name, semantic type and aggregation.");
            column.FriendlyName = input.Name;
            column.Description = input.Description;
            column.Semantic = input.Semantic;
            column.Aggregation = input.Aggregation;
            column.ConfirmedRowAmount = input.ConfirmedRowAmount;
            column.Include = input.Include;
            await models.SaveDesignAsync(model, ct, input.Revision);
            return Results.NoContent();
        });
        api.MapPost("/designer/models/{id:guid}/drafts", async(Guid id, WarehouseWorkflowEndpoints.Approval input, ProfileJobs jobs,CancellationToken ct) =>
        {
            var job=await jobs.SubmitGenerationAsync(id,input.Target,input.Schema,input.Aggregates,ct,reviewedRevision:input.Revision);
            return Results.Accepted(value:new {job.Id});
        });
        api.MapPost("/designer/models/{id:guid}/joins/{edge:guid}/delete",async(Guid id,Guid edge,Revision revision,ModelAppService models,CancellationToken ct)=>
        {
            var model=await models.GetAsync(id,ct);
            if(model.UpdatedAt!=revision.Expected)return Results.Conflict("Reload current relationship evidence.");
            if(!model.Relationships.Any(r=>r.Id==edge&&r.Origin==RelationshipOrigin.Manual))return Results.BadRequest("Only manually added relationships can be deleted.");
            await models.DeleteRelationshipAsync(id,edge,ct,revision.Expected);
            return Results.NoContent();
        });
        api.MapPost("/designer/models/{id:guid}/joins", async (Guid id, JoinEdit input, ModelAppService models, CancellationToken ct) =>
        {
            var relationship = await models.AddRelationshipAsync(id, input.Source, input.SourceColumn, input.Target, input.TargetColumn, ct, input.Revision);
            return Results.Ok(new { relationship.Id });
        });
        api.MapPut("/designer/models/{id:guid}/joins/{relationshipId:guid}", async (Guid id, Guid relationshipId, JoinEdit input, ModelAppService models, CancellationToken ct) =>
        {
            await models.EditRelationshipAsync(id, relationshipId, input.SourceColumn, input.Target, input.TargetColumn, ct, input.Revision);
            return Results.NoContent();
        });
        api.MapPost("/designer/models/{id:guid}/relationships/{relationshipId:guid}", async (Guid id, Guid relationshipId,
            Decision input, ModelAppService models, CancellationToken ct) =>
        {
            var model = await models.GetAsync(id, ct);
            if (input.Revision != model.UpdatedAt) return Results.Conflict("Reload the model to review current evidence.");
            var answer = await models.DecideAsync(id, relationshipId, input.Accept, input.Reason, ct, input.Revision);
            return Results.Ok(answer);
        });
    }
}









