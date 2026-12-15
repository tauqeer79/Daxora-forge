using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DataEngineering.Domain;

namespace DataEngineering.Application.Security;

/// <summary>Roles from the identity provider's groups; pure so it is tested.</summary>
public static class RoleMapping
{
    /// <summary>The highest role any of the groups maps to; null when none is mapped.</summary>
    public static AppRole? Resolve(IEnumerable<string> groups, IReadOnlyList<GroupRoleMapping> mappings)
    {
        var set = groups.Where(g => g.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hits = mappings.Where(m => set.Contains(m.Group.Trim())).Select(m => m.Role).ToList();
        return hits.Count == 0 ? null : hits.Min();     // Administrator < DataEngineer < Operator < Viewer
    }

    /// <summary>Group names, IDs or role values from a claim that is a list, a single string, or comma-separated text.</summary>
    public static IEnumerable<string> FromClaim(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Array => value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!),
        JsonValueKind.String => value.GetString()!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        _ => [],
    };
}

/// <summary>Administrators manage group mappings and the SCIM token.</summary>
public sealed class IdentityAdminService(ISettingsStore settings, AccessGuard guard, AuditWriter audit, ISharedState? shared = null)
{
    public const string TokenPrefix = "dfscim_";

    public async Task<IdentitySettings> GetAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManageUsers, ct);
        var id = (await settings.GetAsync(ct)).Identity;
        if (shared is not null && await shared.GetAsync(ScimService.LastUsedKey, ct) is { } t && DateTimeOffset.TryParse(t, out var at) && at >= (id.ScimTokenCreatedAt ?? DateTimeOffset.MinValue))
            id.ScimLastUsedAt = at;
        return id;
    }

    public async Task SaveMappingsAsync(IReadOnlyList<GroupRoleMapping> mappings, string groupsClaim, bool requireMappedGroup, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageUsers, ct);
        var clean = mappings.Select(m => new GroupRoleMapping { Group = Text.Clean(m.Group), Role = m.Role }).Where(m => m.Group.Length > 0).ToList();
        if (clean.Any(m => m.Group.Length > 256)) throw new ValidationException("A group name or ID is longer than 256 characters.");
        var dup = clean.GroupBy(m => m.Group, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new ValidationException($"'{dup.Key}' is mapped more than once.");
        groupsClaim = Text.Clean(groupsClaim);
        if (groupsClaim.Length is 0 or > 100 || groupsClaim.Any(char.IsWhiteSpace)) throw new ValidationException("Enter the name of the claim that lists groups (usually groups).");
        if (requireMappedGroup && clean.Count == 0) throw new ValidationException("Map at least one group before requiring one.");
        var all = await settings.GetAsync(ct);
        all.Identity.RoleMappings = clean;
        all.Identity.GroupsClaim = groupsClaim;
        all.Identity.RequireMappedGroup = requireMappedGroup;
        await settings.SaveAsync(all, ct);
        await audit.WriteAsync(admin.UserName, "identity.mappings", "single sign-on", string.Join("; ", clean.Select(m => $"{m.Group} → {m.Role}")) + (requireMappedGroup ? " (group required)" : ""), ct: ct);
    }

    /// <summary>A new SCIM token; the previous one stops working. Shown once.</summary>
    public async Task<string> CreateScimTokenAsync(CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageUsers, ct);
        var token = TokenPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var all = await settings.GetAsync(ct);
        all.Identity.ScimTokenHash = Hash(token);
        all.Identity.ScimTokenCreatedAt = DateTimeOffset.UtcNow;
        all.Identity.ScimTokenCreatedBy = admin.UserName;
        all.Identity.ScimLastUsedAt = null;
        await settings.SaveAsync(all, ct);
        await audit.WriteAsync(admin.UserName, "identity.scim-token", "SCIM", "created (any previous token stopped working)", ct: ct);
        return token;
    }

    public async Task RevokeScimTokenAsync(CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageUsers, ct);
        var all = await settings.GetAsync(ct);
        all.Identity.ScimTokenHash = null;
        all.Identity.ScimTokenCreatedAt = null;
        await settings.SaveAsync(all, ct);
        await audit.WriteAsync(admin.UserName, "identity.scim-token", "SCIM", "revoked", ct: ct);
    }

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

/// <summary>A SCIM failure with its HTTP status and scimType (RFC 7644 §3.12).</summary>
public sealed class ScimException(int status, string detail, string? scimType = null) : Exception(detail)
{
    public int Status { get; } = status;
    public string? ScimType { get; } = scimType;
}

