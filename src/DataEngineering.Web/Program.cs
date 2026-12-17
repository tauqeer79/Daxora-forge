using System.Text;
using DataEngineering.AI;
using DataEngineering.Application;
using DataEngineering.Infrastructure;
using DataEngineering.Infrastructure.Storage;
using DataEngineering.Notifications;
using DataEngineering.Scheduler;
using DataEngineering.Intelligence;
using DataEngineering.Web.Auth;
using DataEngineering.Web.Components;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Server.Kestrel.Core;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var schedulerOnly = args.Contains("--scheduler-only", StringComparer.Ordinal);
var warehouseOnly = args.Contains("--warehouse-worker", StringComparer.Ordinal);
if (schedulerOnly && warehouseOnly) throw new InvalidOperationException("Choose one service role per process.");
var serviceOnly = schedulerOnly || warehouseOnly;
if (serviceOnly)
{
    args = args.Where(x => x != "--scheduler-only" && x != "--warehouse-worker").ToArray();
    var explicitConfig = Environment.GetEnvironmentVariable("BI_NEXTGEN_CONFIG");
    if (!Path.IsPathFullyQualified(explicitConfig ?? "") || !File.Exists(explicitConfig))
        throw new InvalidOperationException("An independent service requires an explicit existing BI_NEXTGEN_CONFIG.");
}
var builder = WebApplication.CreateBuilder(args);
// Settings that must survive upgrades live outside the install folder (later files override earlier ones):
//   %ProgramData%\BI-NextGen\appsettings.json  (Linux: /etc/bi-nextgen/appsettings.json), or the file named by BI_NEXTGEN_CONFIG.
var sharedConfig = Environment.GetEnvironmentVariable("BI_NEXTGEN_CONFIG")
    ?? (OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BI-NextGen", "appsettings.json")
        : "/etc/bi-nextgen/appsettings.json");
