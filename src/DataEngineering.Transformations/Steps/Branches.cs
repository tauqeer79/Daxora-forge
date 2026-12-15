using System.Text.Json;
using DataEngineering.Domain;

namespace DataEngineering.Transformations.Steps;

/// <summary>One branch's schema: the columns arriving at its split point and its steps' flow.</summary>
public sealed record BranchSchema(PipelineBranch Branch, IReadOnlyList<StepDefinition> Steps, IReadOnlyList<FlowColumn> Input, FlowResult Flow, int SplitAfter, IReadOnlyList<string> Errors)
{
    public IReadOnlyList<FlowColumn> Output => Flow.Final;
}

/// <summary>Branches in run order (a branch comes after the branch it splits from and after every branch it reads).</summary>
public sealed record BranchAnalysis(IReadOnlyList<BranchSchema> Ordered, IReadOnlyList<string> Errors)
{
    public bool Ok => Errors.Count == 0;
    public static readonly BranchAnalysis None = new([], []);
}

/// <summary>
/// Schema analysis for branched pipelines. The main line is analysed as before; each branch starts from the columns
/// after its split step, Lookup/Union steps that read another branch take that branch's output columns, and
/// branches are ordered so every branch runs after what it depends on. Cycles are reported, not followed.
/// </summary>
public static class BranchFlow
{
    public const int MaxBranches = 20;

    public static BranchAnalysis Analyze(IReadOnlyList<FlowColumn> mapped, IReadOnlyList<StepDefinition> mainSteps, FlowResult main,
        IReadOnlyList<PipelineBranch> branches, Func<OtherSource, string> otherName)
    {
        var errors = new List<string>();
        foreach (var s in mainSteps.Where(s => s.Enabled && s.Other?.BranchId is not null))
            errors.Add($"Step '{Label(s)}' of the main line reads a branch; only steps inside a branch can read another branch's output.");
        var active = branches.Where(b => b.Enabled).ToList();
        if (active.Count == 0) return new([], errors);
        if (active.Count > MaxBranches) errors.Add($"A pipeline can have at most {MaxBranches} branches.");
        foreach (var b in active.Where(b => string.IsNullOrWhiteSpace(b.Name))) errors.Add("Every branch needs a name.");
        foreach (var d in active.Where(b => !string.IsNullOrWhiteSpace(b.Name)).GroupBy(b => b.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add($"Two branches are named '{d.Key}'.");
        var byId = active.ToDictionary(b => b.Id);

        // Dependencies: the parent branch, and every branch read by a Lookup/Union step.
        var deps = active.ToDictionary(b => b.Id, b =>
        {
            var set = new HashSet<Guid>();
            if (b.FromBranch is { } f) set.Add(f);
            foreach (var s in b.Steps.Where(s => s.Enabled && s.Other?.BranchId is { } r && r != PipelineBranch.MainId)) set.Add(s.Other!.BranchId!.Value);
            return set;
        });
        foreach (var b in active)
            foreach (var d in deps[b.Id].Where(d => !byId.ContainsKey(d)))
                errors.Add(b.FromBranch == d ? $"Branch '{b.Name}' splits from a branch that no longer exists (or is turned off)." : $"Branch '{b.Name}' reads a branch that no longer exists (or is turned off).");
        var order = new List<PipelineBranch>();
        var done = new HashSet<Guid>();
        while (order.Count < active.Count)
        {
            var ready = active.Where(b => !done.Contains(b.Id) && deps[b.Id].All(d => done.Contains(d) || !byId.ContainsKey(d))).ToList();
            if (ready.Count == 0)
            {
                errors.Add($"Branches depend on each other in a circle: {string.Join(", ", active.Where(b => !done.Contains(b.Id)).Select(b => b.Name))}.");
                break;
            }
            foreach (var r in ready) { order.Add(r); done.Add(r.Id); }
        }

        var schemas = new Dictionary<Guid, BranchSchema>();
        var outputs = new Dictionary<Guid, IReadOnlyList<FlowColumn>> { [PipelineBranch.MainId] = main.Final };
        foreach (var b in order)
        {
            var bErrors = new List<string>();
            IReadOnlyList<FlowColumn> parentInput; IReadOnlyList<StepDefinition> parentSteps; FlowResult parentFlow;
            if (b.FromBranch is { } pid)
            {
                if (!schemas.TryGetValue(pid, out var ps)) continue;   // reported above
                (parentInput, parentSteps, parentFlow) = (ps.Input, ps.Steps, ps.Flow);
            }
            else (parentInput, parentSteps, parentFlow) = (mapped, mainSteps, main);

            IReadOnlyList<FlowColumn> input = parentInput;
            var splitAfter = 0;
            if (b.AfterStep is { } after)
            {
                var idx = parentSteps.ToList().FindIndex(s => s.Id == after);
                if (idx < 0) { bErrors.Add("the step it splits after no longer exists; choose the split point again"); }
                else
                {
                    if (!parentSteps[idx].Enabled) bErrors.Add($"it splits after '{Label(parentSteps[idx])}', which is turned off");
                    var at = parentFlow.Steps.ElementAtOrDefault(idx);
                    if (at is null || at.Errors.Count > 0) bErrors.Add($"fix step '{Label(parentSteps[idx])}' first: the branch starts from its output");
                    else input = at.Output;
                    splitAfter = parentSteps.Take(idx + 1).Count(s => s.Enabled);
                }
            }

            // Steps that read another branch take its current output columns (a copy; the design is not changed).
            var steps = Clone(b.Steps);
            foreach (var s in steps.Where(s => s.Other?.BranchId is not null))
            {
                var rid = s.Other!.BranchId!.Value;
                if (rid == b.Id) { bErrors.Add($"step '{Label(s)}' reads its own branch"); continue; }
                if (!outputs.TryGetValue(rid, out var cols)) continue;   // missing or circular: reported above
                s.Other.Columns = cols.Select(c => new ForeignColumn(c.Name, c.Type)).ToList();
                s.Other.ObjectPath = rid == PipelineBranch.MainId ? "main line" : $"branch {byId[rid].Name}";
                s.Other.ConnectionName = "this pipeline";
            }
            var flow = SchemaFlow.Analyze(input, steps, otherName);
            bErrors.AddRange(flow.Errors);
            if (b.Target.ConnectionId == Guid.Empty) bErrors.Add("choose its destination");
            if (string.IsNullOrWhiteSpace(b.Target.Table)) bErrors.Add("name its destination table or file");
            var schema = new BranchSchema(b, steps, input, flow, splitAfter, bErrors);
            schemas[b.Id] = schema;
            outputs[b.Id] = flow.Final;
            errors.AddRange(bErrors.Select(e => $"Branch '{b.Name}': {e.TrimEnd('.')}."));
        }
        return new(order.Where(b => schemas.ContainsKey(b.Id)).Select(b => schemas[b.Id]).ToList(), errors);
    }

    private static string Label(StepDefinition s) => string.IsNullOrWhiteSpace(s.Name) ? s.Kind.ToString() : s.Name;

    private static List<StepDefinition> Clone(IEnumerable<StepDefinition> steps) =>
        JsonSerializer.Deserialize<List<StepDefinition>>(JsonSerializer.Serialize(steps.ToList()))!;
}
