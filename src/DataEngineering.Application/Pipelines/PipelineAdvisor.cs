using DataEngineering.Domain;
using DataEngineering.Transformations.Expressions;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.Pipelines;

/// <summary>The typed changes the advisor can make. Each one is applied by code in this file, never by generated code.</summary>
public enum AdviceKind { MoveFilterUp, ExcludeColumns, RunInDatabase, RemoveStep, ReuseColumn, Incremental }

/// <param name="Id">Stable for the same design: kind plus the step or columns it touches.</param>
/// <param name="Evidence">What was measured or read, in words; every advice carries some.</param>
/// <param name="Comparable">True when running both designs on the same sample rows must give the same output.</param>
public sealed record Advice(string Id, AdviceKind Kind, string Title, string Evidence, string Impact, string Change, bool Comparable,
    Guid? StepId = null, int? ToIndex = null, IReadOnlyList<string>? Columns = null, string? Column = null);

public sealed record AdviceOutcome(string Message, int Version, bool Deployed);

/// <summary>A version's runs next to the version before it, for the before/after view of an applied change.</summary>
public sealed record VersionRunStats(int Version, int Runs, double? MedianSeconds, double? MedianRowsRead, double? MedianRowsWritten, long? PeakMemoryMb);

/// <summary>
/// Reviews a saved pipeline design for changes that make it cheaper without changing its result, using evidence:
/// the design itself (where each column goes, which steps can move), the last measured runs, and the optimizer's plan.
/// Every advice is a typed change with a preview on the same sample rows; applying saves a new version (it goes live
/// at once only in Development, as any save does), and any earlier version can be restored.
/// </summary>
public sealed class PipelineAdvisor(IConnectionRepository connectionStore, IPipelineVersionRepository versions, IRunRepository runs, PipelineAppService pipelines,
    ExecutionPlanner planner, Operations.DeploymentAppService deployments, AccessGuard guard, AuditWriter audit)
{
    /// <summary>Steps a filter may move in front of: each passes every row on (or drops some) and keeps the columns the filter reads unchanged.</summary>
    private static readonly HashSet<StepKind> Commuting = [StepKind.Derive, StepKind.Select, StepKind.Convert, StepKind.Clean, StepKind.NullHandling, StepKind.Merge,
        StepKind.Filter, StepKind.Sort, StepKind.Lookup, StepKind.AiEnrich, StepKind.Score, StepKind.Area];
    private static readonly HashSet<StepKind> Expensive = [StepKind.Lookup, StepKind.AiEnrich, StepKind.Score, StepKind.Sort, StepKind.Area];

    public async Task<IReadOnlyList<Advice>> AdviseAsync(Guid pipelineId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct);
        var history = (await runs.QueryAsync(new RunQuery { PipelineId = p.Id, Statuses = [RunStatus.Succeeded], Take = 10 }, ct)).OrderByDescending(r => r.EndedAt).ToList();
        ExecutionPlanEstimate? plan = null;
        try { plan = await planner.PlanAsync(p, ct); } catch (AppException) { /* advice that needs the plan is skipped */ }
        var source = await connectionStore.GetAsync(p.Source.ConnectionId, ct);
        return Advise(p, history.FirstOrDefault(r => r.Metrics is not null), plan, source?.ConnectorKey);
    }

    public static List<Advice> Advise(PipelineDefinition p, RunRecord? last, ExecutionPlanEstimate? plan, string? sourceKey)
    {
        var advice = new List<Advice>();
        var flow = PipelineAppService.AnalyzeFlow(p);
        if (!flow.Ok) return advice;
        var metrics = last?.Metrics;
        StageMetric? Stage(int index, StepDefinition s) => metrics?.Stages.FirstOrDefault(m => m.Kind == "Step" && m.Name == $"{index + 1}. {(string.IsNullOrWhiteSpace(s.Name) ? s.Kind.ToString() : s.Name)}");

        // 1. A filter placed after steps it does not depend on: moved up, it runs before them, and (at the top) the source applies it.
        var firstMovable = p.Steps.FindIndex(s => s.Enabled && s.Kind != StepKind.Filter);
        if (firstMovable >= 0)
            for (var i = firstMovable + 1; i < p.Steps.Count; i++)
            {
                var f = p.Steps[i];
                if (!f.Enabled || f.Kind != StepKind.Filter || string.IsNullOrWhiteSpace(f.Expression)) continue;
                var to = MoveTarget(p, flow, i);
                if (to is null) continue;
                var moved = Copy(p);
                var step = moved.Steps[i]; moved.Steps.RemoveAt(i); moved.Steps.Insert(to.Value, step);
                if (!SameOutput(flow, PipelineAppService.AnalyzeFlow(moved))) continue;
                var jumped = p.Steps.Skip(to.Value).Take(i - to.Value).Where(s => s.Enabled).ToList();
                var evidence = new List<string>();
                var label = string.IsNullOrWhiteSpace(f.Name) ? f.Expression! : f.Name;
                if (Stage(i, f) is { RowsIn: > 0 } m)
                    evidence.Add($"In the last run it kept {m.RowsOut:N0} of {m.RowsIn:N0} rows ({RunMetricsSummary.Pct((double)m.RowsOut / m.RowsIn)}), after {string.Join(", ", jumped.Select(Label))} had already handled all {m.RowsIn:N0}.");
                var pushable = Pushes(moved, p, sourceKey);
                if (pushable) evidence.Add("At the top it can be sent to the source database, which then returns only the rows that pass.");
                else if (Stage(i, f) is { RowsIn: > 0 } kept && kept.RowsOut >= kept.RowsIn * 0.95) continue;   // it removes almost nothing: no gain to report
                if (evidence.Count == 0 && !jumped.Any(s => Expensive.Contains(s.Kind))) continue;   // nothing measurable to gain
                if (evidence.Count == 0) evidence.Add($"It reads only columns that {string.Join(", ", jumped.Select(Label))} leave unchanged.");
                advice.Add(new($"move:{f.Id}:{to}", AdviceKind.MoveFilterUp, $"Filter earlier: move '{label}' up {i - to.Value} place(s)",
                    string.Join(" ", evidence),
                    pushable ? "Fewer rows are read from the source and pass through the steps." : $"Fewer rows reach {string.Join(", ", jumped.Where(s => Expensive.Contains(s.Kind)).Select(Label).DefaultIfEmpty("the steps it skips"))}.",
                    $"Move step '{label}' from position {i + 1} to position {to + 1}. The output is the same, because the steps it moves past do not change the columns it reads ({string.Join(", ", Used(f, Input(flow, p, i)))}).",
                    Comparable: true, StepId: f.Id, ToIndex: to));
            }

        // 2. Columns read from the source that no step uses and that never reach the destination.
        if (!p.Branches.Any(b => b.Enabled))
        {
            var protectedCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (p.WatermarkColumn is { } wm) protectedCols.Add(wm);
            if (p.PartitionColumn is { } pc) protectedCols.Add(pc);
            foreach (var k in p.Target.KeyColumns) protectedCols.Add(k);
            var unused = new List<ColumnMapping>();
            foreach (var c in p.Columns.Where(c => c.Include && !c.IsKey && !protectedCols.Contains(c.TargetName.Trim())))
            {
                if (flow.Final.Any(x => string.Equals(x.Name, c.TargetName.Trim(), StringComparison.OrdinalIgnoreCase))) continue;
                var without = Copy(p);
                without.Columns.Single(x => x.SourceName == c.SourceName && x.TargetName == c.TargetName).Include = false;
                foreach (var u in unused) without.Columns.Single(x => x.SourceName == u.SourceName && x.TargetName == u.TargetName).Include = false;
                if (SameOutput(flow, PipelineAppService.AnalyzeFlow(without)) && Compiler.PipelineCompiler.Validate(without).Count() == 0) unused.Add(c);
            }
            if (unused.Count > 0)
            {
                var names = unused.Select(c => c.SourceName).ToList();
                var dropper = p.Steps.Where(s => s.Enabled && s.Kind is StepKind.Select or StepKind.Aggregate or StepKind.Pivot).Select(Label).FirstOrDefault();
                advice.Add(new($"exclude:{string.Join(",", names.Order(StringComparer.OrdinalIgnoreCase))}", AdviceKind.ExcludeColumns,
                    $"Stop reading {names.Count} column(s) that never reach the destination",
                    $"{string.Join(", ", names)} {(names.Count == 1 ? "is" : "are")} read from the source but no step uses {(names.Count == 1 ? "it" : "them")}{(dropper is null ? "" : $", and {dropper} drops {(names.Count == 1 ? "it" : "them")}")}. Without {(names.Count == 1 ? "it" : "them")} the output has exactly the same columns.",
                    $"{names.Count} of {p.Columns.Count(c => c.Include)} source columns are no longer read or moved.",
                    $"Untick {string.Join(", ", names)} in the column mapping.", Comparable: true, Columns: names));
            }
        }

        // 3. The whole design runs inside the destination database (the optimizer checked it translates exactly).
        if (plan?.Strategies.FirstOrDefault(s => s.Key == "in-database") is { Available: true, Current: false } && !p.RunInDatabase)
        {
            var rows = plan.Stages.FirstOrDefault(s => s.Kind == "Read")?.RowsOut;
            advice.Add(new("in-database", AdviceKind.RunInDatabase, "Run it inside the database",
                $"The source and the destination are the same database, and every step translates exactly into its SQL (checked by the compiler).{(rows is { } r ? $" The source's statistics put the rows to read at about {r:N0}." : "")}{(metrics is { TotalSeconds: > 0 } lm ? $" The last run took {RunMetricsSummary.Secs(lm.TotalSeconds)} through the agent." : "")}",
                "No rows leave the database: nothing crosses the network and the agent holds nothing. In the 1M-row SQL Server benchmark on the test machine it was 3x faster than streaming through the agent.",
                "Turn on \"Run inside the database when possible\" (Load policy).", Comparable: false));
        }

        // 4. Redundant steps: an exact repeat of the step before it, or a sort whose order the next step does not keep.
        var enabled = p.Steps.Select((s, i) => (s, i)).Where(x => x.s.Enabled).ToList();
        for (var k = 1; k < enabled.Count; k++)
        {
            var (prev, _) = enabled[k - 1];
            var (cur, ci) = enabled[k];
            string? why = null;
            if (cur.Kind == prev.Kind && Settings(cur) == Settings(prev) && cur.Kind is not (StepKind.Sql or StepKind.Python or StepKind.Union or StepKind.Limit))
                why = $"It repeats {Label(prev)} with the same settings, so it changes nothing.";
            else if (prev.Kind == StepKind.Sort && cur.Kind is StepKind.Aggregate or StepKind.Pivot)
            { why = $"{Label(cur)} groups the rows right after it, so the order {Label(prev)} produces is not kept."; cur = prev; ci = enabled[k - 1].i; }
            if (why is null) continue;
            var without = Copy(p); without.Steps.RemoveAt(ci);
            if (!SameOutput(flow, PipelineAppService.AnalyzeFlow(without))) continue;
            var held = Stage(ci, cur) is { HeldRows: > 0 } hm ? $" In the last run it held {hm.HeldRows:N0} rows in memory." : "";
            advice.Add(new($"remove:{cur.Id}", AdviceKind.RemoveStep, $"Remove step '{Label(cur)}'", why + held,
                cur.Kind == StepKind.Sort ? "One fewer step that holds every row in memory." : "One step fewer per row.",
                $"Delete step {ci + 1} ('{Label(cur)}').", Comparable: true, StepId: cur.Id));
        }

        // 5. The same calculation written twice: the second one reads the first result instead.
        for (var a = 0; a < p.Steps.Count; a++)
        {
            var first = p.Steps[a];
            if (!first.Enabled || first.Kind != StepKind.Derive || string.IsNullOrWhiteSpace(first.Expression) || string.IsNullOrWhiteSpace(first.OutputColumn)) continue;
            for (var b = a + 1; b < p.Steps.Count; b++)
            {
                var second = p.Steps[b];
                if (!second.Enabled || second.Kind != StepKind.Derive || second.OutputColumn == first.OutputColumn || Normalize(second.Expression) != Normalize(first.Expression)) continue;
                if (Normalize(second.Expression) == Normalize($"[{first.OutputColumn}]")) continue;
                var reuse = Copy(p); reuse.Steps[b].Expression = $"[{first.OutputColumn}]";
                if (!SameOutput(flow, PipelineAppService.AnalyzeFlow(reuse))) continue;
                // Only when nothing between them changes the inputs or the first result.
                var inputs = Used(first, Input(flow, p, a)).Append(first.OutputColumn!).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!Unchanged(flow, p, a + 1, b, inputs)) continue;
                advice.Add(new($"reuse:{second.Id}", AdviceKind.ReuseColumn, $"Reuse {first.OutputColumn} in '{Label(second)}'",
                    $"'{Label(second)}' calculates {second.Expression} again; step {a + 1} already put that result in {first.OutputColumn}, and nothing in between changes it.",
                    "The calculation runs once per row instead of twice.", $"Set the expression of step {b + 1} to [{first.OutputColumn}].", Comparable: true, StepId: second.Id, Column: first.OutputColumn));
                break;
            }
        }

        // 6. A full reload that keeps a key: when a change-date column exists, only changed rows need to be read.
        var keys = Compiler.PipelineCompiler.KeyColumns(p);
        if (p.LoadMode == LoadMode.Full && p.Target.WriteMode == WriteMode.Replace && keys.Count > 0 && !p.Branches.Any(b => b.Enabled))
        {
            var candidates = p.Columns.Where(c => c.Include && c.TargetType.Type is CanonicalType.DateTime or CanonicalType.DateTimeOffset && DataEngineering.Transformations.Watermarks.IsSupported(c.TargetType.Type)
                                                  && ChangeWords.Any(w => c.SourceName.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
            if (candidates.FirstOrDefault() is { } wc && last is { RowsRead: > 10_000 })
                advice.Add(new($"incremental:{wc.TargetName.Trim()}", AdviceKind.Incremental, $"Load only changed rows (incremental on {wc.TargetName.Trim()})",
                    $"Every run reads the whole source: the last one read {last.RowsRead:N0} rows. The rows have a key ({string.Join(", ", keys)}) and a change-date column ({wc.SourceName}).",
                    "After one full load, each run reads only rows whose change date is later than the last one loaded.",
                    $"Load mode Full → Incremental on {wc.TargetName.Trim()}; write mode Replace → Upsert on {string.Join(", ", keys)}. Rows deleted at the source are no longer removed from the destination.",
                    Comparable: false, Column: wc.TargetName.Trim()));
        }
        return advice;
    }

    private static readonly string[] ChangeWords = ["modif", "updat", "chang", "last_", "lastedit", "timestamp", "rowversion"];

    private static string Label(StepDefinition s) => string.IsNullOrWhiteSpace(s.Name) ? s.Kind.ToString() : s.Name;
    private static string Normalize(string? e) => string.Concat((e ?? "").Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();
    private static string Settings(StepDefinition s)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<StepDefinition>(System.Text.Json.JsonSerializer.Serialize(s))!;
        copy.Id = Guid.Empty; copy.Name = ""; copy.GroupId = null; copy.GroupVersion = null;
        return System.Text.Json.JsonSerializer.Serialize(copy);
    }

    public static PipelineDefinition Copy(PipelineDefinition p) =>
        System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(System.Text.Json.JsonSerializer.Serialize(p))!;

    /// <summary>The columns entering step <paramref name="index"/> (0-based). The flow has one entry per step, disabled ones included.</summary>
    private static IReadOnlyList<FlowColumn> Input(FlowResult flow, PipelineDefinition p, int index) =>
        index == 0 ? Compiler.PipelineCompiler.StartColumns(p) : flow.Steps[index - 1].Output;

    private static IReadOnlyList<string> Used(StepDefinition s, IReadOnlyList<FlowColumn> input)
    {
        try { return Expression.Compile(s.Expression ?? "", input.Select(c => new ExprColumn(c.Name, c.Type)).ToList()).Columns; }
        catch (Exception) { return []; }
    }

    /// <summary>The furthest place (lowest index) the filter at <paramref name="i"/> can move to with an unchanged result.</summary>
    private static int? MoveTarget(PipelineDefinition p, FlowResult flow, int i)
    {
        var used = Used(p.Steps[i], Input(flow, p, i)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (used.Count == 0) return null;
        int? to = null;
        for (var j = i - 1; j >= 0; j--)
        {
            var s = p.Steps[j];
            if (!s.Enabled) { continue; }
            if (!Commuting.Contains(s.Kind)) break;
            if (s.Kind == StepKind.Filter) { to = j; continue; }
            if (!Unchanged(flow, p, j, j + 1, used)) break;
            to = j;
        }
        // Leading filters stay first; a filter already directly after them gains nothing.
        if (to is null) return null;
        while (to < i && p.Steps[to.Value] is { Enabled: true, Kind: StepKind.Filter }) to++;
        return to < i ? to : null;
    }

    /// <summary>True when steps [from, to) (0-based) leave the named columns present with the same lineage and type.</summary>
    private static bool Unchanged(FlowResult flow, PipelineDefinition p, int from, int to, IReadOnlySet<string> names)
    {
        for (var j = from; j < to; j++)
        {
            if (!p.Steps[j].Enabled) continue;
            var before = Input(flow, p, j);
            var after = flow.Steps[j].Output;
            foreach (var n in names)
            {
                var a = before.FirstOrDefault(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase));
                var b = after.FirstOrDefault(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase));
                if (a is null || b is null || a.Type != b.Type || !a.Ops.SequenceEqual(b.Ops) || !a.Sources.SequenceEqual(b.Sources)) return false;
            }
        }
        return true;
    }

    private static bool SameOutput(FlowResult a, FlowResult b) =>
        b.Ok && a.Final.Count == b.Final.Count && a.Final.Zip(b.Final).All(x => x.First.Name == x.Second.Name && x.First.Type == x.Second.Type);

    private static bool Pushes(PipelineDefinition after, PipelineDefinition before, string? sourceKey)
    {
        var dialect = SourcePushdown.DialectOf(sourceKey ?? "");
        if (dialect is null) return false;
        List<SourcePushdown.Column> Cols(PipelineDefinition d) => d.Columns.Where(c => c.Include).Select(c => new SourcePushdown.Column(c.SourceName, c.SourceCanonical, c.TargetName.Trim(), c.TargetType, c.Trim)).ToList();
        var a = SourcePushdown.Where(dialect.Value, Cols(after), after.Steps.Where(s => s.Enabled));
        var b = SourcePushdown.Where(dialect.Value, Cols(before), before.Steps.Where(s => s.Enabled));
        return a is not null && a != b;
    }

    /// <summary>The design with the advice applied (nothing is saved).</summary>
    public static PipelineDefinition Apply(PipelineDefinition p, Advice a)
    {
        var d = Copy(p);
        switch (a.Kind)
        {
            case AdviceKind.MoveFilterUp:
            {
                var i = d.Steps.FindIndex(s => s.Id == a.StepId);
                var s = d.Steps[i]; d.Steps.RemoveAt(i); d.Steps.Insert(a.ToIndex!.Value, s);
                break;
            }
            case AdviceKind.ExcludeColumns:
                foreach (var c in d.Columns.Where(c => c.Include && a.Columns!.Contains(c.SourceName))) c.Include = false;
                break;
            case AdviceKind.RunInDatabase: d.RunInDatabase = true; break;
            case AdviceKind.RemoveStep: d.Steps.RemoveAll(s => s.Id == a.StepId); break;
            case AdviceKind.ReuseColumn: d.Steps.Single(s => s.Id == a.StepId).Expression = $"[{a.Column}]"; break;
            case AdviceKind.Incremental:
                d.LoadMode = LoadMode.Incremental; d.WatermarkColumn = a.Column;
                d.Target.WriteMode = WriteMode.Upsert; d.Target.KeyColumns = Compiler.PipelineCompiler.KeyColumns(d).ToList();
                break;
            default: throw new ValidationException("Unknown change.");
        }
        return d;
    }

    private async Task<(PipelineDefinition P, Advice A)> CurrentAsync(Guid pipelineId, string adviceId, CancellationToken ct)
    {
        var p = await pipelines.GetAsync(pipelineId, ct);
        var a = (await AdviseAsync(pipelineId, ct)).FirstOrDefault(x => x.Id == adviceId) ?? throw new ValidationException("That advice no longer applies to this pipeline; check it again.");
        return (p, a);
    }

    /// <summary>Both designs on the same sample rows. Not available for changes whose output is meant to differ (incremental) or that move work into the database.</summary>
    public async Task<DesignComparison> PreviewAsync(Guid pipelineId, string adviceId, int rows = 1000, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        var (p, a) = await CurrentAsync(pipelineId, adviceId, ct);
        if (!a.Comparable) throw new ValidationException("This change is not checked on sample rows: " + (a.Kind == AdviceKind.Incremental ? "it changes which rows each run reads." : "the database runs it, so there is nothing to run here."));
        return await pipelines.CompareAsync(p, Apply(p, a), rows, ct);
    }

    /// <summary>Saves the changed design as a new version with a note. A comparable change is checked on sample rows first and refused if the output differs.</summary>
    public async Task<AdviceOutcome> ApplyAsync(Guid pipelineId, string adviceId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var (p, a) = await CurrentAsync(pipelineId, adviceId, ct);
        var changed = Apply(p, a);
        if (a.Comparable)
        {
            var check = await pipelines.CompareAsync(p, changed, 1000, ct);
            if (!check.Identical) throw new ValidationException($"Not applied: on {check.SourceRows:N0} sample rows the output changed ({Describe(check)}).");
        }
        var from = p.CurrentVersion;
        var saved = await pipelines.SaveAsync(changed, ct);
        if (!saved.NewVersion) return new("Nothing changed: the design was already like this.", saved.Version, false);
        await NoteAsync(p.Id, saved.Version, $"Advisor: {a.Title} (from version {from})", ct);
        var live = await deployments.AutoDeployAsync(saved, $"advisor change applied (Development): {a.Title}", ct);
        await audit.WriteAsync(user.UserName, "pipeline.advice", p.Name, $"{a.Title}; version {from} → {saved.Version}{(live ? "; deployed (Development)" : "; not deployed")}", ct: ct);
        return new(live ? $"Saved as version {saved.Version} and deployed (Development)." : $"Saved as version {saved.Version}. It is not deployed: deploy it from Deployments when ready.", saved.Version, live);
    }

    /// <summary>Saves an earlier version's design as a new version (nothing is deleted).</summary>
    public async Task<AdviceOutcome> RestoreAsync(Guid pipelineId, int version, CancellationToken ct = default, DateTimeOffset? expectedRevision = null)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct);
        var v = (await versions.ListAsync(pipelineId, ct)).FirstOrDefault(x => x.Version == version) ?? throw new NotFoundException($"Version {version} does not exist.");
        if (v.DesignJson is null) throw new ValidationException($"Version {version} was saved before designs were kept with versions, so it cannot be restored.");
        var old = System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(v.DesignJson, Operations.DesignJson.Options)!;
        old.Id = p.Id; old.Name = p.Name; old.ProjectId = p.ProjectId;
        var saved = await pipelines.SaveAsync(old, ct, expectedRevision);
        if (!saved.NewVersion) return new($"The current design is already the same as version {version}.", saved.Version, false);
        await NoteAsync(p.Id, saved.Version, $"Restored version {version}", ct);
        var live = await deployments.AutoDeployAsync(saved, $"restored version {version} (Development)", ct);
        await audit.WriteAsync(user.UserName, "pipeline.restore", p.Name, $"version {version} restored as version {saved.Version}{(live ? "; deployed (Development)" : "; not deployed")}", ct: ct);
        return new(live ? $"Version {version} restored as version {saved.Version} and deployed (Development)." : $"Version {version} restored as version {saved.Version}. It is not deployed: deploy it from Deployments when ready.", saved.Version, live);
    }

    /// <summary>Succeeded runs of each version, so a change can be compared with the version before it.</summary>
    public async Task<IReadOnlyList<VersionRunStats>> VersionStatsAsync(Guid pipelineId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        await pipelines.GetAsync(pipelineId, ct);
        var all = await runs.QueryAsync(new RunQuery { PipelineId = pipelineId, Statuses = [RunStatus.Succeeded], Take = 500 }, ct);
        static double? Median(IEnumerable<double> xs) { var l = xs.Order().ToList(); return l.Count == 0 ? null : l.Count % 2 == 1 ? l[l.Count / 2] : (l[l.Count / 2 - 1] + l[l.Count / 2]) / 2; }
        return all.GroupBy(r => r.Version).OrderByDescending(g => g.Key).Select(g =>
        {
            var last = g.OrderByDescending(r => r.EndedAt).Take(5).ToList();
            return new VersionRunStats(g.Key, g.Count(),
                Median(last.Where(r => r.StartedAt is not null && r.EndedAt is not null).Select(r => (r.EndedAt!.Value - r.StartedAt!.Value).TotalSeconds)),
                Median(last.Select(r => (double)r.RowsRead)), Median(last.Select(r => (double)r.RowsWritten)),
                last.Select(r => r.Metrics?.AgentPeakMemoryMb).Max());
        }).ToList();
    }

    private async Task NoteAsync(Guid pipelineId, int version, string note, CancellationToken ct)
    {
        if ((await versions.ListAsync(pipelineId, ct)).FirstOrDefault(x => x.Version == version) is { } v) { v.ChangeNote = note; await versions.SaveAsync(v, ct); }
    }

    public static string Describe(DesignComparison c)
    {
        var parts = new List<string>();
        if (c.ColumnChanges.Count > 0) parts.Add(string.Join("; ", c.ColumnChanges));
        else if (!c.SameColumns) parts.Add("the columns are in a different order");
        if (c.OnlyBefore > 0) parts.Add($"{c.OnlyBefore:N0} row(s) only in the current output");
        if (c.OnlyAfter > 0) parts.Add($"{c.OnlyAfter:N0} row(s) only in the changed output");
        if (c.BeforeRejected != c.AfterRejected) parts.Add($"rejected rows {c.BeforeRejected:N0} → {c.AfterRejected:N0}");
        return parts.Count == 0 ? "identical" : string.Join("; ", parts);
    }
}
