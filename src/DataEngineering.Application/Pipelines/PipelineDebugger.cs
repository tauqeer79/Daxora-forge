using DataEngineering.Domain;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.Pipelines;

/// <summary>Records what a preview run did, including when it fails part-way (the engine, the rows read and the failure).</summary>
public sealed class PreviewProbe
{
    public StepEngine? Engine { get; set; }
    public Func<long> SourceRowsRead { get; set; } = () => 0;
    public IReadOnlyList<string> Rejections { get; set; } = [];
    public Exception? Failure { get; private set; }

    /// <summary>For an exception filter: records the failure and returns false, so the exception is not caught.</summary>
    public bool Record(Exception ex) { Failure ??= ex; return false; }
}

public enum DebugStatus { Passed, Warning, Failed, Stopped, Disabled, DesignError }

/// <summary>One step as the debugger saw it: measured counts on the sample, and the schema change from the design.</summary>
public sealed record DebugStep(int Index, Guid StepId, string Name, StepKind Kind, DebugStatus Status, string Reason,
    long? In, long? Out, long? Rejected, string? Note, IReadOnlyList<string> Added, IReadOnlyList<string> Removed, IReadOnlyList<string> Changed);

/// <summary>
/// A trace of the main line on the first rows of the source. FirstProblem is the earliest step that failed or did
/// something to look at (rejected rows, removed every row); a step is only blamed for a failure its own code raised.
/// </summary>
public sealed record DebugTrace(int SampleRows, long SourceRowsRead, IReadOnlyList<DebugStep> Steps, int? FirstProblem, string? Failure, bool SourceFailed,
    IReadOnlyList<string> Rejections, bool BranchesNotTraced);

