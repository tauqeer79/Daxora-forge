namespace DataEngineering.Domain;

public enum AppRole
{
    Administrator,
    DataEngineer,
    Operator,
    Viewer
}

public enum Permission
{
    ViewPlatform,
    ViewConnections,
    TestConnections,
    ManageOwnConnections,
    ManageAllConnections,
    RunDiagnostics,
    ManageUsers,
    ViewAudit,
    ManageSettings,
    ViewPipelines,
    ManagePipelines,
    RunPipelines,
    ManageAgents,
    ManageSchedules,
    DeployPipelines,
    ManageCatalog
}

/// <summary>Least-privilege role matrix. The single place that decides who may do what.</summary>
public static class RolePermissions
{
    private static readonly Dictionary<AppRole, HashSet<Permission>> Map = new()
    {
        [AppRole.Administrator] = Enum.GetValues<Permission>().ToHashSet(),
        [AppRole.DataEngineer] = [Permission.ViewPlatform, Permission.ViewConnections, Permission.TestConnections,
                                  Permission.ManageOwnConnections, Permission.RunDiagnostics,
                                  Permission.ViewPipelines, Permission.ManagePipelines, Permission.RunPipelines, Permission.ManageSchedules, Permission.ManageCatalog],
        [AppRole.Operator] = [Permission.ViewPlatform, Permission.ViewConnections, Permission.TestConnections,
                              Permission.RunDiagnostics, Permission.ViewPipelines, Permission.RunPipelines, Permission.ManageSchedules, Permission.DeployPipelines],
        [AppRole.Viewer] = [Permission.ViewPlatform, Permission.ViewConnections, Permission.ViewPipelines],
    };

    public static bool Has(AppRole role, Permission permission) => Map[role].Contains(permission);

    public static IReadOnlyCollection<Permission> For(AppRole role) => Map[role];

    public static string Describe(AppRole role) => role switch
    {
        AppRole.Administrator => "Full access, including users, settings and audit",
        AppRole.DataEngineer => "Creates and manages own connections, designs and runs pipelines",
        AppRole.Operator => "Tests connections, runs, schedules, deploys and monitors",
        AppRole.Viewer => "Read-only",
        _ => ""
    };

    public static string Label(AppRole role) => role switch
    {
        AppRole.DataEngineer => "Data Engineer",
        _ => role.ToString()
    };
}

public sealed class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Email { get; set; } = "";
    public AppRole Role { get; set; } = AppRole.Viewer;
    public string PasswordHash { get; set; } = "";
    /// <summary>"" for local accounts; "oidc" or "windows" for accounts that sign in through the organisation's identity provider.</summary>
    public string ExternalProvider { get; set; } = "";
    /// <summary>The identity provider's own ID for this person, when it provisions accounts (SCIM externalId).</summary>
    public string ExternalId { get; set; } = "";
    public bool IsDisabled { get; set; }
    /// <summary>May see values of columns flagged sensitive (administrators always may). Everyone else sees masked values.</summary>
    public bool CanSeeSensitive { get; set; }
    /// <summary>Project chosen in the top bar; lists show only that project's items. Null shows everything the user may see.</summary>
    public Guid? FocusProjectId { get; set; }

    /// <summary>Changes whenever credentials, role or status change; invalidates existing sign-ins.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastLoginAt { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
}

public sealed class AuditEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string Actor { get; set; } = "";
    public string Action { get; set; } = "";
    public string Target { get; set; } = "";
    public string Details { get; set; } = "";
    public bool Success { get; set; } = true;
    public string CorrelationId { get; set; } = "";
}

public static class SensitiveAccess
{
    public static bool Allowed(AppUser? user) => user is not null && (user.Role == AppRole.Administrator || user.CanSeeSensitive);
}

// ------------------------------------------------------------------ projects

/// <summary>
/// What a member may do inside one project, lowest to highest. Dataiku-style levels: a dashboard-only member sees the
/// project's dashboards and charts and nothing else; a viewer sees everything; an operator may also run pipelines and
/// scenarios; an editor changes the project's items; an owner manages members and settings and may hand the project over.
/// </summary>
public enum ProjectRole { DashboardOnly, Viewer, Operator, Editor, Owner }

public static class ProjectRoles
{
    public static string Label(ProjectRole r) => r == ProjectRole.DashboardOnly ? "Dashboard only" : r.ToString();

    public static string Describe(ProjectRole r) => r switch
    {
        ProjectRole.DashboardOnly => "Sees the project's dashboards and charts only.",
        ProjectRole.Viewer => "Sees everything in the project; changes and runs nothing.",
        ProjectRole.Operator => "Sees everything and may run pipelines and scenarios.",
        ProjectRole.Editor => "Builds and changes the project's data, pipelines, scenarios and dashboards.",
        _ => "Everything an editor does, plus members, settings and handing the project over.",
    };
}

public sealed class ProjectMember
{
    public Guid UserId { get; set; }
    public ProjectRole Role { get; set; } = ProjectRole.Editor;
}

/// <summary>
/// A workspace that groups pipelines, connections, scenarios, charts and dashboards. Items without a project are shared
/// (visible as before). Items in a project are visible only to its members and administrators; the platform role still
/// decides what a member may do, and a project Viewer may not change the project's items.
/// </summary>
public sealed class Project
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Color { get; set; } = "#0e9f4f";
    public List<ProjectMember> Members { get; set; } = [];
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
