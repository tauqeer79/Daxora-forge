using DataEngineering.Application;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Modeling;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class DesignCatalogEndpoints
{
    internal sealed record Toggle(bool Disabled);
    internal sealed record ProfileRequest(Guid Connection, string[] Paths, long? MaxRows);
    internal sealed record Prepare(string Name, Guid Connection, string ObjectPath, Guid Destination, string Schema, string Table);
    internal sealed record Draft(PipelineDefinition Design, string Goal);

    internal static void MapDesignCatalog(this RouteGroupBuilder api)
    {
        api.MapGet("/designer/catalog/pipelines", async (HttpContext http, PipelineAppService pipelines, ProjectService projects,
            ScenarioAppService scenarios, CancellationToken ct) =>
        {
            var summaries = await pipelines.ListAsync(ct);
            var visible = (await projects.VisibleAsync(ct)).ToDictionary(p => p.Id);
            var scenarioOf = new Dictionary<Guid, string>();
            if (http.User.Can(Permission.ViewPipelines))
                foreach (var scenario in (await scenarios.ListAsync(ct)).OrderBy(s => s.Name))
                    foreach (var step in scenario.Steps) scenarioOf.TryAdd(step.PipelineId, scenario.Name);
            var scope = await projects.ScopeAsync(ct);
            return Results.Ok(new {
                canManage = http.User.Can(Permission.ManagePipelines),
                items = summaries.Select(s => {
                    var p = s.Pipeline;
                    var project = p.ProjectId.HasValue ? visible.GetValueOrDefault(p.ProjectId.Value) : null;
                    return new { p.Id, p.Name, p.Description, p.OwnerName, p.ProjectId, projectName = project?.Name, projectColor = project?.Color,
                        scenario = scenarioOf.GetValueOrDefault(p.Id), s.SourceName, s.TargetName, source = p.Source.ObjectPath,
                        target = $"{p.Target.Schema}.{p.Target.Table}", writeMode = p.Target.WriteMode.ToString(), p.CurrentVersion, p.DeployedVersion, p.IsDisabled, s.CanEdit,
                        canRun = http.User.Can(Permission.RunPipelines) && scope.CanRun(p.ProjectId),
                        status = s.LastRun?.Status.ToString(), runId = s.LastRun?.Id, lastQueuedAt=s.LastRun?.QueuedAt, lastRowsWritten=s.LastRun?.RowsWritten,
                        inputs = p.Inputs.Select(i => new { i.Name, i.Label, i.Required, i.Default, i.Choices, type = i.Type.ToString(), i.Help }) };
                })
            });
        });
        api.MapPost("/designer/pipelines/{id:guid}/disabled", async (Guid id, Toggle input, PipelineAppService svc, CancellationToken ct) =>
        {
            await svc.GetAsync(id, ct);
            await svc.SetDisabledAsync(id, input.Disabled, ct);
            return Results.NoContent();
        });
        api.MapDelete("/designer/pipelines/{id:guid}", async (Guid id, PipelineAppService svc, CancellationToken ct) =>
        {
            await svc.GetAsync(id, ct);
            await svc.DeleteAsync(id, ct);
            return Results.NoContent();
        });
        api.MapGet("/designer/catalog/steps", async (PipelineAppService svc, CancellationToken ct) =>
        {
            var list = await svc.ListAsync(ct);
            return list.SelectMany(s => s.Pipeline.Steps.Select((step, i) => Step(s.Pipeline, step, i, null))
                .Concat(s.Pipeline.Branches.SelectMany(b => b.Steps.Select((step, i) => Step(s.Pipeline, step, i, b.Name)))));
        });

        api.MapGet("/designer/catalog/models", async (HttpContext http, ModelAppService svc, ProfileJobs jobs, CancellationToken ct) =>
            Results.Ok(new { canManage = http.User.Can(Permission.ManagePipelines), aiAvailable = await svc.LlmConfiguredAsync(ct), sampleSizes = ProfilingAppService.SampleSizes,
                models = (await svc.ListAsync(ct)).Select(m => new { m.Id,m.Name,m.OwnerName,m.UpdatedAt,style = m.Style.ToString(),objects=m.Entities.Count,
                    facts=m.Entities.Count(e=>e.Role==EntityRole.Fact),accepted=m.Relationships.Count(r=>r.Status==RelationshipStatus.Accepted),
                    proposed=m.Relationships.Count(r=>r.Status==RelationshipStatus.Proposed),m.AiAnalyzedAt,m.AiModel }),
                jobs = (await jobs.MineAsync(ct)).Where(j=>j.ModelName is not null).Select(Job) }));
        api.MapGet("/designer/catalog/relationships", async (HttpContext http, ModelAppService svc, bool? includeOptions, CancellationToken ct) =>
        {
            var models = await svc.ListAsync(ct);
            var items=models.SelectMany(m => m.Relationships.Select(r => new { modelId=m.Id, model=m.Name, revision=m.UpdatedAt,
                r.Id,join=ModelAppService.Describe(m,r),status=r.Status.ToString(),origin=r.Origin.ToString(),evidence=r.Evidence?.Summary,
                sufficient=r.Evidence?.Sufficient==true,r.OverrideReason,
                canEdit=http.User.Can(Permission.ManagePipelines)&&(http.User.UserId()==m.OwnerId||http.User.Can(Permission.ManageAllConnections)) }));
            return includeOptions==true ? Results.Ok(new {items,origins=Enum.GetNames<RelationshipOrigin>(),statuses=Enum.GetNames<RelationshipStatus>()}) : Results.Ok(items);
        });

        api.MapGet("/designer/catalog/profiles", async (HttpContext http, ProfilingAppService svc, ProfileJobs jobs, CancellationToken ct) =>
            Results.Ok(new { canManage=http.User.Can(Permission.ManagePipelines),sampleSizes=ProfilingAppService.SampleSizes,
                profiles=(await svc.ListAsync(ct)).DistinctBy(p=>p.Key).Select(p=>new {p.Id,p.ConnectionName,p.ConnectorKey,p.ObjectPath,p.RowsScanned,p.IsComplete,
                    columns=p.Columns.Count,keys=p.Columns.Where(c=>c.Is(ColumnFlags.PrimaryKeyCandidate)).Select(c=>c.Name).Take(3),p.DuplicateRows,p.DuplicatePct,p.ProfiledAt,p.ProfiledBy}),
                jobs=(await jobs.MineAsync(ct)).Where(j=>j.ModelName is null).Select(Job) }));
        api.MapPost("/designer/catalog/profiles", async (ProfileRequest input, ProfileJobs jobs, CancellationToken ct) =>
        {
            if(input.Paths is not {Length:>0}||!ProfilingAppService.SampleSizes.Contains(input.MaxRows))return Results.BadRequest("Choose objects and a supported profiling sample.");
            var job=await jobs.SubmitAsync(input.Connection,input.Paths,input.MaxRows,ct);
            return Results.Accepted(value:new {job.Id});
        });
        api.MapGet("/designer/catalog/profiles/{id:guid}", async (Guid id, ProfilingAppService profiles, SensitiveDataService sensitive, CancellationToken ct) =>
        {
            var p=await sensitive.ApplyAsync(await profiles.GetAsync(id,ct),ct);
            return Results.Ok(new {p.Id,p.ConnectionName,p.ConnectionId,p.ObjectPath,p.RowsScanned,p.IsComplete,p.Seconds,p.ProfiledAt,p.ProfiledBy,p.DuplicateRows,p.DuplicatePct,
                findings=ProfileGuidance.Findings(p), goal=ProfileGuidance.SuggestedGoal(p), p.ObservedCompositeKeys, primaryColumns=p.DeclaredSchema?.PrimaryColumns(),p.CatalogNote,
                columns=p.Columns.Select(c=>new {c.Name,c.SourceType,type=c.Type.ToString(),c.TypeEvidence,c.NullPct,c.Distinct,c.DistinctCapped,c.Unique,c.Min,c.Max,c.Mean,c.Outliers,c.Unconvertible,c.TopValues,flags=c.Flags.ToString()})});
        });

        api.MapPost("/designer/pipelines/draft/validate", async (PipelineDefinition draft, AccessGuard guard, CancellationToken ct) =>
        {
            await guard.RequireAsync(Permission.ManagePipelines, ct);
            return Results.Ok(new { errors = DataEngineering.Compiler.PipelineCompiler.Validate(draft) });
        });
        api.MapPost("/designer/pipelines/prepare", async (Prepare input, PipelineAppService pipelines, ConnectionAppService connections, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrWhiteSpace(input.Table)) return Results.BadRequest("Name the pipeline and destination table.");
            var target = await connections.GetAsync(input.Destination,ct);
            if(!target.CanWrite || target.IsDisabled) return Results.BadRequest("Choose an available destination.");
            var schema = input.Schema?.Trim();
            if (string.IsNullOrEmpty(schema))
            {
                if (target.ConnectorKey != "csvexport") return Results.BadRequest("Choose a destination schema.");
                schema = new PipelineTarget().Schema;
            }
            var columns = await pipelines.SuggestColumnsAsync(input.Connection,input.ObjectPath,ct);
            var design = new PipelineDefinition { Name=input.Name.Trim(), Source=new(){ConnectionId=input.Connection,ObjectPath=input.ObjectPath},
                Target=new(){ConnectionId=input.Destination,Schema=schema,Table=input.Table.Trim()},Columns=columns.Select(c=>c.Mapping).ToList() };
            return Results.Ok(DesignerEndpoints.Document(design,true));
        });
        api.MapPost("/designer/pipelines/draft", async (Draft input, PipelineAssistant assistant, PipelineAppService pipelines,
            ConnectionAppService connections, CancellationToken ct) =>
        {
            // Resolve the source in the caller's project scope before preparing its metadata for inference.
            await connections.GetAsync(input.Design.Source.ConnectionId, ct);
            if (string.IsNullOrWhiteSpace(input.Goal)) return Results.BadRequest("Describe the transformation goal.");
            var result=await assistant.DraftAsync(input.Design,input.Goal,false,ct);
            return Results.Ok(new { document=DesignerEndpoints.Document(result.Design,true),result.Explanation,result.Applied,result.Dropped });
        });
        api.MapPost("/designer/pipelines", async (PipelineDefinition design, PipelineAppService svc, DeploymentAppService deploy, CancellationToken ct) =>
        {
            design.Id=Guid.NewGuid();
            var result=await svc.SaveAsync(design,ct);
            var deployed=await deploy.AutoDeployAsync(result,"Auto-deployed on save (Development)",ct);
            return Results.Ok(new { id=result.Pipeline.Id,result.Version,result.NewVersion,deployed });
        });
    }
    private static object Step(PipelineDefinition p,StepDefinition s,int i,string? branch)=>new {pipelineId=p.Id,pipeline=p.Name,branch,index=i+1,s.Id,s.Name,kind=s.Kind.ToString(),s.Enabled,description=s.Describe()};
    private static object Job(ProfileJob j)=>new {j.Id,j.ModelId,j.ModelName,j.Progress,j.Error,status=j.Status.ToString(),j.Submitted,j.ProfileIds,j.Paths,j.TargetConnectionId,j.TargetSchema,j.GeneratedPipelines,j.ScenarioId,generation=j.GenerationModelId.HasValue,analysis=j.AnalysisModelId.HasValue || (j.AnalyzeAfterDiscovery && j.ModelId.HasValue), published=j.Publication is not null, refreshable=j.Publication is not null && j.StagingSchema is not null};
}


