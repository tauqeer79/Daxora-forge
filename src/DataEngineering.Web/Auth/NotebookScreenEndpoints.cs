using DataEngineering.Application.Code;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class NotebookScreenEndpoints
{
    internal sealed record New(string Name,Guid ConnectionId,string ObjectPath,int SampleRows);
    internal sealed record Cell(Guid Id,NotebookCellKind Kind,string Source);
    internal sealed record Edit(string Name,int SampleRows,DateTimeOffset Revision,List<Cell> Cells);
    internal sealed record Run(Guid? Cell);
    internal sealed record Promote(Guid Cell,Guid Pipeline);
    public static void MapNotebookScreens(this RouteGroupBuilder api)
    {
        var group=api.MapGroup("/notebooks");
        group.MapGet("",async (NotebookService service,HttpContext http,CancellationToken ct)=> new {
            edit=http.User.Can(Permission.ManagePipelines),
            items=(await service.ListAsync(ct)).Select(n=>new {n.Id,n.Name,n.ObjectPath,n.SampleRows,n.UpdatedAt,n.CreatedBy,cells=n.Cells.Count})
        });
        group.MapPost("",async(New input,NotebookService service,ConnectionAppService connections,CancellationToken ct)=>{
            await connections.GetAsync(input.ConnectionId,ct);
            var n=await service.SaveAsync(new Notebook {Name=input.Name,ConnectionId=input.ConnectionId,ObjectPath=input.ObjectPath,SampleRows=input.SampleRows,
                Cells=[new(){Kind=NotebookCellKind.Note,Source="Explore the sample. SQL cells query it as input; Python cells get it as df (pandas)."},
                       new(){Kind=NotebookCellKind.Sql,Source="SELECT *\nFROM input\nLIMIT 20"},new(){Kind=NotebookCellKind.Python,Source="df.describe(include='all')"}]},ct);
            return Results.Ok(new {n.Id});
        });
        group.MapGet("/{id:guid}",async(Guid id,NotebookService service,ProjectService projects,PipelineAppService pipelines,HttpContext http,CancellationToken ct)=>{
            var n=await service.GetAsync(id,ct);
            var edit=http.User.Can(Permission.ManagePipelines)&&(await projects.ScopeAsync(ct)).CanEdit(n.ProjectId);
            return Results.Ok(new {notebook=n,edit,pipelines=edit?(await pipelines.ListAsync(ct)).Where(p=>p.CanEdit).Select(p=>new {p.Pipeline.Id,p.Pipeline.Name}).ToList():[]});
        });
        group.MapGet("/{id:guid}/columns",async(Guid id,NotebookService service,CancellationToken ct)=>{
            var n=await service.GetAsync(id,ct);
            var sample=await service.SampleAsync(n,ct:ct);return Results.Ok(sample.Cols.Select(c=>c.Name));
        });
        group.MapPost("/{id:guid}",async(Guid id,Edit input,NotebookService service,CancellationToken ct)=>{
            var n=await service.GetAsync(id,ct);
            if(n.UpdatedAt!=input.Revision)return Results.Conflict("The notebook changed. Reload before saving.");
            if(input.Cells.Select(c=>c.Id).Distinct().Count()!=input.Cells.Count)return Results.BadRequest("Cell identifiers must be unique.");
            var cells=n.Cells.ToDictionary(c=>c.Id);
            n.Name=input.Name;n.SampleRows=input.SampleRows;
            n.Cells=input.Cells.Select(c=>cells.TryGetValue(c.Id,out var prior)&&prior.Kind==c.Kind&&prior.Source==c.Source?prior:new NotebookCell{Id=c.Id,Kind=c.Kind,Source=c.Source}).ToList();
            return Results.Ok(await service.SaveAsync(n,ct));
        });
        group.MapPost("/{id:guid}/run",async(Guid id,Run input,NotebookService service,CancellationToken ct)=>
            Results.Ok(await service.RunAsync(id,input.Cell,ct)));
        group.MapPost("/{id:guid}/promote",async(Guid id,Promote input,NotebookService service,CancellationToken ct)=>{
            var p=await service.AddToPipelineAsync(id,input.Cell,input.Pipeline,ct);return Results.Ok(new {p.Id,p.Name});
        });
        group.MapDelete("/{id:guid}",async(Guid id,NotebookService service,CancellationToken ct)=>{await service.DeleteAsync(id,ct);return Results.NoContent();});
    }
}

