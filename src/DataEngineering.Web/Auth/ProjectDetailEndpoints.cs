using DataEngineering.Application;
using DataEngineering.Application.Platform;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Operations;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class ProjectDetailEndpoints
{
    internal sealed record Move(ProjectItemKind Kind, Guid Item, bool IntoProject);
    internal sealed record Member(Guid User, ProjectRole? Role);

    public static void MapProjectDetails(this RouteGroupBuilder api)
    {
        var group=api.MapGroup("/projects/{id:guid}");
        group.MapGet("", async (Guid id, ProjectService service, HttpContext http, CancellationToken ct) =>
        {
            var p=await service.GetAsync(id,ct);
            var scope=await service.ScopeAsync(ct);
            var role=scope.RoleIn(id);
            var owner=role==ProjectRole.Owner;
            var edit=scope.CanEdit(id)&&http.User.Can(Permission.ManagePipelines);
            var items=await service.OpenableItemsAsync(ct);
            var members=role==ProjectRole.DashboardOnly?[]:await service.MembersAsync(id,ct);
            var candidates=owner?await service.CandidatesAsync(id,ct):[];
            return Results.Ok(new {
                project=new { p.Id,p.Name,p.Description,p.Color },scope.Focus,owner,edit,
                canRun=scope.CanRun(id)&&http.User.Can(Permission.RunPipelines),dashboardOnly=role==ProjectRole.DashboardOnly,
                myId=http.User.UserId(), canFocus=role is not null,
                items=items.Where(i=>(edit || i.ProjectId==id) && (role!=ProjectRole.DashboardOnly || i.Kind is ProjectItemKind.Dashboard or ProjectItemKind.Chart))
                    .Select(i=>new {kind=(int)i.Kind,label=i.Kind.ToString(),i.Id,i.Name,i.ProjectId}),
                members=members.Select(m=>new {m.UserId,m.UserName,m.DisplayName,role=(int)m.Role}),
                candidates=candidates.Select(u=>new {u.Id,u.UserName,u.DisplayName}),
                roles=Enum.GetValues<ProjectRole>().Select(r=>new {value=(int)r,label=ProjectRoles.Label(r)})
            });
        });
        group.MapGet("/flow",async (Guid id,ProjectService projects,FlowGraphService graph,CancellationToken ct)=>
        {
            var scope=await projects.ScopeAsync(ct);
            if(scope.Focus!=id||!scope.CanOpen(id))throw new AccessDeniedException("Select a project you can open.");
            var g=await graph.BuildAsync(ct);
            return Results.Ok(new {nodes=g.Nodes.Select(n=>new {n.Id,n.Label,n.Detail,n.Status,kind=n.Kind.ToString(),n.PipelineId,n.ObjectPath}),edges=g.Edges});
        });
        group.MapPost("/settings",async (Guid id,ProjectScreenEndpoints.Create input,ProjectService projects,CancellationToken ct)=>
            Results.Ok(new { (await projects.SaveAsync(id,input.Name,input.Description,input.Color,ct)).Id }));
        group.MapDelete("",async (Guid id,ProjectService projects,CancellationToken ct)=>
        {await projects.DeleteAsync(id,ct);return Results.NoContent();});
        group.MapPost("/items",async (Guid id,Move input,ProjectService projects,CancellationToken ct)=>
        {
            var open=await projects.OpenableItemsAsync(ct);
            if(!open.Any(i=>i.Id==input.Item&&i.Kind==input.Kind&&(input.IntoProject||i.ProjectId==id)))
                throw new NotFoundException("The item is unavailable in this project.");
            await projects.MoveAsync(input.Kind,input.Item,input.IntoProject?id:null,ct);return Results.NoContent();
        });
        group.MapPost("/members",async (Guid id,Member input,ProjectService projects,CancellationToken ct)=>
        {await projects.SetMemberAsync(id,input.User,input.Role,ct);return Results.NoContent();});
        group.MapPost("/ownership",async (Guid id,Member input,ProjectService projects,CancellationToken ct)=>
        {await projects.TransferOwnershipAsync(id,input.User,ct);return Results.NoContent();});
        group.MapPost("/run",async (Guid id,ProjectService projects,ScenarioAppService scenarios,CancellationToken ct)=>
        {
            if(!(await projects.ScopeAsync(ct)).CanRun(id))throw new AccessDeniedException("Operator access is required.");
            var rows=(await scenarios.ListAsync(ct)).Where(s=>s.ProjectId==id).ToList();
            if(rows.Count!=1)return Results.Ok(new {url="/scenarios"});
            await scenarios.RunNowAsync(rows[0].Id,ct);return Results.Ok(new {url="/runs"});
        });
    }
}
