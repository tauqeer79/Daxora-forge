using DataEngineering.Application;
using DataEngineering.Application.Modeling;
using DataEngineering.Domain;
using Microsoft.AspNetCore.Antiforgery;

namespace DataEngineering.Web.Auth;

public static class WarehouseWorkflowEndpoints
{
    public sealed record Discovery(string Name, string? Description, List<ObjectRef> Objects, long? MaxRows,
        bool Reprofile, bool Analyze, Guid Destination, string? Schema);
    public sealed record Approval(DateTimeOffset Revision, Guid Target, string Schema, bool Aggregates);
    public sealed record Analysis(bool ShareSamples);

    public static void MapWarehouseWorkflowEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/warehouse/v1").RequireAuthorization();
        api.AddEndpointFilter(async (ctx, next) =>
        {
            try {
                if (!HttpMethods.IsGet(ctx.HttpContext.Request.Method))
                    await ctx.HttpContext.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(ctx.HttpContext);
                return await next(ctx);
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest("A valid request verification token is required."); }
            catch (AccessDeniedException) { return Results.Forbid(); }
            catch (NotFoundException) { return Results.NotFound(); }
            catch (ValidationException ex) { return Results.BadRequest(ex.Message); }
        });
        api.MapGet("/session", (IAntiforgery csrf, HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var tokens = csrf.GetAndStoreTokens(http);
            return Results.Ok(new { tokens.HeaderName, tokens.RequestToken });
        });
        api.MapGet("/jobs", async (ProfileJobs jobs, CancellationToken ct) =>
            Results.Ok((await jobs.MineAsync(ct)).Select(Status)));
        api.MapPost("/discovery", async (Discovery input, ProfileJobs jobs, CancellationToken ct) =>
        {
            if (input.Objects is null) return Results.BadRequest("Select source objects.");
            var job = await jobs.SubmitModelAsync(input.Name, input.Description ?? "", input.Objects, input.MaxRows,
                input.Reprofile, ct, input.Analyze, input.Destination, input.Schema ?? "");
            return Results.Accepted(value: Status(job));
        });
        api.MapPost("/models/{id:guid}/analysis", async (Guid id, Analysis input, ProfileJobs jobs, CancellationToken ct) =>
            Results.Accepted(value: Status(await jobs.SubmitAnalysisAsync(id, input.ShareSamples, ct))));
        api.MapPost("/models/{id:guid}/approval", async (Guid id, Approval input, ProfileJobs jobs, CancellationToken ct) =>
            Results.Accepted(value: Status(await jobs.ApproveWarehouseAsync(id, input.Revision, input.Target, input.Schema ?? "", input.Aggregates, ct))));
        api.MapPost("/publications/{id:guid}/refresh", async (Guid id, ProfileJobs jobs, CancellationToken ct) =>
            Results.Accepted(value: Status(await jobs.RefreshPublishedAsync(id, ct))));
        api.MapPost("/jobs/{id:guid}/cancel", async (Guid id, ProfileJobs jobs, CancellationToken ct) =>
        {
            await jobs.CancelAsync(id, ct);
            return Results.NoContent();
        });
    }

    private static object Status(ProfileJob job) => new { job.Id, job.ModelId, job.ModelName,
        Status = job.Status.ToString(), job.Progress, job.Error, job.Submitted, job.GeneratedPipelines, job.ScenarioId };
}
