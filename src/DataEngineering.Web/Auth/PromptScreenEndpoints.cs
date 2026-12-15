using DataEngineering.Application.Connections;
using DataEngineering.Application.GenAi;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class PromptScreenEndpoints
{
    internal sealed record Sample(PromptTemplate Design,int Rows,Guid? CompareProfileId,bool Compare);
    internal sealed record Pipeline(Guid Id);
    public static void MapPromptScreens(this RouteGroupBuilder api)
    {
        var group=api.MapGroup("/prompts");
        group.MapGet("",async(PromptStudioService studio,SettingsAppService settings,PipelineAppService pipelines,HttpContext http,CancellationToken ct)=>
            Results.Ok(new {edit=http.User.Can(Permission.ManagePipelines),models=await settings.ModelConnectionsAsync(ct),
                templates=(await studio.ListAsync(ct)).Select(p=>new {p.Id,p.Name,p.Description,p.ObjectPath,p.UpdatedAt,p.UpdatedBy}),
                pipelines=(await pipelines.ListAsync(ct)).Where(p=>p.CanEdit).Select(p=>new {p.Pipeline.Id,p.Pipeline.Name})}));
        group.MapGet("/{id:guid}",(Guid id,PromptStudioService studio,CancellationToken ct)=>studio.GetAsync(id,ct));
        group.MapGet("/columns",(Guid connection,string path,PromptStudioService studio,CancellationToken ct)=>studio.ColumnsAsync(connection,path,ct));
        group.MapPost("/test",async(Sample input,ConnectionAppService connections,PromptStudioService studio,CancellationToken ct)=>{
            await connections.GetAsync(input.Design.ConnectionId,ct);
            return Results.Ok(await studio.TestAsync(input.Design,input.Rows,input.CompareProfileId,input.Compare,ct));
        });
        group.MapPost("",async(PromptTemplate input,PromptStudioService studio,ConnectionAppService connections,CancellationToken ct)=>{
            await connections.GetAsync(input.ConnectionId,ct);
            input.Id=Guid.NewGuid();input.ProjectId=null;return Results.Ok(await studio.SaveAsync(input,ct));
        });
        group.MapPost("/{id:guid}",async(Guid id,PromptTemplate input,PromptStudioService studio,ConnectionAppService connections,CancellationToken ct)=>{
            var existing=await studio.GetAsync(id,ct);await connections.GetAsync(input.ConnectionId,ct);
            if(input.UpdatedAt!=existing.UpdatedAt)return Results.Conflict("The prompt changed. Reload before saving.");
            input.Id=id;input.ProjectId=existing.ProjectId;return Results.Ok(await studio.SaveAsync(input,ct));
        });
        group.MapPost("/{id:guid}/promote",async(Guid id,Pipeline target,PromptStudioService studio,CancellationToken ct)=>{
            var result=await studio.AddToPipelineAsync(id,target.Id,ct);return Results.Ok(new{result.Pipeline.Id,result.Pipeline.Name,result.Version});
        });
        group.MapDelete("/{id:guid}",async(Guid id,PromptStudioService studio,CancellationToken ct)=>{await studio.DeleteAsync(id,ct);return Results.NoContent();});
    }
}