var install = DataEngineering.Web.InstallSettings.Ensure(builder.Environment.ContentRootPath, sharedConfig, builder.Configuration);
builder.Configuration.AddJsonFile(sharedConfig, optional: true, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables();
// A machine-wide installation must never silently replace an explicitly requested test store.
// Check before constructing the scheduler, agent, or any metadata writer.
using (var requested = new ConfigurationManager())
{
    requested.AddCommandLine(args);
    foreach (var key in new[] { "DataEngineering:DataPath", "DataEngineering:MetadataProvider", "ConnectionStrings:Metadata" })
    {
        if (requested[key] is not { } value) continue;
        if (!string.Equals(value, builder.Configuration[key], StringComparison.Ordinal))
            throw new InvalidOperationException($"The requested {key} conflicts with installation settings. Set BI_NEXTGEN_CONFIG to an isolated settings file before starting.");
    }
}
DataEngineering.Logging.StructuredLogging.AddStructuredLogging(builder.Logging, builder.Configuration, builder.Environment.ContentRootPath, "web");

var dataPath = builder.Configuration["DataEngineering:DataPath"] ?? "App_Data";
if (!Path.IsPathRooted(dataPath)) dataPath = Path.Combine(builder.Environment.ContentRootPath, dataPath);
var maxUploadMb = builder.Configuration.GetValue("DataEngineering:MaxUploadMegabytes", 250);
var metadata = new MetadataOptions
{
    DataPath = dataPath,
    MaxUploadBytes = maxUploadMb * 1024L * 1024,
    // "SqlServer" keeps metadata in ConnectionStrings:Metadata so several web servers can share it (DataPath must then be a shared folder).
    SqlConnectionString = string.Equals(builder.Configuration["DataEngineering:MetadataProvider"], "SqlServer", StringComparison.OrdinalIgnoreCase)
        ? builder.Configuration.GetConnectionString("Metadata") ?? throw new InvalidOperationException("MetadataProvider is SqlServer but ConnectionStrings:Metadata is empty.")
        : null,
    KeyCertificateThumbprint = builder.Configuration["DataEngineering:KeyCertificateThumbprint"],
    // SQL metadata keeps the key ring in the database unless this is true (then KeysPath must be a shared folder).
    KeysInFolder = string.Equals(builder.Configuration["DataEngineering:KeysInFolder"], "true", StringComparison.OrdinalIgnoreCase),
};

// Command line: DataEngineering.Web --backup [file.zip] [--with-uploads] writes a backup and exits (used before upgrades).
if (Array.IndexOf(args, "--backup") is var bi and >= 0)
{
    var target = bi + 1 < args.Length && !args[bi + 1].StartsWith("--") ? args[bi + 1]
        : Path.Combine(metadata.DataPath, "backups", $"manual-{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip");
    var result = await PlatformBackup.CreateAsync(metadata, Path.GetFullPath(target), args.Contains("--with-uploads"), CancellationToken.None);
    Console.WriteLine($"Backup written: {result.Path} ({result.Files} files{(result.FromDatabase ? $", {result.Records} metadata records from SQL Server" : "")}).");
    return;
}

builder.Services.AddDataEngineeringInfrastructure(metadata);
builder.Services.AddSingleton(new StorageInfo(metadata.Sql is null ? "Files" : "SQL Server", Path.GetFullPath(metadata.DataPath), sharedConfig, File.Exists(sharedConfig)));
builder.Services.AddSingleton<DataEngineering.Application.IMailLocalizer, DataEngineering.Web.Localization.UiMailLocalizer>();   // e-mails in the organisation's language
builder.Services.AddSingleton(DataEngineering.Application.Operations.InstanceIdentity.Current(Path.GetFullPath(metadata.DataPath)));   // this web server, for the Web servers list
var warehouseSettings = builder.Configuration.GetSection("DataEngineering:Warehouse");
var external = warehouseSettings.GetValue<bool>("External");
if ((external || warehouseOnly) && (metadata.Sql is null || string.IsNullOrWhiteSpace(metadata.SqlConnectionString)))
    throw new InvalidOperationException("Independent warehouse workers require SQL Server metadata.");
var pool = warehouseSettings["Pool"]?.Trim() ?? "";
var roles = (warehouseSettings["Capabilities"] ?? "Analysis,Publication")
    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
if (pool.Length > 100 || roles.Count == 0 || roles.Any(r => !r.Equals("Analysis",StringComparison.OrdinalIgnoreCase) && !r.Equals("Publication",StringComparison.OrdinalIgnoreCase)))
    throw new InvalidOperationException("Invalid warehouse pool or capabilities. Use Analysis, Publication or both.");
builder.Services.AddSingleton(new DataEngineering.Application.Modeling.WarehouseWorkerOptions(pool,
    roles.Contains("Analysis"), roles.Contains("Publication"), external));
builder.Services.AddDataEngineeringApplication(hostWarehouse: !external && !serviceOnly);
builder.Services.AddHostedService<DataEngineering.Web.Auth.WebHeartbeat>();
if (builder.Configuration.GetValue<bool>("DataEngineering:Scheduler:External"))
{
    if (metadata.Sql is null) throw new InvalidOperationException("External scheduling requires SQL Server metadata.");
    builder.Services.AddSingleton<DataEngineering.Application.Operations.ScenarioNotifications>();
}
else builder.Services.AddDataEngineeringScheduler();
builder.Services.AddDataEngineeringIntelligence(metadata.DataPath);
builder.Services.AddSingleton<ILlmHealthCheck, OpenAiCompatibleHealthCheck>();
builder.Services.AddScoped<ILlmAnalyzer, OpenAiCompatibleAnalyzer>();
builder.Services.AddSingleton<ILlmClient, ProviderLlmClient>();
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddHostedService<BuiltInAgentHost>();
builder.Services.AddScoped<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler, TenantCircuitHandler>();
builder.Services.AddScoped<ICurrentUserAccessor, CurrentUserAccessor>();
builder.Services.AddScoped<DataEngineering.Web.Components.Shared.UiBusy>();
builder.Services.AddScoped<DataEngineering.Web.Components.Shared.CopilotContext>();
builder.Services.AddScoped<DisplayClock>();

/// <summary>
/// Sign-in cookies travel only over HTTPS outside development. An install reached by plain HTTP on a trusted network can
/// turn this off with DataEngineering:RequireHttps = false (the sign-in page says so when it applies).
/// </summary>
static bool RequireHttps(WebApplicationBuilder b) => b.Configuration.GetValue("DataEngineering:RequireHttps", !b.Environment.IsDevelopment());

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/login";
        o.LogoutPath = "/auth/logout";
        o.AccessDeniedPath = "/access-denied";
        var pageLogin = o.Events.OnRedirectToLogin;
        var pageDenied = o.Events.OnRedirectToAccessDenied;
        o.Events.OnRedirectToLogin = context =>
        {
            if (!context.Request.Path.StartsWithSegments("/api")) return pageLogin(context);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        o.Events.OnRedirectToAccessDenied = context =>
        {
            if (!context.Request.Path.StartsWithSegments("/api")) return pageDenied(context);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
        o.Cookie.Name = "bi.de.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        // HTTPS-only outside development (where HTTPS redirection and HSTS are on too); plain http stays usable on a developer's machine.
        o.Cookie.SecurePolicy = RequireHttps(builder) ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        o.ExpireTimeSpan = TimeSpan.FromHours(10);
        o.SlidingExpiration = true;
        o.Events.OnValidatePrincipal = SessionValidator.ValidateAsync;
    });
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

builder.Services.AddLocalization();
builder.Services.AddSingleton<DataEngineering.Web.Auth.AgentPackageService>();
builder.Services.AddRazorComponents().AddInteractiveServerComponents()
    .AddHubOptions(o => o.MaximumReceiveMessageSize = 1024 * 1024);
builder.Services.Configure<KestrelServerOptions>(o => o.Limits.MaxRequestBodySize = metadata.MaxUploadBytes + 1024 * 1024);

// Behind a reverse proxy on the same host (nginx, IIS ARR) honour X-Forwarded-Proto/For so HTTPS redirects and secure cookies work.
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
    o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto);

