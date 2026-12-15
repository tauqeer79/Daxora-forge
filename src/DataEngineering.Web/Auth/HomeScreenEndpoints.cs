using DataEngineering.Application;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;
using DataEngineering.Web.Localization;

namespace DataEngineering.Web.Auth;

internal static class HomeScreenEndpoints
{
    public static void MapHomeScreens(this RouteGroupBuilder api)
    {
        api.MapGet("/overview",async(OverviewService overview,AttentionService attention,SchedulerStatus scheduler,HttpContext http,CancellationToken ct)=>{
            var v=await overview.GetAsync(ct);
            IReadOnlyList<AttentionItem> items;
            try{items=await attention.ListAsync(ct);}catch(AppException){items=[];}
            return Results.Ok(new {
                name=(http.User.FindFirst("display_name")?.Value??http.User.Identity?.Name??"").Split(' ',StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??"",
                admin=http.User.Role()==AppRole.Administrator,edit=http.User.Can(Permission.ManagePipelines),
                v.Environment,v.Connections,v.EnabledConnections,v.FailingConnections,v.UntestedConnections,v.Sources,v.Destinations,
                v.Models,v.Pipelines,v.RunsToday,v.FailedToday,v.Running,v.AgentsRegistered,v.AgentsOnline,v.Succeeded7d,v.Finished7d,v.RowsWritten7d,
                v.LlmConfigured,v.SmtpConfigured,scheduler.IsHealthy,scheduler.Standby,v.Trend,
                connectors=v.ByConnector.Select(g=>new {g.Connector,g.Count}),
                recent=v.RecentRuns.Select(r=> new{r.Id,r.PipelineName,r.Version,status=r.Status.ToString(),trigger=r.Trigger.ToString(),r.QueuedAt}),
                events=v.RecentActivity?.Select(a=>new{a.At,a.Actor,a.Action,a.Target}),
                attention=items.Select(i=>new {i.Area,title=UiText.Tr(i.Title),detail=i.DetailFormat is {} format?UiText.Sentence(format,i.DetailArgs):i.Detail,i.Link,i.Action})
            });
        });
    }
}
