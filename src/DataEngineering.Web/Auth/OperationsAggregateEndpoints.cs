using DataEngineering.Application;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record AggregateDraftInput(Guid ConnectionId, string SourceObject, string Request);
    internal sealed record AggregateRefreshInput(bool Rebuild);

    private static void MapAggregateScreens(RouteGroupBuilder ops)
    {
        ops.MapGet("/aggregates", async (AggregateLayerService service, ProjectService projects, SettingsAppService settings, ConnectionAppService connections, HttpContext http, CancellationToken ct) =>
        {
            var list = await service.ListAsync(ct);
            var targets = (await connections.ListAsync(false, ct)).Where(c => BackfillAppService.DatabaseTargets.Contains(c.ConnectorKey) && c.Role.HasFlag(ConnectionRole.Destination));
            var defaults = new AggregateDefinition { WeekStart = (await settings.BrandingAsync(ct)).WeekStart, GulfCalendar = true,
                Grains = [AggGrain.Day, AggGrain.Week, AggGrain.Month], Measures = [new() { Function = AggregateFunction.Count, Name = "row_count" }], TablePrefix = "Agg_" };
            return new { CanEdit = http.User.Can(Permission.ManagePipelines), Defaults = defaults,
                Sources = (await connections.ListSourcesAsync(ct)).Select(c => new { c.Id, c.Name }),
                Targets = targets.Select(c => new { c.Id, c.Name, Schema = DefaultTargetSchema(c) }),
                Projects = (await projects.VisibleAsync(ct)).Select(p => new { p.Id, p.Name }),
                Grains = EnumOptions<AggGrain>(), Weeks = EnumOptions<WeekStart>(), Functions = EnumOptions<AggregateFunction>(),
                Zones = TimeZoneInfo.GetSystemTimeZones().Select(z => z.Id),
                Items = list.Select(a => new { a.Id, a.Name, a.Description, a.ProjectId, a.SourceObject, a.RefreshMinutes,
                    a.Enabled, a.Grains, a.TargetSchema, a.TablePrefix, a.UpdatedAt }) };
        });
        ops.MapGet("/aggregates/{id:guid}", async (Guid id, AggregateLayerService service, CancellationToken ct) =>
        {
            var v = await service.GetAsync(id, ct);
            return new { v.Definition, v.LocalNow, v.NextRefresh,
                Grains = v.Grains.Select(g => new { g.Grain, g.Table, g.OpenPeriod, g.OpenFrom, g.NextFrom, g.NextTo, g.FinalThroughLabel, g.ReadQuery,
                    g.State, PipelineId = g.Pipeline?.Id, DeployedVersion = g.Pipeline?.DeployedVersion,
                    RunStatus = g.LastRun?.Status.ToString() }) };
        });
        ops.MapGet("/aggregates/source/{id:guid}", async (Guid id, ConnectionAppService connections, CancellationToken ct) =>
            (await connections.DiscoverAsync(id, ct)).Objects.Select(o => o.Path));
        ops.MapGet("/aggregates/columns/{id:guid}", async (Guid id, string sourceObject, PipelineAppService pipelines, CancellationToken ct) =>
            (await pipelines.SuggestColumnsAsync(id, sourceObject, ct)).Select(s => new { Name = s.Mapping.SourceName, Type = s.Mapping.TargetType.Type.ToString() }));
        ops.MapPost("/aggregates/draft", async (AggregateDraftInput input, AggregateAssistant assistant, PipelineAppService pipelines, AccessGuard guard, CancellationToken ct) =>
        {
            await guard.RequireAsync(Permission.ManagePipelines, ct);
            var cols = (await pipelines.SuggestColumnsAsync(input.ConnectionId, input.SourceObject, ct)).Select(s => s.Mapping).ToList();
            return await assistant.DraftAsync(input.Request, cols, ct);
        });
        ops.MapPost("/aggregates", async (AggregateDefinition input, AggregateLayerService service, CancellationToken ct) => new { (await service.SaveAsync(input, ct)).Id });
        ops.MapPost("/aggregates/{id:guid}/refresh", async (Guid id, AggregateRefreshInput input, AggregateLayerService service, CancellationToken ct) =>
            new { Queued = await service.RefreshNowAsync(id, input.Rebuild, ct) });
        ops.MapDelete("/aggregates/{id:guid}", async (Guid id, AggregateLayerService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            return Results.NoContent();
        });
    }

    private static object EnumOptions<T>() where T : struct, Enum => Enum.GetValues<T>().Select(v => new { Name = v.ToString(), Value = Convert.ToInt32(v) });
    private static string DefaultTargetSchema(ConnectionView c)
    {
        if (c.Settings.TryGetValue("schema", out var schema) && !string.IsNullOrEmpty(schema)) return schema;
        return c.ConnectorKey switch
        {
            "postgresql" => "public",
            "mysql" => c.Settings.GetValueOrDefault("database", ""),
            "oracle" => c.Settings.GetValueOrDefault("user", "").ToUpperInvariant(),
            _ => "dbo"
        };
    }
}
