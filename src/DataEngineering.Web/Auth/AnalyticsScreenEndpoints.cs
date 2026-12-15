using DataEngineering.Application;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Governance;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class AnalyticsScreenEndpoints
{
    internal sealed record RenderRequest(ChartDefinition Chart, List<ChartFilter>? Filters, bool Refresh);
    internal sealed record PinRequest(Guid? DashboardId);
    internal sealed record ChartFilters(List<ChartFilter>? Filters, bool Refresh);
    internal sealed record EditDashboard(string Name, string Description, List<DashboardTile> Tiles, List<string> FilterColumns, int RefreshMinutes);

    internal static void MapAnalyticsScreens(this RouteGroupBuilder api)
    {
        api.MapDataIqScreens();
        api.MapAskScreens();
        api.MapFeatureScreens();
        api.MapLearningScreens();
        api.MapPredictionScreens();
        var charts = api.MapGroup("/analytics/charts");
        charts.MapGet("", async (HttpContext http, ChartService service, CancellationToken ct) =>
            new { canEdit=http.User.Can(Permission.ManagePipelines), items=await service.ListAsync(ct) });
        charts.MapGet("/options", () => new {
            types=Enum.GetNames<ChartType>(), aggregations=Enum.GetNames<ChartAgg>(), grains=Enum.GetNames<ChartGrain>(), operators=Enum.GetNames<FilterOp>(),
            template=new ChartDefinition { Measures=[new ChartMeasure { Agg=ChartAgg.Count }] }
        });
        charts.MapGet("/{id:guid}", async (Guid id, ChartService service, CancellationToken ct) =>
        {
            var c=await service.GetAsync(id,ct);
            return c is null ? Results.NotFound() : Results.Ok(new { chart=c, canEdit=await service.CanEditAsync(c.ProjectId,ct) });
        });
        charts.MapGet("/columns", async (Guid connectionId, string path, ChartService service, AccessGuard guard, ConnectionAppService connections, CancellationToken ct) =>
        {
            await guard.RequireAsync(Permission.ManagePipelines,ct);
            await connections.GetAsync(connectionId,ct);
            var (_,rows,cols)=await service.DataAsync(connectionId,path,ct:ct);
            var chart=new ChartDefinition {ConnectionId=connectionId,ObjectPath=path};
            ChartEngine.Suggest(chart,cols);
            var map=new ChartDefinition {ConnectionId=connectionId,ObjectPath=path,Type=ChartType.Map};
            ChartEngine.SuggestMap(map,cols);
            return new {columns=cols,rowCount=rows.Count,suggestion=chart,map};
        });
        charts.MapPost("/preview", async (RenderRequest input, ChartService service, AccessGuard guard, ConnectionAppService connections, CancellationToken ct) =>
        {
            await guard.RequireAsync(Permission.ManagePipelines,ct);
            await connections.GetAsync(input.Chart.ConnectionId,ct);
            return await service.RunAsync(input.Chart,input.Filters,input.Refresh,ct);
        });
        charts.MapPost("/{id:guid}/render", async (Guid id, ChartFilters input, ChartService service, CancellationToken ct) =>
        {
            var c=await service.GetAsync(id,ct);
            return c is null ? Results.NotFound() : Results.Ok(await service.RunAsync(c,input.Filters,input.Refresh,ct));
        });
        charts.MapPost("", async (ChartDefinition input, ChartService service, ConnectionAppService connections, CancellationToken ct) =>
        {
            await connections.GetAsync(input.ConnectionId,ct);
            if (await service.GetAsync(input.Id,ct) is { } saved) input.ProjectId=saved.ProjectId;
            else input.ProjectId=null;
            return await service.SaveAsync(input,ct);
        });
        charts.MapPost("/{id:guid}/pin", async (Guid id, PinRequest input, ChartService service, CancellationToken ct) =>
        {
            var chart=await service.GetAsync(id,ct);
            if(chart is null)return Results.NotFound();
            var board=input.DashboardId is { } dest ? await service.DashboardAsync(dest,ct) : new Dashboard {Name=chart.Name+" dashboard"};
            if(board is null)return Results.NotFound();
            board.Tiles.Add(new DashboardTile { ChartId=chart.Id,Width=chart.Type==ChartType.Kpi?3:6,Height=chart.Type==ChartType.Kpi?160:320 });
            return Results.Ok(new { (await service.SaveDashboardAsync(board,ct)).Id });
        });
        charts.MapDelete("/{id:guid}", async (Guid id, ChartService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(id,ct);return Results.NoContent();
        });

        var boards=api.MapGroup("/analytics/dashboards/{id:guid}");
        boards.MapGet("", async (Guid id, ChartService service, CancellationToken ct) =>
        {
            var d=await service.DashboardAsync(id,ct);
            if(d is null) return Results.NotFound();
            var canEdit=await service.CanEditAsync(d.ProjectId,ct);
            var all=await service.OpenableAsync(ct);
            return Results.Ok(new { d.Id,d.Name,d.Description,d.Tiles,d.FilterColumns,d.RefreshMinutes,canEdit,
                charts=all.Where(c=>canEdit || d.Tiles.Any(t=>t.ChartId==c.Id)) });
        });
        boards.MapPut("", async (Guid id, EditDashboard input, ChartService service, CancellationToken ct) =>
        {
            var d=await service.DashboardAsync(id,ct);
            if(d is null) return Results.NotFound();
            var available=(await service.OpenableAsync(ct)).Select(c=>c.Id).ToHashSet();
            if(input.Tiles.Any(t=>!available.Contains(t.ChartId)||t.Width is <3 or >12||t.Height is <160 or >720) || input.RefreshMinutes<0)
                throw new ValidationException("Choose accessible charts and valid tile sizes.");
            d.Name=input.Name;d.Description=input.Description;d.Tiles=input.Tiles;d.FilterColumns=input.FilterColumns;d.RefreshMinutes=input.RefreshMinutes;
            await service.SaveDashboardAsync(d,ct);return Results.NoContent();
        });
        boards.MapGet("/filters", async (Guid id, ChartService service, CancellationToken ct) =>
        {
            var d=await service.DashboardAsync(id,ct);
            if(d is null)return Results.NotFound();
            var chartIds=d.Tiles.Select(t=>t.ChartId).ToHashSet();
            var sources=(await service.OpenableAsync(ct)).Where(c=>chartIds.Contains(c.Id)).Select(c=>(c.ConnectionId,c.ObjectPath)).Distinct();
            var result=new Dictionary<string,SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach(var (connectionId,path) in sources)
            {
                var (_,_,cols)=await service.DataAsync(connectionId,path,ct:ct);
                foreach(var c in cols)
                {
                    if(!result.TryGetValue(c.Name,out var values))result[c.Name]=values=new(StringComparer.OrdinalIgnoreCase);
                    values.UnionWith(c.TopValues);
                }
            }
            return Results.Ok(result);
        });
        boards.MapGet("/mail", async (Guid id, ChartService service, DashboardMailService mail, CancellationToken ct) =>
        {
            var d=await service.DashboardAsync(id,ct);
            if(d is null)return Results.NotFound();
            var (smtpReady,timeZone)=await mail.StatusAsync(ct);
            var schedules=new List<object>();
            foreach(var schedule in d.Subscriptions) schedules.Add(new {schedule,next=await mail.NextAsync(schedule,ct)});
            return Results.Ok(new {smtpReady,timeZone,schedules,template=new DashboardSubscription()});
        });
        boards.MapPost("/mail", async (Guid id, DashboardSubscription input, DashboardMailService mail, CancellationToken ct) =>
            await mail.SaveSubscriptionAsync(id,input,ct));
        boards.MapDelete("/mail/{subscription:guid}", async (Guid id, Guid subscription, DashboardMailService mail, CancellationToken ct) =>
        {await mail.DeleteSubscriptionAsync(id,subscription,ct); return Results.NoContent();});
        boards.MapPost("/mail/{subscription:guid}/send", async (Guid id, Guid subscription, DashboardMailService mail, CancellationToken ct) =>
            Results.Ok(await mail.SendNowAsync(id,subscription,ct)));
        boards.MapPost("/mail/preview", async (Guid id, DashboardSubscription input, DashboardMailService mail, CancellationToken ct) =>
        {var preview=await mail.PreviewAsync(id,input,ct); return new {preview.Subject,preview.PreviewHtml,preview.Tiles,preview.Failed};});
        boards.MapDelete("", async (Guid id, ChartService service, CancellationToken ct) =>
        {await service.DeleteDashboardAsync(id,ct);return Results.NoContent();});
    }
}
