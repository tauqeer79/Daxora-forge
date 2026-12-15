using DataEngineering.Application;
using DataEngineering.Application.Collaboration;
using DataEngineering.Application.GenAi;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class DiscussionScreenEndpoints
{
    internal sealed record Message(string Text, Guid? ThreadId);
    internal sealed record Resolution(bool Resolved);
    private sealed record Target(string Name, Guid? Project, string Link);

    public static void MapDiscussionScreen(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/discussion/{kind}/{objectId:guid}");
        // Resolve through the object's service before touching its discussion or inbox links.
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var kind = http.Request.RouteValues["kind"]?.ToString();
            if (!Guid.TryParse(http.Request.RouteValues["objectId"]?.ToString(), out var id))
                return Results.NotFound();
            var ct = http.RequestAborted;
            Target target;
            switch (kind)
            {
                case "pipeline":
                    var pipeline = await http.RequestServices.GetRequiredService<PipelineAppService>().GetAsync(id, ct);
                    target = new(pipeline.Name, pipeline.ProjectId, $"/pipelines/{id}");
                    break;
                case "knowledge":
                    var bank = await http.RequestServices.GetRequiredService<KnowledgeService>().GetAsync(id, ct);
                    target = new(bank.Name, bank.ProjectId, $"/knowledge/{id}");
                    break;
                case "prompt":
                    var prompt = await http.RequestServices.GetRequiredService<PromptStudioService>().GetAsync(id, ct);
                    target = new(prompt.Name, prompt.ProjectId, $"/prompts/{id}");
                    break;
                case "aggregate":
                    var aggregate = (await http.RequestServices.GetRequiredService<AggregateLayerService>().GetAsync(id, ct)).Definition;
                    target = new(aggregate.Name, aggregate.ProjectId, $"/rolling-aggregates/{id}");
                    break;
                default:
                    return Results.NotFound();
            }
            http.Items[typeof(Target)] = target;
            if (http.Request.RouteValues["commentId"] is string commentKey && Guid.TryParse(commentKey, out var commentId))
            {
                var repo = http.RequestServices.GetRequiredService<ICommentRepository>();
                var comment = await repo.GetAsync(commentId, ct);
                if (comment?.ObjectType != kind || comment.ObjectId != id.ToString())
                    return Results.NotFound();
            }
            return await next(context);
        });
        group.MapGet("", async (string kind, Guid objectId, HttpContext http, DiscussionService service, CancellationToken ct) =>
            Results.Ok(new { threads = await service.ThreadsAsync(kind, objectId.ToString(), ct),
                me = http.User.Identity?.Name, admin = http.User.Role() == AppRole.Administrator }));
        group.MapPost("", async (string kind, Guid objectId, Message input, HttpContext http, DiscussionService service, CancellationToken ct) =>
        {
            var target = (Target)http.Items[typeof(Target)]!;
            return Results.Ok(await service.PostAsync(kind, objectId.ToString(), target.Name, target.Project,
                input.ThreadId, input.Text, target.Link, ct));
        });
        group.MapPut("/{commentId:guid}", async (Guid commentId, Message input, DiscussionService service, CancellationToken ct) =>
        { await service.EditAsync(commentId, input.Text, ct); return Results.NoContent(); });
        group.MapDelete("/{commentId:guid}", async (Guid commentId, DiscussionService service, CancellationToken ct) =>
        { await service.DeleteAsync(commentId, ct); return Results.NoContent(); });
        group.MapPost("/{commentId:guid}/resolve", async (Guid commentId, Resolution input, DiscussionService service, CancellationToken ct) =>
        { await service.ResolveAsync(commentId, input.Resolved, ct); return Results.NoContent(); });
    }
}

