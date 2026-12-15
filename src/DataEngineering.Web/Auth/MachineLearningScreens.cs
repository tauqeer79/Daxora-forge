using DataEngineering.Application;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using DataEngineering.Intelligence;

namespace DataEngineering.Web.Auth;

internal static partial class MachineLearningScreens
{
    internal sealed record ExperimentInput(string Name,string Description,Guid ConnectionId,string Path,string Target);
    internal sealed record RegisterInput(Guid RunId,string Name);
    internal sealed record RunInput(Guid RunId);
    internal sealed record ForecastInput(Guid ConnectionId,string Path,string DateColumn,string? Measure,Agg Agg,TimeGrain Grain,int Horizon,int? Season,bool Explain=false);

    internal static void MapLearningScreens(this RouteGroupBuilder api)
    {
        var ex=api.MapGroup("/analytics/experiments");
        ex.MapGet("",async(HttpContext http,DataIqService service,ModelOpsService ops,CancellationToken ct)=>
        {
            var items=await service.ExperimentsAsync(ct);
            var modes=new[]{AutoMlModes.Quick,AutoMlModes.Interpretable,AutoMlModes.HighPerformance,AutoMlModes.Custom};
            return new {canEdit=http.User.Can(Permission.ManagePipelines),items=items.Select(ExperimentView),
                presets=modes.Select(mode=>{var (algorithms,tune)=AutoMlModes.For(mode);return new {mode,algorithms,tune,description=AutoMlModes.Describe(mode)};}),
                algorithms=Algorithms.All,pythonAlgorithms=Algorithms.Python,agentCanTrain=await ops.AgentCanTrainAsync(ct)};
        });
        ex.MapGet("/python",(DataIqService service,CancellationToken ct)=>service.PythonStatusAsync(ct));
        ex.MapPost("",async(ExperimentInput input,DataIqService service,CancellationToken ct)=>
            ExperimentView(await service.CreateExperimentAsync(input.Name,input.ConnectionId,input.Path,input.Target,input.Description,ct)));
        ex.MapDelete("/{id:guid}",async(Guid id,DataIqService service,CancellationToken ct)=>
        {await service.DeleteExperimentAsync(id,ct); return Results.NoContent();});
        ex.MapPost("/{id:guid}/train",async(Guid id,TrainSpec input,DataIqService service,CancellationToken ct)=>
        {
            var (run,result)=await service.RunExperimentAsync(id,input,ct);
            var c=result.Classification;
            return new {run=RunView(run),result.DroppedRows,regression=result.Regression,trainRegression=result.TrainRegression,trainAccuracy=Finite(result.TrainAccuracy),
                classification=c is null?null:new {c.Accuracy,c.Auc,c.MacroF1,c.PerClass,c.Labels,
                    confusion=Enumerable.Range(0,c.Confusion.GetLength(0)).Select(i=>Enumerable.Range(0,c.Confusion.GetLength(1)).Select(j=>c.Confusion[i,j]))}};
        });
        ex.MapPost("/{id:guid}/automl",async(Guid id,AutoMlSpec input,DataIqService service,ModelOpsService ops,CancellationToken ct)=>
        {await service.RequireExperimentEditAsync(id,ct);return JobView(await ops.QueueAutoMlAsync(id,input,ct));});
        ex.MapGet("/{id:guid}/jobs",async(Guid id,DataIqService service,ModelOpsService ops,CancellationToken ct)=>
        {
            if(!(await service.ExperimentsAsync(ct)).Any(e=>e.Id==id))throw new NotFoundException("Experiment unavailable.");
            return (await ops.JobsAsync(experimentId:id,ct:ct)).Select(JobView);
        });
        ex.MapPost("/{id:guid}/register",async(Guid id,RegisterInput input,DataIqService service,CancellationToken ct)=>
        {var model=await service.RegisterAsync(id,input.RunId,input.Name,ct);return new {model.Id,model.Name,model.Version,stage=model.Stage.ToString()};});
        ex.MapPost("/{id:guid}/explain",async(Guid id,RunInput input,DataIqService service,CancellationToken ct)=>
        {
            var e=(await service.ExperimentsAsync(ct)).SingleOrDefault(e=>e.Id==id)??throw new NotFoundException("Experiment unavailable.");
            var r=e.Runs.SingleOrDefault(r=>r.Id==input.RunId)??throw new NotFoundException("Run unavailable.");
            return await service.ExplainAsync($"Model predicting {e.Target}",new {task=e.Task.ToString(),r.Algorithm,summary=Summary(r.Summary),r.Features,r.Settings},ct);
        });
        api.MapPost("/analytics/forecast",async(ForecastInput input,DataIqService service,CancellationToken ct)=>
        {
            var f=await service.ForecastAsync(input.ConnectionId,input.Path,input.DateColumn,input.Measure,input.Agg,input.Grain,input.Horizon,input.Season,ct);
            var backtests=f.Backtests.Select(b=>new {b.Label,mae=Finite(b.Mae),rmse=Finite(b.Rmse),mape=Finite(b.Mape)}).ToList();
            var explanation=input.Explain?await service.ExplainAsync($"Forecast of {input.Measure??"rows"}",new {method=f.Method.ToString(),f.Holdout,f.Season,backtests,f.Forecast,f.Note},ct):null;
            return new {method=Forecasting.Label(f.Method),f.History,f.Forecast,backtests,f.Holdout,f.Season,f.Note,explanation};
        });
    }

    static double? Finite(double? n)=>n is double x&&double.IsFinite(x)?x:null;
    static object Summary(RunSummary s)=>new{s.ScoreName,score=Finite(s.Score),s.TrainRows,s.TestRows,r2=Finite(s.R2),mae=Finite(s.Mae),
        rmse=Finite(s.Rmse),accuracy=Finite(s.Accuracy),auc=Finite(s.Auc),macroF1=Finite(s.MacroF1),s.Notes,
        ranking=s.Ranking.Select(r=>new{r.Column,association=Finite(r.Association),weight=Finite(r.Weight),r.Selected})};
    static object RunView(ExperimentRun r)=>new{r.Id,r.Number,r.At,r.By,r.Features,r.TestShare,r.Seed,r.Lambda,r.TopK,r.DatasetRows,r.DatasetSampled,
        summary=Summary(r.Summary),r.Algorithm,r.Settings,r.Seconds,r.Batch,r.Importance,r.Shap,r.Dependence};
    static object ExperimentView(Experiment e)=>new {e.Id,e.Name,e.Description,e.Dataset,e.Target,task=e.Task.ToString(),e.CreatedBy,e.CreatedAt,runs=e.Runs.Select(RunView)};
    static object JobView(TrainingJob j)=>new{j.Id,j.Title,status=j.Status.ToString(),j.QueuedAt,j.StartedAt,j.EndedAt,j.Outcome,j.RunIds,j.NewModelId,j.OnAgent,j.AgentName};
}

