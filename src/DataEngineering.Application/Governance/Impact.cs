using DataEngineering.Compiler;
using DataEngineering.Transformations.Steps;
using DataEngineering.Domain;

namespace DataEngineering.Application.Governance;

/// <summary>An object (table, file, API resource) as pipelines refer to it.</summary>
public sealed record ImpactObject(Guid ConnectionId, string ConnectionName, string ObjectPath, IReadOnlyList<string> Columns, string Roles);

public sealed record ImpactedPipeline(Guid PipelineId, string Pipeline, int Depth, string How, string Destination,
    IReadOnlyList<string> AffectedOutputs, IReadOnlyList<string> Steps, IReadOnlyList<string> QualityRules, bool Breaks, bool Deployed, bool Scheduled);

public sealed record ImpactReport(ImpactObject Object, string? Column, IReadOnlyList<ImpactedPipeline> Pipelines, IReadOnlyList<string> Scenarios,
    IReadOnlyList<(Guid ConnectionId, string ObjectPath)> DownstreamTables)
{
    public int Breaking => Pipelines.Count(p => p.Breaks);
}

/// <summary>
/// "What breaks if I change this?" From the designs (not guesses): pipelines that read the object as source, lookup
/// or union; which of their output columns and steps depend on the column; quality rules on those outputs; and,
/// following each destination table, the pipelines that read it in turn (up to 5 levels).
/// </summary>
public sealed class ImpactService(IPipelineRepository pipelines, IConnectionRepository connections, IScenarioRepository scenarios,
    IScheduleRepository schedules, AccessGuard guard, Platform.ProjectService projectScope)
{
    public const int MaxDepth = 5;

    public static string Norm(string path) => path.Replace("[", "").Replace("]", "").Replace("\"", "").Trim().ToLowerInvariant();

    private static string TargetPath(PipelineDefinition p) => string.IsNullOrWhiteSpace(p.Target.Schema) ? p.Target.Table : DataEngineering.Connectors.Abstractions.ConnectorExtensions.JoinObjectPath(p.Target.Schema, p.Target.Table);

    /// <summary>Every object a pipeline reads or writes, with the columns known from the designs.</summary>
    public async Task<IReadOnlyList<ImpactObject>> ObjectsAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var names = (await connections.ListAsync(ct)).ToDictionary(c => c.Id, c => c.Name);
        var map = new Dictionary<(Guid, string), (string Path, SortedSet<string> Cols, SortedSet<string> Roles)>();
        void Add(Guid conn, string path, IEnumerable<string> cols, string role)
        {
            if (conn == Guid.Empty || string.IsNullOrWhiteSpace(path)) return;
            var key = (conn, Norm(path));
            if (!map.TryGetValue(key, out var e)) map[key] = e = (path, new(StringComparer.OrdinalIgnoreCase), new());
            foreach (var c in cols) e.Cols.Add(c);
            e.Roles.Add(role);
        }
        var scope = await projectScope.ScopeAsync(ct);
        foreach (var p in (await pipelines.ListAsync(ct)).Where(p => scope.CanOpen(p.ProjectId)))
        {
            if (!p.Source.IsQuery) Add(p.Source.ConnectionId, p.Source.ObjectPath, p.Columns.Select(c => c.SourceName), "source");
            foreach (var s in p.Steps.Where(s => s.Other is not null)) Add(s.Other!.ConnectionId, s.Other.ObjectPath, s.Other.Columns.Select(c => c.Name), s.Kind.ToString().ToLowerInvariant());
            var flow = PipelineCompiler.Flow(p, "src", o => o.ObjectPath);
            Add(p.Target.ConnectionId, TargetPath(p), flow.Final.Select(c => c.Name), "destination");
        }
        return map.Select(kv => new ImpactObject(kv.Key.Item1, names.GetValueOrDefault(kv.Key.Item1, "?"), kv.Value.Path, kv.Value.Cols.ToList(), string.Join(", ", kv.Value.Roles)))
                  .OrderBy(o => o.ConnectionName).ThenBy(o => o.ObjectPath).ToList();
    }

    public async Task<ImpactReport> AnalyzeAsync(Guid connectionId, string objectPath, string? column, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        // Impact is followed through every pipeline so nothing downstream is missed; pipelines in projects the user is not
        // a member of are reported without their name or design details.
        var all = await pipelines.ListAsync(ct);
        var scope = await projectScope.ScopeAsync(ct);
        var names = (await connections.ListAsync(ct)).ToDictionary(c => c.Id, c => c.Name);
        var scheduled = (await schedules.ListAsync(ct)).Where(s => s.Enabled).Select(s => s.PipelineId).ToHashSet();
        var objects = await ObjectsAsync(ct);
        var obj = objects.FirstOrDefault(o => o.ConnectionId == connectionId && Norm(o.ObjectPath) == Norm(objectPath))
                  ?? new ImpactObject(connectionId, names.GetValueOrDefault(connectionId, "?"), objectPath, [], "not used by any pipeline");
        column = string.IsNullOrWhiteSpace(column) ? null : column.Trim();

        var results = new List<ImpactedPipeline>();
        var seen = new HashSet<Guid>();
        var tables = new List<(Guid, string)>();
        // Breadth-first: the object itself, then each affected destination table (with the affected output columns).
        var queue = new Queue<(Guid Conn, string Path, IReadOnlyList<string>? Cols, int Depth)>();
        queue.Enqueue((connectionId, objectPath, column is null ? null : [column], 1));
        while (queue.Count > 0)
        {
            var (conn, path, cols, depth) = queue.Dequeue();
            if (depth > MaxDepth) continue;
            foreach (var p in all)
            {
                if (seen.Contains(p.Id)) continue;
                var how = new List<string>();
                var prefixes = new List<string>();
                if (!p.Source.IsQuery && p.Source.ConnectionId == conn && Norm(p.Source.ObjectPath) == Norm(path)) { how.Add("reads it as source"); prefixes.Add("src"); }
                foreach (var s in p.Steps.Where(s => s.Enabled && s.Other is { } o && o.ConnectionId == conn && Norm(o.ObjectPath) == Norm(path)))
                { how.Add($"{s.Kind.ToString().ToLowerInvariant()} step '{s.Name}'"); prefixes.Add("other:" + Norm(path)); }
                if (how.Count == 0) continue;

                var flow = PipelineCompiler.Flow(p, "src", o => "other:" + Norm(o.ObjectPath));
                bool Hits(FlowColumn c) => cols is null
                    ? c.Sources.Any(src => prefixes.Any(px => src.StartsWith(px + ".", StringComparison.OrdinalIgnoreCase)))
                    : c.Sources.Any(src => prefixes.Any(px => cols.Any(col => string.Equals(src, $"{px}.{col}", StringComparison.OrdinalIgnoreCase))));
                var outputs = flow.Final.Where(Hits).Select(c => c.Name).ToList();
                // Steps that name the column (or, for the whole object, every step) depend on it.
                var mapped = cols is null ? null : p.Columns.Where(m => m.Include && cols.Contains(m.SourceName, StringComparer.OrdinalIgnoreCase)).Select(m => m.TargetName.Trim()).ToList();
                var steps = p.Steps.Where(s => s.Enabled && (mapped is null || Mentions(s, mapped))).Select(s => $"{s.Name}: {s.Describe()}").ToList();
                var rules = p.QualityRules.Where(r => r.Enabled && r.Columns.Any(c => outputs.Contains(c, StringComparer.OrdinalIgnoreCase) || (mapped?.Contains(c, StringComparer.OrdinalIgnoreCase) ?? false))).Select(r => r.Name).ToList();
                var usedAsKey = mapped is not null && (p.Columns.Any(m => m.Include && m.IsKey && mapped.Contains(m.TargetName.Trim(), StringComparer.OrdinalIgnoreCase))
                                                     || p.Target.KeyColumns.Any(k => outputs.Contains(k, StringComparer.OrdinalIgnoreCase)) || string.Equals(p.WatermarkColumn, mapped.FirstOrDefault(), StringComparison.OrdinalIgnoreCase));
                var breaks = cols is null || mapped!.Count != 0 || outputs.Count > 0 || steps.Count > 0;
                if (cols is not null && !breaks) continue; // reads the object but not this column
                seen.Add(p.Id);
                var dest = $"{names.GetValueOrDefault(p.Target.ConnectionId, "?")} · {TargetPath(p)}";
                if (usedAsKey) how.Add("the column is a key or watermark");
                if (scope.CanOpen(p.ProjectId))
                    results.Add(new(p.Id, p.Name, depth, string.Join("; ", how), dest, outputs, steps, rules, breaks, p.DeployedVersion is not null, scheduled.Contains(p.Id)));
                else
                    results.Add(new(Guid.Empty, "A pipeline in a project you are not a member of", depth, "reads it", "(hidden)", [], [], [], breaks, p.DeployedVersion is not null, scheduled.Contains(p.Id)));
                if (p.Target.ConnectionId != Guid.Empty)
                {
                    tables.Add((p.Target.ConnectionId, TargetPath(p)));
                    queue.Enqueue((p.Target.ConnectionId, TargetPath(p), cols is null ? null : outputs, depth + 1));
                }
            }
        }
        var ids = results.Select(r => r.PipelineId).ToHashSet();
        var sc = (await scenarios.ListAsync(ct)).Where(s => s.Steps.Any(x => ids.Contains(x.PipelineId)) && scope.CanOpen(s.ProjectId)).Select(s => s.Name).ToList();
        return new(obj, column, results, sc, tables);
    }

    private static bool Mentions(StepDefinition s, IReadOnlyList<string> cols)
    {
        bool Has(string? x) => x is not null && cols.Any(c => string.Equals(x, c, StringComparison.OrdinalIgnoreCase));
        bool In(string? text) => text is not null && cols.Any(c => System.Text.RegularExpressions.Regex.IsMatch(text, $@"(\[{System.Text.RegularExpressions.Regex.Escape(c)}\]|\b{System.Text.RegularExpressions.Regex.Escape(c)}\b)", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        return s.Columns.Any(Has) || s.SortKeys.Any(k => Has(k.Column)) || s.Keys.Any(k => Has(k.Left)) || Has(s.AsOfLeft) || s.Renames.Any(r => Has(r.From))
            || s.Converts.Any(c => Has(c.Column)) || s.Aggregates.Any(a => Has(a.Column)) || s.Windows.Any(w => Has(w.Column))
            || Has(s.PivotColumn) || Has(s.ValueColumn) || In(s.Expression);
    }
}
