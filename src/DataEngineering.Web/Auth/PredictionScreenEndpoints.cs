using DataEngineering.Application;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using DataEngineering.Intelligence;

namespace DataEngineering.Web.Auth;

internal static partial class MachineLearningScreens
{
    internal sealed record Selection(Guid ConnectionId,string Path);
    internal sealed record ExplainRow(Guid ConnectionId,string Path,int Row);
    internal sealed record AddScore(Guid PipelineId,string OutputColumn,ScoreMode Mode);
    internal sealed record StageInput(ModelStage Stage);
    internal sealed record KeyInput(string Label);
    internal sealed record ShadowInput(bool Enabled);

    internal static void MapPredictionScreens(this RouteGroupBuilder api)
    {
        var models=api.MapGroup("/analytics/models");
        models.MapGet("",async(HttpContext http,DataIqService service,CancellationToken ct)=>new {
            canEdit=http.User.Can(Permission.ManagePipelines),canDeploy=http.User.Can(Permission.DeployPipelines),
            stages=Enum.GetNames<ModelStage>(),scoreModes=Enum.GetNames<ScoreMode>(),
            models=(await service.ModelsAsync(ct)).Select(ModelView)});
        models.MapGet("/pipelines",async(PipelineAppService pipes,CancellationToken ct)=>(await pipes.ListAsync(ct)).Select(p=>new{p.Pipeline.Id,p.Pipeline.Name}));
        var selected=models.MapGroup("/{id:guid}");
        selected.AddEndpointFilter(async(ctx,next)=>{
            var id=Guid.Parse(ctx.HttpContext.Request.RouteValues["id"]!.ToString()!);
            var models=await ctx.HttpContext.RequestServices.GetRequiredService<DataIqService>().ModelsAsync(ctx.HttpContext.RequestAborted);
            var m=models.FirstOrDefault(m=>m.Id==id);
            if(m is null)return Results.NotFound();
            ctx.HttpContext.Items["selected-analytics-model"]=m;
            return await next(ctx);
        });
        static RegisteredModel Selected(HttpContext http)=>(RegisteredModel)http.Items["selected-analytics-model"]!;
        selected.MapPost("/stage",async(Guid id,StageInput input,DataIqService service,CancellationToken ct)=>{
            await service.SetStageAsync(id,input.Stage,ct);return Results.NoContent();});
        selected.MapPost("/score",async(Guid id,Selection d,DataIqService service,CancellationToken ct)=>{
            var s=await service.ScoreAsync(id,d.ConnectionId,d.Path,ct);return new{s.Rows,s.Scored,s.Columns,s.Preview,s.Csv,s.Note};});
        selected.MapPost("/explain-row",(Guid id,ExplainRow d,DataIqService service,CancellationToken ct)=>service.ExplainRowAsync(id,d.ConnectionId,d.Path,d.Row,ct));
        selected.MapPost("/use",async(Guid id,AddScore d,DataIqService service,CancellationToken ct)=>{
            var r=await service.AddToPipelineAsync(id,d.PipelineId,d.OutputColumn,d.Mode,ct);
            return new {r.Pipeline.Id,r.Pipeline.Name,r.Version};});
        selected.MapGet("/usage",(HttpContext http,DataIqService service,CancellationToken ct)=>service.UsageAsync(Selected(http).Name,ct));
        selected.MapPost("/usage/{pipeline:guid}",async(Guid id,Guid pipeline,DataIqService service,CancellationToken ct)=>{
            var r=await service.MoveUsageAsync(id,pipeline,ct);return new {r.Pipeline.Id,r.Version};});
        selected.MapGet("/monitor",async(Guid id,DataIqService service,CancellationToken ct)=>{
            var m=await service.MonitorAsync(id,ct);
            return new{m.Status,m.Summary,runs=m.Runs.Select(r=>new{r.RunId,r.Pipeline,r.At,r.Rows,r.Status,mean=Finite(r.PredictionMean),psi=Finite(r.PredictionPsi),
                features=r.Features.Select(f=>new{f.Column,psi=Finite(f.Psi),f.Status,bins=f.Bins.Select(b=>new{b.Bin,training=Finite(b.Training),current=Finite(b.Now)})}),
                bins=r.PredictionBins.Select(b=>new{b.Bin,training=Finite(b.Training),current=Finite(b.Now)})})};});
        selected.MapGet("/retraining",async(HttpContext http,ModelOpsService ops,CancellationToken ct)=>{
            var m=Selected(http);
            return new {policy=await ops.PolicyAsync(m.Name,ct)??new RetrainPolicy{ModelName=m.Name,Enabled=false},
                modes=Enum.GetNames<RetrainWhen>(),jobs=(await ops.JobsAsync(modelName:m.Name,ct:ct)).Select(JobView)};
        });
        selected.MapPost("/retraining",async(HttpContext http,RetrainPolicy input,DataIqService service,ModelOpsService ops,CancellationToken ct)=>{
            var m=Selected(http);await service.RequireModelFamilyEditAsync(m.Name,ct);input.ModelName=m.Name;
            return await ops.SavePolicyAsync(input,ct);
        });
        selected.MapPost("/retrain",async(HttpContext http,DataIqService service,ModelOpsService ops,CancellationToken ct)=>{
            var m=Selected(http);await service.RequireModelFamilyEditAsync(m.Name,ct);
            return JobView(await ops.RetrainNowAsync(m.Name,ct));
        });
        selected.MapGet("/serving",async(HttpContext http,ModelServingService serving,CancellationToken ct)=>{
            var name=Selected(http).Name;
            return new {keys=(await serving.KeysAsync(name,ct)).Select(k=>new{k.Id,k.Name,k.Hint,k.CreatedBy,k.CreatedAt,k.LastUsedAt,k.Requests,k.Rows,k.Revoked}),
                shadow=await serving.ShadowReportAsync(name,ct)};
        });
        selected.MapPost("/keys",async(HttpContext http,KeyInput input,DataIqService service,ModelServingService serving,CancellationToken ct)=>{
            var name=Selected(http).Name;await service.RequireModelFamilyEditAsync(name,ct);
            var s=await serving.IssueKeyAsync(name,input.Label,ct);http.Response.Headers.CacheControl="no-store";
            return new {s.Key.Id,s.Key.Hint,s.Secret};
        });
        selected.MapDelete("/keys/{key:guid}",async(HttpContext http,Guid key,DataIqService service,ModelServingService serving,CancellationToken ct)=>{
            var name=Selected(http).Name;await service.RequireModelFamilyEditAsync(name,ct);
            if(!(await serving.KeysAsync(name,ct)).Any(k=>k.Id==key))return Results.NotFound();
            await serving.RevokeKeyAsync(key,ct);return Results.NoContent();
        });
        selected.MapPost("/shadow",async(Guid id,HttpContext http,ShadowInput input,DataIqService service,ModelServingService serving,CancellationToken ct)=>{
            await service.RequireModelFamilyEditAsync(Selected(http).Name,ct);await serving.SetShadowAsync(id,input.Enabled,ct);return Results.NoContent();
        });
    }
    private static object ModelView(RegisteredModel m)=>new{m.Id,m.Name,m.Version,stage=m.Stage.ToString(),m.ExperimentId,m.RunId,m.RunNumber,m.TrainedOn,
        task=m.Task.ToString(),m.Target,summary=Summary(m.Summary),m.Algorithm,m.Importance,m.Shap,m.Dependence,m.ScoringExpression,m.RegisteredBy,
        m.RegisteredAt,m.StageChangedBy,m.StageChangedAt,m.WatchStatus,m.WatchSummary,m.WatchAt,m.Shadow};
}
