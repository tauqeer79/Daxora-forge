using DataEngineering.Domain;

namespace DataEngineering.Application.Platform;

public enum ProjectItemKind { Pipeline, Connection, Scenario, Chart, Dashboard }

public sealed record ProjectItem(ProjectItemKind Kind, Guid Id, string Name, Guid? ProjectId);

public sealed record ProjectSummary(Project Project, ProjectRole? MyRole, int Pipelines, int Connections, int Scenarios, int Charts, int Dashboards, IReadOnlyList<ProjectMemberView> Members);

public sealed record ProjectMemberView(Guid UserId, string UserName, string DisplayName, ProjectRole Role);

/// <summary>
/// What the current user may see. <see cref="CanOpen"/> answers "may this user open the item at all";
/// <see cref="Sees"/> also applies the project chosen in the top bar, and is what lists use.
/// Background work (no signed-in user) sees everything.
/// </summary>
public sealed class ProjectScope
{
    public static readonly ProjectScope Everything = new(true, new Dictionary<Guid, ProjectRole>(), null);

    private readonly bool _all;
    private readonly IReadOnlyDictionary<Guid, ProjectRole> _roles;
    public Guid? Focus { get; }
    public bool CanSeeUnattributedHistory => _all && Focus is null;

    public ProjectScope(bool all, IReadOnlyDictionary<Guid, ProjectRole> roles, Guid? focus) { _all = all; _roles = roles; Focus = focus; }

    /// <summary>May see that the project exists and its dashboards and charts (any member, including dashboard-only).</summary>
    public bool CanView(Guid? projectId) => projectId is null || _all || _roles.ContainsKey(projectId.Value);

    /// <summary>May open the project's data, pipelines and the rest (Viewer and above).</summary>
    public bool CanOpen(Guid? projectId) => projectId is null || _all || (_roles.TryGetValue(projectId.Value, out var r) && r >= ProjectRole.Viewer);

    /// <summary>May run the project's pipelines and scenarios (Operator and above; the platform role still has to allow running).</summary>
    public bool CanRun(Guid? projectId) => projectId is null || _all || (_roles.TryGetValue(projectId.Value, out var r) && r >= ProjectRole.Operator);

    /// <summary>For dashboard and chart lists: what <see cref="Sees"/> is for everything else, but open to dashboard-only members too.</summary>
    public bool SeesInsight(Guid? projectId) => CanView(projectId) && (Focus is null || projectId == Focus);

    /// <summary>For lists: visible and inside the focused project (shared connections stay listed so pipelines can use them).</summary>
    public bool Sees(Guid? projectId, bool sharedAlwaysListed = false) =>
        CanOpen(projectId) && (Focus is null || projectId == Focus || (sharedAlwaysListed && projectId is null));

    /// <summary>Changing an item needs Editor or Owner in its project (administrators always may). Shared items follow the platform role only.</summary>
    public bool CanEdit(Guid? projectId) => projectId is null || _all || (_roles.TryGetValue(projectId.Value, out var r) && r >= ProjectRole.Editor);

    public ProjectRole? RoleIn(Guid projectId) => _all ? ProjectRole.Owner : _roles.TryGetValue(projectId, out var r) ? r : null;
}

/// <summary>Bumped whenever membership or a project changes, so every open page's cached scope is rebuilt on its next check.</summary>
public static class ProjectScopeVersion
{
    private static int _v;
    public static int Current => Volatile.Read(ref _v);
    public static void Bump() => Interlocked.Increment(ref _v);
}

