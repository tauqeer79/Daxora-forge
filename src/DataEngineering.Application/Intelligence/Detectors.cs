using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Application.Intelligence;

/// <summary>Everything recorded about one pipeline that the detectors read. Gathered once per investigation.</summary>
public sealed record PipelineFacts(
    PipelineDefinition Pipeline,
    string? SourceKey,
    IReadOnlyList<RunRecord> Finished,
    IReadOnlyList<RunLogEntry> LatestFailedLog,
    IReadOnlyList<SchemaDriftEvent> OpenDrift,
    FreshnessRow? Freshness,
    IReadOnlyList<string> DownstreamPipelines,
    bool HasActiveContract,
    ObjectProfile? SourceProfile,
    DateTimeOffset Now);

/// <summary>Project-wide facts: its connections, the models built over its sources, and how long its runs waited for an agent.</summary>
public sealed record ProjectFacts(
    Guid ProjectId,
    IReadOnlyList<Connection> Connections,
    IReadOnlyList<PipelineDefinition> Pipelines,
    IReadOnlyList<ObjectProfile> Profiles,
    IReadOnlyList<DataModel> Models,
    IReadOnlyList<RunRecord> RecentRuns,
    DateTimeOffset Now);

/// <summary>
/// Turns recorded facts into findings. Every finding is a template filled with measured values: nothing is estimated
/// without saying so, and nothing is reported without the evidence it rests on. Pure functions, so each rule is tested on its own.
/// </summary>
public static class Detectors
{
    public const int FailureWindow = 10;
    public const double SlowWaitMinutes = 5;
    public const double FailureCostMinutes = 10;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string N(long v) => v.ToString("N0", Inv);
    private static string When(DateTimeOffset? t) => t is null ? "—" : t.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", Inv);
    private static string Clip(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    public static IReadOnlyList<Finding> ForPipeline(PipelineFacts f)
    {
        var list = new List<Finding>();
        var p = f.Pipeline;
        var link = $"/pipelines/{p.Id}";
        var finished = f.Finished.Where(r => r.EndedAt is not null).OrderByDescending(r => r.EndedAt).ToList();
        var impact = ImpactOf(f);

        Finding New(FindingKind kind, string detail, FindingCategory cat, FindingCertainty cert, FindingSeverity sev) => new()
        {
            ProjectId = p.ProjectId ?? Guid.Empty, PipelineId = p.Id, PipelineName = p.Name, Kind = kind, Category = cat, Certainty = cert, Severity = sev,
            Signature = $"{kind}:{p.Id:N}{(detail.Length > 0 ? ":" + Short(detail) : "")}".ToLowerInvariant(), Link = link, FirstSeenAt = f.Now, LastSeenAt = f.Now,
        };

        // ---- Repeated failures: the latest runs failed, one after another, or often in the recent window.
        var decided = finished.Where(r => r.Status is RunStatus.Succeeded or RunStatus.Failed).ToList();
        var streak = decided.TakeWhile(r => r.Status == RunStatus.Failed).Count();
        var window = decided.Take(FailureWindow).ToList();
        var failedInWindow = window.Count(r => r.Status == RunStatus.Failed);
        if (streak >= 2 || (streak >= 1 && failedInWindow >= 3))
        {
            var latest = decided[0];
            var lastOk = decided.FirstOrDefault(r => r.Status == RunStatus.Succeeded);
            var x = New(FindingKind.RepeatedFailure, "", FindingCategory.Problem, FindingCertainty.Confirmed,
                streak >= 3 || f.Freshness?.State == FreshnessState.Stale || f.DownstreamPipelines.Count > 0 ? FindingSeverity.High : FindingSeverity.Medium);
            x.Title = new("{0} keeps failing", p.Name);
            x.Discovery = streak >= 2
                ? new("The last {0} runs failed in a row. The latest failed at step '{1}'.", streak, Blank(latest.FailedStep, latest.CurrentStep))
                : new("{0} of the last {1} finished runs failed, including the latest.", failedInWindow, window.Count);
            foreach (var r in decided.Where(r => r.Status == RunStatus.Failed).Take(3))
                x.Evidence.Add(new() { Label = new("Run failed"), Value = Clip(r.Error, 200), Link = $"/runs/{r.Id}", At = r.EndedAt });
            x.Evidence.Add(new() { Label = new("Failed runs in a row"), Value = N(streak) });
            x.Evidence.Add(new() { Label = new("Failed among the last {0} finished runs", window.Count), Value = N(failedInWindow) });
            x.Evidence.Add(new() { Label = new("Last successful run"), Value = lastOk is null ? "never" : When(lastOk.EndedAt), Link = lastOk is null ? "" : $"/runs/{lastOk.Id}", At = lastOk?.EndedAt });
            x.Impact.AddRange(impact);
            var fix = RunFixService.Suggest(latest, p, f.LatestFailedLog).FirstOrDefault(fx => fx.CanApply);
            if (fix is not null)
            {
                x.Recommendation = new("Apply the suggested fix: {0}. {1}", fix.Title, fix.Change);
                x.Action = new() { Kind = ImprovementActionKind.RunFix, PipelineId = p.Id, Ref = fix.Id, RunId = latest.Id, Change = new("{0}", fix.Change) };
            }
            else x.Recommendation = new("Open the latest failed run: its error and log show where it stopped and what to change.");
            x.ExpectedOutcome = new("The next run completes without this error. Checked after the first run of the changed version.");
            x.Link = $"/runs/{latest.Id}";
            Confirmed(x, "Taken from the recorded runs.");
            list.Add(x);
        }

        // ---- Schema drift that nobody has acknowledged yet.
        foreach (var d in f.OpenDrift)
        {
            var x = New(FindingKind.SchemaDrift, d.Signature, FindingCategory.Problem, FindingCertainty.Confirmed, d.StoppedRun ? FindingSeverity.High : FindingSeverity.Medium);
            x.Title = new("The source of {0} changed", p.Name);
            x.Discovery = d.StoppedRun
                ? new("{0} change(s) in {1} stopped a run. They were first seen at {2} and seen {3} time(s).", d.Changes.Count, d.ObjectPath, When(d.DetectedAt), d.Occurrences)
                : new("{0} change(s) in {1}, first seen at {2} and seen {3} time(s).", d.Changes.Count, d.ObjectPath, When(d.DetectedAt), d.Occurrences);
            foreach (var c in d.Changes.Take(8))
                x.Evidence.Add(new() { Label = new("{0}: {1}", c.Column, c.Kind.ToString()), Value = Blank($"{c.Expected} → {c.Actual}".Trim(' ', '→'), c.Kind.ToString()), Link = d.RunId is { } rid ? $"/runs/{rid}" : "/schema-drift", At = d.LastSeenAt });
            x.Impact.AddRange(impact);
            var run = d.RunId is { } id ? finished.FirstOrDefault(r => r.Id == id) : null;
            var rename = run is null ? null : RunFixService.Suggest(run, p, []).FirstOrDefault(fx => fx.CanApply && fx.Id.StartsWith("rename:", StringComparison.Ordinal));
            if (rename is not null)
            {
                x.Recommendation = new("Apply the suggested fix: {0}. {1}", rename.Title, rename.Change);
                x.Action = new() { Kind = ImprovementActionKind.RunFix, PipelineId = p.Id, Ref = rename.Id, RunId = run!.Id, Change = new("{0}", rename.Change) };
                x.ExpectedOutcome = new("The next run reads the renamed column into the same destination column. Checked after the first run of the changed version.");
            }
            else
            {
                x.Recommendation = new("Review the change on the schema drift page: update the mapping if the pipeline should follow it, then acknowledge it.");
                x.ExpectedOutcome = new("Once the mapping matches the source, runs stop reporting this change.");
            }
            x.Link = "/schema-drift";
            Confirmed(x, "Recorded by the runs that read the source.");
            list.Add(x);
        }

        // ---- A freshness target that is missed now.
        if (f.Freshness is { State: FreshnessState.Stale, TargetHours: { } hours } fr)
        {
            var x = New(FindingKind.Stale, "", FindingCategory.Problem, FindingCertainty.Confirmed, FindingSeverity.High);
            x.Title = new("{0} is out of date", fr.Destination);
            x.Discovery = fr.LastSuccessAt is null
                ? new("The destination must be loaded at least every {0} hour(s), and it has never been loaded successfully.", hours)
                : new("The destination must be loaded at least every {0} hour(s). The last successful load was {1} hour(s) ago.", hours, (long)Math.Floor((f.Now - fr.LastSuccessAt.Value).TotalHours));
            x.Evidence.Add(new() { Label = new("Freshness target (hours)"), Value = N(hours) });
            x.Evidence.Add(new() { Label = new("Last successful load"), Value = When(fr.LastSuccessAt), Link = fr.LastSuccessRunId is { } s ? $"/runs/{s}" : "", At = fr.LastSuccessAt });
            if (fr.LastRunId is { } lr) x.Evidence.Add(new() { Label = new("Latest run"), Value = fr.LastStatus?.ToString() ?? "", Link = $"/runs/{lr}", At = fr.LastRunAt });
            x.Impact.AddRange(impact);
            x.Recommendation = list.Any(y => y.Kind == FindingKind.RepeatedFailure)
                ? new("Fix the failing runs (see the finding about them); the destination becomes current with the next successful run.")
                : new("Check the pipeline's schedule and its latest run; then run it once to bring the destination up to date.");
            x.ExpectedOutcome = new("The destination is current again after the next successful run.");
            Confirmed(x, "The freshness target and the last successful load are recorded.");
            list.Add(x);
        }

        // ---- Deviations from the pipeline's own history (possible anomalies).
        foreach (var t in HealthTrends.Of(finished))
        {
            var (kind, cat, sev) = t.Kind switch
            {
                "duration" => (FindingKind.SlowerRuns, FindingCategory.Problem, FindingSeverity.Low),
                "write-time" => (FindingKind.SlowerWrites, FindingCategory.Problem, FindingSeverity.Low),
                "volume" => (FindingKind.UnusualVolume, FindingCategory.Information, FindingSeverity.Medium),
                "rejects" => (FindingKind.MoreRejects, FindingCategory.Problem, FindingSeverity.Medium),
                "retries" => (FindingKind.FrequentRetries, FindingCategory.Problem, FindingSeverity.Medium),
                _ => (FindingKind.SlowerRuns, FindingCategory.Information, FindingSeverity.Low),
            };
            if (t.Kind == "memory") continue;   // an agent capacity fact, reported by the agent pages
            var x = New(kind, t.Kind, cat, FindingCertainty.Possible, sev);
            x.Title = new(t.Title + ": {0}", p.Name);
            x.Discovery = new(t.Format ?? t.Detail, (t.Args ?? []).ToArray());
            x.Evidence.Add(new() { Label = new("Latest run"), Value = When(finished.FirstOrDefault(r => r.Id == t.LatestRunId)?.EndedAt), Link = $"/runs/{t.LatestRunId}" });
            var ok = finished.Count(r => r.Status == RunStatus.Succeeded);
            x.Evidence.Add(new() { Label = new("Successful runs compared"), Value = N(ok) });
            x.Impact.AddRange(impact);
            x.Recommendation = kind switch
            {
                FindingKind.UnusualVolume => new("Check whether the source really changed this much (a new feed, a purge, a filter). If it is expected, acknowledge this."),
                FindingKind.MoreRejects => new("Open the latest run's rejected rows to see which columns and reasons grew."),
                FindingKind.FrequentRetries => new("Open the failed attempts: a recurring cause (time-outs, locks, a busy source) is worth fixing at the source or by scheduling."),
                FindingKind.SlowerWrites => new("Check the destination: indexes, locks or other loads at the same time often slow writes down."),
                _ => new("Compare the slower runs with the earlier ones (rows read, stages) to see what grew."),
            };
            x.ExpectedOutcome = new("No change is proposed automatically, because a deviation can be normal. Acknowledge it if it is expected.");
            x.Link = $"/runs/{t.LatestRunId}";
            x.Confidence = ok >= 10 ? FindingConfidence.Medium : FindingConfidence.Low;
            x.ConfidenceReason = new("Compared with this pipeline's own {0} earlier successful runs; it may be a normal change.", Math.Max(0, ok - 1));
            list.Add(x);
        }

        // ---- Quality: a drop in the latest score, and rules that fail on every recent run.
        var scored = finished.Where(r => r.Status == RunStatus.Succeeded && r.QualityScore is not null).ToList();
        if (scored.Count >= 4)
        {
            var now = scored[0].QualityScore!.Value;
            var usual = Median(scored.Skip(1).Take(10).Select(r => r.QualityScore!.Value));
            if (usual - now >= 10)
            {
                var x = New(FindingKind.QualityDrop, "", FindingCategory.Problem, FindingCertainty.Confirmed, FindingSeverity.Medium);
                x.Title = new("Data quality dropped in {0}", p.Name);
                x.Discovery = new("The latest run scored {0} on its quality rules, against a median of {1} over the {2} runs before.", now.ToString("0.#", Inv), usual.ToString("0.#", Inv), Math.Min(10, scored.Count - 1));
                x.Evidence.Add(new() { Label = new("Latest quality score"), Value = now.ToString("0.#", Inv), Link = $"/runs/{scored[0].Id}", At = scored[0].EndedAt });
                x.Evidence.Add(new() { Label = new("Usual quality score (median)"), Value = usual.ToString("0.#", Inv) });
                foreach (var q in scored[0].Quality.Where(q => !q.Passed).Take(5))
                    x.Evidence.Add(new() { Label = new("Rule '{0}' failed", q.Name), Value = N(q.Failed) });
                x.Impact.AddRange(impact);
                x.Recommendation = new("Open the latest run's quality results to see which rules failed and on how many rows; fix the data at its source.");
                x.ExpectedOutcome = new("The score returns to its usual level once the source data is fixed.");
                x.Link = $"/runs/{scored[0].Id}";
                Confirmed(x, "The scores are recorded by each run.");
                list.Add(x);
            }
        }
        var lastOk5 = finished.Where(r => r.Status == RunStatus.Succeeded).Take(RecommendationService.RecurringRuns).ToList();
        if (lastOk5.Count >= RecommendationService.RecurringRuns)
            foreach (var rule in lastOk5[0].Quality.Where(q => !q.Passed).Select(q => q.Name).Distinct())
                if (lastOk5.All(r => r.Quality.Any(q => q.Name == rule && !q.Passed)))
                {
                    var rows = lastOk5.Sum(r => r.Quality.First(q => q.Name == rule).Failed);
                    var x = New(FindingKind.RecurringRuleFailure, rule, FindingCategory.Problem, FindingCertainty.Confirmed, FindingSeverity.Medium);
                    x.Title = new("Rule '{0}' fails on every run of {1}", rule, p.Name);
                    x.Discovery = new("It did not pass in any of the last {0} successful runs ({1} rows in total).", lastOk5.Count, N(rows));
                    foreach (var r in lastOk5) x.Evidence.Add(new() { Label = new("Rows failing '{0}'", rule), Value = N(r.Quality.First(q => q.Name == rule).Failed), Link = $"/runs/{r.Id}", At = r.EndedAt });
                    x.Impact.AddRange(impact);
                    x.Recommendation = new("Fix the data at its source, or change the rule if it no longer describes the data correctly.");
                    x.ExpectedOutcome = new("The rule passes on the next run once the cause is fixed.");
                    x.Link = link + "#quality";
                    Confirmed(x, "The rule results are recorded by each run.");
                    list.Add(x);
                }

        // ---- Performance advice: typed design changes from the pipeline advisor, each with its evidence.
        var measured = finished.FirstOrDefault(r => r.Status == RunStatus.Succeeded && r.Metrics is not null);
        foreach (var a in PipelineAdvisor.Advise(p, measured, null, f.SourceKey))
        {
            var x = New(FindingKind.PerformanceAdvice, a.Id, FindingCategory.Improvement, FindingCertainty.Confirmed, FindingSeverity.Low);
            x.Title = new("{0}: {1}", p.Name, a.Title);
            x.Discovery = new("{0}", a.Evidence);
            if (measured is not null)
                x.Evidence.Add(new() { Label = new("Measured run"), Value = $"{RunMetricsSummary.Secs(measured.Duration?.TotalSeconds ?? 0)}, {N(measured.RowsRead)} rows", Link = $"/runs/{measured.Id}", At = measured.EndedAt });
            x.Evidence.Add(new() { Label = new("Design"), Value = Clip(a.Change, 200) });
            x.Recommendation = new("{0}", a.Change);
            x.ExpectedOutcome = new("Estimated: {0}", a.Impact);
            x.Action = new() { Kind = ImprovementActionKind.Advice, PipelineId = p.Id, Ref = a.Id, Change = new("{0}", a.Change) };
            x.Confidence = measured is null ? FindingConfidence.Medium : FindingConfidence.High;
            x.ConfidenceReason = measured is null
                ? new("Read from the design; no measured run is available yet.")
                : new("Read from the design and the measured run at {0}.", When(measured.EndedAt));
            if (a.Comparable) x.ConfidenceReason = new(x.ConfidenceReason.Format + " The change is checked on sample rows before it is applied.", x.ConfidenceReason.Args.Cast<object?>().ToArray());
            list.Add(x);
        }

        // ---- Keys: duplicates or empty values in the source key (from its profile), and keys without checks.
        var keys = Compiler.PipelineCompiler.KeyColumns(p);
        if (keys.Count > 0 && f.SourceProfile is { } prof)
        {
            foreach (var key in keys)
            {
                var src = p.Columns.FirstOrDefault(c => c.Include && string.Equals(c.TargetName.Trim(), key, StringComparison.OrdinalIgnoreCase))?.SourceName;
                var col = src is null ? null : prof.Columns.FirstOrDefault(c => string.Equals(c.Name, src, StringComparison.OrdinalIgnoreCase));
                if (col is null || col.DistinctCapped) continue;
                var dup = keys.Count == 1 && !col.Unique && col.NonNull > col.Distinct;
                if (col.Nulls == 0 && !dup) continue;
                var x = New(FindingKind.KeyIntegrity, key, FindingCategory.Problem, FindingCertainty.Confirmed, p.Target.WriteMode is WriteMode.Upsert or WriteMode.History ? FindingSeverity.High : FindingSeverity.Medium);
                x.Title = new("Key {0} of {1} has empty or repeated values in the source", key, p.Name);
                x.Discovery = dup
                    ? new("The source profile found {0} empty and {1} repeated value(s) in {2}, which the pipeline uses as its key.", N(col.Nulls), N(col.NonNull - col.Distinct), src!)
                    : new("The source profile found {0} empty value(s) in {1}, which the pipeline uses as its key.", N(col.Nulls), src!);
                x.Evidence.Add(new() { Label = new("Profiled"), Value = When(prof.ProfiledAt), Link = "/profiling", At = prof.ProfiledAt });
                x.Evidence.Add(new() { Label = new("Rows scanned"), Value = N(prof.RowsScanned) + (prof.IsComplete ? "" : " (sample)") });
                x.Evidence.Add(new() { Label = new("Empty values in {0}", src!), Value = N(col.Nulls) });
                x.Evidence.Add(new() { Label = new("Distinct values in {0}", src!), Value = N(col.Distinct) });
                x.Impact.AddRange(impact);
                if (p.Target.WriteMode is WriteMode.Upsert or WriteMode.History) x.Impact.Add(new("With {0}, rows that share a key overwrite each other, so one of them is lost on every load.", p.Target.WriteMode.ToString()));
                x.Recommendation = new("Fix the key at the source, or choose a key that identifies one row. Until then, a check on the key makes each run report the affected rows.");
                if (!HasKeyChecks(p, keys))
                    x.Action = new() { Kind = ImprovementActionKind.AddKeyChecks, PipelineId = p.Id, Columns = keys, Change = new("Add quality rules: {0} must not be empty and must be unique (severity Warn: rows are reported, not blocked).", string.Join(", ", keys)) };
                x.ExpectedOutcome = new("Each run reports how many rows have an empty or repeated key; nothing is blocked.");
                x.Confidence = prof.IsComplete ? FindingConfidence.High : FindingConfidence.Medium;
                x.ConfidenceReason = prof.IsComplete ? new("The profile read every row on {0}.", When(prof.ProfiledAt)) : new("The profile read a sample of {0} rows on {1}.", N(prof.RowsScanned), When(prof.ProfiledAt));
                list.Add(x);
            }
        }
        if (keys.Count > 0 && !HasKeyChecks(p, keys) && (f.HasActiveContract || f.DownstreamPipelines.Count > 0) && !list.Any(y => y.Kind == FindingKind.KeyIntegrity))
        {
            var x = New(FindingKind.MissingQualityChecks, "", FindingCategory.Improvement, FindingCertainty.Confirmed, FindingSeverity.Low);
            x.Title = new("{0} has no checks on its key", p.Name);
            x.Discovery = f.HasActiveContract
                ? new("Its output has an active data contract, but no rule checks that {0} is filled and unique.", string.Join(", ", keys))
                : new("{0} other pipeline(s) read its output, but no rule checks that {1} is filled and unique.", f.DownstreamPipelines.Count, string.Join(", ", keys));
            x.Evidence.Add(new() { Label = new("Key columns"), Value = string.Join(", ", keys) });
            x.Evidence.Add(new() { Label = new("Enabled quality rules"), Value = N(p.QualityRules.Count(r => r.Enabled)) });
            if (f.SourceProfile is { } sp) x.Evidence.Add(new() { Label = new("Source profile"), Value = When(sp.ProfiledAt), Link = "/profiling", At = sp.ProfiledAt });
            x.Impact.AddRange(impact);
            x.Recommendation = new("Add a not-empty and a unique check on the key, reporting only (severity Warn).");
            x.Action = new() { Kind = ImprovementActionKind.AddKeyChecks, PipelineId = p.Id, Columns = keys, Change = new("Add quality rules: {0} must not be empty and must be unique (severity Warn: rows are reported, not blocked).", string.Join(", ", keys)) };
            x.ExpectedOutcome = new("Each run reports empty or repeated keys before consumers see them; nothing is blocked.");
            Confirmed(x, "Read from the pipeline's design and its readers.");
            list.Add(x);
        }

        // ---- Time spent on runs that failed (last 30 days).
        var month = f.Finished.Where(r => r.Status == RunStatus.Failed && r.StartedAt is not null && r.EndedAt is not null && r.EndedAt >= f.Now.AddDays(-30)).ToList();
        var failedMinutes = month.Sum(r => (r.EndedAt!.Value - r.StartedAt!.Value).TotalMinutes);
        if (failedMinutes >= FailureCostMinutes)
        {
            var x = New(FindingKind.FailureCost, "", FindingCategory.Information, FindingCertainty.Confirmed, FindingSeverity.Low);
            x.Title = new("Failed runs of {0} used {1} agent minutes in 30 days", p.Name, failedMinutes.ToString("N0", Inv));
            x.Discovery = new("{0} run(s) failed in the last 30 days after running for {1} minutes in total; that work was not loaded.", month.Count, failedMinutes.ToString("N0", Inv));
            x.Evidence.Add(new() { Label = new("Failed runs (30 days)"), Value = N(month.Count) });
            x.Evidence.Add(new() { Label = new("Agent minutes spent on them"), Value = failedMinutes.ToString("N1", Inv) });
            x.Recommendation = new("Fix the cause of the failures; see the related finding for this pipeline.");
            x.ExpectedOutcome = new("Estimated: up to {0} agent minutes a month stop being spent on failed work. Measured again after the fix.", failedMinutes.ToString("N0", Inv));
            Confirmed(x, "Summed from recorded run times.");
            list.Add(x);
        }
        return list;
    }

    public static IReadOnlyList<Finding> ForProject(ProjectFacts f)
    {
        var list = new List<Finding>();
        Finding New(FindingKind kind, string detail, FindingCategory cat, FindingSeverity sev, Guid? pipelineId = null, string pipelineName = "") => new()
        {
            ProjectId = f.ProjectId, PipelineId = pipelineId, PipelineName = pipelineName, Kind = kind, Category = cat, Certainty = FindingCertainty.Confirmed, Severity = sev,
            Signature = $"{kind}:{f.ProjectId:N}:{Short(detail)}".ToLowerInvariant(), FirstSeenAt = f.Now, LastSeenAt = f.Now,
        };

        // ---- New sources nobody has profiled or used yet (connected in the last 30 days).
        foreach (var c in f.Connections.Where(c => !c.IsDisabled && c.Role.HasFlag(ConnectionRole.Source) && c.CreatedAt >= f.Now.AddDays(-30)))
        {
            if (f.Profiles.Any(pr => pr.ConnectionId == c.Id) || f.Pipelines.Any(p => p.Source.ConnectionId == c.Id)) continue;
            var x = New(FindingKind.NewSource, c.Id.ToString("N"), FindingCategory.Information, FindingSeverity.Low);
            x.Title = new("New source {0} has not been profiled", c.Name);
            x.Discovery = new("{0} was connected on {1} and no profile or pipeline uses it yet.", c.Name, When(c.CreatedAt));
            x.Evidence.Add(new() { Label = new("Connected"), Value = When(c.CreatedAt), At = c.CreatedAt });
            x.Evidence.Add(new() { Label = new("Connection test"), Value = c.LastTestSucceeded switch { true => "passed", false => "failed", _ => "not tested" }, At = c.LastTestedAt });
            x.Recommendation = new("Profile its tables to see keys, types, empty values and relationships before building pipelines on it.");
            x.ExpectedOutcome = new("A profile shows what the source contains; this finding closes once it is profiled or used.");
            x.Link = "/profiling";
            Confirmed(x, "Read from the project's connections and profiles.");
            list.Add(x);
        }

        // ---- Model relationships whose keys do not all match (orphans), from the profiling evidence stored with the model.
        foreach (var m in f.Models)
        {
            var entities = m.Entities.ToDictionary(e => e.Id);
            foreach (var r in m.Relationships.Where(r => r.Status != RelationshipStatus.Rejected && r.Evidence is { Orphans: > 0 }))
            {
                if (!entities.TryGetValue(r.FromEntityId, out var from) || !entities.TryGetValue(r.ToEntityId, out var to)) continue;
                var e = r.Evidence!;
                var x = New(FindingKind.ModelOrphans, $"{m.Id:N}:{r.Id:N}", FindingCategory.Problem, e.Coverage < 0.95 ? FindingSeverity.Medium : FindingSeverity.Low);
                x.Title = new("{0}.{1} has values with no match in {2}", from.FriendlyName, r.FromColumn, to.FriendlyName);
                x.Discovery = new("In model {0}, {1} of {2} distinct value(s) of {3}.{4} are not found in {5}.{6} ({7} matched).",
                    m.Name, N(e.Orphans), N(e.FromDistinct), from.FriendlyName, r.FromColumn, to.FriendlyName, r.ToColumn, (e.Coverage * 100).ToString("0.#", Inv) + "%");
                x.Evidence.Add(new() { Label = new("Distinct values in {0}.{1}", from.FriendlyName, r.FromColumn), Value = N(e.FromDistinct) });
                x.Evidence.Add(new() { Label = new("Matched in {0}.{1}", to.FriendlyName, r.ToColumn), Value = N(e.Matched) });
                x.Evidence.Add(new() { Label = new("Without a match"), Value = N(e.Orphans) });
                x.Evidence.Add(new() { Label = new("Relationship status"), Value = r.Status.ToString() });
                x.Impact.Add(new("Reports that join {0} to {1} drop or blank the rows whose key has no match.", from.FriendlyName, to.FriendlyName));
                x.Recommendation = new("Check the source for the missing {0} rows, or load an 'unknown' member so that no row is dropped when they are joined.", to.FriendlyName);
                x.ExpectedOutcome = new("Every value finds its match once the missing rows exist; profiling again shows it.");
                x.Link = $"/models/{m.Id}";
                x.Confidence = FindingConfidence.High;
                x.ConfidenceReason = new("Counted when the model was profiled; the source may have changed since.");
                list.Add(x);
            }
        }

        // ---- Runs that waited for an agent (last 7 days).
        var waits = f.RecentRuns.Where(r => r.StartedAt is not null && r.QueuedAt >= f.Now.AddDays(-7))
            .Select(r => (r, Wait: (r.StartedAt!.Value - (r.NotBefore is { } nb && nb > r.QueuedAt ? nb : r.QueuedAt)).TotalMinutes)).ToList();
        if (waits.Count >= 5)
        {
            var median = Median(waits.Select(w => w.Wait));
            if (median >= SlowWaitMinutes)
            {
                var pools = waits.Select(w => Blank(w.r.Pool, "any")).GroupBy(x => x).OrderByDescending(g => g.Count()).First().Key;
                var x = New(FindingKind.AgentWait, "", FindingCategory.Problem, FindingSeverity.Medium);
                x.Title = new("Runs wait {0} minutes for an agent", median.ToString("N0", Inv));
                x.Discovery = new("Over the last 7 days, {0} runs of this project waited a median of {1} minutes between being queued and starting. Most ran in pool '{2}'.", waits.Count, median.ToString("N1", Inv), pools);
                x.Evidence.Add(new() { Label = new("Runs measured (7 days)"), Value = N(waits.Count) });
                x.Evidence.Add(new() { Label = new("Median wait (minutes)"), Value = median.ToString("N1", Inv) });
                x.Evidence.Add(new() { Label = new("Longest wait (minutes)"), Value = waits.Max(w => w.Wait).ToString("N1", Inv) });
                x.Impact.Add(new("Every run of the project finishes about {0} minutes later than it could.", median.ToString("N0", Inv)));
                x.Recommendation = new("Add an agent to the pool, or spread the schedules that start at the same time.");
                x.ExpectedOutcome = new("Runs start within a minute of being queued when an agent is free.");
                x.Link = "/admin/runtime";
                Confirmed(x, "Measured from the recorded queue and start times.");
                list.Add(x);
            }
        }
        return list;
    }

    /// <summary>Who depends on the destination, and how out of date it is: only what is recorded.</summary>
    private static List<Phrase> ImpactOf(PipelineFacts f)
    {
        var list = new List<Phrase>();
        if (f.DownstreamPipelines.Count > 0)
            list.Add(new("{0} other pipeline(s) read its destination: {1}.", f.DownstreamPipelines.Count, string.Join(", ", f.DownstreamPipelines.Take(5)) + (f.DownstreamPipelines.Count > 5 ? ", …" : "")));
        if (f.HasActiveContract) list.Add(new("Its output has an active data contract, so consumers rely on it."));
        if (f.Freshness is { TargetHours: { } h, State: FreshnessState.Stale or FreshnessState.Due } fr)
            list.Add(new("The destination's freshness target is {0} hour(s); it is now {1}.", h, fr.State == FreshnessState.Stale ? "missed" : "almost missed"));
        return list;
    }

    private static bool HasKeyChecks(PipelineDefinition p, IReadOnlyList<string> keys) =>
        keys.All(k => p.QualityRules.Any(r => r.Enabled && r.Kind == QualityRuleKind.NotNull && r.Columns.Contains(k, StringComparer.OrdinalIgnoreCase)))
        && p.QualityRules.Any(r => r.Enabled && r.Kind == QualityRuleKind.Unique && keys.All(k => r.Columns.Contains(k, StringComparer.OrdinalIgnoreCase)));

    private static void Confirmed(Finding x, string reason)
    {
        x.Confidence = FindingConfidence.High;
        x.ConfidenceReason = new(reason);
    }

    /// <summary>Keeps a signature short: details longer than 40 characters (drift changes, rule names, advice ids) are hashed.</summary>
    private static string Short(string detail) =>
        detail.Length <= 40 ? detail : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(detail)))[..16];

    private static string Blank(string? s, string fallback) => string.IsNullOrWhiteSpace(s) ? fallback : s;

    public static double Median(IEnumerable<double> xs)
    {
        var l = xs.Order().ToList();
        return l.Count == 0 ? 0 : l.Count % 2 == 1 ? l[l.Count / 2] : (l[l.Count / 2 - 1] + l[l.Count / 2]) / 2;
    }

    /// <summary>A hash of what the finding says (evidence values and the discovery), so an unchanged finding is not reported again.</summary>
    public static string HashOf(Finding f)
    {
        var sb = new StringBuilder(f.Discovery.ToString());
        foreach (var e in f.Evidence) sb.Append('|').Append(e.Label).Append('=').Append(e.Value);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }
}
