using DataEngineering.Application;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;
using DataEngineering.Domain.Scheduling;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record EnabledInput(bool Enabled);
    internal sealed record BackfillInput(Guid PipelineId, DateOnly From, DateOnly To, string Grain, int Parallel);

    public static void MapOperationsScreens(this RouteGroupBuilder api)
    {
        var ops = api.MapGroup("/operations");
        MapGovernance(ops);
        MapExecution(ops);
        MapAdministration(ops);
        MapPipelineOperations(ops);
        MapEnvironment(ops);
        MapProducts(ops);
        MapPipelineContracts(ops);
        MapAggregateScreens(ops);
        MapRuntimeScreens(ops);
        MapCopilotScreens(ops);
        ops.MapGet("/runs", async (Guid? pipeline, RunStatus? status, string? search, int? offset, int? limit, RunAppService runs, DisplayClock clock, CancellationToken ct) =>
        {
            await clock.InitAsync();
            var page = await runs.HistoryPageAsync(pipeline, status, search, offset ?? 0, limit ?? 100, ct);
            return new { Zone = clock.Zone, Statuses = Enum.GetNames<RunStatus>(), page.Total,
                Items = page.Items.Select(r => new {
                    r.Id, r.PipelineId, r.PipelineName, r.Trigger, r.Version, r.RequestedBy, r.AgentName,
                    r.QueuedAt, QueuedDisplay = clock.Format(r.QueuedAt, "MM-dd HH:mm:ss"), Status = r.Status.ToString(),
                    r.IsFinished, r.Attempt, r.MaxAttempts, r.CancelRequested, r.CurrentStep,
                    Error = r.Error.Length > 90 ? r.Error[..90] + "…" : r.Error,
                    r.RowsRead, r.RowsWritten, r.RowsRejected, Seconds = r.Duration?.TotalSeconds
                })
            };
        });
        ops.MapGet("/schedules", async (ScheduleAppService schedules, PipelineAppService pipelines, DisplayClock clock, HttpContext http, CancellationToken ct) =>
        {
            await clock.InitAsync();
            return new {
                Zone = clock.Zone, Zones = TimeZoneInfo.GetSystemTimeZones().Select(z => z.Id).Order(),
                CanManage = http.User.Can(Permission.ManageSchedules),
                Pipelines = (await pipelines.ListAsync(ct)).Select(p => new { p.Pipeline.Id, p.Pipeline.Name, p.Pipeline.DeployedVersion }),
                Items = (await schedules.ListAsync(ct)).Select(v => new {
                    v.Schedule.Id, v.Schedule.PipelineId, v.Schedule.PipelineName, v.Schedule.Cron, v.Schedule.TimeZone,
                    v.Schedule.Note, v.Schedule.Enabled, v.Schedule.LastOutcome, v.Schedule.LastRunId, v.DeployedVersion,
                    v.Description, v.Problem, LastDue = clock.Format(v.Schedule.LastFiredAt), Next = clock.Format(v.Schedule.NextRunAt)
                })
            };
        });
        ops.MapGet("/schedules/preview", async (string cron, string zone, AccessGuard guard, CancellationToken ct) =>
        {
            await guard.RequireAsync(Permission.ManageSchedules, ct);
            var times = ScheduleAppService.Preview(cron, zone);
            var timezone = ScheduleAppService.Zone(zone);
            return new { Description = Cron.Describe(cron), Times = times.Select(t => TimeZoneInfo.ConvertTime(t, timezone).ToString("ddd dd MMM HH:mm")) };
        });
        ops.MapPost("/schedules", async (ScheduleInput input, ScheduleAppService schedules, CancellationToken ct) =>
            Results.Ok(new { (await schedules.SaveAsync(input, ct)).Id }));
        ops.MapPost("/schedules/{id:guid}/enabled", async (Guid id, EnabledInput input, ScheduleAppService schedules, CancellationToken ct) =>
        {
            await schedules.SetEnabledAsync(id, input.Enabled, ct);
            return Results.NoContent();
        });
        ops.MapDelete("/schedules/{id:guid}", async (Guid id, ScheduleAppService schedules, CancellationToken ct) =>
        {
            await schedules.DeleteAsync(id, ct);
            return Results.NoContent();
        });

        ops.MapGet("/backfills", async (BackfillAppService backfills, PipelineAppService pipelines, DisplayClock clock, HttpContext http, CancellationToken ct) =>
        {
            await clock.InitAsync();
            return new { CanRun = http.User.Can(Permission.RunPipelines),
                MaximumParallel = BackfillAppService.MaxParallelLimit, Grains = Enum.GetNames<PartitionGrain>(),
                Pipelines = (await pipelines.ListAsync(ct)).Where(x => !x.Pipeline.IsDisabled).Select(x => new { x.Pipeline.Id, x.Pipeline.Name, x.Pipeline.PartitionColumn }),
                Items = (await backfills.ListAsync(ct:ct)).Select(v => BackfillSummary(v, clock)) };
        });
        ops.MapGet("/backfills/{id:guid}", async (Guid id, BackfillAppService backfills, DisplayClock clock, HttpContext http, CancellationToken ct) =>
        {
            await clock.InitAsync();
            var view = await backfills.GetAsync(id, ct);
            return new { Item = BackfillSummary(view, clock), CanRun = http.User.Can(Permission.RunPipelines),
                Partitions = view.Partitions.Select(p => new { p.Label, p.Attempts,
                    Run = p.Run is {} r ? new { r.Id, r.RowsWritten, r.CurrentStep, Status = r.Status.ToString(), r.Error } : null }) };
        });
        ops.MapPost("/backfills", async (BackfillInput input, BackfillAppService backfills, CancellationToken ct) =>
        {
            if (!Enum.TryParse<PartitionGrain>(input.Grain, true, out var grain) || !Enum.IsDefined(grain))
                return Results.BadRequest("Choose a supported partition grain.");
            var entry = await backfills.StartAsync(input.PipelineId, input.From.ToDateTime(TimeOnly.MinValue),
                input.To.ToDateTime(TimeOnly.MinValue), grain, input.Parallel, ct);
            return Results.Ok(new { entry.Id });
        });
        ops.MapPost("/backfills/{id:guid}/cancel", async (Guid id, BackfillAppService backfills, CancellationToken ct) =>
        {
            await backfills.CancelAsync(id, ct);
            return Results.NoContent();
        });
        ops.MapPost("/backfills/{id:guid}/retry", async (Guid id, BackfillAppService backfills, CancellationToken ct) =>
            Results.Ok(new { Count = await backfills.RetryFailedAsync(id, ct) }));
        ops.MapGet("/audit", async (string? text, bool? failuresOnly, DateOnly? from, DateOnly? to, int? skip, bool? export,
            AuditAppService audit, DisplayClock clock, CancellationToken ct) =>
        {
            await clock.InitAsync();
            var until = to is null || to.Value == DateOnly.MaxValue ? null : (DateTimeOffset?)clock.StartOfDay(to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue)).AddTicks(-1);
            var page = await audit.QueryAsync(new AuditQuery(text, failuresOnly ?? false,
                from is null ? null : clock.StartOfDay(from.Value.ToDateTime(TimeOnly.MinValue)), until,
                export == true ? 0 : Math.Max(0,skip ?? 0), export == true ? 500 : 100), ct);
            return new { clock.Zone, page.Total, Items = page.Items.Select(e => new {
                e.At, DisplayAt = clock.Format(e.At,"yyyy-MM-dd HH:mm:ss"), e.Actor, e.Action, e.Target, e.Details, e.Success, e.CorrelationId }) };
        }).RequireAuthorization(policy => policy.RequireRole("Administrator"));
    }

    private static object BackfillSummary(BackfillView view, DisplayClock clock)
    {
        var b = view.Backfill;
        return new { b.Id, b.PipelineId, b.PipelineName, b.PartitionColumn, b.Version, b.CreatedBy,
            CreatedAt = clock.Format(b.CreatedAt), From = b.From.ToString("yyyy-MM-dd"), To = b.To.ToString("yyyy-MM-dd"),
            b.MaxParallel, Grain = b.Grain.ToString(), Status = b.Status.ToString(), Count = view.Partitions.Count,
            view.Done, view.Running, view.Failed, view.RowsWritten };
    }
}





