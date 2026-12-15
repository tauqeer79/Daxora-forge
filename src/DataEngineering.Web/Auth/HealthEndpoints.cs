using DataEngineering.Domain;
using DataEngineering.Application;
using DataEngineering.Application.Operations;

namespace DataEngineering.Web.Auth;

/// <summary>Unauthenticated liveness for load balancers and monitoring: no secrets, no counts that reveal data.</summary>
public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/healthz", async (IMetadataHealth metadata, SchedulerStatus scheduler, CancellationToken ct) =>
        {
            var (ok, _) = await metadata.ProbeAsync(ct);
            var body = new
            {
                status = ok && scheduler.IsHealthy ? "healthy" : ok ? "degraded" : "unhealthy",
                metadata = ok ? "ok" : "failed",
                scheduler = scheduler.IsHealthy ? "ok" : "stalled",
                version = typeof(HealthEndpoints).Assembly.GetName().Version?.ToString(),
                time = DateTimeOffset.UtcNow,
            };
            return Results.Json(body, statusCode: ok ? 200 : 503);
        }).AllowAnonymous();
    }
}

/// <summary>
/// Prometheus text-format performance counters. Readable with Metrics:Token as a bearer token, or from the local
/// machine when no token is configured. Counts only: no names, data or errors.
/// </summary>
public static class MetricsEndpoints
{
    private static readonly DateTimeOffset Started = DateTimeOffset.UtcNow;

    public static void MapMetricsEndpoints(this WebApplication app)
    {
        app.MapGet("/metrics", async (HttpContext http, IConfiguration config, IRunRepository runs, IAgentRepository agents, SchedulerStatus scheduler, CancellationToken ct) =>
        {
            var token = config["Metrics:Token"];
            if (!string.IsNullOrEmpty(token))
            {
                var given = http.Request.Headers.Authorization.ToString();
                var expected = "Bearer " + token;
                if (given.Length != expected.Length || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                        System.Text.Encoding.UTF8.GetBytes(given), System.Text.Encoding.UTF8.GetBytes(expected)))
                    return Results.StatusCode(401);
            }
            else if (http.Connection.RemoteIpAddress is { } ip && !System.Net.IPAddress.IsLoopback(ip))
                return Results.StatusCode(403);

            var since = DateTimeOffset.UtcNow.AddHours(-24);
            var all = (await runs.QueryAsync(new RunQuery { QueuedSince = since.AddDays(-7) }, ct)).Concat(await runs.QueryAsync(RunQuery.Active, ct)).DistinctBy(r => r.Id).ToList();
            var day = all.Where(r => r.EndedAt > since).ToList();
            var ag = await agents.ListAsync(ct);
            var proc = System.Diagnostics.Process.GetCurrentProcess();
            var sb = new System.Text.StringBuilder();
            void M(string name, string help, string type, IEnumerable<(string Labels, double Value)> values)
            {
                sb.Append("# HELP ").Append(name).Append(' ').Append(help).Append('\n').Append("# TYPE ").Append(name).Append(' ').Append(type).Append('\n');
                foreach (var (l, v) in values) sb.Append(name).Append(l).Append(' ').Append(v.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            }
            M("de_runs", "Runs by current status.", "gauge", Enum.GetValues<RunStatus>().Select(s => ($"{{status=\"{s.ToString().ToLowerInvariant()}\"}}", (double)all.Count(r => r.Status == s))));
            M("de_runs_finished_24h", "Runs that finished in the last 24 hours, by status.", "gauge", Enum.GetValues<RunStatus>().Select(s => ($"{{status=\"{s.ToString().ToLowerInvariant()}\"}}", (double)day.Count(r => r.Status == s))));
            M("de_rows_written_24h", "Rows committed by successful runs in the last 24 hours.", "gauge", [("", day.Where(r => r.Status == RunStatus.Succeeded).Sum(r => (double)r.RowsWritten))]);
            M("de_rows_rejected_24h", "Rows rejected or quarantined in the last 24 hours.", "gauge", [("", day.Sum(r => (double)r.RowsRejected))]);
            var durations = day.Where(r => r.Status == RunStatus.Succeeded && r.Duration is not null).Select(r => r.Duration!.Value.TotalSeconds).Order().ToList();
            M("de_run_duration_seconds_p95_24h", "95th percentile duration of successful runs in the last 24 hours.", "gauge", [("", durations.Count == 0 ? 0 : durations[(int)Math.Ceiling(durations.Count * 0.95) - 1])]);
            M("de_queue_oldest_seconds", "Age of the oldest queued run.", "gauge", [("", all.Where(r => r.Status == RunStatus.Queued).Select(r => (DateTimeOffset.UtcNow - r.QueuedAt).TotalSeconds).DefaultIfEmpty(0).Max())]);
            M("de_agents", "Registered runtime agents by state.", "gauge", [("{state=\"online\"}", ag.Count(a => a.IsOnline)), ("{state=\"offline\"}", ag.Count(a => !a.IsOnline && !a.IsRevoked)), ("{state=\"revoked\"}", ag.Count(a => a.IsRevoked))]);
            M("de_scheduler_healthy", "1 when the scheduler ticked in the last two minutes.", "gauge", [("", scheduler.IsHealthy ? 1 : 0)]);
            M("de_scheduler_fired_total", "Schedules fired since start.", "counter", [("", scheduler.FiredTotal)]);
            M("process_working_set_bytes", "Web process working set.", "gauge", [("", proc.WorkingSet64)]);
            M("dotnet_gc_heap_bytes", "Managed heap size.", "gauge", [("", GC.GetTotalMemory(false))]);
            M("process_uptime_seconds", "Seconds since the web app started.", "counter", [("", Math.Round((DateTimeOffset.UtcNow - Started).TotalSeconds))]);
            return Results.Text(sb.ToString(), "text/plain; version=0.0.4");
        }).AllowAnonymous();
    }
}

