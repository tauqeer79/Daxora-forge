using System.Text.RegularExpressions;
using DataEngineering.Application.Operations;
using DataEngineering.Domain;

namespace DataEngineering.Application.Pipelines;

/// <summary>A change that likely fixes a failed (or lossy) run. Link-only fixes have no automatic apply.</summary>
public sealed record RunFix(string Id, string Title, string Explanation, string Change, string? Link = null)
{
    public bool CanApply => Link is null;
}

public sealed record FixOutcome(string Message, int? Version, Guid? RunId);

/// <summary>
/// Reads a run's error, log, drift and rejections, recognises common failures and proposes one-click fixes:
/// refresh columns after source changes, widen text columns, switch to Upsert or de-duplicate on duplicate keys,
/// keep rows whose values do not convert, quarantine instead of failing on quality rules, rebuild a mismatched table.
/// Applying saves a new version, deploys it (or requests approval) and starts a run.
/// </summary>
public sealed class RunFixService(IRunRepository runs, IRunLogStore logs, IPipelineRepository repo, ISchemaDriftRepository drifts,
    PipelineAppService pipelines, DeploymentAppService deployments, RunAppService runService, AccessGuard guard, AuditWriter audit)
{
    private static readonly Regex RejectLine = new(@"rejected: column (?<col>[^:]+): (?<why>.+)", RegexOptions.IgnoreCase);

    public async Task<IReadOnlyList<RunFix>> SuggestAsync(Guid runId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var run = await runs.GetAsync(runId, ct) ?? throw new NotFoundException("The run no longer exists.");
        var p = await repo.GetAsync(run.PipelineId, ct);
        if (p is null) return [];
        return Suggest(run, p, await logs.ReadAsync(runId, ct));
    }

    public static List<RunFix> Suggest(RunRecord run, PipelineDefinition p, IReadOnlyList<RunLogEntry> log)
    {
        var fixes = new List<RunFix>();
        var err = run.Error ?? "";
        bool Has(params string[] words) => words.Any(w => err.Contains(w, StringComparison.OrdinalIgnoreCase));
        var keys = Compiler.PipelineCompiler.KeyColumns(p);

        // Self-healing: a mapped column that disappeared while a similar one appeared is most likely a rename.
        var renames = Renames(run.Drift);
        foreach (var (from, to, evidence) in renames)
        {
            var col = p.Columns.FirstOrDefault(c => c.Include && string.Equals(c.SourceName, from, StringComparison.OrdinalIgnoreCase));
            if (col is null) continue;
            fixes.Add(new($"rename:{from}>{to}", $"Read '{to}' into {col.TargetName} (the source renamed '{from}')",
                $"'{from}' disappeared from the source and '{to}' appeared in the same run: {evidence}.",
                $"Map source column '{to}' to the existing destination column {col.TargetName}. The destination table, its history and every step keep working unchanged."));
        }
        foreach (var gone in run.Drift.Where(x => x.Kind == SchemaChangeKind.Removed && x.Mapped && !x.Key && !renames.Any(r => string.Equals(r.From, x.Column, StringComparison.OrdinalIgnoreCase))))
        {
            var col = p.Columns.FirstOrDefault(c => c.Include && string.Equals(c.SourceName, gone.Column, StringComparison.OrdinalIgnoreCase));
            if (col is null) continue;
            fixes.Add(new($"fill-null:{gone.Column}", $"Keep {col.TargetName} in the destination but leave it empty",
                $"The source no longer has '{gone.Column}', and no new column looks like its replacement.",
                $"Stop reading '{gone.Column}'; {col.TargetName} stays in the destination table and is filled with NULL, so reports and the table structure keep working."));
        }

        if (run.Drift.Count > 0 || Has("Invalid column name", "does not exist in the source", "missing from the source", "schema drift", "column not found"))
            fixes.Add(new("refresh-columns", "Refresh the columns from the source",
                run.Drift.Count > 0 ? $"The source changed: {string.Join("; ", run.Drift.Take(4))}." : "The source no longer matches the saved columns.",
                "Re-read the source columns: new columns are added, removed ones dropped, existing names, types and keys kept. Open drift is acknowledged."));

        if (Has("truncated", "too long", "String or binary data", "value too large", "exceeds the maximum"))
        {
            var text = p.Columns.Where(c => c.Include && c.TargetType.Type == CanonicalType.String).ToList();
            fixes.Add(new("widen-text", "Widen the text columns",
                "A text value is longer than its destination column.",
                $"Double the length of {text.Count} text column(s) (at least 255, up to 4000, beyond that unlimited)" +
                (p.Target.WriteMode == WriteMode.Replace ? " and rebuild the table from the mapping on each run (Recreate), so the wider columns take effect." : ". The existing table must be altered by a DBA, or use Recreate.")));
        }

        if (Has("duplicate key", "PRIMARY KEY constraint", "UNIQUE KEY constraint", "same row of the target", "Cannot insert duplicate", "unique constraint", "Duplicate entry"))
        {
            if (keys.Count > 0 && p.Target.WriteMode == WriteMode.Append)
                fixes.Add(new("upsert", $"Update existing rows instead (Upsert on {string.Join(", ", keys)})", "Rows with a key that is already in the table were inserted again.",
                    "Write mode Append → Upsert: matching keys are updated, new keys inserted."));
            if (keys.Count > 0)
                fixes.Add(new("dedupe", $"Remove duplicate keys in the source (keep the last row per {string.Join(", ", keys)})", "The source itself has several rows with the same key.",
                    "Add a Deduplicate step on the key columns, keeping the last occurrence."));
        }

        var rejected = log.Select(l => RejectLine.Match(l.Message)).Where(m => m.Success).GroupBy(m => m.Groups["col"].Value.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).Take(3).ToList();
        foreach (var g in rejected)
        {
            var col = p.Columns.FirstOrDefault(c => c.Include && (string.Equals(c.TargetName, g.Key, StringComparison.OrdinalIgnoreCase) || string.Equals(c.SourceName, g.Key, StringComparison.OrdinalIgnoreCase)));
            if (col is null || col.OnError == OnConversionError.SetNull || keys.Contains(col.TargetName, StringComparer.OrdinalIgnoreCase)) continue;
            fixes.Add(new($"null-on-error:{col.TargetName}", $"Keep rows where {col.TargetName} cannot be read (leave it empty)",
                $"{run.RowsRejected:N0} row(s) were rejected; e.g. {g.First().Groups["why"].Value.Trim().TrimEnd('.')}.",
                $"Unreadable {col.TargetName} values become NULL instead of rejecting the row (the column becomes nullable)."));
        }

        if (err.StartsWith("Quality rule(s) failed", StringComparison.OrdinalIgnoreCase))
            foreach (var r in p.QualityRules.Where(r => r.Enabled && r.Severity == QualitySeverity.Fail && err.Contains(r.Name, StringComparison.Ordinal)))
            {
                fixes.Add(new($"quarantine-rule:{r.Id}", $"Quarantine rows failing '{r.Name}' and load the rest",
                    "The rule stopped the whole load.", "Severity Fail → Quarantine: failing rows go to a quarantine file for review; good rows load."));
                fixes.Add(new($"warn-rule:{r.Id}", $"Only warn on '{r.Name}'", "The rule stopped the whole load.", "Severity Fail → Warn: everything loads and the breach is reported."));
            }

        if (Has("does not match the mapping", "is an identity or computed column", "required column"))
            fixes.Add(p.Target.WriteMode == WriteMode.Replace
                ? new("recreate", "Rebuild the destination table from the mapping", "The existing table has different columns or types than the pipeline writes.",
                    "Write mode Replace → Recreate: the table is dropped and created from the mapping inside the load transaction (data is replaced anyway).")
                : new("recreate-info", "Align the destination table", "The existing table has different columns or types than the pipeline writes.",
                    "Add the missing columns to the table, or change the mapping, then re-run. (Recreate would drop the history this write mode keeps.)", $"/pipelines/{p.Id}"));

        if (Has("needs the LLM", "no LLM is configured"))
            fixes.Add(new("llm", "Configure the LLM", "An AI enrich step needs the LLM.", "Open Admin › LLM Settings, then re-run.", "/admin/llm"));
        if (Has("Reconciliation failed"))
            fixes.Add(new("reconcile-warn", "Warn on reconciliation differences instead of failing", "The destination totals did not match what was sent, so the load was rolled back.",
                "Keep reconciliation but commit the load and warn. Check concurrent writers to the table first."));
        return fixes;
    }

    public async Task<FixOutcome> ApplyAsync(Guid runId, string fixId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var run = await runs.GetAsync(runId, ct) ?? throw new NotFoundException("The run no longer exists.");
        var p = await repo.GetAsync(run.PipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        var fix = Suggest(run, p, await logs.ReadAsync(runId, ct)).FirstOrDefault(f => f.Id == fixId && f.CanApply)
                  ?? throw new ValidationException("That fix no longer applies to this run.");
        await MutateAsync(p, fixId, user.UserName, persist: true, ct);
        var saved = await pipelines.SaveAsync(p, ct);
        var msg = $"Applied: {fix.Title}. Saved version {saved.Version}";
        Guid? newRun = null;
        try
        {
            var (dep, pending) = await deployments.RequestDeployAsync(p.Id, saved.Version, $"one-click fix: {fix.Title}", ct);
            if (pending is not null) msg += "; the deploy waits for approval, then re-run.";
            else
            {
                msg += ", deployed";
                try { newRun = (await runService.RunNowAsync(p.Id, ct)).Run.Id; msg += " and re-running."; }
                catch (AppException ex) { msg += $"; not re-run: {ex.Message}"; }
            }
        }
        catch (AppException ex)
        {
            msg += $"; not deployed ({ex.Message}).";
            if (ex.Message.Contains("already deployed")) { try { newRun = (await runService.RunNowAsync(p.Id, ct)).Run.Id; msg += " Re-running."; } catch (AppException) { } }
        }
        await audit.WriteAsync(user.UserName, "run.fix", p.Name, $"{fix.Title} (from run {runId:N}); version {saved.Version}", ct: ct);
        return new(msg, saved.Version, newRun);
    }

    /// <summary>Changes the pipeline as the fix describes. With persist=false (previews) nothing else is touched.</summary>
    private async Task MutateAsync(PipelineDefinition p, string fixId, string userName, bool persist, CancellationToken ct)
    {
        var keys = Compiler.PipelineCompiler.KeyColumns(p);
        switch (fixId.Split(':')[0])
        {
            case "rename":
            {
                var (from, to) = (fixId[7..].Split('>')[0], fixId[7..].Split('>')[1]);
                var col = p.Columns.First(c => string.Equals(c.SourceName, from, StringComparison.OrdinalIgnoreCase));
                col.SourceName = to;
                if (persist) await AcknowledgeAsync(p, userName, $"Column '{from}' was renamed to '{to}'; mapping updated by a one-click fix.", ct);
                break;
            }
            case "fill-null":
            {
                var col = p.Columns.First(c => string.Equals(c.SourceName, fixId[10..], StringComparison.OrdinalIgnoreCase));
                col.Include = false;
                p.Steps.Insert(0, new StepDefinition { Kind = StepKind.Derive, Name = $"{col.TargetName} (no longer in the source)", OutputColumn = col.TargetName, Expression = "NULL", OutputType = col.TargetType });
                if (persist) await AcknowledgeAsync(p, userName, $"'{fixId[10..]}' left the source; destination column kept and filled with NULL.", ct);
                break;
            }
            case "refresh-columns":
            {
                var fresh = (await pipelines.SuggestColumnsAsync(p.Source.ConnectionId, p.Source.ObjectPath, ct, p.Source.Query)).Select(s => s.Mapping).ToList();
                var merged = new List<ColumnMapping>();
                foreach (var f in fresh)
                {
                    var old = p.Columns.FirstOrDefault(c => string.Equals(c.SourceName, f.SourceName, StringComparison.OrdinalIgnoreCase));
                    if (old is null) { merged.Add(f); continue; }
                    old.SourceType = f.SourceType; old.SourceCanonical = f.SourceCanonical; old.SourceNullable = f.SourceNullable; old.SourceLength = f.SourceLength;
                    if (f.TargetType.Type == CanonicalType.String && old.TargetType.Type == CanonicalType.String && (f.TargetType.Length ?? int.MaxValue) > (old.TargetType.Length ?? int.MaxValue))
                        old.TargetType = f.TargetType;
                    merged.Add(old);
                }
                p.Columns = merged;
                if (persist) await AcknowledgeAsync(p, userName, "Columns refreshed by a one-click fix.", ct);
                break;
            }
            case "widen-text":
                foreach (var c in p.Columns.Where(c => c.Include && c.TargetType.Type == CanonicalType.String))
                    c.TargetType = c.TargetType.Length is { } l && l * 2 <= 4000 ? ColumnType.Text(Math.Max(255, l * 2)) : ColumnType.Text();
                if (p.Target.WriteMode == WriteMode.Replace) p.Target.WriteMode = WriteMode.Recreate;
                break;
            case "upsert": p.Target.WriteMode = WriteMode.Upsert; break;
            case "dedupe":
                p.Steps.Insert(0, new StepDefinition { Kind = StepKind.Deduplicate, Name = "Remove duplicate keys", Columns = keys.ToList(), KeepLast = true });
                break;
            case "null-on-error":
            {
                var col = p.Columns.First(c => c.TargetName == fixId.Split(':', 2)[1]);
                col.OnError = OnConversionError.SetNull; col.Nullable = true;
                break;
            }
            case "quarantine-rule": p.QualityRules.First(r => r.Id == fixId.Split(':', 2)[1]).Severity = QualitySeverity.Quarantine; break;
            case "warn-rule": p.QualityRules.First(r => r.Id == fixId.Split(':', 2)[1]).Severity = QualitySeverity.Warn; break;
            case "recreate": p.Target.WriteMode = WriteMode.Recreate; break;
            case "reconcile-warn": p.Target.ReconcileFailOnMismatch = false; break;
            default: throw new ValidationException("Unknown fix.");
        }
    }

    private async Task AcknowledgeAsync(PipelineDefinition p, string userName, string note, CancellationToken ct)
    {
        foreach (var e in (await drifts.ListAsync(ct)).Where(e => e.PipelineId == p.Id && !e.Acknowledged))
        { e.Acknowledged = true; e.AcknowledgedBy = userName; e.AcknowledgedAt = DateTimeOffset.UtcNow; e.Note = note; await drifts.SaveAsync(e, ct); }
    }

    /// <summary>The pipeline's output on sample rows as it would be after the fix (nothing is saved).</summary>
    public async Task<OutputPreview> PreviewAsync(Guid runId, string fixId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        var run = await runs.GetAsync(runId, ct) ?? throw new NotFoundException("The run no longer exists.");
        var p = await repo.GetAsync(run.PipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        if (!Suggest(run, p, await logs.ReadAsync(runId, ct)).Any(f => f.Id == fixId && f.CanApply)) throw new ValidationException("That fix no longer applies to this run.");
        var copy = System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(System.Text.Json.JsonSerializer.Serialize(p))!;
        await MutateAsync(copy, fixId, "", persist: false, ct);
        return await pipelines.PreviewOutputAsync(copy, 10, ct);
    }

    /// <summary>The design as it would be after the fix, on a copy: nothing is saved and no drift is acknowledged.</summary>
    public async Task<PipelineDefinition> ChangedDesignAsync(Guid runId, string fixId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        var run = await runs.GetAsync(runId, ct) ?? throw new NotFoundException("The run no longer exists.");
        var p = await repo.GetAsync(run.PipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        if (!Suggest(run, p, await logs.ReadAsync(runId, ct)).Any(f => f.Id == fixId && f.CanApply)) throw new ValidationException("That fix no longer applies to this run.");
        var copy = System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(System.Text.Json.JsonSerializer.Serialize(p))!;
        await MutateAsync(copy, fixId, "", persist: false, ct);
        return copy;
    }

    /// <summary>After a fix for a source change is saved: marks that pipeline's open drift as reviewed, as applying the fix here does.</summary>
    public async Task AcknowledgeDriftForFixAsync(PipelineDefinition p, string fixId, string userName, string note, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (fixId.Split(':')[0] is "rename" or "fill-null" or "refresh-columns") await AcknowledgeAsync(p, userName, note, ct);
    }

    /// <summary>Plain-language account of a run, compared with the pipeline's recent runs.</summary>
    public async Task<RunExplanation> ExplainAsync(Guid runId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var run = await runs.GetAsync(runId, ct) ?? throw new NotFoundException("The run no longer exists.");
        var history = (await runs.QueryAsync(new RunQuery { PipelineId = run.PipelineId, Take = 200 }, ct)).ToList();
        return RunExplainer.Explain(run, history, await logs.ReadAsync(runId, ct));
    }

    /// <summary>Pairs of (removed, added) source columns that look like renames, best match first, with the evidence in words.</summary>
    public static List<(string From, string To, string Evidence)> Renames(IReadOnlyList<SchemaChange> drift)
    {
        var removed = drift.Where(x => x.Kind == SchemaChangeKind.Removed && x.Mapped).ToList();
        var added = drift.Where(x => x.Kind == SchemaChangeKind.Added).ToList();
        var candidates = new List<(SchemaChange R, SchemaChange A, double Score, bool SameType, double NameSim)>();
        foreach (var r in removed)
            foreach (var a in added)
            {
                var sameType = Family(r.Expected) == Family(a.Actual) && Family(r.Expected).Length > 0;
                var sim = Similarity(r.Column, a.Column);
                var onlyPair = removed.Count == 1 && added.Count == 1;
                var score = sim + (sameType ? 0.3 : 0) + (onlyPair ? 0.2 : 0);
                if ((sameType || sim >= 0.8) && (score >= 0.75 || onlyPair && sameType)) candidates.Add((r, a, score, sameType, sim));
            }
        var result = new List<(string, string, string)>();
        foreach (var c in candidates.OrderByDescending(c => c.Score))
        {
            if (result.Any(x => x.Item1 == c.R.Column || x.Item2 == c.A.Column)) continue;
            var why = new List<string>();
            if (c.SameType) why.Add($"same type ({c.A.Actual})");
            why.Add($"names {c.NameSim:P0} alike");
            if (removed.Count == 1 && added.Count == 1) why.Add("the only column removed and the only one added");
            result.Add((c.R.Column, c.A.Column, string.Join(", ", why)));
        }
        // What is left: exactly one removed and one added column of the same type are paired too.
        var leftR = removed.Where(r => result.All(x => x.Item1 != r.Column)).ToList();
        var leftA = added.Where(a => result.All(x => x.Item2 != a.Column)).ToList();
        if (leftR.Count == 1 && leftA.Count == 1 && Family(leftR[0].Expected) == Family(leftA[0].Actual) && Family(leftR[0].Expected).Length > 0)
            result.Add((leftR[0].Column, leftA[0].Column, $"same type ({leftA[0].Actual}), and the only removed and added columns left after the other renames"));
        return result;
    }

    private static string Family(string type) => Regex.Replace(type.ToLowerInvariant(), @"\(.*\)|\s+", "");

    /// <summary>Name likeness 0..1: edit distance on normalized names (case, spaces, _ and - ignored), with credit for one containing the other.</summary>
    public static double Similarity(string a, string b)
    {
        string N(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9\u0600-\u06ff]", "");
        var (x, y) = (N(a), N(b));
        if (x.Length == 0 || y.Length == 0) return 0;
        if (x == y) return 1;
        var d = new int[x.Length + 1, y.Length + 1];
        for (var i = 0; i <= x.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= y.Length; j++) d[0, j] = j;
        for (var i = 1; i <= x.Length; i++)
            for (var j = 1; j <= y.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (x[i - 1] == y[j - 1] ? 0 : 1));
        var sim = 1.0 - (double)d[x.Length, y.Length] / Math.Max(x.Length, y.Length);
        if (x.Contains(y) || y.Contains(x)) sim = Math.Max(sim, 0.8);
        return sim;
    }
}
