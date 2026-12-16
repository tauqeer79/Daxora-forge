using DataEngineering.Application;
using DataEngineering.Application.Intelligence;
using DataEngineering.Domain;
using DataEngineering.Web.Localization;

namespace DataEngineering.Web.Auth;

internal static class IntelligenceScreenEndpoints
{
    internal sealed record Review(string Action, string? Reason, bool AcceptBreaking);
    static object FindingView(Finding f) => new {
        f.Id, f.PipelineId, f.PipelineName, kind=f.Kind.ToString(), category=f.Category.ToString(), status=f.Status.ToString(), severity=f.Severity.ToString(),
        confidence=f.Confidence.ToString(), certainty=f.Certainty.ToString(), title=IntelText.P(f.Title), discovery=IntelText.P(f.Discovery),
        reason=IntelText.P(f.ConfidenceReason), impact=f.Impact.Select(IntelText.P), recommendation=IntelText.P(f.Recommendation),
        expected=IntelText.P(f.ExpectedOutcome), actionable=f.Action!=null, f.Signature, f.EvidenceHash,
        history=f.History.Select(h=>new {h.At,h.By,from=h.From?.ToString(),to=h.To.ToString(),note=IntelText.Tr(h.Note)}),
        evidence=f.Evidence.Select(e=> new {label=IntelText.P(e.Label),value=IntelText.Value(e.Value),e.Link,e.At})
    };
    public static void MapIntelligenceScreens(this RouteGroupBuilder api)
    {
        var group=api.MapGroup("/projects/{id:guid}/intelligence");
        group.MapGet("",async (Guid id,ProjectIntelligenceService service,CancellationToken ct)=>{
            var view=await service.OverviewAsync(id,ct);
            return Results.Ok(new {view.ProjectName,summary=IntelText.P(view.Summary),view.CanAct,view.CanChange,view.ReviewedDeploys,
                open=view.Open.Select(FindingView), closed=view.Closed.Select(FindingView),
                plans=view.Plans.Select(p=>new {p.Id,p.FindingId,p.PipelineName,state=p.State.ToString(),p.Breaking,p.FromVersion,p.ToVersion,
                    changes=p.DesignChanges.Select(IntelText.P),steps=p.Steps.Select(s=>new {kind=s.Kind.ToString(),state=s.State.ToString(),notes=s.Notes.Select(IntelText.P)}),
                    measures=p.Measures.Select(m=>new {label=IntelText.P(m.Label),m.Before,m.Estimated,m.Actual})}),
                recent=view.Recent.Select(r=>new {r.Id,r.At,r.By,triggers=r.Triggers.Select(IntelText.P),r.PipelinesChecked,r.Created,r.Reopened,r.Updated,r.Resolved})
            });
        });
        group.MapGet("/findings/{findingId:guid}/flow",async(Guid id,Guid findingId,ProjectIntelligenceService service,CancellationToken ct)=>{
            var view=await service.OverviewAsync(id,ct);
            var finding=view.Open.Concat(view.Closed).FirstOrDefault(f=>f.Id==findingId);
            if(finding?.PipelineId is not Guid pipelineId) return Results.NotFound();
            return Results.Ok(await service.FlowAsync(pipelineId,ct));
        });
        group.MapPost("/analyze",async(Guid id,ProjectIntelligenceService service,CancellationToken ct)=>{
            var r=await service.AnalyzeAsync(id,ct);return Results.Ok(new {r.PipelinesChecked,r.Created,r.Resolved});
        });
        group.MapPost("/findings/{finding:guid}",async(Guid id,Guid finding,Review input,ProjectIntelligenceService service,CancellationToken ct)=>{
            if((await service.FindingAsync(finding,ct)).ProjectId!=id)return Results.NotFound();
            switch(input.Action){
                case "acknowledge":await service.AcknowledgeAsync(finding,input.Reason,ct);break;
                case "reopen":await service.ReopenAsync(finding,ct);break;
                case "dismiss":await service.DismissAsync(finding,input.Reason??"",ct);break;
                case "preview":await service.PreviewAsync(finding,ct);break;
                default:return Results.BadRequest("Unknown finding action.");
            }
            return Results.NoContent();
        });
        group.MapPost("/plans/{plan:guid}",async(Guid id,Guid plan,Review input,ProjectIntelligenceService service,CancellationToken ct)=>{
            if(!(await service.OverviewAsync(id,ct)).Plans.Any(p=>p.Id==plan))return Results.NotFound();
            switch(input.Action){
                case "test":await service.TestAsync(plan,ct);break;
                case "apply":await service.ApplyAsync(plan,input.AcceptBreaking,ct);break;
                case "rollback":await service.RollbackAsync(plan,ct);break;
                case "abandon":await service.AbandonAsync(plan,ct);break;
                default:return Results.BadRequest("Unknown plan action.");
            }
            return Results.NoContent();
        });
    }
}
