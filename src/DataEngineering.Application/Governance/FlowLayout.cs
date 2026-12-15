using System.Globalization;
using System.Text;

namespace DataEngineering.Application.Governance;

public sealed record FlowBox(string Id, double X, double Y, double W, double H);

/// <summary>One drawn connection: Count is how many real dependencies it stands for (more than 1 only where a collapsed group merges them).</summary>
public sealed record FlowRoute(string From, string To, string Kind, string Path, int Count);

public sealed record FlowDrawing(IReadOnlyList<FlowBox> Boxes, IReadOnlyList<FlowRoute> Routes, double Width, double Height, int Crossings, int Layers);

/// <summary>
/// Layered left-to-right layout of a dependency graph: longest-path layers, long edges split into per-layer waypoints so ordering
/// sees them, barycentre sweeps plus neighbour swaps to cut crossings, then vertical placement that pulls each box towards its
/// neighbours without ever letting two boxes in a layer overlap. Pure and deterministic: the same graph gives the same drawing.
/// </summary>
public static class FlowLayout
{
    public const double GapX = 84, GapY = 26, DummyGap = 12, DummyHeight = 6;

    private sealed class V
    {
        public string Id = ""; public bool Dummy; public int L, Pos; public double W, H, X, Y;
        public readonly List<V> In = [], Out = [];
    }

