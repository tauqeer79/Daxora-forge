using DataEngineering.Application.Modeling;
using DataEngineering.Connectors.Abstractions;

namespace DataEngineering.Web.Auth;

internal static class WarehouseVersionEndpoints
{
    internal sealed record RestoreRequest(Guid ExpectedActive);

    internal static void MapWarehouseVersions(this RouteGroupBuilder api)
    {
        var versions = api.MapGroup("/publications/{id:guid}");
        versions.AddEndpointFilter(async (ctx, next) =>
        {
            try { return await next(ctx); }
            catch (WarehouseVersionConflict ex) { return Results.Conflict(ex.Message); }
        });
        versions.MapGet("/retention", (Guid id, WarehouseVersionService service, CancellationToken ct) =>
            service.RetentionAsync(id, ct));
        versions.MapPut("/retention", async (Guid id, WarehouseRetentionPolicy policy, WarehouseVersionService service, CancellationToken ct) =>
        {
            await service.SetRetentionAsync(id, policy, ct);
            return Results.NoContent();
        });
        versions.MapPost("/retire", async (Guid id, RestoreRequest request, WarehouseVersionService service, CancellationToken ct) =>
        {
            await service.RetireAsync(id, request.ExpectedActive, ct);
            return Results.NoContent();
        });
        versions.MapGet("/versions", (Guid id, WarehouseVersionService service, CancellationToken ct) =>
            service.ListAsync(id, ct));
        versions.MapPost("/restore", async (Guid id, RestoreRequest request, WarehouseVersionService service, CancellationToken ct) =>
        {
            await service.RestoreAsync(id, request.ExpectedActive, ct);
            return Results.NoContent();
        });
    }
}
