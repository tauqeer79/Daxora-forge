using DataEngineering.Application.GenAi;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class KnowledgeScreenEndpoints
{
    internal sealed record Edit(string Name,string Description,Guid? ProfileId);
    internal sealed record Question(string Text);
    public static void MapKnowledgeScreens(this RouteGroupBuilder api)
    {
        var group=api.MapGroup("/knowledge");
        group.MapGet("",async(KnowledgeService service,SettingsAppService settings,HttpContext http,CancellationToken ct)=>
            new {edit=http.User.Can(Permission.ManagePipelines),models=await settings.ModelConnectionsAsync(ct),
                banks=(await service.ListAsync(ct)).Select(b=>new {b.Id,b.Name,b.Description,b.CreatedBy,documents=b.Documents.Count,chunks=b.Documents.Sum(d=>d.Chunks)})});
        group.MapGet("/{id:guid}",async(Guid id,KnowledgeService service,ProjectService projects,HttpContext http,CancellationToken ct)=>{
            var b=await service.GetAsync(id,ct);
            return Results.Ok(new {b.Id,b.Name,b.Description,b.ProfileId,b.EmbeddedWith,b.Documents,
                edit=http.User.Can(Permission.ManagePipelines)&&(await projects.ScopeAsync(ct)).CanEdit(b.ProjectId)});
        });
        group.MapPost("",async(Edit input,KnowledgeService service,CancellationToken ct)=>{
            var b=await service.SaveAsync(new KnowledgeBank{Name=input.Name,Description=input.Description,ProfileId=input.ProfileId},ct);
            return Results.Ok(new {b.Id});
        });
        group.MapPost("/{id:guid}",async(Guid id,Edit input,KnowledgeService service,CancellationToken ct)=>{
            var b=await service.GetAsync(id,ct);b.Name=input.Name;b.Description=input.Description;b.ProfileId=input.ProfileId;
            await service.SaveAsync(b,ct);return Results.NoContent();
        });
        group.MapDelete("/{id:guid}",async(Guid id,KnowledgeService service,CancellationToken ct)=>{
            await service.DeleteAsync(id,ct);return Results.NoContent();
        });
        group.MapPost("/{id:guid}/document",async(Guid id,HttpRequest request,KnowledgeService service,CancellationToken ct)=>{
            var form=await request.ReadFormAsync(ct);
            if(form.Files.GetFile("file") is not {} file||file.Length>DocumentText.MaxBytes)return Results.BadRequest("Choose a supported document within the upload limit.");
            await using var source=file.OpenReadStream();using var data=new MemoryStream((int)file.Length);
            await source.CopyToAsync(data,ct);
            return Results.Ok(await service.AddDocumentAsync(id,Path.GetFileName(file.FileName),data.ToArray(),ct));
        });
        group.MapDelete("/{id:guid}/document/{doc:guid}",async(Guid id,Guid doc,KnowledgeService service,CancellationToken ct)=>{
            await service.RemoveDocumentAsync(id,doc,ct);return Results.NoContent();
        });
        group.MapPost("/{id:guid}/reindex",async(Guid id,KnowledgeService service,CancellationToken ct)=>{
            await service.ReindexAsync(id,ct);return Results.NoContent();
        });
        group.MapPost("/{id:guid}/ask",async(Guid id,Question input,KnowledgeService service,CancellationToken ct)=>{
            var answer=await service.AskAsync(id,input.Text,ct);
            return Results.Ok(new {answer.Answer,answer.Grounded,answer.Citations,
                sources=answer.Sources.Select(h=>new {h.Score,h.Keyword,h.Vector}),answer.UncitedSentences,answer.UnverifiedNumbers,answer.Notes});
        });
    }
}