/// <summary>Administrator download of the platform's state as a zip (metadata, keys, packages, run logs, profiles, Data IQ; uploads optional).</summary>
public static class BackupEndpoints
{
    public static string[] Folders => DataEngineering.Infrastructure.Storage.PlatformBackup.Folders;

    public static void MapBackupEndpoints(this WebApplication app)
    {
        app.MapGet("/admin/backup/download", async (HttpContext http, bool? uploads, AccessGuard guard, AuditWriter audit,
            DataEngineering.Infrastructure.Storage.MetadataOptions options, CancellationToken ct) =>
        {
            AppUser user;
            try { user = await guard.RequireAsync(DataEngineering.Domain.Permission.ManageSettings, ct); }
            catch (AccessDeniedException) { return Results.StatusCode(403); }
            var tmpDir = Path.GetFullPath(Path.Combine(options.DataPath, "tmp"));
            Directory.CreateDirectory(tmpDir);
            var tmp = Path.Combine(tmpDir, $"backup-{Guid.NewGuid():N}.zip");
            var result = await DataEngineering.Infrastructure.Storage.PlatformBackup.CreateAsync(options, tmp, uploads == true, ct);
            var files = result.Files;
            await audit.WriteAsync(user.UserName, "platform.backup", "App_Data", $"{files} files{(result.FromDatabase ? $", {result.Records} metadata records exported from SQL Server" : "")}{(uploads == true ? ", including uploads" : "")}", ct: ct);
            http.Response.RegisterForDispose(new TempFile(tmp));
            return Results.File(tmp, "application/zip", $"dataforge-backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip");
        });
    }

    public static void MapLineageEndpoints(this WebApplication app)
    {
        app.MapGet("/api/warehouse/v1/publications/{id:guid}", async (Guid id, DataEngineering.Application.Modeling.ProfileJobs jobs, CancellationToken ct) =>
        {
            try { return Results.Json(await jobs.PublicationAsync(id, ct)); }
            catch (AccessDeniedException) { return Results.Forbid(); }
            catch (NotFoundException) { return Results.NotFound(); }
        }).RequireAuthorization();
        app.MapGet("/api/warehouse/v1/models/{id:guid}/review", async (Guid id, Guid target, string schema, bool? aggregates,
            DataEngineering.Application.Modeling.ModelAppService models, CancellationToken ct) =>
        {
            try { return Results.Json(await models.ReviewWarehouseAsync(id, target, schema, aggregates ?? false, ct)); }
            catch (AccessDeniedException) { return Results.Forbid(); }
            catch (NotFoundException) { return Results.NotFound(); }
            catch (ValidationException ex) { return Results.BadRequest(ex.Message); }
        }).RequireAuthorization();
        app.MapGet("/api/warehouse/v1/runs/{runId:guid}/manifest", async (Guid runId, DataEngineering.Application.Pipelines.RunAppService runs, CancellationToken ct) =>
        {
            try { return Results.Json(await runs.WarehouseManifestAsync(runId, ct)); }
            catch (AccessDeniedException) { return Results.Forbid(); }
            catch (NotFoundException) { return Results.NotFound(); }
            catch (ValidationException ex) { return Results.BadRequest(ex.Message); }
        }).RequireAuthorization();
        app.MapGet("/admin/lineage/openlineage.jsonl", async (DataEngineering.Application.Governance.LineageExportService lineage, CancellationToken ct) =>
        {
            try { return Results.File(System.Text.Encoding.UTF8.GetBytes(await lineage.ExportAsync(ct)), "application/x-ndjson", $"dataforge-lineage-{DateTime.UtcNow:yyyyMMdd}.jsonl"); }
            catch (AccessDeniedException) { return Results.StatusCode(403); }
        });
    }

