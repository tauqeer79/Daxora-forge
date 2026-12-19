using DataEngineering.Application;
using DataEngineering.Application.Modeling;
using DataEngineering.Application.Operations;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static class WarehouseProgressEndpoints
{
    internal static void MapWarehouseProgress(this RouteGroupBuilder api)
    {
        api.MapGet("/jobs/{id:guid}/execution", async (Guid id, AccessGuard guard, IProfileJobStore jobs,
            ScenarioAppService scenarios, IRunRepository runs, CancellationToken ct) =>
        {
            var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
            var job = await jobs.GetAsync(id, ct);
            if (job?.OwnerId != user.Id) return Results.NotFound();
            if (job.ScenarioId is not {} scenarioId) return Results.Ok(Array.Empty<object>());
            var scenario = await scenarios.GetAsync(scenarioId, ct);
            if (scenario is null) return Results.NotFound();
            var current = scenario.Current?.Id == job.Id;
            var execution = current ? scenario.Current : scenario.History.FirstOrDefault(e => e.Id == job.Id);
            var steps = execution?.Steps.GroupBy(s => s.Index).ToDictionary(g => g.Key, g => g.Last());
            var active = new Dictionary<Guid, RunRecord>();
            if (current)
            {
                foreach (var runId in scenario.ActiveRunIds)
                    if (await runs.GetAsync(runId, ct) is {} run) active[run.PipelineId] = run;
            }
            var items = new List<object>(scenario.Steps.Count);
            for (var i = 0; i < scenario.Steps.Count; i++)
            {
                var step = scenario.Steps[i];
                var result = steps?.GetValueOrDefault(i + 1);
                var run = result?.RunId is {} runId ? await runs.GetAsync(runId, ct) : active.GetValueOrDefault(step.PipelineId);
                items.Add(new { step.PipelineName, step.PipelineId, runId = run?.Id, status = run?.Status.ToString() ?? result?.Outcome ?? "Pending",
                    currentStep = run?.CurrentStep, rowsRead = run?.RowsRead, rowsWritten = run?.RowsWritten, rowsRejected = run?.RowsRejected, quarantinedRows = run?.Metrics?.QuarantinedRows, startedAt = run?.StartedAt, endedAt = run?.EndedAt, error = run?.Error });
            }
            return Results.Ok(items);
        });
    }
}
