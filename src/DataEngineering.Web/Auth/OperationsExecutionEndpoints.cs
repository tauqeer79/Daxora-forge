using DataEngineering.Application;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Platform;
using DataEngineering.Domain;
using DataEngineering.Domain.Scheduling;
using DataEngineering.Web.Localization;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record FixInput(string Fix);
    internal sealed record DriftNote(string Note);

    private static void MapExecution(RouteGroupBuilder ops)
    {
        ops.MapGet("/runs/{id:guid}", async (Guid id, RunAppService runs, RunFixService fixes, SensitiveDataService masking,
            DisplayClock clock, HttpContext http, CancellationToken ct) =>
        {
            var d = await runs.GetAsync(id, ct);
            var r = d.Run;
            await clock.InitAsync();
            var explanation = await fixes.ExplainAsync(id, ct);
            var suggestions = r.IsFinished && (r.Status != RunStatus.Succeeded || r.RowsRejected > 0) ? await fixes.SuggestAsync(id, ct) : [];
            var sensitive = await masking.CanSeeAsync(ct);
            http.Response.Headers.CacheControl = "no-store";
            return new { r.Id, r.PipelineId, r.PipelineName, r.Version, r.Trigger, r.RequestedBy, Queued = clock.Format(r.QueuedAt, "yyyy-MM-dd HH:mm:ss"), clock.Zone,
                Status = r.Status.ToString(), r.IsFinished, r.CancelRequested, r.CurrentStep, r.RowsRead, r.RowsWritten, r.RowsRejected,
                r.RowsInserted, r.RowsUpdated, Seconds = r.Duration?.TotalSeconds, r.Error, r.AgentName, r.Attempt, r.MaxAttempts, r.RetryOfRunId,
                StartsAfter = r.NotBefore > DateTimeOffset.UtcNow ? clock.Format(r.NotBefore) : null, r.WatermarkColumn, r.WatermarkFrom, r.WatermarkTo,
                Started = clock.Format(r.StartedAt,"yyyy-MM-dd HH:mm:ss"), Ended = clock.Format(r.EndedAt,"yyyy-MM-dd HH:mm:ss"),
                CanRun = http.User.Can(Permission.RunPipelines), CanEdit = http.User.Can(Permission.ManagePipelines),
                Explanation = new { Tone = explanation.Tone.ToString(), Head = UiText.Sentence(explanation.Head), Points = explanation.Points.Select(x => new { Tone=x.Tone.ToString(), Text=UiText.Sentence(x) }) },
                Fixes = suggestions, r.Reconciliation, r.ReconcilePassed, r.QualityScore,
                Drift = r.Drift.Select(c => new { c.Breaking, Text=c.ToString() }),
                Quality = r.Quality.Select(q => new {q.Name, Kind=q.Kind.ToString(), Severity=q.Severity.ToString(), q.Checked, q.Failed, q.FailedPercent, q.Passed, q.Detail,
                    Samples = !q.Passed ? q.Samples.Select(s => sensitive ? s : SensitiveDataService.MaskValue(s)?.ToString()) : [] }),
                Metrics = r.Metrics is {} m ? new { m.TotalSeconds, m.ExecutionLocation, m.Stages, m.BytesReadEstimate, m.BytesWrittenEstimate, m.AgentPeakMemoryMb,
                    m.AgentProcessors, m.AgentMemoryMb, m.BatchSize, m.Batches, Summary=RunMetricsSummary.Explain(r,m) } : null,
                Log = d.Log.Select(x => new { At=clock.Format(x.At,"HH:mm:ss.fff"), Level=x.Level.ToString(), x.Message })
            };
        });
        ops.MapPost("/runs/{id:guid}/cancel", async (Guid id, RunAppService runs, CancellationToken ct) =>
        {
            await runs.CancelAsync(id,ct);
            return Results.NoContent();
        });
        ops.MapPost("/runs/{id:guid}/retry", async (Guid id, RunAppService runs, CancellationToken ct) => new { (await runs.RetryAsync(id,ct)).Id });
        ops.MapPost("/runs/{id:guid}/fix-preview", async (Guid id, FixInput input, RunAppService runs, RunFixService fixes, PipelineAppService pipelines,
            SensitiveDataService masking, HttpContext http, CancellationToken ct) =>
        {
            await runs.GetAsync(id,ct);
            var design = await fixes.ChangedDesignAsync(id,input.Fix,ct);
            var preview = await pipelines.PreviewOutputAsync(design,10,ct);
            var (safe, masked) = await masking.ApplyAsync(design,preview,ct);
            http.Response.Headers.CacheControl="no-store";
            return new { Columns = safe.Columns.Select(c => c.Name), safe.Rows, Masked = masked };
        });
        ops.MapPost("/runs/{id:guid}/fix", async (Guid id, FixInput input, RunAppService runs, RunFixService fixes, CancellationToken ct) =>
        {
            await runs.GetAsync(id,ct);
            return await fixes.ApplyAsync(id,input.Fix,ct);
        });
        ops.MapGet("/attention", async (AttentionService attention, DisplayClock clock, CancellationToken ct) =>
        {
            await clock.InitAsync();
            return (await attention.ListAsync(ct)).Select(i => AttentionDto(i,clock));
        });
        ops.MapGet("/recommendations", async (RecommendationService recommendations,CancellationToken ct) =>
            await recommendations.ListAsync(ct:ct));
        ops.MapGet("/monitor", async (OverviewService overview, AttentionService attention, DisplayClock clock, CancellationToken ct) =>
        {
            var view = await overview.GetAsync(ct);
            await clock.InitAsync();
            var items = await attention.ListAsync(ct);
            return new { view.Running, view.RunsToday, view.FailedToday, view.Succeeded7d, view.Finished7d, view.RowsWritten7d, view.Pipelines, view.AgentsOnline, view.AgentsRegistered,
                Problems = items.Count(a => a.Level == AttentionLevel.Problem), Waiting = items.Count(a => a.Level == AttentionLevel.Waiting), Total = items.Count,
                Attention = items.OrderBy(i=>i.Level).Take(8).Select(i=>AttentionDto(i,clock)),
                Recent = view.RecentRuns.Select(r=>new {r.Id,r.PipelineName,r.Trigger,r.Version,Queued=clock.Format(r.QueuedAt,"dd MMM HH:mm"),Status=r.Status.ToString()}) };
        });
        ops.MapGet("/monitoring", async (int? days, MonitoringService monitoring, ProjectService projects, DisplayClock clock, CancellationToken ct) =>
        {
            await clock.InitAsync();
            var view=await monitoring.GetAsync(Math.Clamp(days??7,1,30),ct);
            return new { view.QueuedWaitingForAgent, Projects=(await projects.VisibleAsync(ct)).Select(p=>new{p.Id,p.Name}),
                Scheduler = new {view.Scheduler.IsHealthy,view.Scheduler.Standby,view.Scheduler.LastError,LastTick=clock.Format(view.Scheduler.LastTickAt,"HH:mm:ss")},
                Active = view.Active.Select(r=>new {r.Id,r.PipelineName,r.Trigger,r.Version,Status=r.Status.ToString(),r.RowsRead,r.RowsWritten,r.CurrentStep,r.AgentName,
                    Elapsed=(view.At-(r.StartedAt??r.QueuedAt)).TotalSeconds, RetryAt=r.NotBefore>view.At?clock.Format(r.NotBefore,"HH:mm:ss"):null}),
                Agents = view.Agents.Select(a=>new {a.Agent.Id,a.Agent.Name,a.Agent.Host,a.Agent.Version,a.Agent.IsOnline,LastSeen=clock.Format(a.Agent.LastSeenAt),Current=a.CurrentRun?.PipelineName}),
                Upcoming = view.Upcoming.Select(s=>new {s.Id,s.PipelineName,Description=Cron.Describe(s.Cron),Next=clock.Format(s.NextRunAt,"ddd HH:mm")}),
                Health = view.Health.Select(h=>new {h.Pipeline.Id,h.Pipeline.Name,h.Pipeline.ProjectId,h.Pipeline.DeployedVersion,h.Runs,h.Succeeded,h.Failed,h.SuccessRate,
                    Average=h.AverageDuration?.TotalSeconds,Longest=h.LongestDuration?.TotalSeconds,LastStatus=h.LastRun?.Status.ToString(), LastId=h.LastRun?.Id,
                    LastQueued=h.LastRun?.QueuedAt, Last=clock.Format(h.LastRun?.QueuedAt), Next=clock.Format(h.NextScheduled), Scheduled=h.NextScheduled!=null}),
                Failures = view.RecentFailures.Select(r=>new {r.Id,r.PipelineName,r.Version,r.Trigger,r.Attempt,r.MaxAttempts,At=clock.Format(r.EndedAt??r.QueuedAt,"dd MMM HH:mm"),
                    Error=r.Error.Length>160?r.Error[..160]+"…":r.Error})
            };
        });
        ops.MapGet("/drift",async (bool? reviewed, DriftAppService drift, DisplayClock clock,HttpContext http,CancellationToken ct) =>
        {
            await clock.InitAsync();
            return new { CanAck=http.User.Can(Permission.ManagePipelines),CanCheck=http.User.Can(Permission.RunPipelines),
                Items=(await drift.ListAsync(reviewed??false,ct)).Select(e=>new {e.Id,e.PipelineId,e.PipelineName,e.Version,e.RunId,e.ConnectionName,e.ObjectPath,
                    e.StoppedRun,e.Acknowledged,e.AcknowledgedBy,AcknowledgedAt=clock.Format(e.AcknowledgedAt),e.Note,e.DetectedBy,e.Occurrences,Last=clock.Format(e.LastSeenAt),e.LastSeenAt,
                    Changes=e.Changes.Select(c=>new {Kind=c.Kind.ToString(),c.Column,c.Expected,c.Actual,c.Mapped,c.Key,c.Breaking})})};
        });
        ops.MapPost("/drift/check",async (DriftAppService drift,CancellationToken ct)=>
            (await drift.CheckAllAsync(ct)).Select(c=>new {c.Pipeline.Id,c.Pipeline.Name,c.Error,c.WouldStop,Changes=c.Changes.Select(x=>x.ToString())}));
        ops.MapPost("/drift/{id:guid}/acknowledge",async (Guid id,DriftNote input,DriftAppService drift,CancellationToken ct)=>
        {
            await drift.AcknowledgeAsync(id,input.Note,ct);
            return Results.NoContent();
        });
    }

    private static object AttentionDto(AttentionItem item,DisplayClock clock) => new { Level=item.Level.ToString(),item.Area,item.Title,item.Link,item.Action,
        Detail=item.DetailFormat is {} format?UiText.Sentence(format,item.DetailArgs):item.Detail,At=clock.Format(item.At) };
}
