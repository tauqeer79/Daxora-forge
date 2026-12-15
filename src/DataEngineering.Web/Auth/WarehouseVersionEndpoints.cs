using DataEngineering.Application.Modeling;

namespace DataEngineering.Web.Auth;

internal static class WarehouseVersionEndpoints
{
    internal sealed record RestoreRequest(Guid ExpectedActive);

    internal static void MapWarehouseVersions(this RouteGroupBuilder api)
    {
        api.MapGet("/publications/{id:guid}/versions", (Guid id, WarehouseVersionService service, CancellationToken ct) =>
            service.ListAsync(id, ct));
        api.MapPost("/publications/{id:guid}/restore", async (Guid id, RestoreRequest request, WarehouseVersionService service, CancellationToken ct) =>
        {
            await service.RestoreAsync(id, request.ExpectedActive, ct);
            return Results.NoContent();
        });
    }
}
