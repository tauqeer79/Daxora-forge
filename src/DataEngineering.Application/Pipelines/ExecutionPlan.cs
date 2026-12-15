using DataEngineering.Domain;

namespace DataEngineering.Application.Pipelines;

/// <summary>Plain-language reading of what a run measured. Every sentence states a measured figure; nothing is estimated here.</summary>
public static class RunMetricsSummary
{
    public static IReadOnlyList<string> Explain(RunRecord run, RunMetrics m)
    {
        var lines = new List<string>();
        var total = Math.Max(m.TotalSeconds, 0.001);
        lines.Add(m.ExecutionLocation == "Destination database"
            ? "The whole pipeline ran inside the destination database as one INSERT … SELECT; no rows passed through the agent."
            : $"Rows were read from the source, transformed on the agent{(string.IsNullOrEmpty(run.AgentName) ? "" : $" {run.AgentName}")} and written to the destination in {m.Batches:N0} batch(es).");
        if (m.PushedFilter is { Length: > 0 } f)
            lines.Add($"The source only returned rows matching: {Trim(f, 160)}. The agent re-checked every row.");

        var stages = m.Stages.Where(s => s.Kind != "Failed").ToList();
        // Streamed stages overlap with the load; compare like with like: the slowest of the stages that ran one after another.
        var slowest = stages.Where(s => s.Seconds > 0).OrderByDescending(s => s.Seconds).FirstOrDefault();
        if (slowest is not null && total >= 1)
            lines.Add($"The longest stage was \"{slowest.Name}\" ({Secs(slowest.Seconds)}, {Pct(slowest.Seconds / total)} of the run).");

        var read = stages.FirstOrDefault(s => s.Kind == "Read");
        var load = stages.FirstOrDefault(s => s.Kind == "Load");
        if (read is not null && load is not null && total >= 1)
            lines.Add(load.Seconds > read.Seconds * 1.5
                ? $"The destination was the bottleneck: writing took {Secs(load.Seconds)} while reading took {Secs(read.Seconds)}."
                : read.Seconds > load.Seconds * 1.5
                    ? $"The source was the bottleneck: reading took {Secs(read.Seconds)} while writing took {Secs(load.Seconds)}."
                    : $"Reading ({Secs(read.Seconds)}) and writing ({Secs(load.Seconds)}) took similar time and ran at the same time.");
        var commit = stages.FirstOrDefault(s => s.Kind == "Commit" && s.Name == "Commit the destination");
        if (commit is not null && total >= 1 && commit.Seconds / total > 0.25)
            lines.Add($"Committing took {Secs(commit.Seconds)} ({Pct(commit.Seconds / total)}): {commit.Note}.");
        foreach (var s in stages.Where(s => s.HeldRows > 0).OrderByDescending(s => s.HeldRows).Take(2))
            lines.Add($"\"{s.Name}\" held up to {s.HeldRows:N0} rows in memory on the agent.");
        var filtered = stages.Where(s => s.Kind == "Step" && s.RowsIn > 0 && s.RowsOut < s.RowsIn * 0.5).OrderBy(s => (double)s.RowsOut / s.RowsIn).FirstOrDefault();
        if (filtered is not null && m.ExecutionLocation != "Destination database")
            lines.Add($"\"{filtered.Name}\" kept {Pct((double)filtered.RowsOut / filtered.RowsIn)} of its {filtered.RowsIn:N0} input rows.");
        if (m.ConcurrentRuns > 0)
            lines.Add($"The agent was running {m.ConcurrentRuns} other run(s) when this one started, so the memory figure includes them.");
        lines.AddRange(m.Warnings);
        return lines;
    }

    public static string Secs(double s) => s < 1 ? $"{s * 1000:N0} ms" : s < 120 ? $"{s:N1} s" : $"{s / 60:N1} min";
    public static string Pct(double f) => $"{Math.Clamp(f, 0, 1) * 100:N0}%";
    public static string Bytes(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):N1} GB" : b >= 1L << 20 ? $"{b / (double)(1L << 20):N1} MB" : $"{b / 1024.0:N0} KB";
    private static string Trim(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}

// ------------------------------------------------------------------ the plan before a run

