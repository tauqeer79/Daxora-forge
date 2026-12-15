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

public sealed class SamlOptions
{
    public bool Enabled { get; set; }
    public string DisplayName { get; set; } = "Company SSO (SAML)";
    /// <summary>The identity provider's entity ID (Issuer), e.g. https://sts.windows.net/&lt;tenant&gt;/ or http://www.okta.com/&lt;id&gt;.</summary>
    public string IdpEntityId { get; set; } = "";
    /// <summary>The identity provider's single sign-on URL (HTTP-Redirect binding).</summary>
    public string IdpSsoUrl { get; set; } = "";
    /// <summary>Signing certificate(s), base64 or PEM; several during a certificate rollover.</summary>
    public string IdpCertificate { get; set; } = "";
    /// <summary>Daxora ETL's entity ID; defaults to the public address + /auth/saml.</summary>
    public string SpEntityId { get; set; } = "";
    public string UserNameAttribute { get; set; } = "";
    public string EmailAttribute { get; set; } = "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress";
    public string DisplayNameAttribute { get; set; } = "http://schemas.microsoft.com/identity/claims/displayname";
    public AppRole DefaultRole { get; set; } = AppRole.Viewer;
    public bool AutoCreateUsers { get; set; } = true;
    public bool AllowSha1 { get; set; }
    public bool IsUsable => Enabled && IdpEntityId.Length > 0 && IdpSsoUrl.Length > 0 && IdpCertificate.Length > 0;
}

/// <summary>
/// SAML 2.0 sign-in: /auth/saml/start sends the browser to the identity provider, which posts the signed response to
/// /auth/saml/acs. /auth/saml/metadata describes Daxora ETL for the identity provider. Groups in the assertion map to roles
/// like OpenID Connect groups. Each assertion is accepted once.
/// </summary>
public static class SamlEndpoints
{
    const string BindCookie = "bi.de.saml";
    sealed record Pending(string RequestId, string ReturnUrl, string Bind, DateTimeOffset Expires);
    static readonly string[] GroupAttributes = ["http://schemas.microsoft.com/ws/2008/06/identity/claims/groups", "http://schemas.microsoft.com/ws/2008/06/identity/claims/role", "groups", "Group", "memberOf"];

    static IDataProtector Protector(IDataProtectionProvider dp) => dp.CreateProtector("BI.NextGen.DataEngineering.Saml.v1");

    static async Task<string> RootAsync(HttpContext ctx, ISettingsStore settings, CancellationToken ct)
    {
        var configured = (await settings.GetAsync(ct)).Application.PublicUrl.TrimEnd('/');
        return configured.Length > 0 ? configured : $"{ctx.Request.Scheme}://{ctx.Request.Host}{ctx.Request.PathBase}";
    }

    static string EntityId(SamlOptions o, string root) => o.SpEntityId.Length > 0 ? o.SpEntityId : root + "/auth/saml";

