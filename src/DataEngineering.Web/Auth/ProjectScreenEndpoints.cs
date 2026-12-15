using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;
using DataEngineering.Intelligence;

namespace DataEngineering.Web.Auth;

internal static class ProjectScreenEndpoints
{
    internal sealed record Create(string Name, string Description, string Color);
    internal sealed record BuildModel(Guid ModelId, ModelStyle Style, Guid Target, string Schema, AutoSchedule Schedule, string Time);
    public static void MapProjectScreens(this RouteGroupBuilder api)
    {
        api.MapPost("/quick-load/shape", (List<ProjectStartObject> objects, AutoLoadService auto, CancellationToken ct) =>
            auto.AnalyzeShapeAsync(objects.Select(o => (o.ConnectionId, o.ObjectPath)).ToList(), ct));
        api.MapPost("/quick-load/copy-plan", async (List<AutoLoadRequest> requests, AutoLoadService auto, CancellationToken ct) =>
        {
            var rows = new List<AutoLoadPlan>();
            foreach (var request in requests) rows.AddRange(await auto.PlanAsync(request, ct));
            return Results.Ok(rows.Select(r => new { r.Object, r.PipelineName, r.TargetTable, r.Key, r.Watermark, r.Columns,
                load = r.LoadMode.ToString(), write = r.WriteMode.ToString(), r.Rules, r.Evidence, r.Problem }));
        });
        api.MapPost("/quick-load/copy", async (List<AutoLoadRequest> requests, AutoLoadService auto, CancellationToken ct) =>
        {
            var rows = new List<AutoLoadResult>();
            foreach (var request in requests) rows.AddRange(await auto.CreateAsync(request, ct));
            return Results.Ok(new { rows });
        });
        api.MapPost("/quick-load/build", async (BuildModel input, AutoLoadService auto, CancellationToken ct) =>
        {
            var (rows, scenario, notes) = await auto.CreateFromModelAsync(input.ModelId, input.Style, input.Target, input.Schema, input.Schedule, input.Time, ct:ct);
            return Results.Ok(new { rows, scenario = scenario?.Name, notes });
        });
        api.MapPost("/projects/analyze", async (List<ProjectStartObject> objects, ProjectStartService service, CancellationToken ct) =>
        {
            var plan = await service.AnalyzeAsync(objects, ct);
            return Results.Ok(new { plan.Shape, plan.Overview, plan.Steps, plan.Description,
                profiles = plan.Profiles.Select(p => new { p.ObjectPath, p.IsComplete, p.RowsScanned, p.DuplicateRows }) });
        });
        api.MapPost("/projects/start", async (ProjectStartRequest input, ProjectStartService service, CancellationToken ct) =>
        {
            var created = await service.CreateAsync(input, ct);
            return Results.Ok(new { created.Project.Id, created.Built, created.ScenarioName, created.Notes });
        });
        api.MapGet("/projects", async (ProjectService projects, HttpContext http, CancellationToken ct) =>
            Results.Ok(new {
                canCreate = http.User.Can(Permission.ManagePipelines),
                shared = (await projects.OpenableItemsAsync(ct)).Count(i => i.ProjectId is null),
                items = (await projects.SummariesAsync(ct)).Select(s => new {
                    s.Project.Id, s.Project.Name, s.Project.Description, s.Project.Color,
                    role = s.MyRole?.ToString(), s.Pipelines, s.Connections, s.Scenarios, s.Charts, s.Dashboards,
                    members = s.Members.Select(m => new { m.DisplayName, m.UserName, role = m.Role.ToString() })
                })
            }));
        api.MapPost("/projects", async (Create input, ProjectService projects, CancellationToken ct) =>
            Results.Ok(new { (await projects.SaveAsync(null, input.Name, input.Description, input.Color, ct)).Id }));
        api.MapPost("/projects/sample", async (SampleProjectService sample, ProjectService projects, CancellationToken ct) =>
        {
            var result = await sample.CreateAsync(runNow: true, ct: ct);
            await projects.SetFocusAsync(result.Project.Id, ct);
            return Results.Ok(new { result.Project.Id });
        });
    }
}


