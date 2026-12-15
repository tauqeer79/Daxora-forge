using System.Reflection;
using DataEngineering.Application.Platform;
using DataEngineering.Application.Security;
using DataEngineering.Domain;
using DataEngineering.Web.Localization;
using Microsoft.AspNetCore.Antiforgery;

namespace DataEngineering.Web.Auth;

internal static class PublicScreenEndpoints
{
    public static void MapPublicScreens(this WebApplication app)
    {
        app.MapGet("/api/frontend/site",async (HttpContext http,SettingsAppService settings,CancellationToken ct)=>{
            http.Response.Headers.CacheControl="no-store";
            var org=await settings.BrandingAsync(ct);
            return Results.Ok(new {authenticated=http.User.Identity?.IsAuthenticated==true,organization=org.Name,org.ContactEmail,
                version=typeof(PublicScreenEndpoints).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0],
                stepKinds=Enum.GetValues<StepKind>().Length});
        }).AllowAnonymous();
        app.MapGet("/api/frontend/signin", async (HttpContext http, AuthService auth, SettingsAppService settings,
            IConfiguration config, IWebHostEnvironment env, IAntiforgery antiforgery, StorageInfo storage, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var setup = await auth.NeedsSetupAsync(ct);
            var org = await settings.BrandingAsync(ct);
            var token = antiforgery.GetAndStoreTokens(http);
            string[] labels = ["submit","title","subtitle","username","password","show","signedout","or","windows","lockout","soon"];
            return Results.Ok(new {
                setup, language = UiText.Lang, csrf = new { field = token.FormFieldName, value = token.RequestToken },
                org = new { org.Name, org.LogoDataUrl, org.Initials, org.LoginMessage, org.SupportText },
                languages = UiLanguages.All.Select(l => new { l.Code, l.NativeName, l.Name, l.Available }),
                labels = labels.ToDictionary(k => k,k => UiText.T("signin."+k)),
                oidc = config.GetValue<bool>("Authentication:Oidc:Enabled") ? UiText.T("signin.sso",config["Authentication:Oidc:DisplayName"]??"SSO") : null,
                saml = (config.GetSection("Authentication:Saml").Get<SamlOptions>()??new()).IsUsable ? UiText.T("signin.sso",config["Authentication:Saml:DisplayName"]??"SAML") : null,
                windows = config.GetValue<bool>("Authentication:Windows:Enabled"),
                httpsBlocked = !http.Request.IsHttps && config.GetValue("DataEngineering:RequireHttps",!env.IsDevelopment()),
                setupInfo = setup ? new { storage.Provider, storage.DataPath, storage.SharedConfig, storage.SharedConfigFound, minimum = PasswordPolicy.MinLength } : null
            });
        }).AllowAnonymous();
    }
}

