using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

/// <summary>
/// Something that would make a pipeline or model faster, safer or more trustworthy, with the measurement it rests on.
/// Unlike "Needs attention", nothing here is broken; each item links to where the change is reviewed and made.
/// </summary>
public sealed record Recommendation(string Area, string Title, string Evidence, string Link, string Action, Guid? ProjectId = null);

/// <summary>Adds recommendations from modules outside Application (for example Data IQ models).</summary>
public interface IRecommendationSource
{
    Task<IReadOnlyList<Recommendation>> RecommendationsAsync(CancellationToken ct);
}

/// <summary>
/// The recommendations panel: performance advice from the pipeline advisor (from the last measured run; advice that
/// needs the source's query plan is shown on the pipeline itself), quality gaps on outputs with an active data contract,
/// warnings that recur on every recent run, and what other modules add. Nothing is applied from here.
/// </summary>
public sealed class RecommendationService(IPipelineRepository pipelines, IRunRepository runs, IDataContractRepository contracts, IConnectionRepository connections,
    AccessGuard guard, Platform.ProjectService projects, IEnumerable<IRecommendationSource> sources)
{
    public const int RecurringRuns = 5;

    public async Task<IReadOnlyList<Recommendation>> ListAsync(Guid? projectId = null, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        var list = new List<Recommendation>();
        var active = (await contracts.ListAsync(ct)).Where(c => c.Status == ContractStatus.Active).Select(c => c.PipelineId).ToHashSet();
        var keys = (await connections.ListAsync(ct)).ToDictionary(c => c.Id, c => c.ConnectorKey);
        foreach (var p in (await pipelines.ListAsync(ct)).Where(p => !p.IsDisabled && scope.Sees(p.ProjectId) && (projectId is null || p.ProjectId == projectId)).OrderBy(p => p.Name))
        {
            var recent = (await runs.QueryAsync(new RunQuery { PipelineId = p.Id, Statuses = [RunStatus.Succeeded], Take = RecurringRuns }, ct)).OrderByDescending(r => r.EndedAt).ToList();
            var link = $"/pipelines/{p.Id}";
            foreach (var a in PipelineAdvisor.Advise(p, recent.FirstOrDefault(r => r.Metrics is not null), null, keys.GetValueOrDefault(p.Source.ConnectionId)))
                list.Add(new("Performance", $"{p.Name}: {a.Title}", $"{a.Evidence} {a.Impact}".Trim(), link + "#advisor", "Review", p.ProjectId));

            if (active.Contains(p.Id) && !p.QualityRules.Any(r => r.Enabled))
                list.Add(new("Quality", $"{p.Name}: add quality checks",
                    "Its output has an active data contract, so consumers rely on it, but no quality rule checks the rows before they are loaded.", link + "#quality", "Add a check", p.ProjectId));

            if (recent.Count >= RecurringRuns)
                foreach (var rule in recent[0].Quality.Where(q => !q.Passed).Select(q => q.Name).Distinct())
                    if (recent.All(r => r.Quality.Any(q => q.Name == rule && !q.Passed)))
                    {
                        var failed = recent.Sum(r => r.Quality.First(q => q.Name == rule).Failed);
                        list.Add(new("Quality", $"{p.Name}: '{rule}' fails on every run",
                            $"It did not pass in each of the last {RecurringRuns} successful runs ({failed:N0} rows in total). Fix the data upstream, or change the rule if it no longer fits.", link + "#quality", "Review", p.ProjectId));
                    }
        }
        foreach (var s in sources)
            list.AddRange((await s.RecommendationsAsync(ct)).Where(r => r.ProjectId is null ? projectId is null : scope.Sees(r.ProjectId) && (projectId is null || r.ProjectId == projectId)));
        return list;
    }
}