/// <summary>Projects (workspaces): membership, the top-bar focus, and moving items between projects.</summary>
public sealed class ProjectService(IProjectRepository projects, IUserRepository users, IPipelineRepository pipelines, IConnectionRepository connections,
    IScenarioRepository scenarios, IChartRepository charts, IDashboardRepository dashboards, AccessGuard guard, AuditWriter audit)
{
    private ProjectScope? _scope;
    private Guid _scopeUser;
    private int _scopeVersion;

    /// <summary>The current user's scope (cached for the scope of the request or Blazor circuit).</summary>
    public async Task<ProjectScope> ScopeAsync(CancellationToken ct = default)
    {
        var user = await guard.CurrentAsync(ct);
        if (user is null) return ProjectScope.Everything;
        if (_scope is not null && _scopeUser == user.Id && _scopeVersion == ProjectScopeVersion.Current) return _scope;
        _scopeUser = user.Id;
        _scopeVersion = ProjectScopeVersion.Current;
        var all = await projects.ListAsync(ct);
        var roles = all.SelectMany(p => p.Members.Where(m => m.UserId == user.Id).Select(m => (p.Id, m.Role))).ToDictionary(x => x.Id, x => x.Role);
        var isAdmin = user.Role == AppRole.Administrator;
        var focus = user.FocusProjectId is { } f && all.Any(p => p.Id == f) && (isAdmin || roles.ContainsKey(f)) ? f : (Guid?)null;
        return _scope = new ProjectScope(isAdmin, roles, focus);
    }

    /// <summary>Resolves current pipeline ownership before filtering project-scoped history.</summary>
    public async Task<Func<Guid, bool>> PipelineFilterAsync(CancellationToken ct = default)
    {
        var s = await ScopeAsync(ct);
        var all = (await pipelines.ListAsync(ct)).ToDictionary(p => p.Id, p => p.ProjectId);
        return id => all.TryGetValue(id, out var pid) ? s.Sees(pid) : s.CanSeeUnattributedHistory;
    }

    /// <summary>Throws unless the user may change items of the project (and, when moving, of the destination too).</summary>
    public async Task RequireEditAsync(Guid? projectId, CancellationToken ct = default)
    {
        var s = await ScopeAsync(ct);
        if (!s.CanOpen(projectId)) throw new NotFoundException("That item is in a project you are not a member of.");
        if (!s.CanEdit(projectId)) throw new AccessDeniedException("Changing this project's items needs the Editor role; ask the project's owner.");
    }

    /// <summary>Runs can outlive their design. An orphaned private run can only be identified safely by a site administrator.</summary>
    public async Task RequirePipelineHistoryAsync(Guid pipelineId, bool forExecution, CancellationToken ct = default)
    {
        var scope = await ScopeAsync(ct);
        var pipeline = await pipelines.GetAsync(pipelineId, ct);
        if (pipeline is null)
        {
            if (!scope.CanSeeUnattributedHistory) throw new NotFoundException("The pipeline history is unavailable.");
            return;
        }
        if (forExecution) await RequireRunAsync(pipeline.ProjectId, ct);
        else await RequireOpenAsync(pipeline.ProjectId, ct);
    }
    /// <summary>Throws (as not found) unless the user may open the project's items.</summary>
    public async Task RequireOpenAsync(Guid? projectId, CancellationToken ct = default)
    {
        if (!(await ScopeAsync(ct)).CanOpen(projectId)) throw new NotFoundException("That item is in a project you are not a member of.");
    }

    /// <summary>Throws unless the user may run the project's pipelines and scenarios (Operator or higher).</summary>
    public async Task RequireRunAsync(Guid? projectId, CancellationToken ct = default)
    {
        var s = await ScopeAsync(ct);
        if (!s.CanOpen(projectId)) throw new NotFoundException("That item is in a project you are not a member of.");
        if (!s.CanRun(projectId)) throw new AccessDeniedException("Running in this project needs the Operator role or higher; ask the project's owner.");
    }

    /// <summary>Checks an item's save: may edit where it is now and where it is going. A new item in no project is fine.</summary>
    public async Task RequireSaveAsync(Guid? currentProject, Guid? newProject, CancellationToken ct = default)
    {
        await RequireEditAsync(currentProject, ct);
        if (newProject != currentProject)
        {
            if (newProject is { } np && await projects.GetAsync(np, ct) is null) throw new ValidationException("The project no longer exists.");
            await RequireEditAsync(newProject, ct);
        }
    }

    public async Task<IReadOnlyList<Project>> VisibleAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPlatform, ct);
        var s = await ScopeAsync(ct);
        return (await projects.ListAsync(ct)).Where(p => s.CanView(p.Id)).ToList();
    }

    public async Task<IReadOnlyList<ProjectSummary>> SummariesAsync(CancellationToken ct = default)
    {
        var list = await VisibleAsync(ct);
        var s = await ScopeAsync(ct);
        var items = await AllItemsAsync(ct);
        var byId = (await users.ListAsync(ct)).ToDictionary(u => u.Id);
        return list.Select(p =>
        {
            var who = p.Members.Where(m => byId.ContainsKey(m.UserId)).Select(m => new ProjectMemberView(m.UserId, byId[m.UserId].UserName, byId[m.UserId].DisplayName, m.Role))
                .OrderByDescending(m => m.Role).ThenBy(m => m.UserName, StringComparer.OrdinalIgnoreCase).ToList();
            var mine = items.Where(i => i.ProjectId == p.Id).ToList();
            var dashboardsOnly = s.RoleIn(p.Id) == ProjectRole.DashboardOnly;   // such a member is told only about what they may open
            int N(ProjectItemKind k) => dashboardsOnly && k is not (ProjectItemKind.Dashboard or ProjectItemKind.Chart) ? 0 : mine.Count(i => i.Kind == k);
            return new ProjectSummary(p, s.RoleIn(p.Id), N(ProjectItemKind.Pipeline), N(ProjectItemKind.Connection), N(ProjectItemKind.Scenario), N(ProjectItemKind.Chart), N(ProjectItemKind.Dashboard), who);
        }).ToList();
    }

    public async Task<Project> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPlatform, ct);
        var p = await projects.GetAsync(id, ct) ?? throw new NotFoundException("The project no longer exists.");
        if (!(await ScopeAsync(ct)).CanView(id)) throw new NotFoundException("The project no longer exists or you are not a member.");
        return p;
    }

    /// <summary>Creates (anyone who can design pipelines; the creator becomes Owner) or renames a project (Owner or administrator).</summary>
    public async Task<Project> SaveAsync(Guid? id, string name, string description, string? color, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        name = Text.Clean(name);
        if (name.Length is 0 or > 80) throw new ValidationException("Give the project a name (up to 80 characters).");
        var all = await projects.ListAsync(ct);
        if (all.Any(p => p.Id != id && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) throw new ValidationException($"A project called '{name}' already exists.");
        Project p;
        if (id is { } existing)
        {
            p = await GetAsync(existing, ct);
            await RequireOwnerAsync(p, ct);
        }
        else
        {
            p = new Project { CreatedBy = user.UserName, Members = [new ProjectMember { UserId = user.Id, Role = ProjectRole.Owner }] };
        }
        p.Name = name;
        p.Description = Text.Clean(description) is var d && d.Length > 500 ? d[..500] : Text.Clean(description);
        if (color is { Length: 7 } c && c[0] == '#' && c[1..].All(Uri.IsHexDigit)) p.Color = c;
        p.UpdatedAt = DateTimeOffset.UtcNow;
        await projects.SaveAsync(p, ct);
        _scope = null; ProjectScopeVersion.Bump();
        await audit.WriteAsync(user.UserName, id is null ? "project.create" : "project.update", p.Name, ct: ct);
        return p;
    }

    /// <summary>Deletes a project. Its items are kept and become shared.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPlatform, ct);
        var p = await GetAsync(id, ct);
        await RequireOwnerAsync(p, ct);
        var moved = 0;
        foreach (var i in (await AllItemsAsync(ct)).Where(i => i.ProjectId == id)) { await SetProjectAsync(i, null, ct); moved++; }
        foreach (var u in (await users.ListAsync(ct)).Where(u => u.FocusProjectId == id)) { u.FocusProjectId = null; await users.SaveAsync(u, ct); }
        await projects.DeleteAsync(id, ct);
        _scope = null; ProjectScopeVersion.Bump();
        await audit.WriteAsync(user.UserName, "project.delete", p.Name, $"{moved} item(s) became shared", ct: ct);
    }

    public async Task<IReadOnlyList<ProjectMemberView>> MembersAsync(Guid id, CancellationToken ct = default)
    {
        var p = await GetAsync(id, ct);
        var byId = (await users.ListAsync(ct)).ToDictionary(u => u.Id);
        return p.Members.Where(m => byId.ContainsKey(m.UserId)).Select(m => new ProjectMemberView(m.UserId, byId[m.UserId].UserName, byId[m.UserId].DisplayName, m.Role))
            .OrderByDescending(m => m.Role).ThenBy(m => m.UserName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Active users who are not yet members (for the add-member picker; Owner or administrator only).</summary>
    public async Task<IReadOnlyList<AppUser>> CandidatesAsync(Guid id, CancellationToken ct = default)
    {
        var p = await GetAsync(id, ct);
        await RequireOwnerAsync(p, ct);
        return (await users.ListAsync(ct)).Where(u => !u.IsDisabled && p.Members.All(m => m.UserId != u.Id)).OrderBy(u => u.UserName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Adds, changes or (with null) removes a member. The last Owner cannot be removed or demoted.</summary>
    public async Task SetMemberAsync(Guid id, Guid userId, ProjectRole? role, CancellationToken ct = default)
    {
        var actor = await guard.RequireAsync(Permission.ViewPlatform, ct);
        var p = await GetAsync(id, ct);
        await RequireOwnerAsync(p, ct);
        var target = await users.GetAsync(userId, ct) ?? throw new NotFoundException("The user no longer exists.");
        var m = p.Members.FirstOrDefault(x => x.UserId == userId);
        if (m is null && role is null) return;
        if (m is null && target.IsDisabled) throw new ValidationException("That account is disabled; enable it first.");
        var owners = p.Members.Count(x => x.Role == ProjectRole.Owner);
        if (m is { Role: ProjectRole.Owner } && role != ProjectRole.Owner && owners == 1)
            throw new ValidationException("A project needs at least one owner. Make someone else an owner first.");
        if (role is null) { if (m is not null) p.Members.Remove(m); }
        else if (m is null) p.Members.Add(new ProjectMember { UserId = userId, Role = role.Value });
        else m.Role = role.Value;
        if (role is null && target.FocusProjectId == id) { target.FocusProjectId = null; await users.SaveAsync(target, ct); }
        p.UpdatedAt = DateTimeOffset.UtcNow;
        await projects.SaveAsync(p, ct);
        _scope = null; ProjectScopeVersion.Bump();
        await audit.WriteAsync(actor.UserName, "project.member", p.Name, $"{target.UserName}={(role?.ToString() ?? "removed")}", ct: ct);
    }

    /// <summary>
    /// Hands the project to another member: they become an Owner and the current user steps down to Editor (an
    /// administrator who is not a member keeps nothing to step down from). Other owners keep their role.
    /// </summary>
    public async Task TransferOwnershipAsync(Guid id, Guid newOwnerUserId, CancellationToken ct = default)
    {
        var actor = await guard.RequireAsync(Permission.ViewPlatform, ct);
        var p = await GetAsync(id, ct);
        await RequireOwnerAsync(p, ct);
        if (newOwnerUserId == actor.Id) throw new ValidationException("You already own this project.");
        var target = await users.GetAsync(newOwnerUserId, ct) ?? throw new NotFoundException("The user no longer exists.");
        if (target.IsDisabled) throw new ValidationException("That account is disabled.");
        var m = p.Members.FirstOrDefault(x => x.UserId == newOwnerUserId);
        if (m is null) p.Members.Add(new ProjectMember { UserId = newOwnerUserId, Role = ProjectRole.Owner });
        else m.Role = ProjectRole.Owner;
        if (p.Members.FirstOrDefault(x => x.UserId == actor.Id) is { Role: ProjectRole.Owner } me) me.Role = ProjectRole.Editor;
        p.UpdatedAt = DateTimeOffset.UtcNow;
        await projects.SaveAsync(p, ct);
        _scope = null; ProjectScopeVersion.Bump();
        await audit.WriteAsync(actor.UserName, "project.transfer", p.Name, $"to {target.UserName}", ct: ct);
    }

    /// <summary>Shows only one project's items in lists (null shows everything the user may see). Saved on the user.</summary>
    public async Task SetFocusAsync(Guid? projectId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPlatform, ct);
        if (projectId is { } pid && !(await ScopeAsync(ct)).CanView(pid)) throw new NotFoundException("The project no longer exists or you are not a member.");
        var fresh = await users.GetAsync(user.Id, ct) ?? user;
        fresh.FocusProjectId = projectId;
        await users.SaveAsync(fresh, ct);
        _scope = null; ProjectScopeVersion.Bump();   // the same person's other open pages follow the new focus
    }

    /// <summary>Every item with its project (unfiltered; callers filter).</summary>
    public async Task<IReadOnlyList<ProjectItem>> AllItemsAsync(CancellationToken ct = default)
    {
        var list = new List<ProjectItem>();
        list.AddRange((await pipelines.ListAsync(ct)).Select(x => new ProjectItem(ProjectItemKind.Pipeline, x.Id, x.Name, x.ProjectId)));
        list.AddRange((await connections.ListAsync(ct)).Select(x => new ProjectItem(ProjectItemKind.Connection, x.Id, x.Name, x.ProjectId)));
        list.AddRange((await scenarios.ListAsync(ct)).Select(x => new ProjectItem(ProjectItemKind.Scenario, x.Id, x.Name, x.ProjectId)));
        list.AddRange((await charts.ListAsync(ct)).Select(x => new ProjectItem(ProjectItemKind.Chart, x.Id, x.Name, x.ProjectId)));
        list.AddRange((await dashboards.ListAsync(ct)).Select(x => new ProjectItem(ProjectItemKind.Dashboard, x.Id, x.Name, x.ProjectId)));
        return list;
    }

    /// <summary>Items the user may open, for the project page and the "move in" picker.</summary>
    public async Task<IReadOnlyList<ProjectItem>> OpenableItemsAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPlatform, ct);
        var s = await ScopeAsync(ct);
        return (await AllItemsAsync(ct)).Where(i => i.Kind is ProjectItemKind.Dashboard or ProjectItemKind.Chart ? s.CanView(i.ProjectId) : s.CanOpen(i.ProjectId)).OrderBy(i => i.Kind).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Moves an item into a project (or to shared with null). Needs edit rights where it is and where it goes.</summary>
    public async Task MoveAsync(ProjectItemKind kind, Guid itemId, Guid? projectId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(kind == ProjectItemKind.Connection ? Permission.ManageOwnConnections : Permission.ManagePipelines, ct);
        var item = (await AllItemsAsync(ct)).FirstOrDefault(i => i.Kind == kind && i.Id == itemId) ?? throw new NotFoundException("The item no longer exists.");
        await RequireSaveAsync(item.ProjectId, projectId, ct);
        if (item.ProjectId == projectId) return;
        if (item.ProjectId is null && user.Role != AppRole.Administrator && !await MadeByAsync(item, user, ct))
            throw new AccessDeniedException("A shared item can be moved into a project only by the person who created it (or an administrator), so it does not vanish for everyone else.");
        await SetProjectAsync(item, projectId, ct);
        var to = projectId is { } pid ? (await projects.GetAsync(pid, ct))?.Name ?? "?" : "shared";
        await audit.WriteAsync(user.UserName, "project.move", $"{kind} {item.Name}", $"to {to}", ct: ct);
    }

    private async Task<bool> MadeByAsync(ProjectItem i, AppUser user, CancellationToken ct) => i.Kind switch
    {
        ProjectItemKind.Pipeline => (await pipelines.GetAsync(i.Id, ct))?.OwnerId == user.Id,
        ProjectItemKind.Connection => (await connections.GetAsync(i.Id, ct))?.OwnerId == user.Id,
        ProjectItemKind.Scenario => string.Equals((await scenarios.GetAsync(i.Id, ct))?.CreatedBy, user.UserName, StringComparison.OrdinalIgnoreCase),
        ProjectItemKind.Chart => string.Equals((await charts.GetAsync(i.Id, ct))?.CreatedBy, user.UserName, StringComparison.OrdinalIgnoreCase),
        _ => string.Equals((await dashboards.GetAsync(i.Id, ct))?.CreatedBy, user.UserName, StringComparison.OrdinalIgnoreCase),
    };

    private async Task SetProjectAsync(ProjectItem i, Guid? projectId, CancellationToken ct)
    {
        switch (i.Kind)
        {
            case ProjectItemKind.Pipeline: if (await pipelines.GetAsync(i.Id, ct) is { } p) { p.ProjectId = projectId; await pipelines.SaveAsync(p, ct); } break;
            case ProjectItemKind.Connection: if (await connections.GetAsync(i.Id, ct) is { } c) { c.ProjectId = projectId; await connections.SaveAsync(c, ct); } break;
            case ProjectItemKind.Scenario: if (await scenarios.GetAsync(i.Id, ct) is { } s) { s.ProjectId = projectId; await scenarios.SaveAsync(s, ct); } break;
            case ProjectItemKind.Chart: if (await charts.GetAsync(i.Id, ct) is { } ch) { ch.ProjectId = projectId; await charts.SaveAsync(ch, ct); } break;
            case ProjectItemKind.Dashboard: if (await dashboards.GetAsync(i.Id, ct) is { } d) { d.ProjectId = projectId; await dashboards.SaveAsync(d, ct); } break;
        }
    }

    private async Task RequireOwnerAsync(Project p, CancellationToken ct)
    {
        if ((await ScopeAsync(ct)).RoleIn(p.Id) != ProjectRole.Owner) throw new AccessDeniedException("Only the project's owners (or an administrator) can do this.");
    }
}
