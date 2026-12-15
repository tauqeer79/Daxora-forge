using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Compiler;
using DataEngineering.Domain;

namespace DataEngineering.Application.Governance;

/// <summary>Where one person put one box by hand, relative to where the automatic layout would put it.</summary>
public sealed class FlowOffset { public double X { get; set; } public double Y { get; set; } }

/// <summary>
/// How one person likes the flow of one project (or of everything): boxes moved by hand and groups collapsed.
/// A view preference only: it never changes a pipeline, a dependency or what runs.
/// </summary>
public sealed class FlowPrefs
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    /// <summary>The project id (N format) or "all".</summary>
    public string Scope { get; set; } = "all";
    public Dictionary<string, FlowOffset> Offsets { get; set; } = [];
    public List<string> Collapsed { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public interface IFlowPrefsRepository
{
    Task<FlowPrefs?> GetAsync(Guid userId, string scope, CancellationToken ct = default);
    Task SaveAsync(FlowPrefs prefs, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

/// <summary>Folding a scenario's boxes into one. Dependencies stay: every edge that crosses the group's border is kept and counted.</summary>
public static class FlowCollapse
{
    public static FlowGraph Apply(FlowGraph g, ISet<string> collapsed)
    {
        if (collapsed.Count == 0) return g;
        var members = g.Nodes.Where(n => n.GroupId is not null && collapsed.Contains(n.GroupId)).GroupBy(n => n.GroupId!).ToDictionary(x => x.Key, x => x.ToList());
        if (members.Count == 0) return g;
        string Map(string id, Dictionary<string, string> m) => m.GetValueOrDefault(id, id);
        var map = new Dictionary<string, string>();
        foreach (var (gid, list) in members) foreach (var n in list) map[n.Id] = "g:" + gid;
        var nodes = g.Nodes.Where(n => !map.ContainsKey(n.Id)).ToList();
        foreach (var (gid, list) in members)
        {
            var worst = list.OrderByDescending(n => FlowGraphService.State.Rank(n.Status)).First();
            var pipes = list.Count(n => n.Kind == FlowNodeKind.Pipeline);
            var layer = list.Min(n => n.Layer);
            var failed = list.Count(n => n.Status == FlowGraphService.State.Failed);
            nodes.Add(new FlowNode("g:" + gid, FlowNodeKind.Group, list[0].GroupName ?? "Group", $"{list.Count} boxes hidden: {pipes} pipelines, {list.Count - pipes} tables",
                worst.Kind == FlowNodeKind.Pipeline || worst.Status != "Source" ? worst.Status : FlowGraphService.State.Never, layer, 0,
                LastAt: list.Max(n => n.LastAt), Role: FlowRole.Group, GroupId: gid, GroupName: list[0].GroupName,
                Note: failed > 0 ? $"{failed} failed inside" : ""));
        }
        var counts = new Dictionary<(string, string), (string Kind, int N)>();
        foreach (var e in g.Edges)
        {
            var a = Map(e.From, map); var b = Map(e.To, map);
            if (a == b) continue;
            counts[(a, b)] = counts.TryGetValue((a, b), out var c) ? (c.Kind == e.Kind ? c.Kind : "source", c.N + 1) : (e.Kind, 1);
        }
        return new(nodes, counts.Select(kv => new FlowEdge(kv.Key.Item1, kv.Key.Item2, kv.Value.Kind)).ToList());
    }

    public static IReadOnlyDictionary<(string, string), int> Counts(FlowGraph full, FlowGraph shown, ISet<string> collapsed)
    {
        var map = new Dictionary<string, string>();
        foreach (var n in full.Nodes.Where(n => n.GroupId is not null && collapsed.Contains(n.GroupId))) map[n.Id] = "g:" + n.GroupId;
        var counts = new Dictionary<(string, string), int>();
        foreach (var e in full.Edges)
        {
            var a = map.GetValueOrDefault(e.From, e.From); var b = map.GetValueOrDefault(e.To, e.To);
            if (a == b) continue;
            counts[(a, b)] = counts.GetValueOrDefault((a, b)) + 1;
        }
        return counts;
    }
}

public sealed record FlowCaps(bool CanRun, bool CanEdit, bool CanPreview);

/// <summary>Everything the page draws: the real graph, what is shown after folding, the drawing, and what this person may do.</summary>
public sealed record FlowScreen(FlowGraph Full, FlowGraph Shown, FlowDrawing Drawing, FlowPrefs Prefs, FlowCaps Caps, string Scope,
    IReadOnlyList<(string Id, string Name, int Count, bool Collapsed)> Groups);

public sealed record FlowFact(string Label, string Value);
public sealed record FlowColumnInfo(string Name, string Type, string Note);

/// <summary>What the side panel says about one box. Only facts that exist in metadata or run records are filled; the rest stay empty.</summary>
public sealed record FlowDetail(string Id, string Title, FlowRole Role, string Status, IReadOnlyList<FlowFact> Facts, IReadOnlyList<FlowColumnInfo> Columns,
    IReadOnlyList<string> Operations, IReadOnlyList<(string Id, string Label, string Kind)> Inputs, IReadOnlyList<(string Id, string Label, string Kind)> Outputs,
    IReadOnlyList<ExplainPoint> Quality, RunExplanation? Why, IReadOnlyList<ExplainPoint> Notes);

public sealed class FlowViewService(FlowGraphService graphs, IFlowPrefsRepository prefsRepo, AccessGuard guard, Platform.ProjectService projectScope,
    IPipelineRepository pipelines, RunAppService runService, CatalogAppService catalog, PipelineAppService pipelineService, SensitiveDataService sensitive)
{
    public const double NormalW = 196, NormalH = 62, PresentW = 252, PresentH = 80;

    private async Task<(AppUser User, string Scope)> WhoAsync(CancellationToken ct)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projectScope.ScopeAsync(ct);
        return (user, scope.Focus is { } f ? f.ToString("N") : "all");
    }

    public async Task<FlowScreen> LoadAsync(bool presentation = false, Func<FlowGraph, ISet<string>?>? filter = null, CancellationToken ct = default)
    {
        var (user, scope) = await WhoAsync(ct);
        var full = await graphs.BuildAsync(ct);
        var prefs = await prefsRepo.GetAsync(user.Id, scope, ct) ?? new FlowPrefs { UserId = user.Id, Scope = scope };
        // A group that no longer exists, or a box that was deleted, is forgotten quietly.
        var groupIds = full.Nodes.Where(n => n.GroupId is not null).Select(n => n.GroupId!).ToHashSet();
        var collapsed = prefs.Collapsed.Where(groupIds.Contains).ToHashSet();
        var shown = FlowCollapse.Apply(full, collapsed);
        if (filter?.Invoke(shown) is { } keep)
            shown = new FlowGraph(shown.Nodes.Where(n => keep.Contains(n.Id)).ToList(), shown.Edges.Where(e => keep.Contains(e.From) && keep.Contains(e.To)).ToList());
        var (w, h) = presentation ? (PresentW, PresentH) : (NormalW, NormalH);
        var counts = FlowCollapse.Counts(full, shown, collapsed);
        var offsets = prefs.Offsets.Where(o => shown.Nodes.Any(n => n.Id == o.Key)).ToDictionary(o => o.Key, o => (o.Value.X, o.Value.Y));
        var drawing = FlowLayout.Compute(shown.Nodes.Select(n => n.Id).ToList(),
            shown.Edges.Select(e => (e.From, e.To, e.Kind, counts.GetValueOrDefault((e.From, e.To), 1))).ToList(), _ => (w, h), offsets);
        var groups = full.Nodes.Where(n => n.GroupId is not null).GroupBy(n => n.GroupId!)
            .Select(g => (g.Key, g.First().GroupName ?? "", g.Count(), collapsed.Contains(g.Key))).OrderBy(g => g.Item2, StringComparer.OrdinalIgnoreCase).ToList();
        return new(full, shown, drawing, prefs, await CapsAsync(ct), scope, groups);
    }

    public async Task<FlowCaps> CapsAsync(CancellationToken ct = default)
    {
        var user = await guard.CurrentAsync(ct);
        return user is null ? new(false, false, false) : new(RolePermissions.Has(user.Role, Permission.RunPipelines), RolePermissions.Has(user.Role, Permission.ManagePipelines), RolePermissions.Has(user.Role, Permission.TestConnections));
    }

    private async Task<FlowPrefs> MineAsync(CancellationToken ct)
    {
        var (user, scope) = await WhoAsync(ct);
        return await prefsRepo.GetAsync(user.Id, scope, ct) ?? new FlowPrefs { UserId = user.Id, Scope = scope };
    }

    public async Task MoveAsync(string nodeId, double dx, double dy, CancellationToken ct = default)
    {
        var p = await MineAsync(ct);
        if (nodeId.Length > 200 || !double.IsFinite(dx) || !double.IsFinite(dy)) throw new ValidationException("That position is not valid.");
        var cur = p.Offsets.GetValueOrDefault(nodeId) ?? new FlowOffset();
        p.Offsets[nodeId] = new() { X = Math.Round(Math.Clamp(cur.X + dx, -20000, 20000), 1), Y = Math.Round(Math.Clamp(cur.Y + dy, -20000, 20000), 1) };
        if (p.Offsets.Count > 5000) throw new ValidationException("Too many boxes were moved by hand. Use Reset layout and arrange fewer.");
        p.UpdatedAt = DateTimeOffset.UtcNow;
        await prefsRepo.SaveAsync(p, ct);
    }

    public async Task ResetAsync(CancellationToken ct = default)
    {
        var p = await MineAsync(ct);
        p.Offsets.Clear(); p.Collapsed.Clear(); p.UpdatedAt = DateTimeOffset.UtcNow;
        await prefsRepo.SaveAsync(p, ct);
    }

    public async Task SetCollapsedAsync(string groupId, bool collapsed, CancellationToken ct = default)
    {
        var p = await MineAsync(ct);
        p.Collapsed.Remove(groupId);
        if (collapsed) p.Collapsed.Add(groupId);
        p.UpdatedAt = DateTimeOffset.UtcNow;
        await prefsRepo.SaveAsync(p, ct);
    }

    public async Task SetAllCollapsedAsync(IEnumerable<string> groupIds, CancellationToken ct = default)
    {
        var p = await MineAsync(ct);
        p.Collapsed = groupIds.Distinct().ToList(); p.UpdatedAt = DateTimeOffset.UtcNow;
        await prefsRepo.SaveAsync(p, ct);
    }

    // ---------------------------------------------------------------- the side panel

    public async Task<FlowDetail> DetailAsync(FlowGraph full, string nodeId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var n = full.Nodes.FirstOrDefault(x => x.Id == nodeId) ?? throw new NotFoundException("That box is no longer on the flow.");
        var nodeById = full.Nodes.ToDictionary(x => x.Id);
        (string, string, string) Ref(string id, string kind) => (id, nodeById[id].Label, kind);
        var inputs = full.Edges.Where(e => e.To == n.Id).Select(e => Ref(e.From, e.Kind)).ToList();
        var outputs = full.Edges.Where(e => e.From == n.Id).Select(e => Ref(e.To, e.Kind)).ToList();
        var facts = new List<FlowFact>();
        var columns = new List<FlowColumnInfo>();
        var ops = new List<string>(); var quality = new List<ExplainPoint>(); RunExplanation? why = null; var notes = new List<ExplainPoint>();
        if (n.GroupName is { Length: > 0 }) facts.Add(new("Group", n.GroupName));
        if (n.GuidedRole is { Length: > 0 }) facts.Add(new("Built in the Guided Workspace as", n.GuidedRole == "Single" ? "a single pipeline" : n.GuidedRole.ToLowerInvariant()));

        if (n.Kind == FlowNodeKind.Pipeline && n.PipelineId is { } pid && await pipelines.GetAsync(pid, ct) is { } p)
        {
            facts.Add(new("Version", n.Detail));
            facts.Add(new("Load", $"{p.LoadMode}{(p.LoadMode == LoadMode.Incremental && p.WatermarkColumn is { Length: > 0 } wm ? $" on {wm}" : "")}"));
            facts.Add(new("Writes to", $"{(p.Target.Schema is { Length: > 0 } s ? s + "." : "")}{p.Target.Table} ({p.Target.WriteMode})"));
            ops.AddRange(p.Steps.Where(s => s.Enabled).Select(s => s.Describe()));
            if (ops.Count == 0) notes.Add(Say("No transformation steps: the columns are copied as they are."));
            try
            {
                var flow = PipelineCompiler.Flow(p, "src", o => o.ObjectPath);
                columns.AddRange(flow.Final.Select(c => new FlowColumnInfo(c.Name, c.Type.ToString(), c.Ops.Count > 0 ? string.Join(", ", c.Ops) : "")));
            }
            catch (Exception) { notes.Add(Say("The output columns could not be worked out from the saved design.")); }
            if (n.LastRunId is { } rid)
            {
                try
                {
                    var d = await runService.GetAsync(rid, ct);
                    var r = d.Run;
                    facts.Add(new("Last run", $"{r.Status}{(r.EndedAt is { } e ? " · " + e.ToString("u") : "")}"));
                    if (r.IsFinished) facts.Add(new("Rows", $"{r.RowsRead:N0} read · {r.RowsWritten:N0} written · {r.RowsRejected:N0} rejected"));
                    if (r.Duration is { } du) facts.Add(new("Duration", du.TotalMinutes >= 1 ? $"{du.TotalMinutes:0.#} min" : $"{du.TotalSeconds:0.#} s"));
                    quality.AddRange(QualityLines(r));
                    if (r.Status == RunStatus.Failed)
                    {
                        var history = await runService.ListAsync(pid, 10, ct); // bounded: the last 10 runs of one pipeline
                        why = RunExplainer.Explain(r, history, d.Log);
                    }
                }
                catch (AppException) { notes.Add(Say("The last run is outside what you can open.")); }
            }
            if (n.Status is "Waiting" or "Skipped") notes.Add(Say(n.Note));
        }
        else if (n.Kind is FlowNodeKind.Table or FlowNodeKind.Source && n.ConnectionId is { } cid && n.ObjectPath is { } path)
        {
            facts.Add(new(n.Role == FlowRole.Source ? "Source" : n.Role == FlowRole.Output ? "Published to" : "Intermediate dataset in", n.Detail));
            CatalogItem? item = null;
            try { item = await catalog.GetAsync(cid, path, ct); } catch (AppException) { }
            if (item is not null)
            {
                columns.AddRange(item.Columns.Select(c => new FlowColumnInfo(c.Name, c.Type, c.Sensitive ? "sensitive" : c.NullPct is { } np && np > 0 ? $"{np:0.#}% empty" : "")));
                if (item.Health.RowCount is { } rc) facts.Add(new("Rows", $"{rc:N0}"));
                else if (item.Profile?.RowCountEstimate is { } est) facts.Add(new("Rows (estimate from profiling)", $"{est:N0}"));
                if (item.Profile is { } prof)
                {
                    facts.Add(new("Profiled", $"{prof.ProfiledAt:u} · {prof.RowsScanned:N0} rows{(prof.IsComplete ? "" : " scanned (sample)")}"));
                    if (prof.DuplicateRows > 0) quality.Add(Say("{0:N0} duplicate rows found when profiled.", prof.DuplicateRows));
                }
                else notes.Add(Say("Not profiled yet. Open the catalog to profile it."));
                if (item.Health.QualityScore is { } qs) quality.Add(Say("Data quality score {0:0.#}% from the last runs.", qs));
            }
            else notes.Add(Say("This object is not in the catalog yet, so columns and profile are unknown."));
            if (n.Kind == FlowNodeKind.Table)
            {
                if (n.LastAt is { } at) facts.Add(new("Last successful refresh", at.ToString("u")));
                else facts.Add(new("Last successful refresh", "never"));
                if (n.Rows is { } rw) facts.Add(new("Rows written last time", $"{rw:N0}"));
                if (full.Edges.FirstOrDefault(e => e.To == n.Id && e.Kind == "writes") is { } w && nodeById[w.From].LastRunId is { } wr)
                {
                    try { quality.AddRange(QualityLines((await runService.GetAsync(wr, ct)).Run)); } catch (AppException) { }
                }
                facts.Add(new("Freshness", n.Status switch { "NoTarget" => "no freshness target set", "Never" => "never loaded", var st => st.ToLowerInvariant() }));
            }
            if (n.Role == FlowRole.Output && outputs.Count == 0) notes.Add(Say("Nothing on this flow reads it: it is a published output."));
        }
        else if (n.Kind == FlowNodeKind.Group)
        {
            facts.Add(new("Contains", n.Detail));
            if (n.Note.Length > 0) notes.Add(Say(n.Note));
            notes.Add(Say("Expand the group to see and open each pipeline."));
        }
        return new(n.Id, n.Label, n.Role, n.Status, facts, columns, ops, inputs, outputs, quality, why, notes);
    }

    private static ExplainPoint Say(string format, params object?[] args) => args.Length == 0 ? new(ExplainTone.Info, format) : new(ExplainTone.Info, format, args);

    private static IEnumerable<ExplainPoint> QualityLines(RunRecord r)
    {
        if (r.Quality.Count == 0) { if (r.IsFinished) yield return Say("No quality rules ran on this load."); yield break; }
        var bad = r.Quality.Where(q => q.Failed > 0).ToList();
        yield return bad.Count == 0 ? Say("All {0} quality rules passed.", r.Quality.Count) : Say("{0} of {1} quality rules breached.", bad.Count, r.Quality.Count);
        foreach (var q in bad.Take(5)) yield return Say("{0}: {1:N0} of {2:N0} rows ({3:0.#}%)", q.Name, q.Failed, q.Checked, q.FailedPercent);
    }

    /// <summary>First rows of a source or table, with sensitive columns masked, read on request (it opens the connection).</summary>
    public async Task<(IReadOnlyList<string> Columns, IReadOnlyList<object?[]> Rows, IReadOnlyList<string> Masked)> PreviewAsync(FlowNode n, CancellationToken ct = default)
    {
        if (n.ConnectionId is not { } cid || n.ObjectPath is not { } path || n.Kind == FlowNodeKind.Pipeline || n.Kind == FlowNodeKind.Group)
            throw new ValidationException("Only a table, file or source can be previewed.");
        var raw = await pipelineService.PreviewAsync(cid, path, ct);
        var (masked, names) = await sensitive.ApplyAsync(cid, path, raw, ct);
        return (masked.Columns.Select(c => c.Name).ToList(), masked.Rows.Take(10).ToList(), names);
    }
}
