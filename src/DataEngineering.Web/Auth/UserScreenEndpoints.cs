using DataEngineering.Application.Security;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class UserScreenEndpoints
{
    internal sealed record Edit(string DisplayName, string Email, AppRole Role);
    internal sealed record Flag(bool Value);
    internal sealed record Password(string Value);
    internal sealed record Mapping(List<GroupRoleMapping> Mappings, string GroupsClaim, bool RequireMappedGroup);

    public static void MapUserScreens(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin/users").RequireAuthorization(p => p.RequireRole("Administrator"));
        admin.MapGet("", async (UserAppService users, IdentityAdminService identity, IConfiguration config, CancellationToken ct) =>
        {
            var id = await identity.GetAsync(ct);
            return Results.Ok(new { users = await users.ListAsync(ct),
                roles = Enum.GetValues<AppRole>().Select(r => new { value=(int)r, name=Localization.UiText.Role(r) }),
                identity = new { id.RoleMappings, id.GroupsClaim, id.RequireMappedGroup, hasToken = id.ScimTokenHash is not null,
                    id.ScimTokenCreatedAt, id.ScimTokenCreatedBy, id.ScimLastUsedAt, path = ScimEndpoints.Base,
                    oidc = config.GetValue<bool>("Authentication:Oidc:Enabled"), windows = config.GetValue<bool>("Authentication:Windows:Enabled"),
                    saml = (config.GetSection("Authentication:Saml").Get<SamlOptions>() ?? new()).IsUsable }
            });
        });
        admin.MapPost("", async (NewUserInput input, UserAppService users, CancellationToken ct) =>
            Results.Ok(new { (await users.CreateAsync(input, ct)).Id }));
        admin.MapPost("/{id:guid}/edit", async (Guid id, Edit input, UserAppService users, CancellationToken ct) =>
        { await users.UpdateAsync(id,input.DisplayName,input.Email,input.Role,ct); return Results.NoContent(); });
        admin.MapPost("/{id:guid}/disabled", async (Guid id, Flag input, UserAppService users, CancellationToken ct) =>
        { await users.SetDisabledAsync(id,input.Value,ct); return Results.NoContent(); });
        admin.MapPost("/{id:guid}/sensitive", async (Guid id, Flag input, UserAppService users, CancellationToken ct) =>
        { await users.SetSensitiveAccessAsync(id,input.Value,ct); return Results.NoContent(); });
        admin.MapPost("/{id:guid}/unlock", async (Guid id, UserAppService users, CancellationToken ct) =>
        { await users.UnlockAsync(id,ct); return Results.NoContent(); });
        admin.MapPost("/{id:guid}/password", async (Guid id, Password input, UserAppService users, CancellationToken ct) =>
        { await users.ResetPasswordAsync(id,input.Value,ct); return Results.NoContent(); });
        admin.MapPost("/mappings", async (Mapping input, IdentityAdminService identity, CancellationToken ct) =>
        { await identity.SaveMappingsAsync(input.Mappings,input.GroupsClaim,input.RequireMappedGroup,ct); return Results.NoContent(); });
        admin.MapPost("/scim/create", async (HttpResponse response, IdentityAdminService identity, CancellationToken ct) =>
        { response.Headers.CacheControl="no-store"; return Results.Ok(new { token = await identity.CreateScimTokenAsync(ct) }); });
        admin.MapPost("/scim/revoke", async (IdentityAdminService identity, CancellationToken ct) =>
        { await identity.RevokeScimTokenAsync(ct); return Results.NoContent(); });
    }
}