/// <summary>
/// SCIM 2.0 user provisioning (RFC 7643/7644) for Entra ID and Okta: the identity provider creates, updates and
/// deactivates Daxora ETL accounts. Provisioned people sign in through single sign-on (they get no password here). A
/// deactivation or DELETE disables the account and ends its sessions; history and audit stay. Roles come from the
/// "roles" attribute (a Daxora ETL role name or a mapped group) or the group mappings; otherwise accounts start as Viewer.
/// </summary>
public sealed class ScimService(IUserRepository users, ISettingsStore settings, AuditWriter audit, ISharedState shared)
{
    public const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    public const string ListSchema = "urn:ietf:params:scim:api:messages:2.0:ListResponse";
    public const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    public const string Actor = "scim";
    public const string LastUsedKey = "scim:last-used";

    /// <summary>True when the bearer token is the current SCIM token (constant-time comparison of hashes).</summary>
    public async Task<bool> AuthenticateAsync(string? bearer, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(bearer) || !bearer.StartsWith(IdentityAdminService.TokenPrefix, StringComparison.Ordinal)) return false;
        var all = await settings.GetAsync(ct);
        if (all.Identity.ScimTokenHash is not { } stored) return false;
        var ok = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(IdentityAdminService.Hash(bearer)), Encoding.ASCII.GetBytes(stored));
        // Last use goes to shared state, not the settings document, so it can never overwrite a revoke or rotation made meanwhile.
        if (ok) await shared.SetAsync(LastUsedKey, DateTimeOffset.UtcNow.ToString("O"), TimeSpan.FromDays(400), ct);
        return ok;
    }

    public static JsonObject ToScim(AppUser u, string baseUrl) => new()
    {
        ["schemas"] = new JsonArray(UserSchema),
        ["id"] = u.Id.ToString(),
        ["externalId"] = u.ExternalId.Length > 0 ? u.ExternalId : null,
        ["userName"] = u.UserName,
        ["displayName"] = u.DisplayName,
        ["name"] = new JsonObject { ["formatted"] = u.DisplayName },
        ["emails"] = u.Email.Length > 0 ? new JsonArray(new JsonObject { ["value"] = u.Email, ["type"] = "work", ["primary"] = true }) : new JsonArray(),
        ["active"] = !u.IsDisabled,
        ["roles"] = new JsonArray(new JsonObject { ["value"] = u.Role.ToString(), ["primary"] = true }),
        ["meta"] = new JsonObject
        {
            ["resourceType"] = "User", ["created"] = u.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            ["location"] = $"{baseUrl.TrimEnd('/')}/Users/{u.Id}",
        },
    };

    /// <summary>Only the filters identity providers send: userName eq "x" and externalId eq "x".</summary>
    public static (string Attribute, string Value)? ParseFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(filter.Trim(), @"^(userName|externalId|id)\s+eq\s+""((?:[^""\\]|\\.)*)""$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) throw new ScimException(400, "Only 'userName eq \"…\"', 'externalId eq \"…\"' and 'id eq \"…\"' filters are supported.", "invalidFilter");
        return (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value.Replace("\\\"", "\"").Replace("\\\\", "\\"));
    }

    public async Task<JsonObject> ListAsync(string? filter, int startIndex, int count, string baseUrl, CancellationToken ct = default)
    {
        var f = ParseFilter(filter);
        var all = (await users.ListAsync(ct)).OrderBy(u => u.CreatedAt).ThenBy(u => u.UserName).ToList();
        var matched = f switch
        {
            null => all,
            ("username", var v) => all.Where(u => u.UserName.Equals(v, StringComparison.OrdinalIgnoreCase)).ToList(),
            ("externalid", var v) => all.Where(u => u.ExternalId == v).ToList(),
            (_, var v) => all.Where(u => u.Id.ToString().Equals(v, StringComparison.OrdinalIgnoreCase)).ToList(),
        };
        startIndex = Math.Max(1, startIndex);
        count = Math.Clamp(count <= 0 ? 100 : count, 0, 500);
        var page = matched.Skip(startIndex - 1).Take(count).ToList();
        return new JsonObject
        {
            ["schemas"] = new JsonArray(ListSchema), ["totalResults"] = matched.Count, ["startIndex"] = startIndex, ["itemsPerPage"] = page.Count,
            ["Resources"] = new JsonArray(page.Select(u => (JsonNode)ToScim(u, baseUrl)).ToArray()),
        };
    }

    public async Task<JsonObject> GetAsync(string id, string baseUrl, CancellationToken ct = default) => ToScim(await LoadAsync(id, ct), baseUrl);

    public async Task<JsonObject> CreateAsync(JsonObject body, string baseUrl, CancellationToken ct = default)
    {
        var userName = Text.Clean(Str(body, "userName") ?? "");
        if (userName.Length is 0 or > 100) throw new ScimException(400, "userName is required (at most 100 characters).", "invalidValue");
        if (await users.FindByUserNameAsync(userName, ct) is not null) throw new ScimException(409, $"A user named {userName} already exists.", "uniqueness");
        var identity = (await settings.GetAsync(ct)).Identity;
        var user = new AppUser { UserName = userName, ExternalProvider = "oidc", Role = AppRole.Viewer };
        Apply(user, body, identity, creating: true);
        await users.SaveAsync(user, ct);
        await audit.WriteAsync(Actor, "scim.create", user.UserName, $"role={user.Role}{(user.IsDisabled ? ", inactive" : "")}", ct: ct);
        return ToScim(user, baseUrl);
    }

    public async Task<JsonObject> ReplaceAsync(string id, JsonObject body, string baseUrl, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, ct);
        var before = (user.Role, user.IsDisabled);
        if (Str(body, "userName") is { } name && !name.Equals(user.UserName, StringComparison.OrdinalIgnoreCase))
            await RenameAsync(user, name, ct);
        Apply(user, body, (await settings.GetAsync(ct)).Identity, creating: false);
        await SaveChangedAsync(user, before, "scim.replace", ct);
        return ToScim(user, baseUrl);
    }

    /// <summary>PATCH operations as Entra ID and Okta send them (add/replace/remove; with or without a path; "True"/"False" as text).</summary>
    public async Task<JsonObject> PatchAsync(string id, JsonObject body, string baseUrl, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, ct);
        var before = (user.Role, user.IsDisabled);
        var identity = (await settings.GetAsync(ct)).Identity;
        if (body["Operations"] is not JsonArray ops) throw new ScimException(400, "PATCH needs an Operations list.", "invalidSyntax");
        foreach (var node in ops.OfType<JsonObject>())
        {
            var op = (Str(node, "op") ?? "").ToLowerInvariant();
            if (op is not ("add" or "replace" or "remove")) throw new ScimException(400, $"Unsupported PATCH op '{op}'.", "invalidSyntax");
            var path = Str(node, "path");
            if (path is null)
            {
                if (node["value"] is JsonObject values)
                {
                    if (Str(values, "userName") is { } n && !n.Equals(user.UserName, StringComparison.OrdinalIgnoreCase)) await RenameAsync(user, n, ct);
                    Apply(user, values, identity, creating: false);
                }
                continue;
            }
            var value = op == "remove" ? null : node["value"];
            switch (path.ToLowerInvariant())
            {
                case "active": user.IsDisabled = !(Bool(value) ?? true); break;
                case "displayname": user.DisplayName = Text.Clean(Text0(value)) is { Length: > 0 } d ? d : user.UserName; break;
                case "name.formatted": if (Text0(value) is { Length: > 0 } nf) user.DisplayName = Text.Clean(nf); break;
                case "username": if (Text0(value) is { Length: > 0 } un && !un.Equals(user.UserName, StringComparison.OrdinalIgnoreCase)) await RenameAsync(user, un, ct); break;
                case "externalid": user.ExternalId = Text.Clean(Text0(value)); break;
                case var p when p.StartsWith("emails", StringComparison.Ordinal):
                    user.Email = op == "remove" ? "" : Email(value is JsonArray arr ? arr.OfType<JsonObject>().FirstOrDefault()?["value"] : value is JsonObject eo ? eo["value"] : value);
                    break;
                case "roles":
                    if (op == "remove") break;
                    if (RoleFrom(value as JsonArray ?? new JsonArray(value?.DeepClone()), identity) is { } r) user.Role = r;
                    break;
                default: break;   // attributes Daxora ETL does not keep (phone numbers, addresses…) are accepted and ignored
            }
        }
        await SaveChangedAsync(user, before, "scim.patch", ct);
        return ToScim(user, baseUrl);
    }

    /// <summary>DELETE disables the account (runs, audit and ownership keep their history).</summary>
    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        var user = await LoadAsync(id, ct);
        await GuardLastAdminAsync(user, true, ct);
        user.IsDisabled = true;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await users.SaveAsync(user, ct);
        await audit.WriteAsync(Actor, "scim.delete", user.UserName, "disabled (Daxora ETL keeps the account's history)", ct: ct);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<AppUser> LoadAsync(string id, CancellationToken ct)
    {
        var u = Guid.TryParse(id, out var g) ? await users.GetAsync(g, ct) : null;
        if (u is null) throw new ScimException(404, $"User {id} not found.");
        // Local accounts with a password (such as the break-glass administrator) are managed in Daxora ETL only.
        if (u.ExternalProvider.Length == 0 && u.PasswordHash.Length > 0) throw new ScimException(403, $"{u.UserName} is a local Daxora ETL account; provisioning does not change it.", "mutability");
        return u;
    }

    private async Task RenameAsync(AppUser user, string name, CancellationToken ct)
    {
        name = Text.Clean(name);
        if (name.Length is 0 or > 100) throw new ScimException(400, "userName must be 1 to 100 characters.", "invalidValue");
        if (await users.FindByUserNameAsync(name, ct) is { } other && other.Id != user.Id) throw new ScimException(409, $"A user named {name} already exists.", "uniqueness");
        user.UserName = name;
    }

    private async Task SaveChangedAsync(AppUser user, (AppRole Role, bool Disabled) before, string action, CancellationToken ct)
    {
        await GuardLastAdminAsync(user, user.IsDisabled && !before.Disabled || before.Role == AppRole.Administrator && user.Role != AppRole.Administrator, ct);
        if (user.Role != before.Role || user.IsDisabled != before.Disabled) user.SecurityStamp = Guid.NewGuid().ToString("N");
        await users.SaveAsync(user, ct);
        var what = new List<string>();
        if (user.Role != before.Role) what.Add($"role {before.Role} → {user.Role}");
        if (user.IsDisabled != before.Disabled) what.Add(user.IsDisabled ? "deactivated" : "reactivated");
        await audit.WriteAsync(Actor, action, user.UserName, what.Count > 0 ? string.Join(", ", what) : "profile", ct: ct);
    }

    /// <summary>Provisioning never removes the last active administrator (that would lock everyone out).</summary>
    private async Task GuardLastAdminAsync(AppUser user, bool losing, CancellationToken ct)
    {
        if (!losing) return;
        var stored = await users.GetAsync(user.Id, ct);
        if (stored is null || stored.Role != AppRole.Administrator || stored.IsDisabled) return;
        if (!(await users.ListAsync(ct)).Any(u => u.Id != user.Id && u.Role == AppRole.Administrator && !u.IsDisabled))
            throw new ScimException(409, $"{user.UserName} is the last active administrator; add another administrator in Daxora ETL first.", "mutability");
    }

    private static void Apply(AppUser user, JsonObject body, IdentitySettings identity, bool creating)
    {
        var display = Str(body, "displayName") ?? (body["name"] is JsonObject n ? Str(n, "formatted") ?? string.Join(" ", new[] { Str(n, "givenName"), Str(n, "familyName") }.Where(x => !string.IsNullOrWhiteSpace(x))) : null);
        if (!string.IsNullOrWhiteSpace(display)) user.DisplayName = Text.Clean(display);
        else if (creating) user.DisplayName = user.UserName;
        if (body["emails"] is JsonArray emails)
        {
            var primary = emails.OfType<JsonObject>().OrderByDescending(e => Bool(e["primary"]) == true).FirstOrDefault();
            user.Email = primary is null ? "" : Email(primary["value"]);
        }
        if (Str(body, "externalId") is { } ext) user.ExternalId = Text.Clean(ext);
        if (body.ContainsKey("active")) user.IsDisabled = !(Bool(body["active"]) ?? true);
        if (body["roles"] is JsonArray roles && RoleFrom(roles, identity) is { } r) user.Role = r;
        else if (creating && identity.RequireMappedGroup is false && user.Role == AppRole.Administrator) user.Role = AppRole.Viewer;
    }

    /// <summary>A role from SCIM role values: Daxora ETL role names, or groups/app roles mapped on the Users page.</summary>
    public static AppRole? RoleFrom(JsonArray roles, IdentitySettings identity)
    {
        var values = roles.Select(r => r is JsonObject o ? Str(o, "value") : r is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList();
        var direct = values.Select(v => v.Replace(" ", "")).Where(v => v.Length > 0 && !v.Any(char.IsDigit) && !v.StartsWith('-'))
            .Select(v => Enum.TryParse<AppRole>(v, true, out var role) && Enum.IsDefined(role) ? role : (AppRole?)null).OfType<AppRole>().ToList();
        var mapped = RoleMapping.Resolve(values, identity.RoleMappings);
        var all = direct.Concat(mapped is { } m ? [m] : []).ToList();
        return all.Count == 0 ? null : all.Min();
    }

    private static string Email(JsonNode? v)
    {
        var e = Text.Clean(Text0(v));
        return e.Length > 0 && MailAddress.TryCreate(e, out _) ? e : "";
    }

    private static string? Str(JsonObject o, string key) =>
        o.FirstOrDefault(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string Text0(JsonNode? v) => v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : v?.ToString() ?? "";

    private static bool? Bool(JsonNode? v) => v switch
    {
        JsonValue jv when jv.TryGetValue<bool>(out var b) => b,
        JsonValue jv when jv.TryGetValue<string>(out var s) && bool.TryParse(s, out var b) => b,
        JsonObject o when o["active"] is { } a => Bool(a),
        _ => null,
    };
}
