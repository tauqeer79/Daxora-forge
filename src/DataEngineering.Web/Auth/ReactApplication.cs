using DataEngineering.Application.Collaboration;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;
using DataEngineering.Web.Components.Shared;
using DataEngineering.Web.Localization;
using Microsoft.AspNetCore.Authentication;

namespace DataEngineering.Web.Auth;

internal static class ReactApplication
{
    internal sealed record Focus(Guid? ProjectId);
    static readonly HashSet<string> Screens = ReadScreens();

    static HashSet<string> ReadScreens()
    {
        using var input = typeof(ReactApplication).Assembly.GetManifestResourceStream("Daxora.ReactRoutes.json")
            ?? throw new InvalidOperationException("Missing React route inventory.");
        return new(System.Text.Json.JsonSerializer.Deserialize<string[]>(input)!, StringComparer.OrdinalIgnoreCase);
    }

    public static void UseReactApplication(this WebApplication app)
    {
        var index = new Lazy<string>(() => File.ReadAllText(Path.Combine(app.Environment.WebRootPath, "etl-ui", "index.html")));
        app.Use(async (http, next) =>
        {
            var path = http.Request.Path.Value?.TrimEnd('/') ?? "";
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var routeTemplate = "/" + string.Join("/", parts.Select(p => Guid.TryParse(p, out _) ? ":id" : p));
            if (!HttpMethods.IsGet(http.Request.Method) || !Screens.Contains(routeTemplate) ||
                http.Request.Query["classic"] == "1" || app.Configuration.GetValue<bool>("Frontend:Classic"))
            {
                await next();
                return;
            }
            if (!(routeTemplate is "/" or "/pricing" or "/login" or "/setup") && http.User.Identity?.IsAuthenticated != true)
            {
                await http.ChallengeAsync();
                return;
            }
            if (path.StartsWith("/admin/", StringComparison.OrdinalIgnoreCase) && http.User.Role() != AppRole.Administrator)
            {
                await http.ForbidAsync();
                return;
            }
            http.Response.Headers.CacheControl = "no-store";
            http.Response.ContentType = "text/html; charset=utf-8";
            var language = System.Net.WebUtility.HtmlEncode(UiText.Lang);
            var direction = UiText.Lang == "ar" ? "rtl" : "ltr";
            var document = index.Value.Replace("<html lang=\"en\">", $"<html lang=\"{language}\" dir=\"{direction}\">", StringComparison.Ordinal);
            var page = routeTemplate == "/overview" ? "Home" :
                Workspaces.All.SelectMany(w => w.Items).FirstOrDefault(item => item.Href == path)?.Label;
            if (page is not null)
            {
                var title = System.Net.WebUtility.HtmlEncode(UiText.Tr(page));
                document = document.Replace("<title>Daxora ETL</title>", $"<title>{title} · Daxora ETL</title>", StringComparison.Ordinal);
            }
            await http.Response.WriteAsync(document, http.RequestAborted);
        });
    }

    public static void MapReactApplication(this RouteGroupBuilder api)
    {
        api.MapGet("/application", async (ProjectService projects, HttpContext http, CancellationToken ct) =>
        {
            var role = http.User.Role();
            var scope = await projects.ScopeAsync(ct);
            var dashboardsOnly = scope.Focus is { } focus && scope.RoleIn(focus) == ProjectRole.DashboardOnly;
            var workspaces = Workspaces.All.Where(w => Workspaces.Visible(w, role) &&
                (w != Workspaces.Admin || role == AppRole.Administrator));
            return Results.Ok(new {
                name = http.User.FindFirst("display_name")?.Value ?? http.User.Identity?.Name,
                role = role is { } r ? UiText.Role(r) : "", language = UiText.Lang, labels = UiText.CurrentLabels,
                projects = (await projects.VisibleAsync(ct)).Select(p => new { p.Id, p.Name }),
                scope.Focus, dashboardsOnly,
                navigation = workspaces.Select(w => new {
                    label = UiText.Tr(w.Label), w.Key, w.Home, blurb = UiText.Tr(w.Blurb), aliases = w.Aliases ?? [],
                    links = w.Items.Where(i => Workspaces.Visible(i, role) && (!dashboardsOnly || i.Href == "/dashboards"))
                        .Select(i => new { label = UiText.Tr(i.Label), i.Href, i.Advanced, hint = UiText.Tr(i.Hint ?? ""), group = UiText.Tr(w.Groups.First(g => g.Items.Contains(i)).Label) })
                }).Where(w => w.links.Any())
            });
        });
        api.MapGet("/application/badges", async (AttentionService attention, DiscussionService inbox, CancellationToken ct) =>
        {
            var items = await attention.ListAsync(ct);
            return Results.Ok(new {
                problems = items.Count(i => i.Level == AttentionLevel.Problem),
                waiting = items.Count(i => i.Level == AttentionLevel.Waiting),
                unread = await inbox.UnreadAsync(ct)
            });
        });
        api.MapGet("/application/search", async (PipelineAppService pipelines, CatalogAppService catalog, ProjectService projects, CancellationToken ct) =>
        {
            var scope = await projects.ScopeAsync(ct);
            if (scope.Focus is { } id && scope.RoleIn(id) == ProjectRole.DashboardOnly)
                return Results.Ok(Array.Empty<object>());
            var rows = (await pipelines.ListAsync(ct)).Select(p => new {
                kind = UiText.Tr("Pipeline"), label = p.Pipeline.Name, hint = p.SourceName,
                href = $"/pipelines/{p.Pipeline.Id}"
            }).Concat((await catalog.ListAsync(ct)).Select(c => new {
                kind = UiText.Tr("Dataset"), label = c.ObjectPath, hint = c.ConnectionName,
                href = $"/catalog/item?c={c.ConnectionId}&o={Uri.EscapeDataString(c.ObjectPath)}"
            }));
            return Results.Ok(rows);
        });
        api.MapPost("/application/focus", async (Focus input, ProjectService projects, CancellationToken ct) =>
        {
            await projects.SetFocusAsync(input.ProjectId, ct);
            return Results.NoContent();
        });
    }
}
