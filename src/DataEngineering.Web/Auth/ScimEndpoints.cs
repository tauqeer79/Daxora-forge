using System.Text.Json;
using System.Text.Json.Nodes;
using DataEngineering.Application.Security;

namespace DataEngineering.Web.Auth;

/// <summary>
/// SCIM 2.0 for Entra ID and Okta provisioning at /scim/v2 (Users; groups are mapped to roles instead of provisioned).
/// Every call needs the SCIM bearer token created on the Users page; nothing here uses the browser sign-in.
/// </summary>
public static class ScimEndpoints
{
    public const string Base = "/scim/v2";
    const string ContentType = "application/scim+json";

    static IResult Json(JsonNode body, int status = 200) => Results.Content(body.ToJsonString(), ContentType, null, status);

    public static IResult Error(int status, string detail, string? scimType = null) => Json(new JsonObject
    {
        ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:Error"),
        ["status"] = status.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["scimType"] = scimType,
        ["detail"] = detail,
    }, status);

    static string BaseUrl(HttpContext ctx) => $"{ctx.Request.Scheme}://{ctx.Request.Host}{ctx.Request.PathBase}{Base}";

    static async Task<JsonObject> BodyAsync(HttpContext ctx)
    {
        try
        {
            return await JsonNode.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted) as JsonObject
                   ?? throw new ScimException(400, "The request body must be a JSON object.", "invalidSyntax");
        }
        catch (JsonException ex) { throw new ScimException(400, "The request body is not valid JSON: " + ex.Message, "invalidSyntax"); }
    }

    static async Task<IResult> Guarded(HttpContext ctx, ScimService scim, Func<Task<IResult>> action)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
        if (!await scim.AuthenticateAsync(token, ctx.RequestAborted)) return Error(401, "A valid SCIM token is required (Users page › Single sign-on › SCIM token).");
        ctx.Response.Headers.CacheControl = "no-store";
        try { return await action(); }
        catch (ScimException ex) { return Error(ex.Status, ex.Message, ex.ScimType); }
        catch (Application.ValidationException ex) { return Error(400, ex.Message, "invalidValue"); }
    }

    public static void MapScimEndpoints(this WebApplication app)
    {
        var g = app.MapGroup(Base).AllowAnonymous().DisableAntiforgery();

        g.MapGet("/ServiceProviderConfig", (HttpContext ctx, ScimService scim) => Guarded(ctx, scim, () => Task.FromResult(Json(new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:schemas:core:2.0:ServiceProviderConfig"),
            ["patch"] = new JsonObject { ["supported"] = true },
            ["bulk"] = new JsonObject { ["supported"] = false, ["maxOperations"] = 0, ["maxPayloadSize"] = 0 },
            ["filter"] = new JsonObject { ["supported"] = true, ["maxResults"] = 500 },
            ["changePassword"] = new JsonObject { ["supported"] = false },
            ["sort"] = new JsonObject { ["supported"] = false },
            ["etag"] = new JsonObject { ["supported"] = false },
            ["authenticationSchemes"] = new JsonArray(new JsonObject { ["type"] = "oauthbearertoken", ["name"] = "SCIM token", ["description"] = "Bearer token from Daxora ETL's Users page", ["primary"] = true }),
        }))));

        g.MapGet("/ResourceTypes", (HttpContext ctx, ScimService scim) => Guarded(ctx, scim, () => Task.FromResult(Json(new JsonObject
        {
            ["schemas"] = new JsonArray(ScimService.ListSchema), ["totalResults"] = 1,
            ["Resources"] = new JsonArray(new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:schemas:core:2.0:ResourceType"),
                ["id"] = "User", ["name"] = "User", ["endpoint"] = "/Users", ["schema"] = ScimService.UserSchema,
            }),
        }))));

        g.MapGet("/Users", (HttpContext ctx, ScimService scim, string? filter, int? startIndex, int? count) =>
            Guarded(ctx, scim, async () => Json(await scim.ListAsync(filter, startIndex ?? 1, count ?? 100, BaseUrl(ctx), ctx.RequestAborted))));

        g.MapGet("/Users/{id}", (string id, HttpContext ctx, ScimService scim) =>
            Guarded(ctx, scim, async () => Json(await scim.GetAsync(id, BaseUrl(ctx), ctx.RequestAborted))));

        g.MapPost("/Users", (HttpContext ctx, ScimService scim) =>
            Guarded(ctx, scim, async () => Json(await scim.CreateAsync(await BodyAsync(ctx), BaseUrl(ctx), ctx.RequestAborted), 201)));

        g.MapPut("/Users/{id}", (string id, HttpContext ctx, ScimService scim) =>
            Guarded(ctx, scim, async () => Json(await scim.ReplaceAsync(id, await BodyAsync(ctx), BaseUrl(ctx), ctx.RequestAborted))));

        g.MapPatch("/Users/{id}", (string id, HttpContext ctx, ScimService scim) =>
            Guarded(ctx, scim, async () => Json(await scim.PatchAsync(id, await BodyAsync(ctx), BaseUrl(ctx), ctx.RequestAborted))));

        g.MapDelete("/Users/{id}", (string id, HttpContext ctx, ScimService scim) =>
            Guarded(ctx, scim, async () => { await scim.DeleteAsync(id, ctx.RequestAborted); return Results.NoContent(); }));

        // Groups are not provisioned: access comes from mapping groups to roles. An empty list keeps identity providers that probe it working.
        g.MapGet("/Groups", (HttpContext ctx, ScimService scim) => Guarded(ctx, scim, () => Task.FromResult(Json(new JsonObject
        {
            ["schemas"] = new JsonArray(ScimService.ListSchema), ["totalResults"] = 0, ["startIndex"] = 1, ["itemsPerPage"] = 0, ["Resources"] = new JsonArray(),
        }))));
        g.MapMethods("/Groups/{**rest}", ["POST", "PUT", "PATCH", "DELETE"], (HttpContext ctx, ScimService scim) => Guarded(ctx, scim, () =>
            Task.FromResult(Error(501, "Daxora ETL does not provision groups. Map your groups to roles on the Users page, and provision users only."))));
        g.MapPost("/Groups", (HttpContext ctx, ScimService scim) => Guarded(ctx, scim, () =>
            Task.FromResult(Error(501, "Daxora ETL does not provision groups. Map your groups to roles on the Users page, and provision users only."))));
    }
}
