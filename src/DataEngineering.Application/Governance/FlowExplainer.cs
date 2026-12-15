using System.Text.RegularExpressions;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Application.Governance;

/// <summary>
/// Answers questions about the flow from what is saved: the graph built from pipeline designs, scenarios, run records and the
/// impact analysis. It never calls a language model, so it cannot invent a dependency; a question it does not recognise
/// returns null and the normal Copilot handles it. Every sentence is a template plus values (like the run explanation), so the
/// screen shows it in the person's language and names stay exactly as written.
/// </summary>
public sealed class FlowExplainer(FlowGraphService graphs, RunAppService runService, ImpactService impact, AccessGuard guard)
{
    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "which","what","who","the","a","an","is","are","does","do","did","this","that","pipeline","pipelines","table","tables","produces","produce","builds","build","creates","create",
        "writes","write","loads","load","populates","populate","feeds","feed","for","of","to","in","on","from","me","my","how","why","where","it","its","and","or","if","i","we","you",
        "changes","change","column","columns","field","rename","drop","remove","step","flow","data","dataset","happens","happen","will","would","can","made","make","gets","get","comes","come","up"
    };

    public const string Basis = "Answered from the saved pipeline designs, scenarios and run history on this flow.";

    /// <summary>A status or role as a translatable word: "Never" reads "Never run", "Waiting" reads "Waiting for dependencies".</summary>
    private static ExplainWord W(string s) => new(s switch { "Never" => "Never run", "Waiting" => "Waiting for dependencies", "NoTarget" => "No freshness target", var v => v });

    private static ExplainPoint Say(string format, params object?[] args) => args.Length == 0 ? new(ExplainTone.Info, format) : new(ExplainTone.Info, format, args);
    private static List<ExplainPoint> One(string format, params object?[] args) => [Say(format, args), Say(Basis)];

    public async Task<IReadOnlyList<ExplainPoint>?> AnswerAsync(string question, string? selectedId = null, CancellationToken ct = default)
    {
        var q = (question ?? "").Trim();
        if (q.Length == 0) return null;
        var lower = q.ToLowerInvariant();
        var wantsExplain = Regex.IsMatch(lower, @"\b(explain|describe|summari[sz]e|summary|overview|walk me through|tell me about)\b") && Regex.IsMatch(lower, @"\b(flow|project|everything|whole|all)\b");
        var wantsFail = Regex.IsMatch(lower, @"\bwhy\b.*\b(fail|failed|failing|error|errored|broke|broken|stopped|red)\b") || Regex.IsMatch(lower, @"\bwhat (went|is) wrong\b");
        var wantsColumn = Regex.IsMatch(lower, @"\b(change|rename|drop|remove|alter|modify|delete|edit)\b.*\b(column|field)\b") || Regex.IsMatch(lower, @"\bwhat (happens|breaks).*\b(column|field)\b");
        var wantsProducer = Regex.IsMatch(lower, @"\b(which|what|who)\b.*\b(produce|produces|build|builds|create|creates|write|writes|load|loads|populate|populates)\b");
        var wantsLineage = Regex.IsMatch(lower, @"\b(upstream|downstream|depends? on|depend on|feeds?|reads? from|comes? from|come from|where does)\b");
        var wantsThis = Regex.IsMatch(lower, @"\b(explain|describe)\b.*\b(this|selected)\b");
        if (!(wantsExplain || wantsFail || wantsColumn || wantsProducer || wantsLineage || wantsThis)) return null;

        var g = await graphs.BuildAsync(ct);
        if (g.Nodes.Count == 0) return One("There is nothing on this flow yet: no pipelines are visible in the chosen project.");
        var byId = g.Nodes.ToDictionary(n => n.Id);
        var selected = selectedId is not null && byId.TryGetValue(selectedId, out var sn) ? sn : null;

        if (wantsFail) return await WhyFailedAsync(g, selected, ct);
        if (wantsColumn) return await ColumnAsync(g, selected, q, ct);
        if (wantsExplain && !(wantsThis && selected is not null && !lower.Contains("flow"))) return Overview(g);
        if (wantsProducer) return Producer(g, q, selected);
        if (wantsLineage || wantsThis) return Lineage(g, q, selected);
        return null;
    }

    /// <summary>"'A', 'B', 'C' (+4)": quoted names, with how many more there were.</summary>
    private static string Names(IEnumerable<FlowNode> nodes, int max)
    {
        var list = nodes.Select(n => $"'{n.Label}'").Distinct().ToList();
        return string.Join(", ", list.Take(max)) + (list.Count > max ? $" (+{list.Count - max})" : "");
    }

    private static List<ExplainPoint> Overview(FlowGraph g)
    {
        var sources = g.Nodes.Where(n => n.Role == FlowRole.Source).ToList();
        var pipes = g.Nodes.Where(n => n.Kind == FlowNodeKind.Pipeline).ToList();
        var outputs = g.Nodes.Where(n => n.Role == FlowRole.Output).ToList();
        var inter = g.Nodes.Count(n => n.Role == FlowRole.Intermediate);
        var lines = new List<ExplainPoint> { Say("Flow summary. Sources: {0}. Pipelines: {1}. Intermediate datasets: {2}. Published outputs: {3}.", sources.Count, pipes.Count, inter, outputs.Count) };
        if (sources.Count > 0) lines.Add(Say("Data starts in: {0}.", Names(sources, 8)));
        var byId = g.Nodes.ToDictionary(n => n.Id);
        foreach (var o in outputs.Take(8))
        {
            var writer = g.Edges.FirstOrDefault(e => e.To == o.Id && e.Kind == "writes");
            if (writer is null) continue;
            var ins = g.Edges.Where(e => e.To == writer.From).Select(e => byId[e.From]).ToList();
            lines.Add(ins.Count == 0 ? Say("'{0}' is published by '{1}', which has no listed input.", o.Label, byId[writer.From].Label)
                : Say("'{0}' is published by '{1}', which reads {2}.", o.Label, byId[writer.From].Label, Names(ins, 5)));
        }
        if (outputs.Count > 8) lines.Add(Say("Plus {0} more published outputs.", outputs.Count - 8));
        foreach (var grp in pipes.GroupBy(p => p.Status).OrderByDescending(x => FlowGraphService.State.Rank(x.Key)))
            lines.Add(Say("Latest run of {0} pipelines: {1}.", grp.Count(), W(grp.Key)));
        var groups = g.Nodes.Where(n => n.GroupName is { Length: > 0 }).GroupBy(n => n.GroupName!).ToList();
        if (groups.Count > 0) lines.Add(Say("Related pipelines are grouped by scenario: {0}.", string.Join(", ", groups.Take(6).Select(x => $"{x.Key} ({x.Count(n => n.Kind == FlowNodeKind.Pipeline)})"))));
        lines.Add(Say(Basis));
        return lines;
    }

    private static IReadOnlyList<string> Tokens(string q) =>
        Regex.Matches(q.ToLowerInvariant(), @"[\p{L}\p{N}]+").Select(m => m.Value).Where(t => t.Length > 1 && !Stop.Contains(t)).Select(Stem).Distinct().ToList();

    private static string Stem(string t) => t.Length > 3 && t.EndsWith('s') && !t.EndsWith("ss") ? t[..^1] : t;

    /// <summary>Boxes whose name or path contains the words of the question, best match first. Underscores and dots count as spaces.</summary>
    private static List<FlowNode> Find(FlowGraph g, string q, Func<FlowNode, bool>? only = null)
    {
        var tokens = Tokens(q);
        if (tokens.Count == 0) return [];
        var scored = g.Nodes.Where(n => only?.Invoke(n) ?? true).Select(n =>
        {
            var hay = Regex.Replace(($"{n.Label} {n.ObjectPath}").ToLowerInvariant(), @"[_.\-/\\]+", " ");
            return (n, hits: tokens.Count(t => hay.Contains(t)));
        }).Where(x => x.hits > 0).ToList();
        if (scored.Count == 0) return [];
        var best = scored.Max(x => x.hits);
        return scored.Where(x => x.hits == best && (best == tokens.Count || best >= 2 || tokens.Count == 1)).Select(x => x.n).ToList();
    }

    private static List<ExplainPoint> Producer(FlowGraph g, string q, FlowNode? selected)
    {
        var byId = g.Nodes.ToDictionary(n => n.Id);
        var hits = Find(g, q, n => n.Kind != FlowNodeKind.Group);
        if (hits.Count == 0 && selected is not null && Regex.IsMatch(q, @"\b(this|it)\b", RegexOptions.IgnoreCase)) hits = [selected];
        if (hits.Count == 0) return One("I could not find a table or pipeline on this flow that matches \"{0}\". Try the name as it appears on a box, or use Search.", q.Trim().TrimEnd('?'));
        var lines = new List<ExplainPoint>();
        foreach (var h in hits.Take(4))
        {
            if (h.Kind == FlowNodeKind.Pipeline)
            {
                var outs = g.Edges.Where(e => e.From == h.Id && e.Kind == "writes").Select(e => byId[e.To]).ToList();
                lines.Add(outs.Count == 0 ? Say("Pipeline '{0}' writes no table on this flow. Last run: {1}.", h.Label, W(h.Status))
                    : Say("Pipeline '{0}' writes {1}. Last run: {2}.", h.Label, Names(outs, 5), W(h.Status)));
                continue;
            }
            var writers = g.Edges.Where(e => e.To == h.Id && e.Kind == "writes").Select(e => byId[e.From]).ToList();
            if (writers.Count == 0) { lines.Add(Say("'{0}' is not written by any pipeline on this flow; it is a source ({1}).", h.Label, h.Detail)); continue; }
            foreach (var w in writers)
            {
                var ins = g.Edges.Where(e => e.To == w.Id).Select(e => byId[e.From]).ToList();
                lines.Add(ins.Count == 0 ? Say("'{0}' is produced by pipeline '{1}' ({2}), which has no listed input.", h.Label, w.Label, w.Detail)
                    : Say("'{0}' is produced by pipeline '{1}' ({2}), which reads {3}.", h.Label, w.Label, w.Detail, Names(ins, 6)));
                lines.Add(w.LastAt is { } at ? Say("Its last run: {0}, at {1:u}.", W(w.Status), at) : Say("Its last run: {0}.", W(w.Status)));
            }
        }
        if (hits.Count > 4) lines.Add(Say("{0} more boxes match; select one to be specific.", hits.Count - 4));
        lines.Add(Say(Basis));
        return lines;
    }

    private static List<ExplainPoint> Lineage(FlowGraph g, string q, FlowNode? selected)
    {
        var hits = Find(g, q, n => n.Kind != FlowNodeKind.Group);
        var target = hits.Count == 1 ? hits[0] : selected ?? (hits.Count > 0 ? hits[0] : null);
        if (target is null) return One("Select a box, or name one, and I will list what feeds it and what depends on it.");
        var map = g.Nodes.ToDictionary(n => n.Id);
        List<FlowNode> Walk(bool down)
        {
            var seen = new HashSet<string> { target.Id }; var queue = new Queue<string>([target.Id]); var order = new List<string>();
            while (queue.Count > 0)
            {
                var at = queue.Dequeue();
                foreach (var e in g.Edges.Where(e => down ? e.From == at : e.To == at))
                {
                    var next = down ? e.To : e.From;
                    if (seen.Add(next)) { queue.Enqueue(next); order.Add(next); }
                }
            }
            return order.Select(i => map[i]).ToList();
        }
        var up = Walk(false); var dn = Walk(true);
        var kind = target.Role switch { FlowRole.Source => "Source dataset", FlowRole.Transform => "Transformation", FlowRole.Intermediate => "Intermediate dataset", FlowRole.Output => "Published output", _ => "Group of pipelines" };
        var lines = new List<ExplainPoint> { Say("'{0}' is a: {1}.", target.Label, new ExplainWord(kind)) };
        lines.Add(up.Count == 0 ? Say("Nothing feeds it on this flow; it is where data starts.") : Say("It depends on {0} upstream boxes: {1}.", up.Count, Names(up, 8)));
        lines.Add(dn.Count == 0 ? Say("Nothing reads it on this flow.") : Say("{0} downstream boxes depend on it: {1}.", dn.Count, Names(dn, 8)));
        lines.Add(Say(Basis));
        return lines;
    }

    private async Task<List<ExplainPoint>> WhyFailedAsync(FlowGraph g, FlowNode? selected, CancellationToken ct)
    {
        FlowNode? pick = selected is { Kind: FlowNodeKind.Pipeline } ? selected : null;
        if (pick is null && selected is { Kind: FlowNodeKind.Table } t)
            pick = g.Edges.Where(e => e.To == t.Id && e.Kind == "writes").Select(e => g.Nodes.First(n => n.Id == e.From)).FirstOrDefault();
        if (pick is null)
        {
            var failed = g.Nodes.Where(n => n.Kind == FlowNodeKind.Pipeline && n.Status == FlowGraphService.State.Failed).ToList();
            if (failed.Count == 0) return One("No pipeline on this flow has failed in its latest run.");
            if (failed.Count > 1) return [Say("{0} pipelines failed in their latest run: {1}. Select one and ask again to see why.", failed.Count, Names(failed, 8)), Say(Basis)];
            pick = failed[0];
        }
        if (pick.Status != FlowGraphService.State.Failed || pick.LastRunId is null)
        {
            var lines = new List<ExplainPoint> { Say("Pipeline '{0}' did not fail: its status is {1}.", pick.Label, W(pick.Status)) };
            if (pick.Note.Length > 0) lines.Add(Say(pick.Note));
            lines.Add(Say(Basis));
            return lines;
        }
        var d = await runService.GetAsync(pick.LastRunId.Value, ct);
        var history = await runService.ListAsync(pick.PipelineId, 10, ct); // bounded
        var e = RunExplainer.Explain(d.Run, history, d.Log);
        var answer = new List<ExplainPoint> { Say("Pipeline '{0}' failed.", pick.Label), e.Head };
        answer.AddRange(e.Points);
        answer.Add(Say(Basis));
        return answer;
    }

    private async Task<List<ExplainPoint>> ColumnAsync(FlowGraph g, FlowNode? selected, string q, CancellationToken ct)
    {
        var m = Regex.Match(q, @"(?:column|field)\s+[""'`]?(?<c>[\p{L}\p{N}_]+)", RegexOptions.IgnoreCase);
        if (!m.Success) m = Regex.Match(q, @"[""'`]?(?<c>[\p{L}\p{N}_]+)[""'`]?\s+(?:column|field)", RegexOptions.IgnoreCase);
        var word = m.Success ? m.Groups["c"].Value : "";
        if (word.Length == 0 || Stop.Contains(word) || new[] { "the", "this", "a", "that", "my", "any", "every" }.Contains(word.ToLowerInvariant()))
            return One("Tell me which column, for example \"What happens if I change the customer column?\".");
        var objects = await impact.ObjectsAsync(ct);
        var scoped = objects.AsEnumerable();
        if (selected is { ConnectionId: { } sc, ObjectPath: { } sp })
            scoped = scoped.Where(o => o.ConnectionId == sc && ImpactService.Norm(o.ObjectPath) == ImpactService.Norm(sp));
        var onFlow = g.Nodes.Where(n => n.ConnectionId is not null && n.ObjectPath is not null).Select(n => (n.ConnectionId!.Value, ImpactService.Norm(n.ObjectPath!))).ToHashSet();
        var cands = scoped.Where(o => onFlow.Contains((o.ConnectionId, ImpactService.Norm(o.ObjectPath))))
            .SelectMany(o => o.Columns.Where(c => c.Contains(word, StringComparison.OrdinalIgnoreCase)).Select(c => (Obj: o, Col: c))).ToList();
        if (cands.Count == 0) return One("No column matching \"{0}\" is known on this flow. Columns are taken from saved pipeline designs.", word);
        if (cands.Count > 4 && selected is null)
            return [Say("\"{0}\" matches {1} columns: {2}. Select the table, or give the full column name, and ask again.", word, cands.Count, string.Join(", ", cands.Take(8).Select(c => $"{c.Obj.ObjectPath}.{c.Col}")) + (cands.Count > 8 ? " …" : "")), Say(Basis)];
        var lines = new List<ExplainPoint>();
        foreach (var (o, col) in cands.Take(4))
        {
            var r = await impact.AnalyzeAsync(o.ConnectionId, o.ObjectPath, col, ct);
            if (r.Pipelines.Count == 0) { lines.Add(Say("{0}.{1}: no pipeline uses this column, so changing it affects nothing else on the flow.", o.ObjectPath, col)); continue; }
            lines.Add(Say("{0}.{1}: {2} pipelines depend on it, {3} would break.", o.ObjectPath, col, r.Pipelines.Count, r.Breaking));
            foreach (var p in r.Pipelines.Take(6))
                lines.Add(p.AffectedOutputs.Count > 0
                    ? Say(p.Breaks ? "• '{0}' ({1}) would break; it affects {2}." : "• '{0}' ({1}); it affects {2}.", p.Pipeline, p.How, string.Join(", ", p.AffectedOutputs.Take(4)))
                    : Say(p.Breaks ? "• '{0}' ({1}) would break." : "• '{0}' ({1}).", p.Pipeline, p.How));
            if (r.DownstreamTables.Count > 0) lines.Add(Say("Downstream tables: {0}.", string.Join(", ", r.DownstreamTables.Take(6).Select(t => t.ObjectPath))));
            if (r.Scenarios.Count > 0) lines.Add(Say("Scenarios that run them: {0}.", string.Join(", ", r.Scenarios.Take(4))));
        }
        if (cands.Count > 4) lines.Add(Say("{0} more columns match; select a table to narrow it.", cands.Count - 4));
        lines.Add(Say(Basis));
        return lines;
    }
}