    private sealed class TempFile(string path) : IDisposable
    {
        public void Dispose() { try { File.Delete(path); } catch { /* best effort */ } }
    }
}

/// <summary>External triggers: POST /api/trigger/{pipelineId} and GET /api/trigger/{pipelineId}/runs/{runId}, bearer token per pipeline.</summary>
public static class TriggerEndpoints
{
    private static string? Bearer(HttpContext h) =>
        h.Request.Headers.Authorization.ToString() is { } a && a.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? a[7..].Trim() : null;

    public sealed record TriggerBody(string? Reason);

    public static void MapTriggerEndpoints(this WebApplication app)
    {
        // BI catalog: published summary tables for NxtBI or any BI tool (read-only key; locations and freshness, no secrets, no rows).
        app.MapGet("/api/bi/v1/datasets", async (HttpContext http, DataEngineering.Application.Operations.BiCatalogService bi, CancellationToken ct) =>
        {
            var list = await bi.DatasetsAsync(Bearer(http), ct);
            return list is null ? Results.Json(new { error = "invalid or missing BI key" }, statusCode: 401) : Results.Json(new { version = 1, datasets = list });
        }).AllowAnonymous();

        // Model serving: the Production version of a registered model scores JSON rows (key per model name; shadow version logged, never returned).
        app.MapPost("/api/models/v1/{name}/predict", async (string name, HttpContext http, DataEngineering.Intelligence.ModelServingService serving, CancellationToken ct) =>
        {
            if (http.Request.ContentLength is > 4 * 1024 * 1024) return Results.Json(new { error = "request too large" }, statusCode: 413);
            System.Text.Json.JsonElement body;
            try { body = await http.Request.ReadFromJsonAsync<System.Text.Json.JsonElement>(ct); }
            catch (System.Text.Json.JsonException) { return Results.Json(new { error = "the body is not JSON" }, statusCode: 400); }
            try
            {
                var r = await serving.PredictAsync(name, Bearer(http), body, ct);
                return Results.Json(new { model = r.Model, version = r.Version, target = r.Target, task = r.Task, predictions = r.Predictions.Select(p => new { value = p.Value, probabilities = p.Probabilities }), warnings = r.Warnings });
            }
            catch (DataEngineering.Intelligence.ServingException ex) { return Results.Json(new { error = ex.Message }, statusCode: ex.Status); }
        }).AllowAnonymous().DisableAntiforgery();

        app.MapPost("/api/trigger/{pipelineId:guid}", async (Guid pipelineId, HttpContext http, DataEngineering.Application.Operations.TriggerAppService triggers, CancellationToken ct) =>
        {
            string? reason = null;
            if (http.Request.ContentLength is > 0 and < 4096)
                try { reason = (await http.Request.ReadFromJsonAsync<TriggerBody>(ct))?.Reason; } catch { /* body is optional */ }
            var r = await triggers.FireAsync(pipelineId, Bearer(http), reason, ct);
            if (r is null) return Results.Json(new { error = "invalid token" }, statusCode: 401);
            return r.RunId == Guid.Empty
                ? Results.Json(new { status = r.Status, message = r.Message }, statusCode: 409)
                : Results.Json(new { runId = r.RunId, pipeline = r.Pipeline, version = r.Version, status = r.Status, statusUrl = $"/api/trigger/{pipelineId}/runs/{r.RunId}" }, statusCode: 202);
        }).AllowAnonymous().DisableAntiforgery();

        app.MapGet("/api/trigger/{pipelineId:guid}/runs/{runId:guid}", async (Guid pipelineId, Guid runId, HttpContext http, DataEngineering.Application.Operations.TriggerAppService triggers, CancellationToken ct) =>
        {
            var run = await triggers.StatusAsync(pipelineId, runId, Bearer(http), ct);
            return run is null ? Results.Json(new { error = "not found" }, statusCode: 404) : Results.Json(new
            {
                runId = run.Id, status = run.Status.ToString(), version = run.Version, queuedAt = run.QueuedAt, startedAt = run.StartedAt, endedAt = run.EndedAt,
                rowsRead = run.RowsRead, rowsWritten = run.RowsWritten, rowsRejected = run.RowsRejected, currentStep = run.CurrentStep,
                error = run.Status == DataEngineering.Domain.RunStatus.Failed ? run.Error : null, qualityScore = run.QualityScore,
            });
        }).AllowAnonymous();
    }
}
