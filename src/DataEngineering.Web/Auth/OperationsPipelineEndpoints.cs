using DataEngineering.Application;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;
using DataEngineering.Domain.Scheduling;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record BuildScenarioInput(string Name,List<Guid> Pipelines,string Cron,string TimeZone,bool Replace);
    internal sealed record StepInput(Guid PipelineId,string Condition,bool WithPrevious);
    internal sealed record ScenarioEdit(Guid? Id,string Name,string Description,List<StepInput> Steps,string Cron,string TimeZone,bool Enabled,string Alert,string AlertRecipients);
    internal sealed record DeployInput(int Version,string Note);
    private static void MapPipelineOperations(RouteGroupBuilder ops)
    {
        ops.MapPost("/pipeline-policy/columns", async (PipelineDefinition design, AccessGuard guard, CancellationToken ct) =>
        {
            await guard.RequireAsync(Permission.ViewPipelines, ct);
            var flow = DataEngineering.Compiler.PipelineCompiler.Flow(design, "source", item => item.ObjectPath);
            return new { flow.Errors, Columns = flow.Final.Where(c => c.Type.Type is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double).Select(c => c.Name) };
        });
        ops.MapGet("/quality",async(QualityAppService service,DisplayClock clock,CancellationToken ct)=>
        {
            await clock.InitAsync();
            return (await service.OverviewAsync(ct)).Select(x=>new {x.Pipeline.Id,x.Pipeline.Name,x.Rules,x.BreachedRuns30d,x.CheckedRuns30d,
                Last=x.LastChecked is {} r ? new {r.Id,r.QualityScore,At=clock.Format(r.QueuedAt,"dd MMM HH:mm"),
                    Breaches=r.Quality.Where(q=>!q.Passed).Select(q=>new {q.Name,q.Detail,Severity=q.Severity.ToString()})}:null,
                Trend=x.Trend.Select(t=>new{t.RunId,t.Score,At=clock.Format(t.At,"dd MMM HH:mm")})});
        });
        ops.MapGet("/quality/{id:guid}/history",async(Guid id,QualityAppService service,PipelineAppService pipelines,SensitiveDataService masking,DisplayClock clock,CancellationToken ct)=>
        {
            await pipelines.GetAsync(id,ct);
            await clock.InitAsync();var sensitive=await masking.CanSeeAsync(ct);
            return (await service.HistoryAsync(id,20,ct)).Select(r=>new {r.Id,r.Version,Status=r.Status.ToString(),r.QualityScore,At=clock.Format(r.QueuedAt),
                Results=r.Quality.Select(q=>new {q.Name,Kind=q.Kind.ToString(),Severity=q.Severity.ToString(),q.Checked,q.Failed,q.FailedPercent,q.Passed,q.Detail,
                    Samples=q.Passed?[]:q.Samples.Select(s=>sensitive?s:SensitiveDataService.MaskValue(s)?.ToString())})});
        });
        ops.MapGet("/cost",async(int? days,CostService service,CancellationToken ct)=>
        {
            var r=await service.ReportAsync(days??30,ct);
            return new {r.Days,r.TotalAgentHours,r.TotalRuns,r.FailedRuns,r.FailedAgentHours,r.RowsRead,r.MinutesByHour,r.QueueByHour,r.Tips,r.TimeZone,
                Pipelines=r.Pipelines.Select(p=>new {p.PipelineId,p.Name,p.Kind,p.Runs,p.Failed,p.AgentMinutes,p.AvgMinutes,p.RowsRead,p.RowsWritten,p.SharePercent,p.QueueMinutes,LoadMode=p.LoadMode.ToString()})};
        });
        ops.MapGet("/scenarios",async(ScenarioAppService scenarios,PipelineAppService pipelines,ProjectService projects,DisplayClock clock,HttpContext http,CancellationToken ct)=>
        {
            await clock.InitAsync();
            return new {clock.Zone,Zones=TimeZoneInfo.GetSystemTimeZones().Select(z=>z.Id).Order(), CanManage=http.User.Can(Permission.ManageSchedules),CanRun=http.User.Can(Permission.RunPipelines),
                Scenarios= (await scenarios.ListAsync(ct)).Select(s=>new {s.Id,s.Name,s.Description,s.ProjectId,s.Cron,s.TimeZone,s.Enabled,s.AlertRecipients,
                    Alert=s.Alert.ToString(),DescriptionOfCron=string.IsNullOrEmpty(s.Cron)?"On demand":Cron.Describe(s.Cron),Next=clock.Format(s.NextRunAt),s.CurrentStep,LastStatus=s.LastStatus.ToString(),
                    Current=s.Current is {} curr?ExecutionDto(curr,clock):null,History=s.History.Select(e=>ExecutionDto(e,clock)),
                    Steps=s.Steps.Select(st=>new {st.PipelineId,st.PipelineName,st.WithPrevious,Condition=st.Condition.ToString(),st.ApprovedVersion})}),
                Pipelines=(await pipelines.ListAsync(ct)).Select(p=>new {p.Pipeline.Id,p.Pipeline.Name,p.Pipeline.DeployedVersion}),
                Projects=(await projects.VisibleAsync(ct)).Select(x=>new{x.Id,x.Name}), Conditions=Enum.GetNames<ScenarioCondition>(),Alerts=Enum.GetNames<ScenarioAlert>()
            };
        });
        ops.MapPost("/scenarios",async(ScenarioEdit input,ScenarioAppService scenarios,CancellationToken ct)=>
        {
            var original=input.Id is {} id?await scenarios.GetAsync(id,ct)??throw new NotFoundException("The scenario no longer exists."):null;
            if(!Enum.TryParse<ScenarioAlert>(input.Alert,out var alert)||!Enum.IsDefined(alert))throw new ValidationException("Choose a valid alert policy.");
            var steps=new List<ScenarioStep>();
            foreach(var step in input.Steps){
                if(!Enum.TryParse<ScenarioCondition>(step.Condition,out var condition)||!Enum.IsDefined(condition))throw new ValidationException("Choose a valid step condition.");
                steps.Add(new ScenarioStep{PipelineId=step.PipelineId,WithPrevious=step.WithPrevious,Condition=condition,
                    ApprovedVersion=original?.Steps.FirstOrDefault(s=>s.PipelineId==step.PipelineId)?.ApprovedVersion});
            }
            var s=await scenarios.SaveAsync(new ScenarioInput(input.Id,input.Name,input.Description,steps,input.Cron,input.TimeZone,input.Enabled,alert,input.AlertRecipients),ct);
            return new {s.Id};
        });
        ops.MapPost("/scenarios/build",async(BuildScenarioInput input,ScenarioAppService scenarios,CancellationToken ct)=>
        {
            var (s,notes)=await scenarios.BuildFromDependenciesAsync(input.Name,input.Pipelines,input.Cron,input.TimeZone,input.Replace,ct);
            return new {s.Id,s.Name,Steps=s.Steps.Select(x=>x.PipelineName),Notes=notes};
        });
        ops.MapPost("/scenarios/{id:guid}/run",async(Guid id,ScenarioAppService scenarios,CancellationToken ct)=>new{(await scenarios.RunNowAsync(id,ct)).Id});
        ops.MapPost("/scenarios/{id:guid}/stop",async(Guid id,ScenarioAppService scenarios,CancellationToken ct)=>{await scenarios.StopAsync(id,ct);return Results.NoContent();});
        ops.MapDelete("/scenarios/{id:guid}",async(Guid id,ScenarioAppService scenarios,CancellationToken ct)=>{await scenarios.DeleteAsync(id,ct);return Results.NoContent();});
        ops.MapGet("/deployments",async(DeploymentAppService deployments,SettingsAppService settings,ConnectionAppService connections,DisplayClock clock,HttpContext http,CancellationToken ct)=>
        {
            await clock.InitAsync();
            var environment=await settings.GetEnvironmentNameAsync(ct);
            var canDeploy=http.User.Can(environment=="Development"?Permission.ManagePipelines:Permission.DeployPipelines);
            return new {Environment=environment,Approval=await deployments.ApprovalRequiredAsync(ct),UserName=http.User.Identity?.Name,CanDeploy=canDeploy,CanEdit=http.User.Can(Permission.ManagePipelines),
                Connections=canDeploy?(await connections.ListAsync(false,ct)).Select(c=>new {c.Id,c.Name,c.ConnectorKey}):[],
                Rows=(await deployments.ListAsync(ct)).Select(r=>new {r.Pipeline.Id,r.Pipeline.Name,r.Pipeline.IsDisabled,r.Pipeline.AgentPool,r.RollbackTo,r.State,
                    Latest=r.Latest?.Version,Deployed=r.Deployed?.Version,LatestSha=r.Latest?.Sha256,DeployedSha=r.Deployed?.Sha256,
                    Pending=r.Pipeline.PendingDeploy,LastChange=r.LastChange is {} last?DeployDto(last,clock):null}),
                History=(await deployments.HistoryAsync(ct:ct)).Select(d=>DeployDto(d,clock))};
        });
        ops.MapPost("/deployments/{id:guid}/request",async(Guid id,DeployInput input,DeploymentAppService deploy,CancellationToken ct)=>
        {
            var result=await deploy.RequestDeployAsync(id,input.Version,input.Note,ct);
            return new {Pending=result.Pending!=null};
        });
        ops.MapPost("/deployments/{id:guid}/approve",async(Guid id,DeploymentAppService deploy,CancellationToken ct)=>{await deploy.ApproveAsync(id,ct);return Results.NoContent();});
        ops.MapPost("/deployments/{id:guid}/reject",async(Guid id,DeploymentAppService deploy,CancellationToken ct)=>{await deploy.RejectAsync(id,null,ct);return Results.NoContent();});
        ops.MapPost("/deployments/{id:guid}/rollback",async(Guid id,DeploymentAppService deploy,CancellationToken ct)=>{await deploy.RollbackAsync(id,ct);return Results.NoContent();});
        ops.MapGet("/deployments/{id:guid}/export",async(Guid id,DeploymentAppService deploy,CancellationToken ct)=>{var(name,bytes)=await deploy.ExportAsync(id,ct);return Results.File(bytes,"application/zip",name);});
        ops.MapGet("/deployments/designs/export",async(DesignRepoService designs,CancellationToken ct)=>{var(name,bytes)=await designs.ExportAsync(ct);return Results.File(bytes,"application/zip",name);});
        ops.MapPost("/deployments/designs/{operation}",async(string operation,HttpRequest req,DesignRepoService designs,CancellationToken ct)=>
        {
            var (file,_)=await ReadReleaseForm(req,50*1024*1024,ct);
            var items=operation switch {"preview"=>await designs.PreviewImportAsync(file,ct),"import"=>await designs.ImportAsync(file,ct),_=>throw new ValidationException("Choose preview or import.")};
            return Results.Ok(items);
        });
        ops.MapPost("/deployments/release/preview",async(HttpRequest req,DeploymentAppService deploy,CancellationToken ct)=>
        {
            var(file,_)=await ReadReleaseForm(req,20*1024*1024,ct);
            return await deploy.PreviewImportAsync(file,ct);
        });
        ops.MapPost("/deployments/release/import",async(HttpRequest req,DeploymentAppService deploy,CancellationToken ct)=>
        {
            var(file,form)=await ReadReleaseForm(req,20*1024*1024,ct);
            var mapping=new Dictionary<Guid,Guid>();
            foreach(var field in form.Where(x=>x.Key.StartsWith("map:",StringComparison.Ordinal))){
                if(!Guid.TryParse(field.Key[4..],out var src)||!Guid.TryParse(field.Value,out var dst))throw new ValidationException("Choose a valid connection mapping.");
                mapping[src]=dst;
            }
            var(p,version,_)=await deploy.ImportAsync(file,mapping,string.Equals(form["deploy"],"true",StringComparison.OrdinalIgnoreCase),ct);
            return new { p.Name, version, Deployed = p.DeployedVersion == version, AwaitingApproval = p.PendingDeploy?.Version == version };
        });
    }
    private static object ExecutionDto(ScenarioExecution e,DisplayClock clock)=>new {e.Id,e.Trigger,Status=e.Status.ToString(),Started=clock.Format(e.StartedAt),Ended=clock.Format(e.EndedAt),Steps=e.Steps.Select(s=>new{s.Index,s.Pipeline,s.RunId,s.Outcome,At=clock.Format(s.At)})};
    private static object DeployDto(Deployment d,DisplayClock clock)=>new {d.Id,d.PipelineId,d.PipelineName,d.Version,d.PreviousVersion,d.Sha256,Kind=d.Kind.ToString(),d.Environment,d.By,At=clock.Format(d.At),d.Note};
    private static async Task<(byte[],IFormCollection)> ReadReleaseForm(HttpRequest req,int maximum,CancellationToken ct)
    {
        if(!req.HasFormContentType)throw new ValidationException("Choose a release or designs archive.");
        var form=await req.ReadFormAsync(ct);
        var file=form.Files.GetFile("file");
        if(file==null||file.Length==0||file.Length>maximum)throw new ValidationException($"Choose a non-empty archive of at most {maximum/1024/1024} MB.");
        await using var bytes=new MemoryStream((int)file.Length);
        await file.CopyToAsync(bytes,ct);
        return(bytes.ToArray(),form);
    }
}
