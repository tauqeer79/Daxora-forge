using DataEngineering.Application.Governance;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record PersonInput(string Value);
    internal sealed record SlotInput(Guid ConnectionId, string Name);

    private static void MapGovernance(RouteGroupBuilder ops)
    {
        ops.MapGet("/notifications", async (NotificationAppService service, SettingsAppService settings, DisplayClock clock, HttpContext http, CancellationToken ct) =>
        {
            await clock.InitAsync();
            var policy = await settings.GetAlertPolicyAsync(ct);
            return new {
                clock.Zone, IsAdministrator = http.User.Role() == AppRole.Administrator, Kinds = Enum.GetNames<NotificationKind>(),
                Policy = new { policy.IsConfigured, policy.Recipients, policy.NotifyOnFailure, policy.NotifyOnSuccess, policy.NotifyAfterRetries, policy.NotifyOnRuntimeOffline },
                Items = (await service.ListAsync(ct:ct)).Select(n => new {
                    At = clock.Format(n.At), Kind = n.Kind.ToString(), n.Subject, n.RunId, n.Recipients, n.Sent, n.Error })
            };
        });
        ops.MapGet("/freshness", async (FreshnessService freshness, HttpContext http, DisplayClock clock, CancellationToken ct) =>
        {
            await clock.InitAsync();
            return new { CanRun = http.User.Can(Permission.RunPipelines), Items = (await freshness.BoardAsync(ct)).Select(r => new {
                r.PipelineId, r.Pipeline, r.Destination, Target = r.TargetHours is {} hours ? FreshnessService.Hours(hours) : null,
                r.LastSuccessAt, LastSuccess = clock.Format(r.LastSuccessAt), r.LastSuccessRunId, r.LastRowsWritten,
                Ago = r.Age is {} age ? FreshnessService.Ago(age) : null, r.LastReconcilePassed, LastStatus = r.LastStatus?.ToString(),
                r.LastRunId, State = r.State.ToString(), r.Note
            }) };
        });
        ops.MapPost("/pipelines/{id:guid}/run", async (Guid id, RunAppService runs, CancellationToken ct) =>
        {
            var outcome = await runs.RunNowAsync(id, ct);
            return new { outcome.Run.Id, outcome.Warning };
        });

        var admin = ops.MapGroup("/admin").RequireAuthorization(p => p.RequireRole("Administrator"));
        admin.MapGet("/change-streams", async (ChangeStreamService service, DisplayClock clock, CancellationToken ct) =>
            await StreamsDto(await service.LastAsync(ct), clock));
        admin.MapPost("/change-streams/check", async (ChangeStreamService service, CancellationToken ct) =>
        {
            await service.CheckAsync(ct);
            return Results.NoContent();
        });
        admin.MapPost("/change-streams/drop", async (SlotInput input, ChangeStreamService service, CancellationToken ct) =>
        {
            await service.DropAsync(input.ConnectionId, input.Name, ct);
            return Results.NoContent();
        });
        admin.MapGet("/backup", (StorageInfo storage) =>
        {
            var dir = new DirectoryInfo(Path.Combine(storage.DataPath, "backups"));
            return new { storage.Provider, Directory = dir.FullName,
                Items = dir.Exists ? dir.EnumerateFiles("*.zip").OrderByDescending(f => f.CreationTimeUtc).Take(20)
                    .Select(f => new { f.Name, f.Length, Written = f.CreationTimeUtc.ToString("yyyy-MM-dd HH:mm") }).ToList() : [] };
        });
        admin.MapGet("/compliance", async (ComplianceService service, CancellationToken ct) =>
            new { ComplianceService.MaxTables, ComplianceService.RowsPerTable, Items = await service.MapAsync(ct) });
        admin.MapGet("/compliance/export", async (ComplianceService service, CancellationToken ct) =>
            Results.File(System.Text.Encoding.UTF8.GetBytes(ComplianceService.ToCsv(await service.MapAsync(ct))), "text/csv", $"personal-data-map-{DateTime.UtcNow:yyyy-MM-dd}.csv"));
        admin.MapPost("/compliance/search", async (PersonInput input, ComplianceService service, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return await service.FindPersonAsync(input.Value, ct);
        });
        admin.MapGet("/validation", async (int? days, ValidationService service, DisplayClock clock, CancellationToken ct) =>
        {
            await clock.InitAsync();
            var r = await service.ReportAsync(days ?? 30, ct);
            return new { r.Days, r.Runs, r.Succeeded, r.Failed, r.Cancelled, r.Recovery, r.Reconciliation,
                Connectors = r.Connectors.Select(c => new { c.Key, c.Name, c.Category, c.Connections, c.ConnectionsTestedOk, c.ConnectionsFailingTest,
                    c.ConnectionsNeverTested, c.RunsAsSource, c.RunsAsTarget, c.Succeeded, c.Failed, c.SuccessRate, c.RowsWritten,
                    c.MedianRowsPerSecond, LastSuccess = clock.Format(c.LastSuccess, "dd MMM HH:mm"), c.Proven }),
                Agents = r.Agents.Select(a => new {a.Id, a.Name, a.Version, a.Host, LastSeen = clock.Format(a.LastSeen, "dd MMM HH:mm"), a.Online, a.Revoked, a.Runs, a.Failed, a.Lost}),
                Unverified = r.Unverified.Select(u => new {u.Connector, Reason = u.Reason.ToString(), u.What, At = clock.Format(u.At, "dd MMM HH:mm")})
            };
        });
    }
    private static async Task<object> StreamsDto(ChangeStreamCheck? check, DisplayClock clock)
    {
        await clock.InitAsync();
        return new { Checked = check != null, At = clock.Format(check?.At, "dd MMM HH:mm"), Errors = check?.Errors,
            Items = check?.Streams.Select(s => new { s.Name, s.ConnectionId, s.Connection, s.PipelineId, s.Pipeline,
                s.Orphan, s.Active, s.Lagging, s.Status, Size = ChangeStreamService.Size(s.RetainedBytes) }) };
    }
}
