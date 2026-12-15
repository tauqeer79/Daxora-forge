using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataEngineering.Application;
using DataEngineering.Application.Security;
using DataEngineering.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

namespace DataEngineering.Web.Auth;

public sealed class OidcOptions
{
    public bool Enabled { get; set; }
    public string DisplayName { get; set; } = "Company SSO";
    /// <summary>Issuer URL; /.well-known/openid-configuration is read from it.</summary>
    public string Authority { get; set; } = "";
    public string ClientId { get; set; } = "";
    /// <summary>Optional (public clients use PKCE only). Supply it through an environment variable, not appsettings, in production.</summary>
    public string ClientSecret { get; set; } = "";
    public string Scopes { get; set; } = "openid profile email";
    public string UserNameClaim { get; set; } = "preferred_username";
    public AppRole DefaultRole { get; set; } = AppRole.Viewer;
    public bool AutoCreateUsers { get; set; } = true;
    /// <summary>Microsoft Graph, for Entra ID's groups overage (national clouds have their own address).</summary>
    public string GraphUrl { get; set; } = "https://graph.microsoft.com";
    public bool IsUsable => Enabled && Authority.Length > 0 && ClientId.Length > 0;
}

public sealed class WindowsAuthOptions
{
    public bool Enabled { get; set; }
    /// <summary>Use "user" instead of "DOMAIN\user" as the username.</summary>
    public bool StripDomain { get; set; } = true;
    public AppRole DefaultRole { get; set; } = AppRole.Viewer;
    public bool AutoCreateUsers { get; set; }
}

/// <summary>
/// OpenID Connect authorization-code flow with PKCE, implemented directly (no extra packages): the browser is sent to the
/// identity provider, the code is redeemed server-to-server over TLS, and identity comes from the userinfo endpoint.
/// The id_token is checked for issuer, audience, expiry and nonce (it is received directly from the token endpoint over TLS,
/// which OIDC Core 3.1.3.7 accepts in place of signature validation).
/// </summary>
public static class SsoEndpoints
{
    private const string StateCookie = "bi.de.sso";
    private sealed record Pending(string State, string Nonce, string Verifier, string ReturnUrl, DateTimeOffset Expires);
    public sealed record Discovery(string Issuer, string AuthorizationEndpoint, string TokenEndpoint, string UserinfoEndpoint);

    private static Discovery? _discovery;
    private static DateTimeOffset _discoveredAt;

    public static void MapSsoEndpoints(this WebApplication app)
    {
        var oidc = app.Configuration.GetSection("Authentication:Oidc").Get<OidcOptions>() ?? new();
        var windows = app.Configuration.GetSection("Authentication:Windows").Get<WindowsAuthOptions>() ?? new();

        app.MapGet("/auth/sso/start", async (string? returnUrl, HttpContext ctx, IDataProtectionProvider dp, ISettingsStore settings, CancellationToken ct) =>
        {
            if (!oidc.IsUsable) return Results.NotFound();
            Discovery d;
            try { d = await DiscoverAsync(oidc, ct); }
            catch (Exception ex) { return Results.LocalRedirect("/login?error=" + Uri.EscapeDataString($"Single sign-on is unavailable: {ex.Message}")); }
            var pending = new Pending(Random(32), Random(32), Random(48), AuthEndpoints.SafeReturnUrl(returnUrl), DateTimeOffset.UtcNow.AddMinutes(10));
            ctx.Response.Cookies.Append(StateCookie, Protector(dp).Protect(JsonSerializer.Serialize(pending)), new CookieOptions
            {
                HttpOnly = true, Secure = ctx.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/auth/sso", MaxAge = TimeSpan.FromMinutes(10),
            });
            var url = d.AuthorizationEndpoint + (d.AuthorizationEndpoint.Contains('?') ? "&" : "?") + string.Join("&", new Dictionary<string, string>
            {
                ["response_type"] = "code", ["client_id"] = oidc.ClientId, ["redirect_uri"] = await RedirectUriAsync(ctx, settings, ct), ["scope"] = oidc.Scopes,
                ["state"] = pending.State, ["nonce"] = pending.Nonce, ["code_challenge"] = OidcProtocol.Challenge(pending.Verifier), ["code_challenge_method"] = "S256",
            }.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));
            return Results.Redirect(url);
        }).AllowAnonymous();

