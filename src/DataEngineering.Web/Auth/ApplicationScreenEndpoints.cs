using DataEngineering.Application.Collaboration;
using DataEngineering.Application.Governance;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class ApplicationScreenEndpoints
{
    internal static void MapApplicationScreens(this RouteGroupBuilder api)
    {
        api.MapGet("/inbox", async (DiscussionService service, CancellationToken ct) =>
            (await service.InboxAsync(ct: ct)).Select(i => new { i.Id, i.From, i.Kind, i.Text, i.CreatedAt, i.ReadAt, i.Link }));
        api.MapPost("/inbox/read", async (Guid? id, DiscussionService service, CancellationToken ct) =>
        {
            await service.MarkReadAsync(id, ct);
            return Results.NoContent();
        });
        api.MapGet("/dashboards", async (ChartService service, HttpContext http, CancellationToken ct) =>
            new {
                canEdit = http.User.Can(Permission.ManagePipelines),
                items = (await service.DashboardsAsync(ct)).Select(d => new {
                    d.Id, d.Name, d.Description, d.CreatedBy, widths = d.Tiles.Select(t => t.Width)
                })
            });
        api.MapPost("/dashboards", async (ChartService service, CancellationToken ct) =>
        {
            var items = await service.DashboardsAsync(ct);
            var dashboard = await service.SaveDashboardAsync(new Dashboard { Name = $"Dashboard {items.Count + 1}" }, ct);
            return Results.Ok(new { dashboard.Id });
        });
    }
}
