using DataEngineering.Application.Operations;
using DataEngineering.Domain;

namespace DataEngineering.Application.Governance;

public enum FlowNodeKind { Source, Table, Pipeline, Group }

/// <summary>What a box means on the journey: where data starts, a step that transforms it, a dataset in between, or a published output.</summary>
public enum FlowRole { Source, Transform, Intermediate, Output, Group }

/// <summary>One box in the flow: a table/file/API object, or a pipeline (the "recipe" between them).</summary>
public sealed record FlowNode(string Id, FlowNodeKind Kind, string Label, string Detail, string Status, int Layer, int Row,
    Guid? PipelineId = null, Guid? ConnectionId = null, string? ObjectPath = null, DateTimeOffset? LastAt = null, Guid? LastRunId = null, long? Rows = null,
    FlowRole Role = FlowRole.Source, string? GroupId = null, string? GroupName = null, string? GuidedRole = null, Guid? DraftId = null, Guid? ProjectId = null, string Note = "");

public sealed record FlowEdge(string From, string To, string Kind);

public sealed record FlowGraph(IReadOnlyList<FlowNode> Nodes, IReadOnlyList<FlowEdge> Edges);

/// <summary>
/// The whole project as one diagram, Dataiku-style: objects → pipeline → destination table → next pipeline … built from
/// the designs (sources, lookups, unions, destinations), laid out in layers from left (sources) to right (marts), with the
/// last run of each pipeline and the freshness of each table.
/// </summary>
public sealed class FlowGraphService(IPipelineRepository pipelines, IRunRepository runs, IConnectionRepository connections,
    FreshnessService freshness, ScenarioAppService scenarios, AccessGuard guard, Platform.ProjectService projectScope, Platform.IGuidedDraftRepository drafts)
{
    /// <summary>Statuses a pipeline box can show, from the actual run and scenario records.</summary>
    public static class State
    {
        public const string Never = "Never", Queued = "Queued", Running = "Running", Succeeded = "Succeeded", Failed = "Failed", Cancelled = "Cancelled", Skipped = "Skipped", Waiting = "Waiting";
        /// <summary>Higher = worse / more urgent, for the one status a collapsed group shows.</summary>
        public static int Rank(string s) => s switch { Failed or "Stale" => 7, Running => 6, Queued => 5, Waiting => 4, Skipped or Cancelled => 3, "Due" => 3, Never or "NoTarget" or "Source" => 1, _ => 2 };
    }

    private static string N(string p) => ImpactService.Norm(p);
    private static string TargetPath(PipelineDefinition p) => string.IsNullOrWhiteSpace(p.Target.Schema) ? p.Target.Table : DataEngineering.Connectors.Abstractions.ConnectorExtensions.JoinObjectPath(p.Target.Schema, p.Target.Table);

    public async Task<FlowGraph> BuildAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projectScope.ScopeAsync(ct);
        var defs = (await pipelines.ListAsync(ct)).Where(p => !p.IsDisabled && scope.Sees(p.ProjectId)).ToList();
        var names = (await connections.ListAsync(ct)).ToDictionary(c => c.Id, c => c.Name);
        var allRuns = await runs.LatestPerPipelineAsync(new RunQuery(), ct);
        var fresh = (await freshness.ComputeAsync(DateTimeOffset.UtcNow, ct)).ToDictionary(f => f.PipelineId);

        var scenarioList = new List<Scenario>();
        try { scenarioList = (await scenarios.ListAsync(ct)).Where(sc => sc.Steps.Count > 0 && sc.Enabled).OrderBy(sc => sc.Name, StringComparer.OrdinalIgnoreCase).ToList(); } catch (AppException) { }
        var guided = new Dictionary<Guid, (Guid DraftId, Guid ProjectId, string Role)>();
        try
        {
            foreach (var d in (await drafts.ListAsync(ct)).Where(d => !d.Discarded && scope.Sees(d.ProjectId)))
            {
                foreach (var it in d.Plan.Where(i => i.PipelineId is not null)) guided[it.PipelineId!.Value] = (d.Id, d.ProjectId, it.Role.ToString());
                if (d.Plan.Count == 0 && (d.PipelineId ?? d.EditingPipelineId) is { } single) guided[single] = (d.Id, d.ProjectId, "Single");
            }
        }
        catch (AppException) { }
        var notes = new Dictionary<string, string>();
        var nodes = new Dictionary<string, (FlowNodeKind Kind, string Label, string Detail, string Status, Guid? Pid, Guid? Conn, string? Path, DateTimeOffset? At, Guid? Run, long? Rows)>();
        var edges = new List<FlowEdge>();
        // Destination tables first, so a pipeline reading one links to the same node.
        var tables = new Dictionary<(Guid, string), string>();
        string ObjectId(Guid conn, string path) => $"o:{conn:N}:{N(path)}";
        string? TableFor(Guid conn, string path)
        {
            var n = N(path);
            if (tables.TryGetValue((conn, n), out var id)) return id;
            // Same schema-qualified name on another connection to the same warehouse.
            return n.Contains('.') && !Path.HasExtension(n) ? tables.Where(t => t.Key.Item2 == n).Select(t => t.Value).FirstOrDefault() : null;
        }
        foreach (var p in defs.Where(p => p.Target.ConnectionId != Guid.Empty))
        {
            var id = ObjectId(p.Target.ConnectionId, TargetPath(p));
            tables[(p.Target.ConnectionId, N(TargetPath(p)))] = id;
            var f = fresh.GetValueOrDefault(p.Id);
            var ok = allRuns.Where(r => r.PipelineId == p.Id && r.Status == RunStatus.Succeeded).MaxBy(r => r.QueuedAt);
            nodes[id] = (FlowNodeKind.Table, p.Target.Table, $"{names.GetValueOrDefault(p.Target.ConnectionId, "?")} · {TargetPath(p)}",
                f?.State.ToString() ?? "NoTarget", null, p.Target.ConnectionId, TargetPath(p), f?.LastSuccessAt, f?.LastSuccessRunId, ok?.RowsWritten);
        }
        foreach (var p in defs)
        {
            var pid = $"p:{p.Id:N}";
            var last = allRuns.Where(r => r.PipelineId == p.Id).MaxBy(r => r.QueuedAt);
            var status = last is null ? State.Never : last.IsFinished ? last.Status.ToString() : last.Status == RunStatus.Queued ? State.Queued : State.Running;
            var note = "";
            if (ScenarioState(scenarioList, p.Id, last) is { } sx) { status = sx.Status; note = sx.Note; }
            nodes[pid] = (FlowNodeKind.Pipeline, p.Name, $"v{p.CurrentVersion}{(p.DeployedVersion is { } d ? $" · deployed v{d}" : " · not deployed")} · {p.Target.WriteMode}",
                status, p.Id, null, null, last?.EndedAt ?? last?.QueuedAt, last?.Id, null);
            notes[pid] = note;
            void Input(Guid conn, string path, string kind)
            {
                var id = TableFor(conn, path) ?? ObjectId(conn, path);
                if (!nodes.ContainsKey(id))
                    nodes[id] = (FlowNodeKind.Source, path.Replace('\\', '/').Split('/').Last(), $"{names.GetValueOrDefault(conn, "?")} · {path}", "Source", null, conn, path, null, null, null);
                edges.Add(new(id, pid, kind));
            }
            if (p.Source.IsQuery) Input(p.Source.ConnectionId, "(query)", "source");
            else if (p.Source.ConnectionId != Guid.Empty) Input(p.Source.ConnectionId, p.Source.ObjectPath, "source");
            foreach (var s in p.Steps.Where(s => s.Enabled && s.Other is not null && s.Other.ConnectionId != Guid.Empty))
                Input(s.Other!.ConnectionId, s.Other.ObjectPath, s.Kind.ToString().ToLowerInvariant());
            if (p.Target.ConnectionId != Guid.Empty) edges.Add(new(pid, ObjectId(p.Target.ConnectionId, TargetPath(p)), "writes"));
        }

        // Layers: longest path from any source (cycles fall back to the deepest layer seen).
        var layer = nodes.Keys.ToDictionary(k => k, _ => 0);
        for (var pass = 0; pass < nodes.Count; pass++)
        {
            var changed = false;
            foreach (var e in edges)
                if (layer[e.To] < layer[e.From] + 1 && layer[e.From] + 1 < 4 * Math.Max(1, nodes.Count)) { layer[e.To] = layer[e.From] + 1; changed = true; }
            if (!changed) break;
        }
        // Rows: start by kind and name, then a few barycentre sweeps (each node moves towards the average row of its
        // neighbours in the previous / next layer), which keeps a pipeline beside its inputs and its table beside it.
        var layers = nodes.Keys.GroupBy(k => layer[k]).OrderBy(g => g.Key)
            .Select(g => g.OrderBy(k => nodes[k].Kind).ThenBy(k => nodes[k].Label, StringComparer.OrdinalIgnoreCase).ToList()).ToList();
        var row = new Dictionary<string, double>();
        void Number() { foreach (var l in layers) for (var i = 0; i < l.Count; i++) row[l[i]] = i; }
        Number();
        var preds = edges.GroupBy(e => e.To).ToDictionary(g => g.Key, g => g.Select(e => e.From).ToList());
        var succs = edges.GroupBy(e => e.From).ToDictionary(g => g.Key, g => g.Select(e => e.To).ToList());
        for (var sweep = 0; sweep < 6; sweep++)
        {
            var down = sweep % 2 == 0;
            foreach (var l in down ? layers.Skip(1) : Enumerable.Reverse(layers).Skip(1))
            {
                var nb = down ? preds : succs;
                l.Sort((a, b) =>
                {
                    double Key(string k) => nb.TryGetValue(k, out var ns) && ns.Count > 0 ? ns.Average(n => row[n]) : row[k];
                    var c = Key(a).CompareTo(Key(b));
                    return c != 0 ? c : row[a].CompareTo(row[b]);
                });
                for (var i = 0; i < l.Count; i++) row[l[i]] = i;
            }
        }
        // Scenario membership groups related pipelines (the first scenario, by name, that contains the pipeline); a table joins the
        // group of the pipeline that writes it when every reader is in that group too.
        var distinct = edges.Distinct().ToList();
        var groupOf = new Dictionary<string, (string Id, string Name)>();
        foreach (var sc in scenarioList)
            foreach (var st in sc.Steps)
                if (nodes.ContainsKey($"p:{st.PipelineId:N}") && !groupOf.ContainsKey($"p:{st.PipelineId:N}")) groupOf[$"p:{st.PipelineId:N}"] = ($"s:{sc.Id:N}", sc.Name);
        foreach (var t in nodes.Where(n => n.Value.Kind == FlowNodeKind.Table).Select(n => n.Key))
        {
            var writer = distinct.FirstOrDefault(e => e.To == t && e.Kind == "writes")?.From;
            if (writer is null || !groupOf.TryGetValue(writer, out var g)) continue;
            var readers = distinct.Where(e => e.From == t).Select(e => e.To).ToList();
            if (readers.All(r => groupOf.TryGetValue(r, out var rg) && rg.Id == g.Id)) groupOf[t] = g;
        }
        var result = new List<FlowNode>();
        for (var li = 0; li < layers.Count; li++)
            for (var r = 0; r < layers[li].Count; r++)
            {
                var id = layers[li][r]; var v = nodes[id];
                var role = v.Kind switch { FlowNodeKind.Pipeline => FlowRole.Transform, FlowNodeKind.Source => FlowRole.Source, _ => distinct.Any(e => e.From == id) ? FlowRole.Intermediate : FlowRole.Output };
                groupOf.TryGetValue(id, out var grp);
                (Guid DraftId, Guid ProjectId, string Role) gi = v.Pid is { } gp && guided.TryGetValue(gp, out var found) ? found : default;
                result.Add(new(id, v.Kind, v.Label, v.Detail, v.Status, layer[id], r, v.Pid, v.Conn, v.Path, v.At, v.Run, v.Rows,
                    role, grp.Id, grp.Name, gi.Role, gi.Role is null ? null : gi.DraftId, gi.Role is null ? null : gi.ProjectId, notes.GetValueOrDefault(id, "")));
            }
        return new(result, distinct);
    }

    /// <summary>
    /// What a scenario run says about a pipeline, when it says more than the pipeline's own last run: waiting for the steps before it,
    /// or skipped because an earlier step stopped the run. Null = use the pipeline's own last run.
    /// </summary>
    internal static (string Status, string Note)? ScenarioState(IReadOnlyList<Scenario> scenarios, Guid pipelineId, RunRecord? last)
    {
        foreach (var sc in scenarios)
        {
            var index = sc.Steps.FindIndex(st => st.PipelineId == pipelineId);
            if (index < 0) continue;
            var exec = sc.Current ?? sc.History.FirstOrDefault();
            if (exec is null) continue;
            var started = exec.Steps.Any(r => r.Index == index + 1);
            var newerThanRun = last is null || exec.StartedAt > last.QueuedAt;
            if (!started && newerThanRun && exec.Status == ScenarioStatus.Running)
                return (State.Waiting, $"Waiting for earlier steps of scenario '{sc.Name}'.");
            if (!started && newerThanRun && exec.Status is ScenarioStatus.Failed or ScenarioStatus.Stopped && exec.EndedAt is not null)
            {
                var why = exec.Steps.LastOrDefault(r => r.Index == 0)?.Outcome ?? "an earlier step did not succeed";
                return (State.Skipped, $"Skipped in scenario '{sc.Name}': {why}");
            }
        }
        return null;
    }

    /// <summary>The pipeline and every pipeline downstream of it (through the tables they write and read).</summary>
    public static List<Guid> Downstream(FlowGraph g, Guid pipelineId)
    {
        var start = $"p:{pipelineId:N}";
        var seen = new HashSet<string> { start };
        var queue = new Queue<string>([start]);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var e in g.Edges.Where(e => e.From == current))
                if (seen.Add(e.To)) queue.Enqueue(e.To);
        }
        return g.Nodes.Where(n => n.Kind == FlowNodeKind.Pipeline && seen.Contains(n.Id)).Select(n => n.PipelineId!.Value).ToList();
    }

    /// <summary>Rebuilds a pipeline and everything downstream, in dependency order, as a scenario run now.</summary>
    public async Task<(Scenario Scenario, int Steps)> RebuildDownstreamAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var g = await BuildAsync(ct);
        var ids = Downstream(g, pipelineId);
        var name = (g.Nodes.FirstOrDefault(n => n.PipelineId == pipelineId) ?? throw new NotFoundException("The pipeline is no longer on the flow (deleted, disabled or outside the chosen project).")).Label;
        var (sc, _) = await scenarios.BuildFromDependenciesAsync($"Rebuild from {name}", ids, "", "UTC", false, ct);
        await scenarios.RunNowAsync(sc.Id, ct);
        return (sc, ids.Count);
    }
}
