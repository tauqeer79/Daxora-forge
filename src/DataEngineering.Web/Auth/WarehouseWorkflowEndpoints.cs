using DataEngineering.Application;
using DataEngineering.Application.Modeling;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using Microsoft.AspNetCore.Antiforgery;

namespace DataEngineering.Web.Auth;

public static class WarehouseWorkflowEndpoints
{
    public sealed record Discovery(string Name, string? Description, List<ObjectRef> Objects, long? MaxRows,
        bool Reprofile, bool Analyze, Guid Destination, string? Schema);
    public sealed record AnalyticsEdit(DateTimeOffset Revision,AnalyticalPreferences Preferences);
    public sealed record Approval(DateTimeOffset Revision, Guid Target, string Schema, bool Aggregates);
    public sealed record PasswordChange(string Current, string Next);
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
        api.MapApplicationScreens();
        api.MapReactApplication();
        api.MapDiscussionScreen();
        api.MapWarehouseProgress();
        api.MapHomeScreens();
        api.MapConnectionScreens();
        api.MapProjectScreens();
        api.MapProjectDetails();
        api.MapProjectGit();
        api.MapIntelligenceScreens();
        api.MapNotebookScreens();
        api.MapKnowledgeScreens();
        api.MapPromptScreens();
        api.MapGovAiScreens();
        api.MapUserScreens();
        api.MapOperationsScreens();
        api.MapDesignerEndpoints();
        api.MapWarehouseVersions();
        api.MapAnalyticsScreens();
        api.MapGet("/session", (IAntiforgery csrf, HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var tokens = csrf.GetAndStoreTokens(http);
            return Results.Ok(new { tokens.HeaderName, tokens.FormFieldName, tokens.RequestToken });
        });
        api.MapGet("/account", (HttpContext http) =>
        {
            if (http.User.Role() is not { } role) return Results.Forbid();
            return Results.Ok(new {
                role = Localization.UiText.Role(role),
                description = Localization.UiText.RoleDescription(role),
                permissions = RolePermissions.For(role).Select(p => Localization.UiText.Permission(p))
            });
        });
        api.MapPost("/account/password", async (PasswordChange input, DataEngineering.Application.Security.UserAppService users, CancellationToken ct) =>
        {
            await users.ChangeOwnPasswordAsync(input.Current, input.Next, ct);
            return Results.NoContent();
        });
        api.MapGet("/connections", async (ConnectionAppService connections, CancellationToken ct) =>
            Results.Ok((await connections.ListAsync(false, ct)).Select(Connection)));
        api.MapGet("/connections/{id:guid}/objects", async (Guid id, ProfileJobs jobs, CancellationToken ct) =>
            Results.Ok(await jobs.DiscoverObjectsAsync(id, ct)));
        api.MapPost("/connections", async (ConnectionInput input, ConnectionAppService connections, CancellationToken ct) =>
            Results.Ok(Connection(await connections.SaveAsync(input, ct))));
        api.MapPost("/connections/{id:guid}/test", async (Guid id, ConnectionAppService connections, CancellationToken ct) =>
            Results.Ok(await connections.TestAsync(id, ct)));
        api.MapGet("/pipelines/{id:guid}", async (Guid id, PipelineAppService pipelines, CancellationToken ct) =>
            Results.Ok(await pipelines.GetAsync(id, ct)));
        api.MapPut("/pipelines/{id:guid}", async (Guid id, PipelineDefinition definition, PipelineAppService pipelines, CancellationToken ct) =>
        {
            if (id != definition.Id) return Results.BadRequest("Pipeline identifier mismatch.");
            await pipelines.GetAsync(id, ct);
            var saved = await pipelines.SaveAsync(definition, ct);
            return Results.Ok(new { id, saved.Version, saved.NewVersion });
        });
        api.MapGet("/jobs", async (ProfileJobs jobs, Guid? includeJob, CancellationToken ct) =>
            Results.Ok((await jobs.MineAsync(ct, includeJob)).Select(Status)));
        api.MapPost("/discovery", async (Discovery input, ProfileJobs jobs, CancellationToken ct) =>
        {
            if (input.Objects is null) return Results.BadRequest("Select source objects.");
            var job = await jobs.SubmitModelAsync(input.Name, input.Description ?? "", input.Objects, input.MaxRows,
                input.Reprofile, ct, input.Analyze, input.Destination, input.Schema ?? "");
            return Results.Accepted(value: Status(job));
        });
        api.MapPost("/models/{id:guid}/analysis", async (Guid id, Analysis input, ProfileJobs jobs, CancellationToken ct) =>
            Results.Accepted(value: Status(await jobs.SubmitAnalysisAsync(id, input.ShareSamples, ct))));
        api.MapPut("/models/{id:guid}/analytics",async (Guid id,AnalyticsEdit input,ModelAppService models,CancellationToken ct)=>
        {
            await models.SaveAnalyticsAsync(id,input.Revision,input.Preferences,ct);
            return Results.Ok(new { saved=true });
        });
        api.MapPost("/models/{id:guid}/approval", async (Guid id, Approval input, ProfileJobs jobs, CancellationToken ct) =>
            Results.Accepted(value: Status(await jobs.ApproveWarehouseAsync(id, input.Revision, input.Target, input.Schema ?? "", input.Aggregates, ct))));
        api.MapPut("/publications/{id:guid}/schedule", async (Guid id, WarehouseClock input, ProfileJobs jobs, CancellationToken ct) =>
            Results.Ok(Status(await jobs.ScheduleAsync(id,input.Cron,ct,input.HistoryHours))));
        api.MapPost("/publications/{id:guid}/refresh", async (Guid id, ProfileJobs jobs, CancellationToken ct) =>
            Results.Accepted(value: Status(await jobs.RefreshPublishedAsync(id, ct))));
        api.MapPost("/jobs/{id:guid}/cancel", async (Guid id, ProfileJobs jobs, CancellationToken ct) =>
        {
            await jobs.CancelAsync(id, ct);
            return Results.NoContent();
        });
    }

    private static object Connection(ConnectionView c) => new { c.Id, c.Name, c.ConnectorKey,
        c.CanRead, c.CanWrite, c.CanEdit, c.LastTestSucceeded, Catalog = c.ConnectorKey == "postgresql" && c.Settings.TryGetValue("database", out var db) ? db : null };

    public sealed record WarehouseClock(string? Cron,int HistoryHours=0);
    private static object Status(ProfileJob job) => new { job.HistoryHours, job.HistoryDue, job.RefreshCron, job.RefreshDue, job.ScheduledFor, job.PreviousPublicationId, job.Id, job.ModelId, job.ModelName,
        Stage = job.GenerationModelId.HasValue
            ? job.ActivationStarted ? "Validating results" : job.ScenarioId.HasValue ? "Loading data" : "Generating pipelines"
            : (job.AnalysisModelId.HasValue || (job.AnalyzeAfterDiscovery && job.ModelId.HasValue)) ? "Designing the warehouse"
            : job.ProfileIds.Count == job.Paths.Count ? "Understanding relationships"
            : job.ProfileIds.Count > 0 ? "Checking data quality" : "Discovering tables",
        Publishing = job.GenerationModelId.HasValue, Status = job.Status.ToString(), job.Progress, job.Error, job.Submitted, job.GeneratedPipelines, job.ScenarioId, job.TargetConnectionId, job.TargetSchema };
}





















