using DataEngineering.Application.Connections;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class FeatureScreenEndpoints
{
    internal static void MapFeatureScreens(this RouteGroupBuilder api)
    {
        var group=api.MapGroup("/analytics/features");
        group.MapGet("",async(FeatureStoreService service, HttpContext http, CancellationToken ct)=>new{
            items=await service.ListAsync(ct),canEdit=http.User.Can(Permission.ManagePipelines)});
        group.MapGet("/options",async(PipelineAppService pipelines, ConnectionAppService connections,CancellationToken ct)=>new{
            pipelines=(await pipelines.ListAsync(ct)).Select(p=>new{p.Pipeline.Id,p.Pipeline.Name}),
            destinations=(await connections.ListAsync(false,ct)).Where(c=>c.CanWrite).Select(c=>new{c.Id,c.Name})});
        group.MapGet("/output/{id:guid}",async(Guid id,FeatureStoreService service,CancellationToken ct)=>
            (await service.OutputColumnsAsync(id,ct)).Select(c=>new {c.Name,type=c.Type.ToString()}));
        group.MapGet("/labels",async(Guid connectionId,string path,PipelineAppService pipelines,CancellationToken ct)=>
            (await pipelines.SuggestColumnsAsync(connectionId,path,ct:ct)).Select(v=>v.Mapping.SourceName));
        group.MapPost("",(FeatureSet input,FeatureStoreService service,CancellationToken ct)=>service.SaveAsync(input,ct));
        group.MapDelete("/{id:guid}",async(Guid id,FeatureStoreService service,CancellationToken ct)=>
        {await service.DeleteAsync(id,ct);return Results.NoContent();});
        group.MapPost("/training",async(TrainingSetRequest input,FeatureStoreService service,CancellationToken ct)=>{
            var result=await service.BuildTrainingSetAsync(input,ct);
            return new {id=result.Saved.Pipeline.Id,result.Saved.Pipeline.Name,result.Saved.Version,result.Notes};
        });
    }
}