    public static FlowDrawing Compute(IReadOnlyList<string> ids, IReadOnlyList<(string From, string To, string Kind, int Count)> edges,
        Func<string, (double W, double H)> size, IReadOnlyDictionary<string, (double Dx, double Dy)>? offsets = null)
    {
        var real = new Dictionary<string, V>();
        foreach (var id in ids)
        {
            if (real.ContainsKey(id)) continue;
            var (w, h) = size(id);
            real[id] = new V { Id = id, W = w, H = h };
        }
        var list = edges.Where(e => e.From != e.To && real.ContainsKey(e.From) && real.ContainsKey(e.To)).ToList();

        // 1. Break cycles: an edge that closes a cycle is drawn as a loop back and does not take part in layering.
        var adj = real.Keys.ToDictionary(k => k, _ => new List<string>());
        foreach (var e in list) adj[e.From].Add(e.To);
        var state = new Dictionary<string, int>();
        var back = new HashSet<(string, string)>();
        void Dfs(string u)
        {
            state[u] = 1;
            foreach (var v in adj[u])
            {
                if (!state.TryGetValue(v, out var s)) Dfs(v);
                else if (s == 1) back.Add((u, v));
            }
            state[u] = 2;
        }
        foreach (var id in real.Keys) if (!state.ContainsKey(id)) Dfs(id);
        var forward = list.Where(e => !back.Contains((e.From, e.To))).ToList();

        // 2. Layers: longest path from the left; a box with nothing before it sits just before its first reader, which keeps edges short.
        var preds = real.Keys.ToDictionary(k => k, _ => new List<string>());
        var succs = real.Keys.ToDictionary(k => k, _ => new List<string>());
        foreach (var e in forward) { preds[e.To].Add(e.From); succs[e.From].Add(e.To); }
        var layer = real.Keys.ToDictionary(k => k, _ => 0);
        var indeg = real.Keys.ToDictionary(k => k, k => preds[k].Count);
        var queue = new Queue<string>(real.Keys.Where(k => indeg[k] == 0));
        var topo = new List<string>();
        while (queue.Count > 0)
        {
            var u = queue.Dequeue(); topo.Add(u);
            foreach (var v in succs[u]) { layer[v] = Math.Max(layer[v], layer[u] + 1); if (--indeg[v] == 0) queue.Enqueue(v); }
        }
        foreach (var u in Enumerable.Reverse(topo))
            if (preds[u].Count == 0 && succs[u].Count > 0) layer[u] = succs[u].Min(v => layer[v]) - 1;
        var minLayer = real.Count == 0 ? 0 : layer.Values.Min();
        foreach (var k in layer.Keys.ToList()) layer[k] -= minLayer;
        foreach (var v in real.Values) v.L = layer[v.Id];

        // 3. Waypoints: an edge that spans several layers gets one tiny box in each layer it passes through.
        var all = real.Values.ToList();
        var chains = new Dictionary<(string, string), List<V>>();
        foreach (var e in forward)
        {
            var a = real[e.From]; var b = real[e.To];
            var chain = new List<V>();
            var prev = a;
            for (var l = a.L + 1; l < b.L; l++)
            {
                var d = new V { Id = $"~{e.From}>{e.To}@{l}", Dummy = true, L = l, W = 0, H = DummyHeight };
                all.Add(d); chain.Add(d); prev.Out.Add(d); d.In.Add(prev); prev = d;
            }
            prev.Out.Add(b); b.In.Add(prev);
            chains[(e.From, e.To)] = chain;
        }
        var layerCount = all.Count == 0 ? 0 : all.Max(v => v.L) + 1;
        var layers = Enumerable.Range(0, layerCount).Select(_ => new List<V>()).ToList();
        foreach (var v in all.OrderBy(v => v.Dummy)) layers[v.L].Add(v);
        void Renumber() { foreach (var l in layers) for (var i = 0; i < l.Count; i++) l[i].Pos = i; }
        Renumber();

        // 4. Order boxes inside layers to reduce crossings.
        int Between(int l)
        {
            var pairs = new List<(int, int)>();
            foreach (var u in layers[l]) foreach (var v in u.Out) pairs.Add((u.Pos, v.Pos));
            var n = 0;
            for (var i = 0; i < pairs.Count; i++) for (var j = i + 1; j < pairs.Count; j++)
                if ((pairs[i].Item1 - pairs[j].Item1) * (pairs[i].Item2 - pairs[j].Item2) < 0) n++;
            return n;
        }
        int Total() { var n = 0; for (var l = 0; l + 1 < layerCount; l++) n += Between(l); return n; }
        var best = Total();
        var bestOrder = layers.Select(l => l.ToList()).ToList();
        for (var sweep = 0; sweep < 14 && best > 0; sweep++)
        {
            var down = sweep % 2 == 0;
            var order = down ? Enumerable.Range(1, Math.Max(0, layerCount - 1)) : Enumerable.Range(0, Math.Max(0, layerCount - 1)).Reverse();
            foreach (var l in order)
            {
                var nb = down ? (Func<V, List<V>>)(v => v.In) : v => v.Out;
                double Key(V v) { var ns = nb(v); return ns.Count == 0 ? v.Pos : ns.Average(n => (double)n.Pos); }
                layers[l] = layers[l].OrderBy(Key).ThenBy(v => v.Pos).ToList();
                for (var i = 0; i < layers[l].Count; i++) layers[l][i].Pos = i;
            }
            var t = Total();
            if (t < best) { best = t; bestOrder = layers.Select(l => l.ToList()).ToList(); }
        }
        for (var l = 0; l < layerCount; l++) layers[l] = bestOrder[l].ToList();
        Renumber();
        if (all.Count <= 900)
            for (var round = 0; round < 4 && best > 0; round++)
            {
                var improved = false;
                for (var l = 0; l < layerCount; l++)
                    for (var i = 0; i + 1 < layers[l].Count; i++)
                    {
                        int Local() => (l > 0 ? Between(l - 1) : 0) + (l + 1 < layerCount ? Between(l) : 0);
                        var before = Local();
                        (layers[l][i], layers[l][i + 1]) = (layers[l][i + 1], layers[l][i]);
                        layers[l][i].Pos = i; layers[l][i + 1].Pos = i + 1;
                        if (Local() < before) { improved = true; }
                        else { (layers[l][i], layers[l][i + 1]) = (layers[l][i + 1], layers[l][i]); layers[l][i].Pos = i; layers[l][i + 1].Pos = i + 1; }
                    }
                if (!improved) break;
            }
        var crossings = Total();

        // 5. Horizontal: one column per layer.
        var colX = new double[layerCount]; var colW = new double[layerCount];
        for (var l = 0; l < layerCount; l++) colW[l] = layers[l].Where(v => !v.Dummy).Select(v => v.W).DefaultIfEmpty(0).Max();
        for (var l = 1; l < layerCount; l++) colX[l] = colX[l - 1] + colW[l - 1] + GapX;
        foreach (var v in all) v.X = v.Dummy ? colX[v.L] + colW[v.L] / 2 : colX[v.L] + (colW[v.L] - v.W) / 2;

        // 6. Vertical: stack, then repeatedly pull each box to the average height of its neighbours (isotonic fit keeps the order and the gaps).
        double Gap(V a, V b) => a.Dummy || b.Dummy ? DummyGap : GapY;
        foreach (var l in layers) { var y = 0.0; for (var i = 0; i < l.Count; i++) { l[i].Y = y; y += l[i].H + (i + 1 < l.Count ? Gap(l[i], l[i + 1]) : 0); } }
        var tallest = layers.Count == 0 ? 0 : layers.Max(l => l.Count == 0 ? 0 : l[^1].Y + l[^1].H);
        foreach (var l in layers) if (l.Count > 0) { var shift = (tallest - (l[^1].Y + l[^1].H)) / 2; foreach (var v in l) v.Y += shift; }
        void Fit(List<V> l, Func<V, List<V>> nb)
        {
            if (l.Count == 0) return;
            var desired = new double[l.Count]; var off = new double[l.Count];
            for (var i = 0; i < l.Count; i++)
            {
                var ns = nb(l[i]);
                desired[i] = ns.Count == 0 ? l[i].Y : ns.Average(n => n.Y + n.H / 2) - l[i].H / 2;
                off[i] = i == 0 ? 0 : off[i - 1] + l[i - 1].H + Gap(l[i - 1], l[i]);
            }
            // pool adjacent violators on z = desired - off (must be non-decreasing)
            var blocks = new List<(double Sum, int N, int Start)>();
            for (var i = 0; i < l.Count; i++)
            {
                blocks.Add((desired[i] - off[i], 1, i));
                while (blocks.Count > 1 && blocks[^2].Sum / blocks[^2].N > blocks[^1].Sum / blocks[^1].N)
                {
                    var b = blocks[^1]; var a = blocks[^2];
                    blocks.RemoveRange(blocks.Count - 2, 2); blocks.Add((a.Sum + b.Sum, a.N + b.N, a.Start));
                }
            }
            foreach (var b in blocks) for (var i = b.Start; i < b.Start + b.N; i++) l[i].Y = b.Sum / b.N + off[i];
        }
        for (var it = 0; it < 8; it++)
        {
            for (var l = 1; l < layerCount; l++) Fit(layers[l], v => v.In);
            for (var l = layerCount - 2; l >= 0; l--) Fit(layers[l], v => v.Out);
        }
        var minY = all.Count == 0 ? 0 : all.Min(v => v.Y);
        foreach (var v in all) v.Y -= minY;

        // 7. Positions the person set by hand move a box, never the graph.
        var boxes = real.Values.Select(v =>
        {
            var (dx, dy) = offsets is not null && offsets.TryGetValue(v.Id, out var o) ? o : (0, 0);
            return (V: v, Dx: dx, Dy: dy);
        }).ToList();
        var moved = boxes.Where(b => b.Dx != 0 || b.Dy != 0).Select(b => b.V.Id).ToHashSet();
        var pos = boxes.ToDictionary(b => b.V.Id, b => new FlowBox(b.V.Id, b.V.X + b.Dx, b.V.Y + b.Dy, b.V.W, b.V.H));
        var lowX = pos.Values.Select(b => b.X).DefaultIfEmpty(0).Min(); var lowY = pos.Values.Select(b => b.Y).DefaultIfEmpty(0).Min();
        if (lowX < 0 || lowY < 0)
        {
            var sx = Math.Min(0, lowX); var sy = Math.Min(0, lowY);
            foreach (var k in pos.Keys.ToList()) { var b = pos[k]; pos[k] = b with { X = b.X - sx, Y = b.Y - sy }; }
            foreach (var v in all) { v.X -= sx; v.Y -= sy; }
        }

        // 8. Routes.
        static string F(double d) => d.ToString("0.#", CultureInfo.InvariantCulture);
        string Curve(IReadOnlyList<(double X, double Y)> p)
        {
            var sb = new StringBuilder($"M{F(p[0].X)},{F(p[0].Y)}");
            for (var i = 1; i < p.Count; i++)
            {
                var mx = (p[i - 1].X + p[i].X) / 2;
                sb.Append($" C{F(mx)},{F(p[i - 1].Y)} {F(mx)},{F(p[i].Y)} {F(p[i].X)},{F(p[i].Y)}");
            }
            return sb.ToString();
        }
        var routes = new List<FlowRoute>();
        foreach (var e in list)
        {
            var a = pos[e.From]; var b = pos[e.To];
            var start = (a.X + a.W, a.Y + a.H / 2); var end = (b.X, b.Y + b.H / 2);
            string path;
            if (back.Contains((e.From, e.To)) || b.X < a.X + a.W - 1)
            {
                // against the flow: leave on the right, swing round, enter on the left
                var dy = Math.Max(a.H, b.H) + 40;
                var lift = Math.Min(a.Y, b.Y) - dy;
                path = $"M{F(start.Item1)},{F(start.Item2)} C{F(start.Item1 + 70)},{F(start.Item2)} {F(start.Item1 + 70)},{F(lift)} {F((start.Item1 + end.Item1) / 2)},{F(lift)} S{F(end.Item1 - 70)},{F(end.Item2)} {F(end.Item1)},{F(end.Item2)}";
            }
            else
            {
                var pts = new List<(double X, double Y)> { start };
                if (!moved.Contains(e.From) && !moved.Contains(e.To) && chains.TryGetValue((e.From, e.To), out var ch))
                    foreach (var d in ch) pts.Add((d.X, d.Y + d.H / 2));
                pts.Add(end);
                path = Curve(pts);
            }
            routes.Add(new(e.From, e.To, e.Kind, path, e.Count));
        }
        var width = pos.Values.Select(b => b.X + b.W).DefaultIfEmpty(0).Max();
        var height = pos.Values.Select(b => b.Y + b.H).DefaultIfEmpty(0).Max();
        return new(ids.Where(real.ContainsKey).Distinct().Select(i => pos[i]).ToList(), routes, width, height, crossings, layerCount);
    }
}
