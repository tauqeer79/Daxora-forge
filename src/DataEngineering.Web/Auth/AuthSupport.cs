using System.Security.Claims;
using DataEngineering.Application;
using DataEngineering.Application.Platform;
using DataEngineering.Application.Security;
using DataEngineering.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DataEngineering.Web.Auth;

public static class AppClaims
{
    public const string Stamp = "de:stamp";

    public static ClaimsPrincipal Create(AppUser user) =>
        new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.UserName),
            new Claim("display_name", user.DisplayName),
            new Claim(ClaimTypes.Role, user.Role.ToString()),
            new Claim(Stamp, user.SecurityStamp),
            new Claim("de:tenant", TenantContext.Current),
        ], CookieAuthenticationDefaults.AuthenticationScheme));

    public static Guid? UserId(this ClaimsPrincipal p) =>
        Guid.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public static AppRole? Role(this ClaimsPrincipal p) =>
        Enum.TryParse<AppRole>(p.FindFirstValue(ClaimTypes.Role), out var r) ? r : null;

    public static bool Can(this ClaimsPrincipal p, Permission permission) =>
        p.Role() is { } r && RolePermissions.Has(r, permission);
}

/// <summary>Rejects a cookie when the user was disabled, deleted, demoted or had the password reset.</summary>
public static class SessionValidator
{
    public static async Task ValidateAsync(CookieValidatePrincipalContext ctx)
    {
        var id = ctx.Principal?.UserId();
        var stamp = ctx.Principal?.FindFirstValue(AppClaims.Stamp);
        var auth = ctx.HttpContext.RequestServices.GetRequiredService<AuthService>();
        var issuedFor = ctx.Principal?.FindFirstValue("de:tenant") ?? TenantContext.Default;
        if (issuedFor != TenantContext.Current || id is null || stamp is null || await auth.ValidateSessionAsync(id.Value, stamp) is null)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}

/// <summary>Resolves the caller inside interactive circuits (auth state) and plain HTTP requests (HttpContext).</summary>
public sealed class CurrentUserAccessor(IServiceProvider services, IHttpContextAccessor http) : ICurrentUserAccessor
{
    public string CorrelationId { get; } = Guid.NewGuid().ToString("N")[..12];

    public async Task<Guid?> GetUserIdAsync()
    {
        var provider = services.GetService<AuthenticationStateProvider>();
        if (provider is not null)
        {
            try { return (await provider.GetAuthenticationStateAsync()).User.UserId(); }
            catch (InvalidOperationException) { /* outside a component scope: fall through to HttpContext */ }
        }
        return http.HttpContext?.User.UserId();
    }
}

/// <summary>Shows times in the platform's configured time zone.</summary>
public sealed class DisplayClock(ISettingsStore settings)
{
    private TimeZoneInfo? _tz;

    public async Task InitAsync()
    {
        if (_tz is not null) return;
        var id = (await settings.GetAsync()).Application.TimeZone;
        try { _tz = TimeZoneInfo.FindSystemTimeZoneById(id); } catch { _tz = TimeZoneInfo.Utc; }
    }

    public string Zone => _tz?.Id ?? "UTC";

    /// <summary>Midnight of a calendar day in the platform time zone, as an absolute instant.</summary>
    public DateTimeOffset StartOfDay(DateTime day) =>
        new(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified), _tz ?? TimeZoneInfo.Utc), TimeSpan.Zero);

    public string Format(DateTimeOffset? t, string format = "yyyy-MM-dd HH:mm") =>
        t is null ? "—" : TimeZoneInfo.ConvertTime(t.Value, _tz ?? TimeZoneInfo.Utc).ToString(format);
}

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/auth/login", async ([FromForm] string? userName, [FromForm] string? password, [FromForm] string? returnUrl,
            AuthService auth, HttpContext ctx) =>
        {
            var target = SafeReturnUrl(returnUrl);
            var outcome = await auth.SignInAsync(userName ?? "", password ?? "");
            if (outcome.Status != LoginStatus.Success)
                return Results.LocalRedirect($"/login?error={Uri.EscapeDataString(outcome.Message)}&returnUrl={Uri.EscapeDataString(target)}");
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AppClaims.Create(outcome.User!));
            return Results.LocalRedirect(target);
        });

        app.MapPost("/auth/logout", async (HttpContext ctx, AuditWriter audit) =>
        {
            var name = ctx.User.Identity?.Name;
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (name is not null) await audit.WriteAsync(name, "auth.logout", name);
            return Results.LocalRedirect("/login?signedOut=1");
        });

        app.MapPost("/auth/setup", async ([FromForm] string? displayName, [FromForm] string? userName, [FromForm] string? email,
            [FromForm] string? password, [FromForm] string? confirm, AuthService auth, HttpContext ctx) =>
        {
            if (!await auth.NeedsSetupAsync()) return Results.LocalRedirect("/login");
            if (password != confirm)
                return Results.LocalRedirect("/setup?error=" + Uri.EscapeDataString("The two passwords do not match."));
            try
            {
                var user = await auth.CreateInitialAdministratorAsync(new NewUserInput
                {
                    DisplayName = displayName ?? "", UserName = userName ?? "", Email = email ?? "", Password = password ?? ""
                });
                await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AppClaims.Create(user));
                return Results.LocalRedirect("/overview");
            }
            catch (AppException ex)
            {
                return Results.LocalRedirect("/setup?error=" + Uri.EscapeDataString(ex.Message));
            }
        });
    }

    public static string SafeReturnUrl(string? url) =>
        !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//") && !url.StartsWith("/\\") ? url : "/overview";
}