        app.MapGet("/auth/sso/callback", async (string? code, string? state, string? error, string? error_description, HttpContext ctx,
            IDataProtectionProvider dp, AuthService auth, ISettingsStore settings, CancellationToken ct) =>
        {
            if (!oidc.IsUsable) return Results.NotFound();
            static IResult Fail(string m) => Results.LocalRedirect("/login?error=" + Uri.EscapeDataString(m));
            var raw = ctx.Request.Cookies[StateCookie];
            ctx.Response.Cookies.Delete(StateCookie, new CookieOptions { Path = "/auth/sso" });
            if (error is not null) return Fail($"The identity provider refused the sign-in: {error_description ?? error}.");
            Pending? p = null;
            try { if (raw is not null) p = JsonSerializer.Deserialize<Pending>(Protector(dp).Unprotect(raw)); } catch (CryptographicException) { }
            if (p is null || p.Expires < DateTimeOffset.UtcNow || state is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(p.State), Encoding.ASCII.GetBytes(state)))
                return Fail("The sign-in took too long or was started elsewhere. Try again.");
            if (string.IsNullOrEmpty(code)) return Fail("The identity provider returned no authorization code.");
            try
            {
                var d = await DiscoverAsync(oidc, ct);
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                var form = new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = await RedirectUriAsync(ctx, settings, ct),
                    ["client_id"] = oidc.ClientId, ["code_verifier"] = p.Verifier,
                };
                if (oidc.ClientSecret.Length > 0) form["client_secret"] = oidc.ClientSecret;
                using var tokenResponse = await http.PostAsync(d.TokenEndpoint, new FormUrlEncodedContent(form), ct);
                var tokenJson = await tokenResponse.Content.ReadAsStringAsync(ct);
                if (!tokenResponse.IsSuccessStatusCode) return Fail($"The identity provider rejected the code ({(int)tokenResponse.StatusCode}).");
                using var tokens = JsonDocument.Parse(tokenJson);
                var access = tokens.RootElement.GetProperty("access_token").GetString()!;
                JsonDocument? idTokenPayload = null;
                if (tokens.RootElement.TryGetProperty("id_token", out var idt) && idt.GetString() is { } idToken)
                {
                    if (OidcProtocol.CheckIdToken(idToken, d.Issuer, oidc.ClientId, p.Nonce) is { } problem) return Fail($"The identity token is not valid: {problem}.");
                    idTokenPayload = OidcProtocol.Payload(idToken);
                }
                using var idTokenScope = idTokenPayload;
                using var req = new HttpRequestMessage(HttpMethod.Get, d.UserinfoEndpoint);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
                using var infoResponse = await http.SendAsync(req, ct);
                if (!infoResponse.IsSuccessStatusCode) return Fail($"The identity provider's userinfo endpoint answered {(int)infoResponse.StatusCode}.");
                using var info = JsonDocument.Parse(await infoResponse.Content.ReadAsStringAsync(ct));
                string Claim(string n) => info.RootElement.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
                var userName = new[] { Claim(oidc.UserNameClaim), Claim("preferred_username"), Claim("email"), Claim("sub") }.FirstOrDefault(x => x.Length > 0) ?? "";
                // Groups and app roles: from the id_token (Entra ID puts them there) and the userinfo response (Okta can put them there).
                var identity = (await settings.GetAsync(ct)).Identity;
                var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var claim in new[] { identity.GroupsClaim, "roles" }.Distinct())
                {
                    if (info.RootElement.TryGetProperty(claim, out var g)) groups.UnionWith(RoleMapping.FromClaim(g));
                    if (idTokenPayload?.RootElement.TryGetProperty(claim, out var tg) == true) groups.UnionWith(RoleMapping.FromClaim(tg));
                }
                // Entra ID's groups overage: more than 200 groups do not fit in the token, so ask Microsoft Graph (only when groups are mapped).
                if (identity.RoleMappings.Count > 0 && idTokenPayload is not null && OidcProtocol.GroupsOverage(idTokenPayload.RootElement))
                {
                    try { groups.UnionWith(await OidcProtocol.GraphGroupsAsync(http, oidc.GraphUrl, access, ct)); }
                    catch (Exception ex) when (ex is InvalidOperationException or JsonException or KeyNotFoundException or HttpRequestException)
                    { return Fail(ex is InvalidOperationException ? ex.Message : "Microsoft Graph did not return your groups in a readable form."); }
                }
                var outcome = await auth.SignInExternalAsync("oidc", userName, Claim("name"), Claim("email"), oidc.AutoCreateUsers, oidc.DefaultRole, ct, groups);
                if (outcome.Status != LoginStatus.Success) return Fail(outcome.Message);
                await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AppClaims.Create(outcome.User!));
                return Continue(p.ReturnUrl);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or TaskCanceledException)
            {
                return Fail($"Single sign-on failed: {ex.Message}");
            }
        }).AllowAnonymous();

        // Windows Integrated sign-in when hosted in IIS with Windows Authentication enabled for /auth/windows.
        app.MapGet("/auth/windows", async (string? returnUrl, HttpContext ctx, AuthService auth, CancellationToken ct) =>
        {
            if (!windows.Enabled) return Results.NotFound();
            AuthenticateResult result;
            try { result = await ctx.AuthenticateAsync("Windows"); }
            catch (InvalidOperationException)
            {
                return Results.LocalRedirect("/login?error=" + Uri.EscapeDataString("Windows sign-in needs IIS with Windows Authentication enabled for this site."));
            }
            if (!result.Succeeded || result.Principal?.Identity?.Name is not { Length: > 0 } name) return Results.Challenge(authenticationSchemes: ["Windows"]);
            var userName = windows.StripDomain && name.Contains('\\') ? name[(name.LastIndexOf('\\') + 1)..] : name;
            var outcome = await auth.SignInExternalAsync("windows", userName, userName, "", windows.AutoCreateUsers, windows.DefaultRole, ct);
            if (outcome.Status != LoginStatus.Success) return Results.LocalRedirect("/login?error=" + Uri.EscapeDataString(outcome.Message));
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AppClaims.Create(outcome.User!));
            return Results.LocalRedirect(AuthEndpoints.SafeReturnUrl(returnUrl));
        }).AllowAnonymous();
    }

    /// <summary>The auth cookie is SameSite=Strict, so leave the IdP's cross-site redirect chain with a same-site navigation.</summary>
    private static IResult Continue(string target)
    {
        var safe = System.Net.WebUtility.HtmlEncode(AuthEndpoints.SafeReturnUrl(target));
        return Results.Content($"<!doctype html><html><head><meta charset=\"utf-8\"><meta http-equiv=\"refresh\" content=\"0;url={safe}\"><title>Signing in…</title></head>" +
                               $"<body><p>Signed in. <a href=\"{safe}\">Continue</a></p></body></html>", "text/html");
    }

    private static IDataProtector Protector(IDataProtectionProvider dp) => dp.CreateProtector("BI.NextGen.DataEngineering.Sso.v1");

    private static async Task<string> RedirectUriAsync(HttpContext ctx, ISettingsStore settings, CancellationToken ct)
    {
        var configured = (await settings.GetAsync(ct)).Application.PublicUrl.TrimEnd('/');
        var root = configured.Length > 0 ? configured : $"{ctx.Request.Scheme}://{ctx.Request.Host}{ctx.Request.PathBase}";
        return root + "/auth/sso/callback";
    }

    public static async Task<Discovery> DiscoverAsync(OidcOptions o, CancellationToken ct)
    {
        if (_discovery is not null && DateTimeOffset.UtcNow - _discoveredAt < TimeSpan.FromHours(1)) return _discovery;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var url = o.Authority.TrimEnd('/') + "/.well-known/openid-configuration";
        using var doc = JsonDocument.Parse(await http.GetStringAsync(url, ct));
        string S(string n) => doc.RootElement.TryGetProperty(n, out var v) ? v.GetString() ?? "" : "";
        var d = new Discovery(S("issuer"), S("authorization_endpoint"), S("token_endpoint"), S("userinfo_endpoint"));
        if (d.AuthorizationEndpoint.Length == 0 || d.TokenEndpoint.Length == 0 || d.UserinfoEndpoint.Length == 0)
            throw new InvalidOperationException("the discovery document lacks the authorization, token or userinfo endpoint");
        _discovery = d;
        _discoveredAt = DateTimeOffset.UtcNow;
        return d;
    }

    private static string Random(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
