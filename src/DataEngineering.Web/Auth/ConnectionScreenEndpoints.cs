using DataEngineering.Application.Connections;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class ConnectionScreenEndpoints
{
    internal sealed record WriteTest(int Rows, string Schema);
    internal sealed record Activation(bool Disabled);
    internal static void MapConnectionScreens(this RouteGroupBuilder api)
    {
        api.MapGet("/connection-manager", async (ConnectionAppService service, HttpContext http, CancellationToken ct) =>
        {
            var list = await service.ListAsync(true, ct);
            return Results.Ok(new {
                canCreate = http.User.Can(Permission.ManageOwnConnections), canWriteTest = http.User.Can(Permission.ManageAllConnections),
                connections = list.Select(c => new { c.Id, c.Name, c.Description, c.ConnectorKey, c.ConnectorName,
                    role = (int)c.Role, c.OwnerName, c.IsDisabled, c.CanEdit, c.LastTestSucceeded }),
                connectors = service.Connectors.Select(d => new {
                    d.Key, d.DisplayName, d.Category, roles = (int)d.SupportedRoles, d.Summary, d.FileExtensions,
                    fields = d.Fields.Select(f => new { f.Key, f.Label, kind = f.Kind.ToString(), f.Required,
                        initial = f.Kind == FieldKind.Secret ? null : f.Default, f.Placeholder, f.Help, f.Choices, f.VisibleWhen })
                })
            });
        });
        api.MapGet("/connection-manager/{id:guid}", async (Guid id, ConnectionAppService service, CancellationToken ct) =>
        {
            var c = await service.GetAsync(id, ct);
            if (!c.CanEdit) return Results.Forbid();
            return Results.Ok(new { c.Id, c.Name, c.Description, c.ConnectorKey, role = (int)c.Role, c.Settings, c.HasSecret });
        });
        api.MapDelete("/connection-manager/{id:guid}", async (Guid id, ConnectionAppService service, CancellationToken ct) =>
        { await service.DeleteAsync(id, ct); return Results.NoContent(); });
        api.MapPost("/connection-manager/probe", async (ConnectionInput input, ConnectionAppService service, CancellationToken ct) =>
        {
            var probe = await service.ProbeRestDraftAsync(input, ct: ct);
            return Results.Ok(new { probe.Format, probe.RecordsPath, probe.Records, probe.Suggested, probe.Notes });
        });
        api.MapPost("/connection-manager/{id:guid}/write-test", async (Guid id, WriteTest input, WriteSelfTestService service, CancellationToken ct) =>
            Results.Ok(await service.RunAsync(id,input.Rows,input.Schema,ct)));
        api.MapPost("/connection-manager/databases", async (ConnectionInput input, ConnectionAppService service, CancellationToken ct) =>
            Results.Ok(await service.AccessibleDatabasesAsync(input, ct)));
        api.MapPost("/connection-manager/test", async (ConnectionInput input, ConnectionAppService service, CancellationToken ct) =>
            Results.Ok(await service.TestDraftAsync(input, ct)));
        api.MapPost("/connection-manager/{id:guid}/clone", async (Guid id, ConnectionAppService service, CancellationToken ct) =>
            Results.Ok(new { (await service.CloneAsync(id, ct)).Id }));
        api.MapPost("/connection-manager/{id:guid}/activation", async (Guid id, Activation activation, ConnectionAppService service, CancellationToken ct) =>
        {
            await service.SetDisabledAsync(id, activation.Disabled, ct);
            return Results.NoContent();
        });
        api.MapPost("/connection-manager/{key}/upload", async (string key, HttpRequest request, ConnectionAppService service, CancellationToken ct) =>
        {
            var form = await request.ReadFormAsync(ct);
            if (form.Files.GetFile("file") is not { } file) return Results.BadRequest("Choose a file.");
            await using var stream = file.OpenReadStream();
            var result = await service.UploadAsync(key, stream, Path.GetFileName(file.FileName), ct);
            return Results.Ok(new { result.Token, result.OriginalName, result.Size });
        });
    }
}