    public static void MapSamlEndpoints(this WebApplication app)
    {
        var o = app.Configuration.GetSection("Authentication:Saml").Get<SamlOptions>() ?? new();
        static IResult Fail(string m) => Results.LocalRedirect("/login?error=" + Uri.EscapeDataString(m));

        app.MapGet("/auth/saml/metadata", async (HttpContext ctx, ISettingsStore settings, CancellationToken ct) =>
        {
            if (!o.Enabled) return Results.NotFound();
            var root = await RootAsync(ctx, settings, ct);
            return Results.Content(SamlProtocol.Metadata(EntityId(o, root), root + "/auth/saml/acs"), "application/samlmetadata+xml");
        }).AllowAnonymous();

        app.MapGet("/auth/saml/start", async (string? returnUrl, HttpContext ctx, IDataProtectionProvider dp, ISettingsStore settings, CancellationToken ct) =>
        {
            if (!o.IsUsable) return Results.NotFound();
            // Without HTTPS the browser binding cookie cannot be set, so SAML runs only over HTTPS (or on this machine for testing).
            if (!ctx.Request.IsHttps && !System.Net.IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress ?? System.Net.IPAddress.None))
                return Fail("SAML sign-in needs Daxora ETL to be reached over HTTPS.");
            var root = await RootAsync(ctx, settings, ct);
            var bind = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var requestId = SamlProtocol.NewRequestId();
            var relay = Protector(dp).Protect(JsonSerializer.Serialize(new Pending(requestId, AuthEndpoints.SafeReturnUrl(returnUrl), bind, DateTimeOffset.UtcNow.AddMinutes(10))));
            // The response arrives by a cross-site POST, so the binding cookie must be SameSite=None (which browsers allow only over HTTPS).
            if (ctx.Request.IsHttps)
                ctx.Response.Cookies.Append(BindCookie, bind, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.None, Path = "/auth/saml", MaxAge = TimeSpan.FromMinutes(10) });
            var (_, url) = SamlProtocol.AuthnRequest(o.IdpSsoUrl, EntityId(o, root), root + "/auth/saml/acs", relay, DateTimeOffset.UtcNow, requestId);
            return Results.Redirect(url);
        }).AllowAnonymous();

        app.MapPost("/auth/saml/acs", async (HttpContext ctx, IDataProtectionProvider dp, AuthService auth, ISettingsStore settings, ISharedState shared, CancellationToken ct) =>
        {
            if (!o.IsUsable) return Results.NotFound();
            var form = await ctx.Request.ReadFormAsync(ct);
            var response = form["SAMLResponse"].ToString();
            var relay = form["RelayState"].ToString();
            Pending? p = null;
            try { if (relay.Length > 0) p = JsonSerializer.Deserialize<Pending>(Protector(dp).Unprotect(relay)); } catch (CryptographicException) { }
            if (p is null || p.Expires < DateTimeOffset.UtcNow) return Fail("The sign-in took too long or was not started here. Try again from Daxora ETL.");
            if (ctx.Request.IsHttps && !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(ctx.Request.Cookies[BindCookie] ?? ""), Encoding.ASCII.GetBytes(p.Bind)))
                return Fail("The sign-in was started in another browser. Try again.");
            ctx.Response.Cookies.Delete(BindCookie, new CookieOptions { Path = "/auth/saml", Secure = true, SameSite = SameSiteMode.None });
            var root = await RootAsync(ctx, settings, ct);
            SamlIdentity id;
            try
            {
                id = SamlProtocol.Validate(response, new SamlCheck(o.IdpEntityId, SamlProtocol.Certificates(o.IdpCertificate), EntityId(o, root), root + "/auth/saml/acs", p.RequestId, o.AllowSha1), DateTimeOffset.UtcNow);
            }
            catch (SamlException ex) { return Fail("SAML sign-in failed: " + ex.Message); }
            // Each assertion once: a captured response cannot be posted again.
            var replayKey = "saml:" + id.AssertionId;
            if (await shared.GetAsync(replayKey, ct) is not null) return Fail("This sign-in response was already used. Try again.");
            await shared.SetAsync(replayKey, "1", (id.NotOnOrAfter - DateTimeOffset.UtcNow).Add(TimeSpan.FromMinutes(5)), ct);

            var userName = o.UserNameAttribute.Length > 0 ? id.First(o.UserNameAttribute) : id.NameId;
            if (userName.Length == 0) userName = id.NameId;
            var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var identity = (await settings.GetAsync(ct)).Identity;
            foreach (var a in GroupAttributes.Append(identity.GroupsClaim)) groups.UnionWith(id.All(a));
            var outcome = await auth.SignInExternalAsync("saml", userName, id.First(o.DisplayNameAttribute, "displayName", "name"),
                id.First(o.EmailAttribute, "email", "mail"), o.AutoCreateUsers, o.DefaultRole, ct, groups);
            if (outcome.Status != LoginStatus.Success) return Fail(outcome.Message);
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AppClaims.Create(outcome.User!));
            var safe = System.Net.WebUtility.HtmlEncode(AuthEndpoints.SafeReturnUrl(p.ReturnUrl));
            return Results.Content($"<!doctype html><html><head><meta charset=\"utf-8\"><meta http-equiv=\"refresh\" content=\"0;url={safe}\"><title>Signing in…</title></head><body><p>Signed in. <a href=\"{safe}\">Continue</a></p></body></html>", "text/html");
        }).AllowAnonymous().DisableAntiforgery();
    }

}