/// <param name="Basis">How the row figures were obtained: "database statistics", "database estimate", "upper bound", "unknown" or "last run".</param>
public sealed record PlanStage(string Name, string Kind, string Location, long? RowsIn, long? RowsOut, string Basis,
    long? HeldRows = null, long? HeldBytes = null, long? LastRunRows = null, double? LastRunSeconds = null, string Note = "", bool Warning = false);

/// <param name="Key">agent, source, in-database, partitioned</param>
public sealed record PlanStrategy(string Key, string Title, string WhereItRuns, bool Available, bool Current, bool Recommended,
    string Benefit, string Cost, IReadOnlyList<string> Assumptions, IReadOnlyList<string> Blockers, double? EstimatedSeconds = null, string? EstimateBasis = null);

public sealed record ExecutionPlanEstimate(
    IReadOnlyList<PlanStage> Stages,
    IReadOnlyList<PlanStrategy> Strategies,
    IReadOnlyList<string> Facts,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Recommendations,
    string? PushedFilter,
    long? SourceRows,
    long? SourceBytes,
    IReadOnlyList<string> SourceIndexes,
    Guid? LastRunId,
    DateTimeOffset At);

/// <summary>
/// Works out how a pipeline would run before it runs: what the source will be asked for, how many rows each stage is
/// likely to handle (from the database's own statistics and optimizer, never from counting), what the agent will hold
/// in memory, and which ways of running it are available here. Every figure carries its basis; nothing is changed.
/// </summary>
public sealed class ExecutionPlanner(
    IConnectionRepository connectionStore,
    Connections.ConnectionAppService connections,
    DataEngineering.Connectors.Abstractions.IConnectorRegistry registry,
    IRunRepository runs,
    AccessGuard guard,
    Platform.ProjectService projectService)
{
    public const long PartitionAdviceRows = 20_000_000;

    public async Task<ExecutionPlanEstimate> PlanAsync(PipelineDefinition d, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projectService.ScopeAsync(ct);
        var src = await connectionStore.GetAsync(d.Source.ConnectionId, ct) ?? throw new ValidationException("Choose the source first.");
        var dst = d.Target.ConnectionId == Guid.Empty ? null : await connectionStore.GetAsync(d.Target.ConnectionId, ct);
        if (!scope.CanOpen(src.ProjectId) || (dst is not null && !scope.CanOpen(dst.ProjectId))) throw new NotFoundException("The connection is in a project you are not a member of.");

        var facts = new List<string>();
        var warnings = new List<string>();
        var advice = new List<string>();
        var stages = new List<PlanStage>();
        registry.TryGet(src.ConnectorKey, out var srcConnector);
        DataEngineering.Connectors.Abstractions.IConnector? dstConnector = null;
        if (dst is not null) registry.TryGet(dst.ConnectorKey, out dstConnector);
        var srcLoc = srcConnector?.Descriptor.Category == "Database" ? "Source database" : "Source";
        var dstLoc = dstConnector is null || dstConnector.Descriptor.Category == "Database" ? "Destination database" : "Destination";
        var steps = d.Steps.Where(s => s.Enabled).ToList();
        var changeCapture = d.LoadMode == LoadMode.ChangeTracking;

        // 1. What the source will be asked for: exactly what the agent will push (shared code).
        string? pushed = null;
        var canPush = srcConnector is not null && srcConnector.Descriptor.Supports(DataEngineering.Connectors.Abstractions.ConnectorCapabilities.Pushdown)
                      && DataEngineering.Transformations.Expressions.SourcePushdown.DialectOf(src.ConnectorKey) is not null && !changeCapture;
        if (canPush)
            pushed = DataEngineering.Transformations.Expressions.SourcePushdown.Where(DataEngineering.Transformations.Expressions.SourcePushdown.DialectOf(src.ConnectorKey)!.Value,
                d.Columns.Where(c => c.Include).Select(c => new DataEngineering.Transformations.Expressions.SourcePushdown.Column(c.SourceName, c.SourceCanonical, c.TargetName.Trim(), c.TargetType, c.Trim)).ToList(), steps);

        // 2. The database's own figures (no COUNT, no scan).
        DataEngineering.Connectors.Abstractions.SourceStatistics? stats = null;
        if (srcConnector is DataEngineering.Connectors.Abstractions.ISourceStatistics ss && !changeCapture)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(45));
                stats = await ss.StatisticsAsync(connections.BuildContext(src, TimeSpan.FromSeconds(45)), d.Source.ObjectPath, d.Source.Query, pushed, cts.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                warnings.Add($"The source's statistics could not be read ({ex.Message}); row figures below are unknown.");
            }
        }
        else if (changeCapture) facts.Add("Change capture reads only the changes since the last run, so the number of rows depends on activity at the source; no estimate is made.");
        else facts.Add($"{srcConnector?.Descriptor.DisplayName ?? src.ConnectorKey} sources do not expose statistics, so row figures are unknown until the first run.");

        var history = (await runs.QueryAsync(new RunQuery { PipelineId = d.Id, Statuses = [RunStatus.Succeeded], Take = 20 }, ct))
            .Where(r => r.Metrics is not null).OrderByDescending(r => r.EndedAt).ToList();
        var last = history.FirstOrDefault();
        StageMetric? LastStage(Func<StageMetric, bool> f) => last?.Metrics!.Stages.FirstOrDefault(f);

        long? tableRows = stats?.Rows;
        long? readRows = stats is null ? null : pushed is not null || d.Source.Query is not null ? stats.EstimatedRows ?? tableRows : tableRows;
        var readBasis = stats is null ? "unknown"
            : pushed is not null || d.Source.Query is not null ? (stats.EstimatedRows is null ? "database statistics (whole table)" : "database estimate") : "database statistics";
        double? rowBytes = stats is { Rows: > 0, Bytes: > 0 } ? (double)stats.Bytes!.Value / stats.Rows!.Value : null;
        if (stats is not null)
        {
            facts.Add(stats.Rows is { } tr ? $"The source table has about {tr:N0} rows ({RunMetricsSummary.Bytes(stats.Bytes ?? 0)} on disk){(stats.StatisticsUpdated is { } at ? $"; statistics last updated {at:yyyy-MM-dd}" : "")}." : "The source's row count is not in its statistics.");
            if (d.LoadMode == LoadMode.Incremental) facts.Add("Incremental: only rows after the stored watermark are read, so the run reads fewer rows than shown here after the first load.");
        }
        stages.Add(new PlanStage(d.Source.Query is null ? $"Read {d.Source.ObjectPath}" : "Read the source query", "Read", srcLoc, tableRows, readRows, readBasis,
            LastRunRows: LastStage(s => s.Kind == "Read")?.RowsOut, LastRunSeconds: LastStage(s => s.Kind == "Read")?.Seconds,
            Note: pushed is null ? "every row is read" : $"WHERE {pushed}"));

        // 3. The steps, in order, with what each is likely to pass on and hold.
        long? est = readRows;          // best estimate, null once unknown
        long? upper = readRows;        // the most rows that can reach this point
        var basis = readBasis;
        var leading = true;
        var notPushed = new List<StepDefinition>();
        var agentMemory = last?.Metrics?.AgentMemoryMb;
        for (var i = 0; i < d.Steps.Count; i++)
        {
            var s = d.Steps[i];
            if (!s.Enabled) continue;
            var name = $"{i + 1}. {(string.IsNullOrWhiteSpace(s.Name) ? s.Kind.ToString() : s.Name)}";
            long? inRows = est, held = null; string note = ""; var warn = false;
            var inUpper = upper;
            switch (s.Kind)
            {
                case StepKind.Filter when leading && pushed is not null && IsPushed(s, d, src.ConnectorKey):
                    note = "applied by the source database as well; the agent re-checks each row";
                    break;
                case StepKind.Filter or StepKind.Rule:
                    if (s.Kind == StepKind.Filter) notPushed.Add(s);
                    est = null; basis = "upper bound"; note = s.Kind == StepKind.Filter ? "runs on the agent; how many rows it keeps is not known before the run" : "may reject rows";
                    break;
                case StepKind.Limit:
                    est = est is null ? null : Math.Min(est.Value, s.Limit ?? 0); upper = upper is null ? s.Limit : Math.Min(upper.Value, s.Limit ?? 0);
                    break;
                case StepKind.Aggregate or StepKind.Pivot:
                    held = inUpper; est = null; basis = "upper bound"; note = "holds one row per group; the number of groups is not known before the run";
                    break;
                case StepKind.Deduplicate:
                    held = inUpper; est = null; basis = "upper bound"; note = s.KeepLast ? "holds one row per key" : "remembers every key it has seen";
                    break;
                case StepKind.Sort or StepKind.Window or StepKind.Python:
                    held = inUpper; note = "holds every input row in memory before passing any on";
                    break;
                case StepKind.Lookup:
                {
                    var other = await OtherRowsAsync(s.Other, scope, ct);
                    held = other.Rows; note = other.Rows is null ? $"holds the table {s.Other?.ObjectPath} in memory ({other.Note})" : $"holds {s.Other?.ObjectPath} in memory: about {other.Rows:N0} rows ({other.Note})";
                    if (s.JoinType == JoinType.Inner) { est = null; basis = "upper bound"; }
                    break;
                }
                case StepKind.Union:
                {
                    var other = await OtherRowsAsync(s.Other, scope, ct);
                    est = est is null || other.Rows is null ? null : est + other.Rows; upper = upper is null || other.Rows is null ? null : upper + other.Rows;
                    note = $"adds the rows of {s.Other?.ObjectPath}{(other.Rows is null ? "" : $" (about {other.Rows:N0})")}";
                    break;
                }
                case StepKind.Split or StepKind.Unpivot:
                    est = null; upper = null; basis = "unknown"; note = "can produce several rows per input row";
                    break;
                case StepKind.AiEnrich:
                    note = "each distinct text is sent to the language model once";
                    break;
            }
            if (s.Kind != StepKind.Filter) leading = false;
            if (held is { } h && h > DataEngineering.Transformations.Steps.SchemaFlow.MaxBlockingRows)
            {
                warn = true;
                warnings.Add($"Step {name} may hold up to {h:N0} rows, more than the agent's limit of {DataEngineering.Transformations.Steps.SchemaFlow.MaxBlockingRows:N0}; the run would stop there.");
            }
            long? heldBytes = held is { } hb && rowBytes is { } rb ? (long)(hb * rb * 2.5) : null;   // in .NET a value takes more room than on disk
            if (heldBytes is { } bytes && agentMemory is { } mem && bytes > mem * 1_048_576L / 2)
            {
                warn = true;
                warnings.Add($"Step {name} may need about {RunMetricsSummary.Bytes(bytes)} of memory, more than half of the {mem:N0} MB the agent reported.");
            }
            var lastStep = LastStage(m => m.Kind == "Step" && m.Name == name);
            stages.Add(new PlanStage(name, "Step", "Agent", inRows, est, est is null ? basis : readBasis, held, heldBytes, lastStep?.RowsOut, lastStep?.Seconds, note, warn));
        }
        var dstName = dst is null ? "the destination" : $"{(dstLoc == "Destination" || string.IsNullOrWhiteSpace(d.Target.Schema) ? "" : d.Target.Schema + ".")}{d.Target.Table} on {dst.Name}";
        stages.Add(new PlanStage($"Write to {dstName}", "Load", dstLoc, est, est, est is null ? basis : readBasis,
            LastRunRows: LastStage(s => s.Kind == "Load")?.RowsOut, LastRunSeconds: LastStage(s => s.Kind == "Load")?.Seconds,
            Note: d.Target.WriteMode switch
            {
                WriteMode.Upsert => "rows are staged, then merged on the key when the run commits",
                WriteMode.History => "rows are staged, then compared with the current versions when the run commits",
                _ => $"{d.Target.WriteMode}, in batches inside one transaction",
            }));

        // 4. The ways this pipeline can run here.
        var strategies = new List<PlanStrategy>();
        var rate = MeasuredRate(history);
        double? Eta(long? rows) => rows is null || rate is null ? null : rows.Value / rate.Value;
        var etaBasis = rate is null ? null : $"estimate: the rows above at the {rate:N0} rows/s measured over the last {Math.Min(history.Count, 5)} run(s)";

        strategies.Add(new PlanStrategy("agent", "Stream through the agent", "Source database → agent → destination database",
            Available: true, Current: !d.RunInDatabase && pushed is null, Recommended: false,
            Benefit: "Every step type works, including lookups across databases, AI and Python steps.",
            Cost: readRows is { } rr ? $"About {rr:N0} rows cross the network twice (source to agent, agent to destination)." : "Every row read crosses the network twice.",
            Assumptions: ["Reading, the steps and writing run at the same time on one agent; the slowest of them sets the pace."],
            Blockers: [], Eta(readRows), etaBasis));

        var pushBlockers = new List<string>();
        if (!canPush) pushBlockers.Add(changeCapture ? "Change capture reads the database's change log, not a filtered table." : $"{srcConnector?.Descriptor.DisplayName ?? src.ConnectorKey} sources do not accept filters from the pipeline.");
        foreach (var f in notPushed)
            pushBlockers.Add($"Filter '{(string.IsNullOrWhiteSpace(f.Name) ? f.Expression : f.Name)}' comes after other steps or uses an expression the source cannot evaluate exactly, so it runs on the agent only.");
        strategies.Add(new PlanStrategy("source", "Filter at the source, transform on the agent", "Source database (filters) → agent (other steps) → destination database",
            Available: canPush && pushed is not null, Current: !d.RunInDatabase && pushed is not null, Recommended: false,
            Benefit: pushed is null ? "Nothing in this design can be filtered at the source yet." : stats?.Rows is { } all && readRows is { } part && all > 0
                ? $"The source returns about {part:N0} of {all:N0} rows ({RunMetricsSummary.Pct((double)part / all)}), so less data crosses the network." : "The source returns only the rows that pass the leading filters.",
            Cost: "The source database does the filtering; an index on the filtered columns keeps that cheap.",
            Assumptions: ["Only leading filters (and incremental watermarks) are sent; every row is still checked again on the agent, so the result is identical."],
            Blockers: pushBlockers, pushed is null ? null : Eta(readRows), etaBasis));

        var sameDb = d.Source.ConnectionId == d.Target.ConnectionId;
        var inDbBlockers = new List<string>();
        if (!sameDb) inDbBlockers.Add("The source and the destination are different connections, so the destination database cannot read the source.");
        else
        {
            var answer = DataEngineering.Compiler.PipelineCompiler.InDatabase(d, src.ConnectorKey, dst?.ConnectorKey ?? "");
            inDbBlockers.AddRange(answer.Reasons);
        }
        strategies.Add(new PlanStrategy("in-database", "Run inside the destination database", "Destination database only (one INSERT … SELECT)",
            Available: inDbBlockers.Count == 0, Current: d.RunInDatabase, Recommended: false,
            Benefit: "No rows leave the database: nothing crosses the network and the agent holds nothing.",
            Cost: "All the work runs on the database server inside one transaction.",
            Assumptions: ["Available only when the design translates exactly into the database's SQL; the plan's SQL can be reviewed before saving."],
            Blockers: inDbBlockers));

        var dateCols = d.Columns.Where(c => c.Include && c.TargetType.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset).Select(c => c.TargetName).ToList();
        var partBlockers = new List<string>();
        if (dateCols.Count == 0) partBlockers.Add("The output has no date column to split the load by.");
        if (d.Branches.Any(b => b.Enabled)) partBlockers.Add("Pipelines with branches load several tables and cannot be split by date.");
        if (d.Target.WriteMode is WriteMode.History or WriteMode.Recreate) partBlockers.Add($"Write mode {d.Target.WriteMode} cannot load one date range at a time.");
        strategies.Add(new PlanStrategy("partitioned", "Load by date range (backfill)", "Several ordinary runs, each loading one date range",
            Available: partBlockers.Count == 0, Current: false, Recommended: false,
            Benefit: "Each range commits on its own, so a failure repeats one range instead of the whole load, and ranges can run side by side on the agents in the pool.",
            Cost: "Each range reads the source separately; without an index on the date column each read scans the table.",
            Assumptions: [$"Uses Backfill on the pipeline page with column {(d.PartitionColumn ?? dateCols.FirstOrDefault() ?? "(a date column)")}.", "Each range is a normal run on one agent; there is no distributed query engine."],
            Blockers: partBlockers));

        // 5. Recommendations: only from the figures above.
        var big = readRows is > 100_000;
        if (strategies.Single(x => x.Key == "in-database") is { Available: true, Current: false } && (big || readRows is null))
        {
            advice.Add("Turn on \"Run inside the database\" (Load policy): every step of this design translates exactly into the database's SQL, so no rows need to leave it.");
            strategies[2] = strategies[2] with { Recommended = true };
        }
        else if (notPushed.Count > 0 && canPush)
        {
            advice.Add($"Move filter '{(string.IsNullOrWhiteSpace(notPushed[0].Name) ? notPushed[0].Expression : notPushed[0].Name)}' to the top of the steps if it only uses source columns: the source would then skip those rows instead of sending them.");
            strategies[1] = strategies[1] with { Recommended = true };
        }
        else if (pushed is not null) strategies[1] = strategies[1] with { Recommended = true };
        else strategies[0] = strategies[0] with { Recommended = true };
        if (readRows is > PartitionAdviceRows && partBlockers.Count == 0)
            advice.Add($"About {readRows:N0} rows: for the first load consider a backfill by {(d.PartitionColumn ?? dateCols[0])}, so a failure repeats one range instead of everything.");
        if (pushed is not null && stats is not null && stats.Indexes.Count > 0 && !PushedColumnsIndexed(pushed, stats.Indexes))
            advice.Add("No index starts with a column the source filter uses; the source scans the whole table to apply it.");
        if (last?.Metrics is { } lm && lm.Stages.FirstOrDefault(x => x.Kind == "Commit" && x.Name == "Commit the destination") is { } commit && lm.TotalSeconds > 5 && commit.Seconds > lm.TotalSeconds * 0.4)
            advice.Add($"In the last run, committing took {RunMetricsSummary.Secs(commit.Seconds)} of {RunMetricsSummary.Secs(lm.TotalSeconds)} ({commit.Note}).");
        if (last?.Metrics is { } am) facts.Add($"The agent that ran it last reported {am.AgentProcessors} CPU cores and {am.AgentMemoryMb:N0} MB of memory; its peak was {am.AgentPeakMemoryMb:N0} MB.");

        return new ExecutionPlanEstimate(stages, strategies, facts, warnings, advice, pushed, stats?.Rows, stats?.Bytes,
            stats?.Indexes.Select(i => $"{i.Name} ({string.Join(", ", i.Columns)}){(i.Unique ? " unique" : "")}{(i.Clustered ? " clustered" : "")}").ToList() ?? [],
            last?.Id, DateTimeOffset.UtcNow);
    }

    private static bool IsPushed(StepDefinition s, PipelineDefinition d, string connectorKey)
    {
        var dialect = DataEngineering.Transformations.Expressions.SourcePushdown.DialectOf(connectorKey);
        if (dialect is null) return false;
        var cols = d.Columns.Where(c => c.Include).Select(c => new DataEngineering.Transformations.Expressions.SourcePushdown.Column(c.SourceName, c.SourceCanonical, c.TargetName.Trim(), c.TargetType, c.Trim)).ToList();
        return DataEngineering.Transformations.Expressions.SourcePushdown.Where(dialect.Value, cols, [s]) is not null;
    }

    private static bool PushedColumnsIndexed(string where, IReadOnlyList<DataEngineering.Connectors.Abstractions.SourceIndex> indexes) =>
        indexes.Any(i => i.Columns.Count > 0 && (where.Contains($"[{i.Columns[0]}]", StringComparison.OrdinalIgnoreCase) || where.Contains($"\"{i.Columns[0]}\"", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Rows per second over the last runs: the slower of reading and writing, which sets the pace when they overlap.</summary>
    private static double? MeasuredRate(IReadOnlyList<RunRecord> history)
    {
        var rates = history.Take(5).Select(r => r.Metrics!).Where(m => m.ExecutionLocation == "Agent").Select(m =>
        {
            var read = m.Stages.FirstOrDefault(s => s.Kind == "Read");
            return read is { RowsIn: > 10_000 } && m.TotalSeconds > 0 ? read.RowsIn / m.TotalSeconds : (double?)null;
        }).Where(x => x is not null).Select(x => x!.Value).ToList();
        return rates.Count == 0 ? null : rates.Order().ElementAt(rates.Count / 2);
    }

    private async Task<(long? Rows, string Note)> OtherRowsAsync(OtherSource? other, Platform.ProjectScope scope, CancellationToken ct)
    {
        if (other is null) return (null, "unknown");
        if (other.BranchId is not null) return (null, "another line of this pipeline");
        var c = await connectionStore.GetAsync(other.ConnectionId, ct);
        if (c is null || !scope.CanOpen(c.ProjectId) || !registry.TryGet(c.ConnectorKey, out var conn) || conn is not DataEngineering.Connectors.Abstractions.ISourceStatistics ss)
            return (null, "no statistics for this source");
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            var st = await ss.StatisticsAsync(connections.BuildContext(c, TimeSpan.FromSeconds(30)), other.ObjectPath, null, null, cts.Token);
            return (st.Rows, "database statistics");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { return (null, "statistics unavailable: " + ex.Message); }
    }
}
