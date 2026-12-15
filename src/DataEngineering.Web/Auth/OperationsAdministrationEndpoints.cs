using DataEngineering.Application;
using DataEngineering.Application.Collaboration;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Security;
using DataEngineering.Domain;
using DataEngineering.Intelligence;
using DataEngineering.Web.Localization;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record OwnerInput(Guid UserId);
    internal sealed record LineageInput(bool Enabled,string Endpoint,string Namespace,string? Key,bool ClearKey);
    private static void MapAdministration(RouteGroupBuilder ops)
    {
        ops.MapGet("/lineage",async (PipelineAppService pipelines,CancellationToken ct)=>
            (await pipelines.LineageAsync(ct)).Select(r=>new { PipelineId=r.Pipeline.Id,Pipeline=r.Pipeline.Name,r.Version,r.Edge.From,r.Edge.To,r.Edge.Operations }));
        ops.MapGet("/impact/objects",async (ImpactService impact,CancellationToken ct)=> await impact.ObjectsAsync(ct));
        ops.MapGet("/impact",async (Guid connectionId,string path,string? column,ImpactService impact,DataIqService dataIq,CancellationToken ct)=>
        {
            var report=await impact.AnalyzeAsync(connectionId,path,column,ct);
            var sources=report.DownstreamTables.Append((connectionId,path)).Select(x=>(x.Item1,ImpactService.Norm(x.Item2))).ToHashSet();
            var models=(await dataIq.ModelsAsync(ct)).Where(m=>m.Stage!=ModelStage.Archived&&sources.Contains((m.TrainedOn.ConnectionId,ImpactService.Norm(m.TrainedOn.ObjectPath)))
                &&(string.IsNullOrEmpty(column)||m.Model.Features.Any(f=>report.Pipelines.Any(p=>p.AffectedOutputs.Contains(f.Column,StringComparer.OrdinalIgnoreCase))||string.Equals(f.Column,column,StringComparison.OrdinalIgnoreCase))||string.Equals(m.Target,column,StringComparison.OrdinalIgnoreCase)))
                .Select(m=>$"{m.Name} v{m.Version} ({m.Stage})");
            return new { report.Object.ObjectPath,report.Column,report.Breaking,report.Pipelines,report.Scenarios,Models=models,ImpactService.MaxDepth };
        });

        var admin=ops.MapGroup("/admin").RequireAuthorization(p=>p.RequireRole("Administrator"));
        admin.MapGet("/lineage",async(LineageExportService lineage,PipelineAppService pipelines,DisplayClock clock,CancellationToken ct)=>
        {
            await clock.InitAsync();
            var s=await lineage.GetAsync(ct);
            return new {s.Enabled,s.Endpoint,s.Namespace,HasKey=s.ProtectedApiKey!=null,SentAt=clock.Format(s.LastSentAt),LastErrorAt=clock.Format(s.LastErrorAt),s.LastError,
                Pipelines=(await pipelines.ListAsync(ct)).Select(p=>new {p.Pipeline.Id,p.Pipeline.Name}).OrderBy(p=>p.Name)};
        });
        admin.MapPost("/lineage",async(LineageInput input,LineageExportService lineage,CancellationToken ct)=>
        {
            await lineage.SaveAsync(input.Enabled,input.Endpoint,input.Namespace,input.Key,input.ClearKey,ct);
            return Results.NoContent();
        });
        admin.MapPost("/lineage/test/{id:guid}",async(Guid id,LineageExportService lineage,CancellationToken ct)=>new {Message=await lineage.SendTestAsync(id,ct)});
        admin.MapGet("/connections",async (ConnectionAppService connections,UserAppService users,CancellationToken ct)=>
            new {Items=(await connections.ListAsync(ct:ct)).Select(c=>new {c.Id,c.Name,c.ConnectorName,c.IsDisabled,c.LastTestSucceeded,c.OwnerName,c.OwnerId}),
                Owners=(await users.ListActiveAsync(ct)).Where(u=>RolePermissions.Has(u.Role,Permission.ManageOwnConnections)).Select(u=>new{u.Id,u.UserName,Role=UiText.Role(u.Role)})});
        admin.MapPost("/connections/{id:guid}/owner",async(Guid id,OwnerInput input,ConnectionAppService connections,UserAppService users,CancellationToken ct)=>
        {
            var owner=(await users.ListActiveAsync(ct)).FirstOrDefault(u=>u.Id==input.UserId&&RolePermissions.Has(u.Role,Permission.ManageOwnConnections))
                ??throw new ValidationException("Choose an active connection owner.");
            await connections.TransferOwnershipAsync(id,owner,ct);
            return Results.NoContent();
        });
        admin.MapPost("/connections/{id:guid}/enabled",async(Guid id,EnabledInput input,ConnectionAppService connections,CancellationToken ct)=>
        {
            await connections.SetDisabledAsync(id,!input.Enabled,ct);
            return Results.NoContent();
        });
        admin.MapGet("/plugins",async (PluginService plugins,DisplayClock clock,CancellationToken ct)=>
        {
            await clock.InitAsync();
            return new {PluginService.MaxZipBytes,Items=(await plugins.ListAsync(ct)).Select(p=>new {p.Id,p.PluginId,p.Name,p.Version,p.Author,p.Enabled,p.Description,p.InstalledBy,
                InstalledAt=clock.Format(p.InstalledAt,"dd MMM yyyy HH:mm"),Sha=p.Sha256[..Math.Min(16,p.Sha256.Length)],Modules=p.PythonModules.Keys,
                Steps=p.Steps.Select(s=>new {s.Name,s.Description,Parameters=s.Params.Select(x=>$"{x.Label} ({x.Type})")})})};
        });
        admin.MapPost("/plugins",async (HttpRequest request,PluginService plugins,CancellationToken ct)=>
        {
            if(!request.HasFormContentType)return Results.BadRequest("Choose a plugin zip.");
            var file=(await request.ReadFormAsync(ct)).Files.GetFile("file");
            if(file is null||file.Length==0||file.Length>PluginService.MaxZipBytes)return Results.BadRequest("Choose a non-empty plugin zip of at most 5 MB.");
            await using var contents=new MemoryStream((int)file.Length);
            await file.CopyToAsync(contents,ct);
            var p=await plugins.InstallAsync(contents.ToArray(),ct);
            return Results.Ok(new {p.Name,p.Version,Steps=p.Steps.Count,Modules=p.PythonModules.Count});
        });
        admin.MapPost("/plugins/{id:guid}/enabled",async(Guid id,EnabledInput input,PluginService plugins,CancellationToken ct)=>
        {
            await plugins.SetEnabledAsync(id,input.Enabled,ct);
            return Results.NoContent();
        });
        admin.MapDelete("/plugins/{id:guid}",async(Guid id,PluginService plugins,CancellationToken ct)=>
        {
            await plugins.UninstallAsync(id,ct);
            return Results.NoContent();
        });
    }
}
