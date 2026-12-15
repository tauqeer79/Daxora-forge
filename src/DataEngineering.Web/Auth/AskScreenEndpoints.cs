using DataEngineering.Application.Connections;
using DataEngineering.Application.Governance;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class AskScreenEndpoints
{
    internal sealed record Question(string Text);
    internal static void MapAskScreens(this RouteGroupBuilder api)
    {
        var group=api.MapGroup("/analytics/ask");
        group.MapGet("",async (HttpContext http,AskService service,ConnectionAppService connections,CancellationToken ct)=>
        {
            var manage=http.User.Can(Permission.ManagePipelines);
            return new {queries=await service.ListAsync(ct),canManage=manage,canApprove=http.User.Can(Permission.DeployPipelines),
                sources=manage?(await connections.ListSourcesAsync(ct)).Select(c=>new{c.Id,c.Name}).ToList():[],
                filters=Enum.GetNames<FilterKind>()};
        });
        group.MapPost("/answer",(Question question,AskService service,CancellationToken ct)=>service.AskAsync(question.Text,ct));
        group.MapPost("/queries",(ApprovedQueryInput input,AskService service,CancellationToken ct)=>service.SaveAsync(input,ct));
        group.MapPost("/queries/{id:guid}/approve",async(Guid id,AskService service,CancellationToken ct)=>
        {await service.ApproveAsync(id,ct);return Results.NoContent();});
        group.MapDelete("/queries/{id:guid}",async(Guid id,AskService service,CancellationToken ct)=>
        {await service.DeleteAsync(id,ct);return Results.NoContent();});
    }
}
