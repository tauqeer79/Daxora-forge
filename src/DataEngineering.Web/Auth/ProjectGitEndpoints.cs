using DataEngineering.Application.Collaboration;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class ProjectGitEndpoints
{
    internal sealed record Link(string RemoteUrl,string Branch,string Folder,string? Token,bool ClearToken,string? SshKey,string? KnownHosts);
    internal sealed record Action(string Value);
    public static void MapProjectGit(this RouteGroupBuilder api)
    {
        var group=api.MapGroup("/projects/{id:guid}/git");
        group.MapGet("",async(Guid id,GitService git,ProjectService projects,HttpContext http,CancellationToken ct)=>{
            var p=await projects.GetAsync(id,ct);
            var s=await git.StatusAsync(id,ct);
            return Results.Ok(new {project=p.Name,edit=http.User.Can(Permission.ManagePipelines)&&(await projects.ScopeAsync(ct)).CanEdit(id),
                link=s.Link is {} l?new {l.RemoteUrl,l.Branch,l.Folder,l.KnownHosts}:null,s.HasToken,s.HasSshKey,s.BranchExists,s.Files,s.History,s.Branches,s.Error});
        });
        group.MapPost("/link",async(Guid id,Link input,GitService git,CancellationToken ct)=>{
            await git.SaveLinkAsync(id,input.RemoteUrl,input.Branch,input.Folder,input.Token,input.ClearToken,input.SshKey,input.KnownHosts,ct);
            return Results.NoContent();
        });
        group.MapPost("/scan-host",async(Guid id,Action input,GitService git,ProjectService projects,HttpContext http,CancellationToken ct)=>{
            if(!http.User.Can(Permission.ManagePipelines)||!(await projects.ScopeAsync(ct)).CanEdit(id))return Results.Forbid();
            var result=await git.ScanHostKeyAsync(input.Value,ct);
            return Results.Ok(new {result.KnownHosts,result.Fingerprints});
        });
        group.MapPost("/push",async(Guid id,Action input,GitService git,CancellationToken ct)=>Results.Ok(new{hash=await git.PushAsync(id,input.Value,ct)}));
        group.MapPost("/pull",async(Guid id,bool apply,GitService git,CancellationToken ct)=>Results.Ok(await git.PullAsync(id,apply,ct)));
        group.MapPost("/branch",async(Guid id,Action input,GitService git,CancellationToken ct)=>{await git.CreateBranchAsync(id,input.Value,ct);return Results.NoContent();});
        group.MapPost("/switch",async(Guid id,Action input,GitService git,CancellationToken ct)=>{await git.SwitchBranchAsync(id,input.Value,ct);return Results.NoContent();});
    }
}

