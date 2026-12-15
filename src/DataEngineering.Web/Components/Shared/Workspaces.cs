using DataEngineering.Domain;

namespace DataEngineering.Web.Components.Shared;

/// <summary>One destination inside a workspace. <paramref name="Need"/> is the permission that makes it visible (the page itself still authorises).</summary>
public sealed record WsItem(string Label, string Href, string Icon, Permission Need = Permission.ViewPlatform, bool Advanced = false, string? Hint = null);
public sealed record WsGroup(string Label, WsItem[] Items);

/// <summary>A workspace: one sidebar entry holding a few groups of pages shown as tabs under the top bar.</summary>
public sealed record Workspace(string Key, string Label, string Icon, string Home, string Blurb, WsGroup[] Groups, string[]? Aliases = null)
{
    public IEnumerable<WsItem> Items => Groups.SelectMany(g => g.Items);
    public bool Owns(string path) =>
        Items.Any(i => Matches(path, i.Href)) || (Aliases ?? []).Any(a => Matches(path, a));
    public static bool Matches(string path, string href)
    {
        var h = href.Split('?')[0];
        return path.Equals(h, StringComparison.OrdinalIgnoreCase) || path.StartsWith(h + "/", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// The project workspace map: five workspaces instead of thirty sidebar entries. Every page keeps its route; this only decides
/// where it is reached from (sidebar → workspace → tab, the command palette, and the old-menu-to-new mapping in the README).
/// </summary>
public static class Workspaces
{
    public const string OverviewKey = "overview", DataKey = "data", PipelinesKey = "pipelines", InsightsKey = "insights", MonitorKey = "monitor", AdminKey = "admin";

    public static readonly Workspace Overview = new(OverviewKey, "Overview", "home", "/flow", "The project at a glance: what to do next, its flow, members and settings.",
        [new("Overview", [new("Overview", "/flow", "home")])], ["/projects/"]);

    public static readonly Workspace Data = new(DataKey, "Data & Sources", "database", "/data-sources", "Connect data, understand it and shape the model.",
    [
        new("Sources", [new("Data Sources", "/data-sources", "plug", Permission.ViewConnections, Hint: "Connections to databases, files and APIs"), new("Quick load", "/quick-load", "zap", Permission.ManagePipelines, Hint: "Profile tables and build the warehouse in one go")]),
        new("Explore", [new("Discovery", "/discovery", "search", Permission.ViewConnections, Hint: "Browse tables and files of a connection"), new("Profiling", "/profiling", "bars", Permission.ViewConnections, Hint: "Columns, types, empty values, duplicates"), new("Relationships", "/relationships", "link", Permission.ViewPipelines, Hint: "Keys and joins found between tables")]),
        new("Models", [new("Data models", "/models", "boxes", Permission.ViewPipelines, Hint: "Facts, dimensions and the pipelines that fill them")]),
        new("Catalog", [new("Data Catalog", "/catalog", "book", Permission.ViewPipelines, Hint: "Every table with its profile, quality and lineage")]),
    ]);

    public static readonly Workspace Pipelines = new(PipelinesKey, "Pipelines & Automation", "flow", "/pipelines", "Prepare, transform and load data, then run it on a timetable.",
    [
        new("Pipelines", [new("Pipelines", "/pipelines", "flow", Permission.ViewPipelines, Hint: "Create, edit, run, see output and history")]),
        new("Automation", [new("Scenarios", "/scenarios", "clock", Permission.ViewPipelines, Hint: "Pipelines in order, in parallel or on completion"), new("Schedules", "/schedules", "clock", Permission.ViewPipelines, Hint: "Nightly, hourly, cron or calendar"),
                           new("Run forms", "/run-forms", "play", Permission.ViewPipelines, Hint: "Runs with parameters a person fills in"), new("Backfills", "/backfills", "clock", Permission.ViewPipelines, Hint: "Reload a date range in slices")]),
        new("Reusable tools", [new("Transformations", "/transformations", "shuffle", Permission.ViewPipelines, true, "Saved step recipes"), new("Step groups", "/step-groups", "boxes", Permission.ViewPipelines, true, "Reusable groups of steps"),
                               new("Aggregations", "/aggregations", "sigma", Permission.ViewPipelines, true, "Summary tables kept up to date"), new("Rolling aggregates", "/rolling-aggregates", "sigma", Permission.ViewPipelines, true, "Moving windows and running totals"),
                               new("Code library", "/library", "code", Permission.ViewPipelines, true, "Python modules and SQL snippets")]),
    ], ["/prepare"]);

    public static readonly Workspace Insights = new(InsightsKey, "Insights & AI", "trend", "/dashboards", "Dashboards, questions in plain words, models and predictions.",
    [
        new("Explore", [new("Ask your data", "/ask", "sparkles", Permission.ViewPlatform, Hint: "Plain-English questions on your tables"), new("Data IQ", "/data-iq", "brain", Permission.ViewPipelines, Hint: "Explore a dataset with statistics and AI")]),
        new("Dashboards", [new("Dashboards", "/dashboards", "bars", Permission.ViewPlatform, Hint: "Approved dashboards"), new("Charts", "/charts", "trend", Permission.ViewPlatform, Hint: "Single charts on any table")]),
        new("Machine learning", [new("Experiments", "/experiments", "flask", Permission.ViewPipelines, Hint: "Train and compare models (AutoML)"), new("Predictions", "/predictions", "trend", Permission.ViewPipelines, Hint: "Forecasts and the model registry"), new("Feature store", "/feature-store", "layers", Permission.ViewPipelines, true, "Reusable model features")]),
        new("AI tools", [new("Notebooks", "/notebooks", "notebook", Permission.ViewPipelines, true, "SQL and Python cells on a sample"), new("Prompt Studio", "/prompts", "sparkles", Permission.ViewPipelines, true, "Prompts for AI steps"), new("Knowledge banks", "/knowledge", "book", Permission.ViewPipelines, true, "Documents the AI can look up")]),
    ]);

    public static readonly Workspace Monitor = new(MonitorKey, "Monitor & Govern", "shield", "/monitor", "What is running, what failed, is the data fresh, and what needs a person.",
    [
        new("Operations", [new("Operations", "/monitor", "activity", Permission.ViewPlatform, Hint: "Running, succeeded, failed, fresh, needs attention"), new("Runs", "/runs", "play", Permission.ViewPlatform, Hint: "Every run with its log"),
                           new("Monitoring", "/monitoring", "activity", Permission.ViewPlatform, true, "Agents, scheduler, upcoming runs"), new("Freshness", "/freshness", "activity", Permission.ViewPlatform, true, "Targets per table"),
                           new("Needs attention", "/attention", "bell", Permission.ViewPlatform, Hint: "Failures, stale data, approvals"), new("Notifications", "/notifications", "bell", Permission.ViewPlatform, true, "Who is told about what"),
                           new("Diagnostics", "/diagnostics", "wrench", Permission.RunDiagnostics, true, "Health checks and a report")]),
        new("Quality", [new("Data Quality", "/data-quality", "shield", Permission.ViewPipelines, Hint: "Rule results per run"), new("Schema Drift", "/schema-drift", "drift", Permission.ViewPipelines, true, "Source columns that changed")]),
        new("Governance", [new("Lineage", "/lineage", "lineage", Permission.ViewPipelines, Hint: "Where each column comes from"), new("Impact analysis", "/impact", "zap", Permission.ViewPipelines, true, "What breaks if a column changes"), new("Data products", "/data-products", "layers", Permission.ViewPipelines, true, "Published outputs with owners and contracts")]),
        new("Deployments", [new("Deployments", "/deployments", "rocket", Permission.ViewPipelines, Hint: "Promote pipelines between environments")]),
    ]);

    /// <summary>System administration: reached from the top bar, never from the project sidebar.</summary>
    public static readonly Workspace Admin = new(AdminKey, "System administration", "wrench", "/admin/organization", "Platform-wide settings, kept out of the project sidebar.",
    [
        new("Organisation", [new("Organisation", "/admin/organization", "globe", Permission.ManageSettings), new("Users & Roles", "/admin/users", "users", Permission.ManageUsers), new("Connections", "/admin/connections", "plug", Permission.ManageAllConnections)]),
        new("AI", [new("LLM Settings", "/admin/llm", "sparkles", Permission.ManageSettings), new("AI usage", "/admin/ai-usage", "activity", Permission.ManageSettings), new("Plugins", "/admin/plugins", "layers", Permission.ManageSettings)]),
        new("Platform", [new("Runtime Settings", "/admin/runtime", "cpu", Permission.ManageSettings), new("Email Settings", "/admin/email", "mail", Permission.ManageSettings), new("Change capture slots", "/admin/change-streams", "database", Permission.ManageSettings),
                         new("Cost & capacity", "/cost", "bars", Permission.ManageSettings), new("Backup", "/admin/backup", "upload", Permission.ManageSettings)]),
        new("Assurance", [new("Enterprise validation", "/admin/validation", "shield", Permission.ManageSettings), new("Compliance", "/admin/compliance", "shield", Permission.ManageSettings), new("Lineage export", "/admin/lineage", "layers", Permission.ManageSettings), new("Audit", "/admin/audit", "list", Permission.ViewAudit)]),
    ]);

    /// <summary>The five project workspaces, in sidebar order.</summary>
    public static readonly Workspace[] Project = [Overview, Data, Pipelines, Insights, Monitor];
    public static readonly Workspace[] All = [.. Project, Admin];

    /// <summary>The workspace that owns a path, or null for pages outside the map (projects list, account, login…).</summary>
    public static Workspace? Find(string path) => All.FirstOrDefault(w => w.Owns(path));

    public static bool Visible(WsItem item, AppRole? role) => role is { } r && RolePermissions.Has(r, item.Need);
    public static bool Visible(Workspace ws, AppRole? role) => ws.Items.Any(i => Visible(i, role));

    /// <summary>Old sidebar entry → where it lives now; the README lists this for people used to the previous menu.</summary>
    public static IEnumerable<(string Old, string Workspace, string Group, string Href)> Mapping() =>
        All.SelectMany(w => w.Groups.SelectMany(g => g.Items.Select(i => (i.Label, w.Label, g.Label, i.Href))));
}