// A file store has no distributed lock. Allow only a private, offline test handoff.
FileStream? isolatedLease = null;
if (metadata.Sql is null && (schedulerOnly || builder.Configuration.GetValue<bool>("DataEngineering:ExclusiveLab")))
{
    var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(metadata.DataPath));
    if (!builder.Configuration.GetValue<bool>("DataEngineering:ExclusiveLab") ||
        Path.GetDirectoryName(root) != Path.TrimEndingDirectorySeparator(Path.GetTempPath()) ||
        !Path.GetFileName(root).StartsWith("df-live-", StringComparison.Ordinal) ||
        Path.GetFullPath(sharedConfig) != Path.Combine(root, "local.json") ||
        (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
        throw new InvalidOperationException("Use SQL Server metadata for independent scheduler services.");
    isolatedLease = new FileStream(Path.Combine(root, ".exclusive"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
}
using var labLifetime = isolatedLease;
var app = builder.Build();
if (install.Changed) app.Logger.LogWarning("{Message}", install.Message); else app.Logger.LogInformation("{Message}", install.Message);
if (!serviceOnly && metadata.Sql is { } sqlMetadata)
{
    try { if (await sqlMetadata.EnsureDatabaseAsync(CancellationToken.None)) app.Logger.LogWarning("Created the metadata database."); }
    catch (Exception ex) { app.Logger.LogWarning("Could not check or create the metadata database ({Message}); it must already exist.", ex.Message); }
    var migrated = await sqlMetadata.MigrateDocumentsAsync(CancellationToken.None);
    if (migrated > 0) app.Logger.LogWarning("Moved {Count} records from the earlier two-table layout into the per-entity tables (schema de).", migrated);
    var moved = await sqlMetadata.ImportFilesAsync(metadata.MetadataPath, CancellationToken.None);
    if (moved > 0) app.Logger.LogWarning("Imported {Count} metadata records from {Path} into SQL Server (one-time).", moved, metadata.MetadataPath);
}
// Upgrade safety: a newer version backs up first; an older version does not start on data a newer one used.
using (var scope = app.Services.CreateScope())
{
    var check = await UpgradeGuard.CheckAsync(metadata, scope.ServiceProvider.GetRequiredService<DataEngineering.Application.ISharedState>(),
        scope.ServiceProvider.GetRequiredService<DataEngineering.Application.IAuditLog>(),
        typeof(StorageInfo).Assembly.GetName().Version ?? new Version(0, 0, 0),
        string.Equals(app.Configuration["DataEngineering:AllowDowngrade"], "true", StringComparison.OrdinalIgnoreCase),
        string.Equals(app.Configuration["DataEngineering:SkipUpgradeBackup"], "true", StringComparison.OrdinalIgnoreCase), CancellationToken.None,
        existingData: metadata.Sql is { } existingSql ? !await existingSql.IsEmptyAsync(CancellationToken.None) : File.Exists(Path.Combine(metadata.MetadataPath, "users.json")));
    if (!check.CanStart)
    {
        app.Logger.LogCritical("Not starting: {Message}", check.Message);
        Environment.ExitCode = 3;
        return;
    }
    if (check.From is not null && check.From != check.To) app.Logger.LogWarning("{Message}", check.Message);
}
// Reuse the application service registrations and leader lock, without starting Kestrel or a built-in runtime.
if (serviceOnly)
{
    await using var lifetime = app;
    var scheduler = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
    scheduler.Services.AddLogging(logging => logging.AddConsole());
    if (warehouseOnly)
    {
        scheduler.Services.AddSingleton<IHostedService>(_ =>
            ActivatorUtilities.CreateInstance<DataEngineering.Application.Modeling.ProfileJobWorker>(app.Services));
    }
    else
    {
        scheduler.Services.AddSingleton<IHostedService>(_ => ActivatorUtilities.CreateInstance<SchedulerWorker>(app.Services));
        scheduler.Services.AddSingleton<IHostedService>(_ => ActivatorUtilities.CreateInstance<ScenarioCompletionWorker>(app.Services));
    }
    await scheduler.Build().RunAsync();
    return;
}
// The enterprise environment overrides stale saved defaults, including rotated credentials.
var enterpriseAi = app.Configuration.GetSection("ReportStudio:Ai");
var managedAi = enterpriseAi.Exists();
var sourceAi = managedAi ? enterpriseAi : app.Configuration.GetSection("Llm");
var configuredEndpoint = sourceAi["Endpoint"]?.Trim();
var configuredModel = sourceAi["Model"]?.Trim();
var configuredKey = sourceAi["ApiKey"];
if (managedAi && (string.IsNullOrWhiteSpace(configuredModel) || string.IsNullOrWhiteSpace(configuredKey) ||
    !Uri.TryCreate(configuredEndpoint, UriKind.Absolute, out var origin) ||
    !DataEngineering.Transformations.Steps.OnPremisesLlmTransport.IsAuthorized(origin)))
    throw new InvalidOperationException("ReportStudio AI requires the authorized GovAI endpoint, model and key.");
if (!string.IsNullOrWhiteSpace(configuredEndpoint) && !string.IsNullOrWhiteSpace(configuredModel))
{
    using var scope = app.Services.CreateScope();
    var store = scope.ServiceProvider.GetRequiredService<DataEngineering.Application.ISettingsStore>();
    var current = await store.GetAsync();
    if (managedAi || !current.Llm.IsConfigured)
    {
        var protector = scope.ServiceProvider.GetRequiredService<DataEngineering.Application.ISecretProtector>();
        var changed = current.Llm.Endpoint != configuredEndpoint || current.Llm.Model != configuredModel ||
            current.Llm.Provider != DataEngineering.Domain.LlmProviders.OpenAi;
        current.Llm.Endpoint = configuredEndpoint;
        current.Llm.Model = configuredModel;
        current.Llm.Provider = DataEngineering.Domain.LlmProviders.OpenAi;
        if (!string.IsNullOrEmpty(configuredKey) && (current.Llm.ProtectedApiKey is null ||
            protector.Unprotect(current.Llm.ProtectedApiKey) != configuredKey))
        {
            current.Llm.ProtectedApiKey = protector.Protect(configuredKey);
            changed = true;
        }
        if (managedAi)
        {
            // Seed once. Subsequent administrator selections survive a restart.
            var profileId = Guid.Parse("868d401a-ea95-48da-97ac-c335e0acb883");
            var warehouse = current.LlmProfiles.FirstOrDefault(p => p.Id == profileId);
            if (warehouse is null)
            {
                warehouse = new DataEngineering.Domain.LlmProfile {
                    Id = profileId, Name = "GovAI warehouse", Endpoint = configuredEndpoint,
                    Model = "deepseek-v4.1-flash", ProtectedApiKey = current.Llm.ProtectedApiKey
                };
                current.LlmProfiles.Add(warehouse);
                current.WarehouseProfileId ??= profileId;
                changed = true;
            }
            else if (warehouse.Endpoint == configuredEndpoint && warehouse.ProtectedApiKey != current.Llm.ProtectedApiKey)
            {
                warehouse.ProtectedApiKey = current.Llm.ProtectedApiKey;
                changed = true;
            }
        }
        if (changed) await store.SaveAsync(current);
    }
}
app.UseForwardedHeaders();
app.UseMiddleware<TenantMiddleware>();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    // No inline or third-party script; styles allow inline attributes (Blazor renders style="�"); the circuit uses same-origin WebSockets.
    ctx.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; connect-src 'self' ws: wss:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    ctx.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
    ctx.Response.Headers["Referrer-Policy"] = "same-origin";
    await next();
});

app.UseStaticFiles();
// Interface language: English today. The culture cookie and request localization are in place so
// adding a language is a matter of translations, not plumbing.
{
    var cultures = DataEngineering.Domain.UiLanguages.All.Where(l => l.Available).Select(l => l.CultureName).ToArray();
    var loc = new Microsoft.AspNetCore.Builder.RequestLocalizationOptions().SetDefaultCulture(cultures[0]).AddSupportedCultures(cultures).AddSupportedUICultures(cultures);
    loc.RequestCultureProviders.Insert(0, new Microsoft.AspNetCore.Localization.CookieRequestCultureProvider { CookieName = DataEngineering.Web.Localization.UiText.CookieName });
    // No personal choice yet: the organisation's default language (Admin � Organisation).
    loc.RequestCultureProviders.Insert(1, new Microsoft.AspNetCore.Localization.CustomRequestCultureProvider(async ctx =>
    {
        try
        {
            var store = ctx.RequestServices.GetRequiredService<DataEngineering.Application.ISettingsStore>();
            var lang = DataEngineering.Domain.UiLanguages.Get((await store.GetAsync()).Organization.DefaultLanguage);
            return new Microsoft.AspNetCore.Localization.ProviderCultureResult(lang.CultureName);
        }
        catch { return null; }
    }));
    app.UseRequestLocalization(loc);
}
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.UseReactApplication();

app.MapAuthEndpoints();
app.MapPublicScreens();
// One-click agent installer: a single-use link created on Admin � Runtime Settings for the administrator who created it.
app.MapGet("/admin/agent-package/{id}", async (string id, HttpContext ctx, DataEngineering.Web.Auth.AgentPackageService packages, DataEngineering.Application.AuditWriter audit) =>
{
    var user = ctx.User.Identity?.Name ?? "";
    var ticket = await packages.TakeAsync(id, user);
    if (ticket is null) return Results.NotFound("This download link was already used or has expired (15 minutes). Create the agent again in Admin � Runtime Settings.");
    var path = await packages.BuildAsync(ticket, ctx.RequestAborted);
    await audit.WriteAsync(user, "agent.package", ticket.AgentName, $"installer downloaded for {ticket.ControlPlaneUrl}", ct: ctx.RequestAborted);
    var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
    ctx.Response.Headers.CacheControl = "no-store";
    return Results.File(stream, "application/zip", $"Daxora ETL-Agent-{DataEngineering.Web.Auth.AgentPackageService.SafeName(ticket.AgentName)}.zip");
}).RequireAuthorization(p => p.RequireRole("Administrator"));
app.MapGet("/culture", (string? c, string? r, HttpContext ctx) =>
{
    var lang = DataEngineering.Domain.UiLanguages.Get(c).CultureName;
    ctx.Response.Cookies.Append(DataEngineering.Web.Localization.UiText.CookieName,
        Microsoft.AspNetCore.Localization.CookieRequestCultureProvider.MakeCookieValue(new(lang)),
        new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, HttpOnly = true, SameSite = SameSiteMode.Lax });
    return Results.LocalRedirect(r is { Length: > 0 } && r.StartsWith('/') && !r.StartsWith("//") ? r : "/");
}).AllowAnonymous();
app.MapHealthEndpoints();
app.MapBackupEndpoints();
app.MapMetricsEndpoints();
app.MapSsoEndpoints();
app.MapScimEndpoints();
app.MapSamlEndpoints();
app.MapLineageEndpoints();
app.MapWarehouseWorkflowEndpoints();
app.MapTriggerEndpoints();
app.MapAgentEndpoints();
app.MapAgentTrainingEndpoints();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();


/// <summary>Where this instance keeps its data and settings; shown on the setup page so a fresh-looking install can be explained.</summary>
public sealed record StorageInfo(string Provider, string DataPath, string SharedConfig, bool SharedConfigFound);