/// <summary>
/// The visual debugger behind the designer: it runs the design (not saved, not written anywhere) on a sample, the same
/// way the preview does, and reports every step's measured rows in and out, its rejections, the columns it added,
/// removed or changed, and the first step with a problem. Steps after a failure are reported as stopped, not failed.
/// </summary>
public sealed class PipelineDebugger(PipelineAppService pipelines)
{
    public async Task<DebugTrace> TraceAsync(PipelineDefinition design, int rows = 200, CancellationToken ct = default)
    {
        rows = Math.Clamp(rows, 1, 1000);
        var d = System.Text.Json.JsonSerializer.Deserialize<PipelineDefinition>(System.Text.Json.JsonSerializer.Serialize(design))!;
        d.QualityRules = [];   // checks apply to the final output, not to a step
        var branches = d.Branches.Any(b => b.Enabled);
        var flow = PipelineAppService.AnalyzeFlow(d);
        var mapped = d.Columns.Where(c => c.Include).Select(c => new FlowColumn(c.TargetName.Trim(), c.TargetType, c.Nullable, [], [])).ToList();

        // Schema change per step, from the design (no data needed).
        var schema = new List<(StepSchema S, List<string> Added, List<string> Removed, List<string> Changed)>();
        IReadOnlyList<FlowColumn> before = mapped;
        foreach (var s in flow.Steps)
        {
            var b = before.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
            var a = s.Output.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
            schema.Add((s,
                s.Output.Where(c => !b.ContainsKey(c.Name)).Select(c => $"{c.Name} ({c.Type})").ToList(),
                before.Where(c => !a.ContainsKey(c.Name)).Select(c => c.Name).ToList(),
                s.Output.Where(c => b.TryGetValue(c.Name, out var o) && o.Type.ToString() != c.Type.ToString()).Select(c => $"{c.Name}: {b[c.Name].Type} → {c.Type}").ToList()));
            if (s.Errors.Count == 0) before = s.Output;
        }

        if (!flow.Ok)
        {
            // A design error: nothing is run. The first step with an error is the problem; later steps are not judged.
            var first = flow.Steps.FirstOrDefault(s => s.Errors.Count > 0);
            var steps = schema.Select(x => new DebugStep(x.S.Index, x.S.Step.Id, Name(x.S.Step), x.S.Step.Kind,
                !x.S.Step.Enabled ? DebugStatus.Disabled : x.S.Errors.Count > 0 ? DebugStatus.DesignError : first is not null && x.S.Index > first.Index ? DebugStatus.Stopped : DebugStatus.Passed,
                x.S.Errors.Count > 0 ? string.Join(" ", x.S.Errors) : first is not null && x.S.Index > first.Index ? "Not run: an earlier step has a design error." : "Design is valid; not run.",
                null, null, null, null, x.Added, x.Removed, x.Changed)).ToList();
            return new(rows, 0, steps, first?.Index, first is null ? string.Join(" ", flow.Errors) : null, false, [], branches);
        }

        var probe = new PreviewProbe();
        string? failure = null;
        try { await pipelines.PreviewOutputAsync(d, rows, ct, probe: probe); }
        catch (AppException ex) when (ex is not (AccessDeniedException or NotFoundException)) { failure = ex.Message; }   // access problems are errors, not trace results
        if (failure is not null && probe.Engine is null)
            return new(rows, 0, schema.Select(x => new DebugStep(x.S.Index, x.S.Step.Id, Name(x.S.Step), x.S.Step.Kind, x.S.Step.Enabled ? DebugStatus.Stopped : DebugStatus.Disabled,
                "Not run: the preview could not start.", null, null, null, null, x.Added, x.Removed, x.Changed)).ToList(), null, failure, true, [], branches);

        var blamed = probe.Failure is { } fx ? StepEngine.FailedStep(fx) : null;
        var sourceFailed = blamed == StepEngine.SourceLabel || failure is not null && blamed is null;
        int? failedIndex = blamed is not null && blamed != StepEngine.SourceLabel ? LeadingIndex(blamed) : null;
        // Engine stats by design step (a SQL step runs as several inner steps: "3.1 …", "3.2 …").
        var stats = probe.Engine!.Stats.GroupBy(x => LeadingIndex(x.Step)).ToDictionary(g => g.Key ?? -1, g => g.ToList());

        var result = new List<DebugStep>();
        int? firstProblem = null;
        foreach (var (s, added, removed, changed) in schema)
        {
            if (!s.Step.Enabled) { result.Add(new(s.Index, s.Step.Id, Name(s.Step), s.Step.Kind, DebugStatus.Disabled, "Turned off.", null, null, null, null, added, removed, changed)); continue; }
            var st = stats.GetValueOrDefault(s.Index) ?? [];
            long? iN = st.Count > 0 ? st[0].In : null, oUT = st.Count > 0 ? st[^1].Out : null, rej = st.Count > 0 ? st.Sum(x => x.Rejected) : null;
            var note = st.Count > 0 ? string.Join("; ", st.Select(x => x.Note).Where(n => !string.IsNullOrEmpty(n))) : null;
            DebugStatus status; string reason;
            if (failedIndex == s.Index) { status = DebugStatus.Failed; reason = failure ?? "Failed."; }
            else if (failure is not null && (sourceFailed || failedIndex is { } fi && s.Index > fi))
            { status = DebugStatus.Stopped; reason = sourceFailed ? "Stopped: reading the source failed; counts are partial." : "Stopped: a step before this one failed; counts are partial."; }
            else if (rej > 0) { status = DebugStatus.Warning; reason = $"{rej:N0} row(s) rejected on the sample."; }
            else if (iN > 0 && oUT == 0) { status = DebugStatus.Warning; reason = "Every sample row was removed here."; }
            else
            {
                status = DebugStatus.Passed;
                reason = iN is null or 0 ? "No rows reached this step." : failure is not null ? "No problem on the rows that reached it before the run stopped." : "Ran on the sample without problems.";
            }
            if (status == DebugStatus.Warning && firstProblem is null) firstProblem = s.Index;
            result.Add(new(s.Index, s.Step.Id, Name(s.Step), s.Step.Kind, status, reason, iN, oUT, rej, string.IsNullOrEmpty(note) ? null : note, added, removed, changed));
        }
        if (failedIndex is { } f && (firstProblem is null || f < firstProblem)) firstProblem = f;
        return new(rows, probe.SourceRowsRead(), result, firstProblem, failure, sourceFailed, probe.Rejections.ToList(), branches);
    }

    private static string Name(StepDefinition s) => string.IsNullOrWhiteSpace(s.Name) ? s.Kind.ToString() : s.Name;

    private static int? LeadingIndex(string label)
    {
        var i = 0;
        while (i < label.Length && char.IsDigit(label[i])) i++;
        return i > 0 && int.TryParse(label[..i], out var n) ? n : null;
    }
}
