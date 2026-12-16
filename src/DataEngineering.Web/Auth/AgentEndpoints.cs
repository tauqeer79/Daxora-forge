using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using System.Text.Json;
using DataEngineering.Domain.Agents;
using DataEngineering.Intelligence;

namespace DataEngineering.Web.Auth;

/// <summary>
/// HTTP API for Runtime agents. Every call carries "Authorization: Bearer deagent_…".
/// No user cookie is accepted here, and no agent token is accepted by the UI.
/// </summary>
public static class AgentEndpoints
{
    public static void MapAgentEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/agent").DisableAntiforgery();

        api.MapPost("/heartbeat", async (AgentHello hello, HttpContext ctx, AgentGateway gw, CancellationToken ct) =>
        {
            var agent = await Authenticate(ctx, gw, ct);
            if (agent is null) return Results.Unauthorized();
            await gw.HeartbeatAsync(agent, hello, ct);
            return Results.Ok(new { serverTime = DateTimeOffset.UtcNow });
        });

        api.MapPost("/lease", async (HttpContext ctx, AgentGateway gw, CancellationToken ct) =>
        {
            var agent = await Authenticate(ctx, gw, ct);
            if (agent is null) return Results.Unauthorized();
            var have = ctx.Request.Headers[AgentApi.HavePackagesHeader].ToString()
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(256).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var lease = await gw.LeaseAsync(agent, ct, have);
            ctx.Response.Headers.CacheControl = "no-store";
            return lease is null ? Results.NoContent() : Results.Ok(lease);
        });

        api.MapPost("/runs/{runId:guid}/progress", async (Guid runId, RunProgress progress, HttpContext ctx, AgentGateway gw, CancellationToken ct) =>
        {
            var agent = await Authenticate(ctx, gw, ct);
            if (agent is null) return Results.Unauthorized();
            return Results.Ok(await gw.ProgressAsync(agent, runId, progress, ct));
        });

        api.MapPost("/runs/{runId:guid}/complete", async (Guid runId, RunCompletion completion, HttpContext ctx, AgentGateway gw, CancellationToken ct) =>
        {
            var agent = await Authenticate(ctx, gw, ct);
            if (agent is null) return Results.Unauthorized();
            await gw.CompleteAsync(agent, runId, completion, ct);
            return Results.Ok();
        });

        api.MapGet("/runs/{runId:guid}/files/{token}", async (Guid runId, string token, HttpContext ctx, AgentGateway gw, CancellationToken ct) =>
        {
            var agent = await Authenticate(ctx, gw, ct);
            if (agent is null) return Results.Unauthorized();
            var path = await gw.ResolveFileAsync(agent, runId, token, ct);
            return path is null ? Results.NotFound() : Results.File(path, "application/octet-stream", enableRangeProcessing: false);
        });
    }

    /// <summary>Training on agents (Data IQ). Bodies use <see cref="TrainingApi.Json"/>, which carries NaN scores.</summary>
    public static void MapAgentTrainingEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/agent/training").DisableAntiforgery();

        api.MapPost("/lease", async (HttpContext ctx, AgentGateway gw, TrainingGateway training, CancellationToken ct) =>
        {
            var agent = await Authenticate(ctx, gw, ct);
            if (agent is null) return Results.Unauthorized();
            if (agent.Draining) return Results.NoContent();
            var lease = await training.LeaseAsync(agent, ct);
            ctx.Response.Headers.CacheControl = "no-store";
            return lease is null ? Results.NoContent() : Results.Text(JsonSerializer.Serialize(lease, TrainingApi.Json), "application/json");
        });

        api.MapPost("/{jobId:guid}/progress", async (Guid jobId, HttpContext ctx, AgentGateway gw, TrainingGateway training, CancellationToken ct) =>
        {
            var agent = await Authenticate(ctx, gw, ct);
            if (agent is null) return Results.Unauthorized();
            var progress = await JsonSerializer.DeserializeAsync<TrainingProgress>(ctx.Request.Body, TrainingApi.Json, ct) ?? new("");
            return Results.Text(JsonSerializer.Serialize(await training.ProgressAsync(agent, jobId, progress, ct), TrainingApi.Json), "application/json");
        });

        api.MapPost("/{jobId:guid}/complete", async (Guid jobId, HttpContext ctx, AgentGateway gw, TrainingGateway training, CancellationToken ct) =>
        {
            var agent = await Authenticate(ctx, gw, ct);
            if (agent is null) return Results.Unauthorized();
            var outcome = await JsonSerializer.DeserializeAsync<TrainingOutcome>(ctx.Request.Body, TrainingApi.Json, ct);
            if (outcome is null) return Results.BadRequest();
            return await training.CompleteAsync(agent, jobId, outcome, ct) ? Results.Ok() : Results.Conflict();
        }).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(512L * 1024 * 1024)); // forests of deep trees are large

        api.MapGet("/{jobId:guid}/files/{token}", async (Guid jobId, string token, HttpContext ctx, AgentGateway gw, TrainingGateway training, CancellationToken ct) =>
        {
            var agent = await Authenticate(ctx, gw, ct);
            if (agent is null) return Results.Unauthorized();
            var path = await training.ResolveFileAsync(agent, jobId, token, ct);
            return path is null ? Results.NotFound() : Results.File(path, "application/octet-stream", enableRangeProcessing: false);
        });
    }

    private static async Task<RuntimeAgent?> Authenticate(HttpContext ctx, AgentGateway gw, CancellationToken ct)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
        var agent = await gw.AuthenticateAsync(token, ct);
        if (agent is null) await Task.Delay(Random.Shared.Next(100, 300), ct); // blunt token guessing
        return agent;
    }
}
