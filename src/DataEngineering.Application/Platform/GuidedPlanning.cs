using System.Text.RegularExpressions;
using DataEngineering.Application.Pipelines;
using DataEngineering.Compiler;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Platform;

/// <summary>The pipeline the plan proposes, with the evidence for each decision and the warnings the compiler raised.</summary>
public sealed record GuidedProposal(PipelineDefinition Design, IReadOnlyList<string> Notes, IReadOnlyList<string> Warnings);

/// <summary>Where the plan's results are written: the connection, whether it can update rows and whether loaded tables can be read back.</summary>
public sealed record GuidedDestination(Guid ConnectionId, bool Upserts, bool Readable, string Schema);

/// <summary>
/// Turns intent + profiles + accepted relationships into one PipelineDefinition made only of existing step kinds, so the
/// designer, compiler, preview and runtime treat it like any pipeline a person built. Pure: nothing is read or saved here.
/// Exact choices (an answered question, an approved business definition, a validated AI plan) win over heuristics.
/// </summary>
public static class GuidedPlanner
{
    static readonly Regex IdLike = new(@"(^id$|_id$|[a-z]id$|^code$|_code$|^key$|_key$|number$|^no$|_no$|^pk$)", RegexOptions.IgnoreCase);
    static readonly Regex Modified = new("(modif|updat|chang|lastedit|last_edit|timestamp|etl_?date|load_?date|created)", RegexOptions.IgnoreCase);
    static readonly Regex LabelLike = new("(name|title|region|country|city|segment|category|type|group|status|area|community)", RegexOptions.IgnoreCase);

    public sealed record SourceInfo(GuidedSource Source, ObjectProfile? Profile, IReadOnlyList<ColumnMapping> Columns, OtherSource Other);

    static long Rows(SourceInfo s) => s.Profile?.RowCountEstimate ?? s.Profile?.RowsScanned ?? 0;

    /// <summary>The fact: on the many side of an accepted relationship, with a date and a measure; ties go to the larger table.</summary>
    public static SourceInfo PickFact(GuidedDraft d, IReadOnlyList<SourceInfo> sources)
    {
        var accepted = d.Relationships.Where(r => r.Status == "Accepted").ToList();
        var measured = d.Intent.MeasureColumns.Select(m => m[..m.LastIndexOf('.')]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return sources.OrderByDescending(s => (measured.Contains(s.Source.ObjectPath) ? 8 : 0)
                + (accepted.Any(r => Same(r.FromObject, s.Source) && !accepted.Any(x => Same(x.ToObject, s.Source))) ? 4 : 0)
                + (DateColumn(s) is not null ? 2 : 0) + (Measures(s, d.Intent).Count > 0 ? 1 : 0)).ThenByDescending(Rows).First();
    }

    /// <summary>The joins to make from a starting table, breadth first: direct lookups, then the tables those point to (multi-hop).</summary>
    public static List<(GuidedRelationship Rel, SourceInfo From, SourceInfo To, int Depth)> Hops(GuidedDraft d, IReadOnlyList<SourceInfo> sources, SourceInfo start, int maxDepth = 3)
    {
        var accepted = d.Relationships.Where(r => r.Status == "Accepted").ToList();
        var result = new List<(GuidedRelationship, SourceInfo, SourceInfo, int)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { start.Source.ObjectPath };
        var frontier = new List<(SourceInfo S, int Depth)> { (start, 0) };
        while (frontier.Count > 0)
        {
            var next = new List<(SourceInfo, int)>();
            foreach (var (from, depth) in frontier)
            {
                if (depth >= maxDepth) continue;
                foreach (var r in accepted.Where(r => Same(r.FromObject, from.Source)))
                {
                    var to = sources.FirstOrDefault(s => Same(r.ToObject, s.Source));
                    if (to is null || !seen.Add(to.Source.ObjectPath)) continue;
                    result.Add((r, from, to, depth + 1));
                    next.Add((to, depth + 1));
                }
            }
            frontier = next;
        }
        return result;
    }

    /// <summary>Typed filters and answered exclusions for one table, as Filter steps whose expressions are built here (never by the AI).</summary>
    public static List<StepDefinition> FilterSteps(GuidedDraft d, SourceInfo s, Func<string, string> output, List<string> notes)
    {
        var steps = new List<StepDefinition>();
        var filters = d.Intent.Filters.Where(f => Same(f.Object, s.Source)).ToList();
        foreach (var q in d.Clarifications.Where(q => q.Kind == "exclude" && q.Answer == "Exclude them" && Same(q.Subject, s.Source)))
            filters.Add(new GuidedFilter { Object = q.Subject, Column = q.Column, Operator = "not in", Values = q.Values, Reason = "Answered: exclude them." });
        foreach (var f in filters)
        {
            if (!s.Columns.Any(c => c.SourceName.Equals(f.Column, StringComparison.OrdinalIgnoreCase))) continue;
            var col = $"[{output(f.Column).Replace("]", "]]")}]";
            string Lit(string v) => "'" + v.Replace("'", "''") + "'";
            var list = string.Join(", ", f.Values.Select(Lit));
            var expr = f.Operator switch
            {
                "in" => $"{col} IN ({list})",
                "not in" => $"{col} IS NULL OR NOT ({col} IN ({list}))",
                "is null" => $"{col} IS NULL",
                "is not null" => $"{col} IS NOT NULL",
                "<>" => $"{col} IS NULL OR {col} <> {Lit(f.Values[0])}",
                "=" or ">" or ">=" or "<" or "<=" => $"{col} {f.Operator} {(decimal.TryParse(f.Values[0], System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _) ? f.Values[0] : Lit(f.Values[0]))}",
                _ => null,
            };
            if (expr is null) continue;
            var label = f.Operator == "not in" ? $"Exclude {string.Join(", ", f.Values)}" : $"Keep {f.Column} {f.Operator} {string.Join(", ", f.Values)}".Trim();
            steps.Add(new StepDefinition { Kind = StepKind.Filter, Name = label.Length > 60 ? label[..60] : label, Expression = expr });
            notes.Add(f.Operator == "not in" ? $"Rows whose {f.Column} is {string.Join(" or ", f.Values)} are left out." : $"Only rows where {f.Column} {f.Operator} {string.Join(", ", f.Values)} are kept.");
        }
        return steps;
    }

    /// <summary>
    /// Builds a single pipeline: the main table, cleaned and filtered, joined (multi-hop) to the tables the person approved,
    /// optionally totalled per period and per the attributes named, written to the destination.
    /// </summary>
    public static GuidedProposal Build(GuidedDraft d, IReadOnlyList<SourceInfo> sources, Guid? destinationId, bool destinationUpserts, string schema, string? tableName)
    {
        var notes = new List<string>(); var warnings = new List<string>();
        if (sources.Count == 0) throw new ValidationException("Choose the data first.");
        var accepted = d.Relationships.Where(r => r.Status == "Accepted").ToList();
        var fact = PickFact(d, sources);
        notes.Add(sources.Count > 1 ? $"{fact.Source.Name} is the main table (the one the others describe); the rest are looked up." : $"{fact.Source.Name} is the only table.");

        var def = NewDesign(d, fact);
        string Out(string src) => def.Columns.FirstOrDefault(c => c.SourceName.Equals(src, StringComparison.OrdinalIgnoreCase))?.TargetName ?? src;
        var key = KeyColumn(fact);
        AddClean(d, def, notes);
        def.Steps.AddRange(FilterSteps(d, fact, Out, notes));
        if (d.Intent.Dedupe && (d.Intent.DedupeWord is null || Stem(fact.Source.Name).Contains(d.Intent.DedupeWord.TrimEnd('s'), StringComparison.OrdinalIgnoreCase)))
        {
            var dupPct = fact.Profile?.DuplicatePct ?? 0;
            def.Steps.Add(new StepDefinition { Kind = StepKind.Deduplicate, Name = "Remove duplicate rows", Columns = [] });
            notes.Add(dupPct > 0 ? $"Remove duplicates: {dupPct:P1} of {fact.Source.Name}'s profiled rows are exact duplicates; the first of each is kept."
                : $"Remove duplicates: the profile found no exact duplicate rows in {fact.Source.Name}; the step stays as a safeguard.");
        }

        // Joins, following approved relationships away from the main table (a → b → c), each keyed on the column as it is named by then.
        var outputs = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            [fact.Source.ObjectPath] = fact.Columns.Where(c => c.Include).ToDictionary(c => c.SourceName, c => c.TargetName, StringComparer.OrdinalIgnoreCase),
        };
        var broughtLabels = new List<string>();
        foreach (var (r, from, dim, depth) in Hops(d, sources, fact))
        {
            if (!outputs.TryGetValue(from.Source.ObjectPath, out var fromCols)) continue;
            var joinKeys = r.LookupKeys(k => fromCols.TryGetValue(k, out var name) ? name : throw new ValidationException($"Missing join column {k}."), k => k);
            var used = CurrentColumns(def);
            var bring = dim.Columns.Where(c => c.Include && !joinKeys.Any(k => k.Right.Equals(c.SourceName, StringComparison.OrdinalIgnoreCase)))
                .Select(c => new ForeignColumn(c.SourceName, c.TargetType, used.Contains(c.TargetName) ? $"{Stem(dim.Source.Name)}_{c.TargetName}" : null)).ToList();
            outputs[dim.Source.ObjectPath] = bring.ToDictionary(b => b.Name, b => b.OutputName, StringComparer.OrdinalIgnoreCase);
            foreach (var k in joinKeys) outputs[dim.Source.ObjectPath][k.Right] = k.Left;
            def.Steps.Add(new StepDefinition
            {
                Kind = StepKind.Lookup, Name = $"Add {Stem(dim.Source.Name)}", JoinType = JoinType.Left, Other = dim.Other,
                Keys = joinKeys, BringColumns = bring,
            });
            var cov = r.Coverage is { } c0 ? $" ({c0 * 100:0}% of sampled values matched)" : "";
            notes.Add($"Join{(depth > 1 ? " (through " + from.Source.Name + ")" : "")}: {from.Source.Name}.{r.FromColumn} → {dim.Source.Name}.{r.ToColumn}{cov}; rows without a match are kept with empty {Stem(dim.Source.Name)} columns.");
            var label = dim.Columns.Where(c => c.Include && c.TargetType.Type == CanonicalType.String && !joinKeys.Any(k => k.Right.Equals(c.SourceName, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(c => LabelLike.IsMatch(c.SourceName)).FirstOrDefault();
            if (label is not null && depth == 1) broughtLabels.Add(bring.First(b => b.Name == label.SourceName).OutputName);
        }
        if (d.Intent.Join && accepted.Count == 0 && sources.Count > 1) warnings.Add("You asked to combine the tables, but no relationship was approved in Understand, so the plan has no join.");
        if (d.Intent.DedupeWord is { } dw && sources.FirstOrDefault(s => Stem(s.Source.Name).Contains(dw.TrimEnd('s'), StringComparison.OrdinalIgnoreCase)) is { } dd && dd != fact)
            notes.Add($"Duplicate {dw}: the lookup on {dd.Source.Name} keeps the first row of each {KeyColumn(dd) ?? "key"}, so repeated {dw} never multiply rows.");

        if (d.Intent.Aggregate)
        {
            var measures = ChooseMeasures(d, fact);
            var date = DateColumn(fact);
            var groupBy = new List<string>();
            if (d.Intent.Period is { } period)
            {
                if (date is null) warnings.Add($"You asked for {period}ly figures, but {fact.Source.Name} has no date column; the totals are not split by {period}.");
                else
                {
                    def.Steps.Add(new StepDefinition { Kind = StepKind.Derive, Name = $"{Cap(period)} of {date}", OutputColumn = period, Expression = $"DATE_TRUNC('{period}', [{Out(date)}])", OutputType = new ColumnType(CanonicalType.Date) });
                    groupBy.Add(period);
                    notes.Add($"Period: each row's {date} is counted in the {period} it falls in.");
                }
            }
            var named = ResolveGroupBy(d, sources, outputs, warnings);
            foreach (var g in named) if (!groupBy.Contains(g)) groupBy.Add(g);
            if (d.Intent.ByWords.Count == 0 && d.Intent.GroupColumns.Count == 0 && groupBy.Count == 0)
                foreach (var lbl in broughtLabels) groupBy.Add(lbl);
            if (measures.Count == 0) warnings.Add($"No numeric column in {fact.Source.Name} matches the figure you asked for; the plan counts rows only. Edit the plan to pick a measure.");
            var aggs = measures.Select(m => new AggregateSpec($"total_{m}".ToLowerInvariant().Replace(' ', '_'), AggregateFunction.Sum, Out(m))).ToList();
            aggs.Add(new AggregateSpec("row_count", AggregateFunction.Count, null));
            def.Steps.Add(new StepDefinition { Kind = StepKind.Aggregate, Name = "Totals", Columns = groupBy, Aggregates = aggs });
            notes.Add($"Totals: {(groupBy.Count == 0 ? "one row for everything" : "one row per " + string.Join(" and ", groupBy))}; {string.Join(", ", aggs.Select(a => a.Function == AggregateFunction.Count ? "row count" : $"sum of {a.Column}"))}.");
            if (groupBy.Count == 1 && broughtLabels.Count > 0 && named.Count == 0) notes.Add($"Add {broughtLabels[0]} to the Totals step for a split per {Stem(accepted[0].ToObject)}.");
        }
        AddRules(d, fact, def, key, Out, notes);

        var table = !string.IsNullOrWhiteSpace(tableName) ? tableName!.Trim() : DefaultTable(d, fact);
        table = Regex.Replace(table, @"[^A-Za-z0-9_]", "_");
        SetTarget(d, def, fact, key, Out, destinationId ?? Guid.Empty, destinationUpserts, schema, table, !d.Intent.Aggregate, notes, warnings);
        def.Name = $"{d.Title}";
        warnings.AddRange(PipelineCompiler.Validate(def).Select(e => "Check: " + e));
        return new GuidedProposal(def, notes, warnings);
    }

    // ---- shared pieces (single pipeline and warehouse) ------------------------------------------------------------------

    internal static PipelineDefinition NewDesign(GuidedDraft d, SourceInfo src) => new()
    {
        Name = "", Description = $"Guided: {d.Request}", ProjectId = d.ProjectId,
        Source = new() { ConnectionId = src.Source.ConnectionId, ObjectPath = src.Source.ObjectPath },
        Columns = src.Columns.Select(c => new ColumnMapping { Include = c.Include, SourceName = c.SourceName, SourceType = c.SourceType, TargetName = c.TargetName, TargetType = c.TargetType, Nullable = c.Nullable, Format = c.Format, Trim = c.Trim, OnError = c.OnError }).ToList(),
    };

    internal static HashSet<string> CurrentColumns(PipelineDefinition def)
    {
        var flow = PipelineAppService.AnalyzeFlow(def);
        return (flow.Ok ? flow.Final.Select(c => c.Name) : def.Columns.Where(c => c.Include).Select(c => c.TargetName)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    internal static void AddClean(GuidedDraft d, PipelineDefinition def, List<string> notes)
    {
        var textCols = def.Columns.Where(c => c.Include && c.TargetType.Type == CanonicalType.String).Select(c => c.TargetName).ToList();
        if (!d.Intent.Clean || textCols.Count == 0) return;
        def.Steps.Add(new StepDefinition { Kind = StepKind.Clean, Name = "Clean text", Columns = textCols, Trim = true, CleanOptions = [CleanOps.CollapseSpaces, CleanOps.EmptyToNull] });
        notes.Add($"Clean: trims {textCols.Count} text column(s), collapses double spaces and turns empty text into NULL.");
    }

    internal static void AddRules(GuidedDraft d, SourceInfo src, PipelineDefinition def, string? key, Func<string, string> Out, List<string> notes)
    {
        IReadOnlyList<string> targetKeys = src.Profile?.DeclaredSchema?.PrimaryColumns() ?? [];
        if (targetKeys.Count == 0 && key is not null) targetKeys = [key];
        if (targetKeys.Count > 0 && !d.Intent.Aggregate)
        {
            foreach (var k in targetKeys) def.QualityRules.Add(new QualityRule { Name = $"{Out(k)} is required", Kind = QualityRuleKind.NotNull, Columns = [Out(k)], Severity = QualitySeverity.Reject });
            def.QualityRules.Add(new QualityRule { Name = $"{string.Join(" + ", targetKeys.Select(Out))} is unique", Kind = QualityRuleKind.Unique, Columns = targetKeys.Select(Out).ToList(), Severity = QualitySeverity.Warn });
            notes.Add($"Checks: each key member is required and the combination {string.Join(" + ", targetKeys.Select(Out))} should be unique.");
        }
        else if (d.Intent.Validate) notes.Add("Checks: rows read, written and set aside are recorded on every run; the Monitor stage shows them.");
    }

    internal static string DefaultTable(GuidedDraft d, SourceInfo fact)
    {
        var measureWord = d.Intent.MeasureWords.FirstOrDefault() ?? (d.Intent.Aggregate ? "totals" : null);
        return d.Intent.Aggregate ? $"{(d.Intent.Period is { } p2 ? (p2 == "day" ? "Daily_" : Cap(p2) + "ly_") : "")}{Cap(measureWord ?? "Totals")}" : (d.Intent.Clean || d.Intent.Dedupe ? "Clean_" : "Stg_") + Cap(Stem(fact.Source.Name));
    }

    /// <summary>Destination, write mode (the request's choice first), key and incremental loading, with business-friendly notes.</summary>
    internal static void SetTarget(GuidedDraft d, PipelineDefinition def, SourceInfo src, string? key, Func<string, string> Out, Guid destinationId, bool destinationUpserts,
        string schema, string table, bool keyed, List<string> notes, List<string> warnings, IReadOnlyList<string>? explicitKeys = null)
    {
        var wanted = d.Intent.WriteMode;
        var answer = d.Clarifications.FirstOrDefault(q => q.Kind == "write" && q.Answer is not null)?.Answer;
        if (answer is not null) wanted = answer.StartsWith("Update") ? "Upsert" : "Replace";
        var keys = explicitKeys ?? src.Profile?.DeclaredSchema?.PrimaryColumns() ?? [];
        if (keys.Count == 0 && key is not null) keys = [key];
        var outputKeys = keys.Select(Out).ToList();
        var canUpsert = outputKeys.Count > 0 && outputKeys.All(k => def.Columns.Any(c => c.Include && c.TargetName == k)) && destinationUpserts && keyed;
        var mode = wanted switch
        {
            "Append" => WriteMode.Append,
            "Replace" => WriteMode.Replace,
            "Upsert" when canUpsert => WriteMode.Upsert,
            null when canUpsert => WriteMode.Upsert,
            _ => WriteMode.Replace,
        };
        if (wanted == "Upsert" && !canUpsert) warnings.Add(key is null ? "You asked to update existing records, but no key column was found; the table is replaced instead." : !destinationUpserts ? "This destination cannot update rows in place; the table is replaced instead." : "A summary table is rebuilt on every run rather than updated.");
        def.Target = new PipelineTarget
        {
            ConnectionId = destinationId, Schema = string.IsNullOrWhiteSpace(schema) ? "dbo" : schema.Trim(), Table = table, CreateIfMissing = true,
            WriteMode = mode, KeyColumns = mode == WriteMode.Upsert ? outputKeys : [],
        };
        foreach (var c in def.Columns) c.IsKey = mode == WriteMode.Upsert && outputKeys.Contains(c.TargetName, StringComparer.OrdinalIgnoreCase);
        notes.Add(mode switch
        {
            WriteMode.Upsert => $"Destination: {table} is updated on {string.Join(" + ", outputKeys)}: changed records replace the old ones and new ones are added, so nothing is duplicated.",
            WriteMode.Append => $"Destination: every run adds its rows to {table}.",
            _ => $"Destination: {table} is rebuilt on every run{(d.Intent.Aggregate ? ", which is right for a summary table" : key is null ? " (no key column was found to update records in place)" : destinationUpserts ? "" : " (this destination cannot update rows in place)")}.",
        });
        if (!d.Intent.Incremental) return;
        var wm = d.Intent.IncrementalColumn is { } ic && Same(ic[..ic.LastIndexOf('.')], src.Source) ? def.Columns.FirstOrDefault(c => c.SourceName.Equals(ic[(ic.LastIndexOf('.') + 1)..], StringComparison.OrdinalIgnoreCase)) : null;
        wm ??= def.Columns.FirstOrDefault(c => c.Include && Modified.IsMatch(c.SourceName) && c.TargetType.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset);
        if (wm is not null && mode == WriteMode.Upsert) { def.LoadMode = LoadMode.Incremental; def.WatermarkColumn = wm.TargetName; notes.Add($"Only new and changed records are processed: each run reads rows whose {wm.SourceName} is later than the last run's."); }
        else warnings.Add(wm is null ? "Processing only new and changed records needs a last-changed date column; none was found, so every run reads the whole table." : "Processing only new and changed records needs the destination to update records on a key; it does not here, so every run reads the whole table.");
    }

    /// <summary>The figures to total: exact choices first (AI plan, answers, business definitions), then the lexicon if exactly one column fits.</summary>
    public static List<string> ChooseMeasures(GuidedDraft d, SourceInfo fact)
    {
        var exact = d.Intent.MeasureColumns.Where(m => Same(m[..m.LastIndexOf('.')], fact.Source)).Select(m => m[(m.LastIndexOf('.') + 1)..])
            .Where(c => fact.Columns.Any(x => x.SourceName.Equals(c, StringComparison.OrdinalIgnoreCase))).ToList();
        foreach (var q in d.Clarifications.Where(q => q.Kind == "measure" && q.Answer is not null && Same(q.Subject, fact.Source)))
            if (!exact.Contains(q.Answer!, StringComparer.OrdinalIgnoreCase)) exact.Add(q.Answer!);
        if (exact.Count > 0) return exact;
        return Measures(fact, d.Intent);
    }

    /// <summary>"by product and area": each word to a real column of the joined tables (business definitions and answers first). Unknown words are reported.</summary>
    internal static List<string> ResolveGroupBy(GuidedDraft d, IReadOnlyList<SourceInfo> sources, Dictionary<string, Dictionary<string, string>> outputs, List<string> warnings)
    {
        var result = new List<string>();
        foreach (var g in d.Intent.GroupColumns)
        {
            var obj = g[..g.LastIndexOf('.')]; var col = g[(g.LastIndexOf('.') + 1)..];
            var hit = outputs.FirstOrDefault(o => o.Key.Equals(obj, StringComparison.OrdinalIgnoreCase) || Stem(o.Key).Equals(Stem(obj), StringComparison.OrdinalIgnoreCase));
            if (hit.Value is not null && hit.Value.TryGetValue(col, out var name)) { if (!result.Contains(name)) result.Add(name); }
            else warnings.Add($"{col} ({Stem(obj)}) is not reachable through the approved relationships, so the totals are not split by it.");
        }
        foreach (var w in d.Intent.ByWords)
        {
            if (result.Count > 0 && d.Intent.GroupColumns.Count > 0) break;
            string? found = null;
            // A table named by the word ("by product" with a products table): its label column.
            var table = outputs.Keys.FirstOrDefault(k => Stem(k).TrimEnd('s').Equals(w.TrimEnd('s'), StringComparison.OrdinalIgnoreCase));
            var src = table is null ? null : sources.FirstOrDefault(s => s.Source.ObjectPath.Equals(table, StringComparison.OrdinalIgnoreCase));
            if (src is not null)
            {
                var label = GuidedLexicon.AttributeCandidates(w, src.Columns.Where(c => c.Include && c.TargetType.Type == CanonicalType.String).Select(c => c.SourceName)).FirstOrDefault()
                    ?? src.Columns.Where(c => c.Include && c.TargetType.Type == CanonicalType.String && !IdLike.IsMatch(c.SourceName)).OrderByDescending(c => LabelLike.IsMatch(c.SourceName)).Select(c => c.SourceName).FirstOrDefault();
                if (label is not null && outputs[table!].TryGetValue(label, out var n)) found = n;
            }
            if (found is null)
            {
                // A descriptive column (AREA, REGION_NAME) wins over an identifier that merely contains the word (LOCATION_ID):
                // totals "by area" are read by people, and the identifier's own table usually holds the description.
                var hits = outputs.SelectMany(o => GuidedLexicon.AttributeCandidates(w, o.Value.Keys).Select(c => (Column: c, Out: o.Value[c]))).ToList();
                found = hits.Where(x => !IdLike.IsMatch(x.Column)).Select(x => x.Out).FirstOrDefault() ?? hits.Select(x => x.Out).FirstOrDefault();
            }
            if (found is null) warnings.Add($"No column of the joined tables matches \"{w}\", so the totals are not split by it. Approve the relationship to the table that holds it, or edit the Totals step.");
            else if (!result.Contains(found)) result.Add(found);
        }
        return result;
    }

    public static bool Same(string obj, GuidedSource s) => obj.Equals(s.ObjectPath, StringComparison.OrdinalIgnoreCase) || obj.Equals(s.Name, StringComparison.OrdinalIgnoreCase) || Stem(obj).Equals(Stem(s.Name), StringComparison.OrdinalIgnoreCase);
    public static string Stem(string name)
    {
        var last = name.Replace('\\', '/').Split('/').Last();
        // A file's extension goes; a database object's schema prefix (DAXORA.CUSTOMERS) goes too, keeping the table name.
        last = FileExt.Replace(last, "");
        return last.Split('.').Last().Trim('[', ']', '"', '`');
    }
    static readonly System.Text.RegularExpressions.Regex FileExt = new(@"\.(csv|tsv|txt|json|jsonl|xml|xlsx?|parquet|avro|orc|gz|zip)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    public static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    public static string Singular(string w) => w.EndsWith("ies", StringComparison.OrdinalIgnoreCase) ? w[..^3] + (char.IsUpper(w[^1]) ? "Y" : "y")
        : w.EndsWith("sses", StringComparison.OrdinalIgnoreCase) ? w[..^2] : w.EndsWith("s", StringComparison.OrdinalIgnoreCase) && !w.EndsWith("ss", StringComparison.OrdinalIgnoreCase) && w.Length > 3 ? w[..^1] : w;
    public static string? KeyColumn(SourceInfo s)
    {
        var primary = s.Profile?.DeclaredSchema?.PrimaryColumns();
        if (primary is { Count: > 0 }) return primary.Count == 1 ? primary[0] : null;
        return s.Profile?.Columns.FirstOrDefault(c => c.Unique && c.NullPct == 0 && !c.Is(ColumnFlags.Measure))?.Name
        ?? s.Columns.FirstOrDefault(c => c.Include && IdLike.IsMatch(c.SourceName))?.SourceName;
    }
    public static string? DateColumn(SourceInfo s) => s.Columns.FirstOrDefault(c => c.Include && c.TargetType.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset && !Modified.IsMatch(c.SourceName))?.SourceName
        ?? s.Columns.FirstOrDefault(c => c.Include && c.TargetType.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset)?.SourceName;
    public static List<string> Measures(SourceInfo s, GuidedIntent intent)
    {
        var numeric = s.Columns.Where(c => c.Include && c.TargetType.Type is CanonicalType.Decimal or CanonicalType.Double or CanonicalType.Int32 or CanonicalType.Int64 && !IdLike.IsMatch(c.SourceName)).ToList();
        var named = new List<string>();
        foreach (var w in intent.MeasureWords)
        {
            var cands = GuidedLexicon.MeasureCandidates(w, numeric.Select(c => c.SourceName));
            if (cands.Count >= 1 && !named.Contains(cands[0])) named.Add(cands[0]);
        }
        if (named.Count > 0) return named;
        var prof = s.Profile;
        return numeric.Where(c => prof?.Columns.FirstOrDefault(p => p.Name == c.SourceName) is not { Unique: true }).Take(1).Select(c => c.SourceName).ToList();
    }
}

/// <summary>
/// The multi-pipeline plan for a warehouse request: one pipeline per dimension (cleaned, de-duplicated on its key, with the
/// tables it points to folded in for a star, or kept separate for a snowflake), one for the fact (with its period column),
/// and a summary per request that reads the loaded fact and dimensions back from the destination. Nothing is forced into one
/// giant table. Dependencies come from what each pipeline reads, so the existing scenario ordering agrees with them.
/// </summary>
public static class GuidedWarehouse
{
    public sealed record Result(List<GuidedPlanItem> Items, List<string> Notes, List<string> Warnings);

    public static Result Build(GuidedDraft d, IReadOnlyList<GuidedPlanner.SourceInfo> sources, GuidedDestination? dest)
    {
        var notes = new List<string>(); var warnings = new List<string>();
        if (sources.Count == 0) throw new ValidationException("Choose the data first.");
        var fact = GuidedPlanner.PickFact(d, sources);
        var hops = GuidedPlanner.Hops(d, sources, fact);
        var schema = string.IsNullOrWhiteSpace(dest?.Schema) ? "dbo" : dest!.Schema;
        var destId = dest?.ConnectionId ?? Guid.Empty;
        var items = new List<GuidedPlanItem>();
        var direct = hops.Where(h => h.Depth == 1).ToList();
        if (direct.Count == 0) warnings.Add($"No relationship from {fact.Source.Name} to another table was approved, so there are no dimensions yet. Approve the relationships in Understand.");
        notes.Add($"{fact.Source.Name} is the fact (the events: one row per {GuidedPlanner.KeyColumn(fact) ?? "record"}); " +
                  (direct.Count > 0 ? $"{string.Join(", ", direct.Select(h => h.To.Source.Name))} describe it and become dimensions." : "no table describes it yet."));
        var star = !d.Shape.Equals("Snowflake", StringComparison.OrdinalIgnoreCase);

        // Dimensions.
        var dimItems = new Dictionary<string, (GuidedPlanItem Item, Dictionary<string, string> Out, string Key)>(StringComparer.OrdinalIgnoreCase);
        var dimSources = star ? direct.Select(h => h.To).ToList() : hops.Select(h => h.To).ToList();
        foreach (var dim in dimSources)
        {
            var targetKeys = hops.First(h => h.To == dim).Rel.Members().Select(m => m.Target).ToList();
            var key = targetKeys[0];
            var def = GuidedPlanner.NewDesign(d, dim);
            var n = new List<string>(); var w = new List<string>();
            string Out(string c) => def.Columns.FirstOrDefault(x => x.SourceName.Equals(c, StringComparison.OrdinalIgnoreCase))?.TargetName ?? c;
            GuidedPlanner.AddClean(d, def, n);
            def.Steps.AddRange(GuidedPlanner.FilterSteps(d, dim, Out, n));
            var dupWanted = d.Intent.Dedupe && (d.Intent.DedupeWord is null || GuidedPlanner.Stem(dim.Source.Name).Contains(d.Intent.DedupeWord.TrimEnd('s'), StringComparison.OrdinalIgnoreCase));
            var keyDup = targetKeys.Count == 1 && dim.Profile?.Columns.FirstOrDefault(c => c.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) is { } kp && !kp.Unique;
            if (dupWanted || keyDup)
            {
                def.Steps.Add(new StepDefinition { Kind = StepKind.Deduplicate, Name = $"One row per {Out(key)}", Columns = targetKeys.Select(Out).ToList(), KeepLast = true });
                n.Add(keyDup ? $"{dim.Source.Name} has repeated {key} values in the profile; one row per {key} is kept (the last one read)." : $"Duplicate {GuidedPlanner.Stem(dim.Source.Name)} are removed: one row per {key} is kept.");
            }
            var outs = def.Columns.Where(c => c.Include).ToDictionary(c => c.SourceName, c => c.TargetName, StringComparer.OrdinalIgnoreCase);
            if (star)
            {
                // Fold the tables this dimension points to into it (customers → locations: the customer dimension gets the area).
                foreach (var (r, from, to, depth) in GuidedPlanner.Hops(d, sources, dim))
                {
                    if (to == fact) continue;
                    var joinKeys = r.LookupKeys(k => from == dim ? Out(k) : outs.GetValueOrDefault($"{from.Source.ObjectPath}.{k}")
                        ?? throw new ValidationException($"Missing join column {k}."), k => k);
                    var used = GuidedPlanner.CurrentColumns(def);
                    var bring = to.Columns.Where(c => c.Include && !joinKeys.Any(k => k.Right.Equals(c.SourceName, StringComparison.OrdinalIgnoreCase)))
                        .Select(c => new ForeignColumn(c.SourceName, c.TargetType, used.Contains(c.TargetName) ? $"{GuidedPlanner.Stem(to.Source.Name)}_{c.TargetName}" : null)).ToList();
                    foreach (var k in joinKeys) outs[$"{to.Source.ObjectPath}.{k.Right}"] = k.Left;
                    foreach (var b in bring) outs[$"{to.Source.ObjectPath}.{b.Name}"] = b.OutputName;
                    def.Steps.Add(new StepDefinition { Kind = StepKind.Lookup, Name = $"Add {GuidedPlanner.Stem(to.Source.Name)}", JoinType = JoinType.Left, Other = to.Other, Keys = joinKeys, BringColumns = bring });
                    n.Add($"{GuidedPlanner.Stem(to.Source.Name)} details are added to each {GuidedPlanner.Singular(GuidedPlanner.Stem(dim.Source.Name))} ({from.Source.Name}.{r.FromColumn} → {to.Source.Name}.{r.ToColumn}{(r.Coverage is { } cv ? $", {cv:P0} matched" : "")}).");
                }
            }
            var table = "Dim_" + Cap(GuidedPlanner.Singular(GuidedPlanner.Stem(dim.Source.Name)));
            GuidedPlanner.SetTarget(KeyedDraft(d), def, dim, key, Out, destId, dest?.Upserts ?? false, schema, table, true, n, w, targetKeys);
            foreach (var k in targetKeys) def.QualityRules.Add(new QualityRule { Name = $"{Out(k)} is required", Kind = QualityRuleKind.NotNull, Columns = [Out(k)], Severity = QualitySeverity.Reject });
            def.QualityRules.Add(new QualityRule { Name = $"{string.Join(" + ", targetKeys.Select(Out))} is unique", Kind = QualityRuleKind.Unique, Columns = targetKeys.Select(Out).ToList(), Severity = QualitySeverity.Warn });
            n.Add($"Checks: every {GuidedPlanner.Singular(GuidedPlanner.Stem(dim.Source.Name))} needs the full key {string.Join(" + ", targetKeys.Select(Out))}.");
            def.Name = $"{d.Title} · {table}";
            var item = new GuidedPlanItem { Role = GuidedRole.Dimension, Name = table, Reads = [dim.Source.Name, .. def.Steps.Where(s => s.Kind == StepKind.Lookup).Select(s => GuidedPlanner.Stem(s.Other!.ObjectPath))], Design = def, Notes = n, Warnings = w, Level = 0 };
            item.Warnings.AddRange(PipelineCompiler.Validate(def).Select(e => "Check: " + e));
            items.Add(item);
            dimItems[dim.Source.ObjectPath] = (item, outs, Out(key));
        }

        // Fact.
        var fdef = GuidedPlanner.NewDesign(d, fact);
        var fn = new List<string>(); var fw = new List<string>();
        string FOut(string c) => fdef.Columns.FirstOrDefault(x => x.SourceName.Equals(c, StringComparison.OrdinalIgnoreCase))?.TargetName ?? c;
        GuidedPlanner.AddClean(d, fdef, fn);
        fdef.Steps.AddRange(GuidedPlanner.FilterSteps(d, fact, FOut, fn));
        var factKey = GuidedPlanner.KeyColumn(fact);
        if (d.Intent.Dedupe && (d.Intent.DedupeWord is null || GuidedPlanner.Stem(fact.Source.Name).Contains(d.Intent.DedupeWord.TrimEnd('s'), StringComparison.OrdinalIgnoreCase)))
        {
            fdef.Steps.Add(new StepDefinition { Kind = StepKind.Deduplicate, Name = "Remove duplicate rows", Columns = [] });
            fn.Add((fact.Profile?.DuplicatePct ?? 0) > 0 ? $"{fact.Profile!.DuplicatePct:P1} of {fact.Source.Name}'s profiled rows are exact duplicates; the first of each is kept." : $"No exact duplicate rows were found in {fact.Source.Name}; the step stays as a safeguard.");
        }
        var date = GuidedPlanner.DateColumn(fact);
        var period = d.Intent.Period;
        if (period is not null && date is not null)
        {
            fdef.Steps.Add(new StepDefinition { Kind = StepKind.Derive, Name = $"{Cap(period)} of {date}", OutputColumn = $"{date}_{period}", Expression = $"DATE_TRUNC('{period}', [{FOut(date)}])", OutputType = new ColumnType(CanonicalType.Date) });
            fn.Add($"Each {GuidedPlanner.Singular(GuidedPlanner.Stem(fact.Source.Name))} is tagged with the {period} of its {date}.");
        }
        else if (period is not null) fw.Add($"You asked for {period}ly figures, but {fact.Source.Name} has no date column.");
        var factTable = "Fact_" + Cap(GuidedPlanner.Stem(fact.Source.Name));
        GuidedPlanner.SetTarget(KeyedDraft(d), fdef, fact, factKey, FOut, destId, dest?.Upserts ?? false, schema, factTable, true, fn, fw);
        if (factKey is not null)
        {
            fdef.QualityRules.Add(new QualityRule { Name = $"{FOut(factKey)} is required", Kind = QualityRuleKind.NotNull, Columns = [FOut(factKey)], Severity = QualitySeverity.Reject });
            fn.Add($"Checks: every row needs a {FOut(factKey)}.");
        }
        fdef.Name = $"{d.Title} · {factTable}";
        var factItem = new GuidedPlanItem { Role = GuidedRole.Fact, Name = factTable, Reads = [fact.Source.Name], Design = fdef, Notes = fn, Warnings = fw, Level = dimItems.Count > 0 ? 1 : 0 };
        // The fact loads after its dimensions so a report never sees facts whose dimension rows are not there yet.
        factItem.DependsOn = dimItems.Values.Select(v => v.Item.Id).ToList();
        factItem.Warnings.AddRange(PipelineCompiler.Validate(fdef).Select(e => "Check: " + e));
        items.Add(factItem);

        // Summary.
        if (d.Intent.Aggregate)
        {
            var agg = Summary(d, sources, fact, fdef, factItem, dimItems, hops, dest, schema, star, period is not null && date is not null ? $"{date}_{period}" : null);
            items.Add(agg);
        }
        foreach (var i in items) if (i.Design.Target.ConnectionId == Guid.Empty) i.Warnings.Insert(0, "Choose where the results are saved.");
        notes.Add(star ? "Shape: star (each dimension holds the details of the tables it points to)." : "Shape: snowflake (one dimension per table, linked by their keys).");
        notes.Add($"Load order: {string.Join(" → ", items.GroupBy(i => i.Level).OrderBy(g => g.Key).Select(g => string.Join(" + ", g.Select(i => i.Name))))}. Pipelines joined by + start together.");
        return new Result(items, notes, warnings);
    }

    static GuidedPlanItem Summary(GuidedDraft d, IReadOnlyList<GuidedPlanner.SourceInfo> sources, GuidedPlanner.SourceInfo fact, PipelineDefinition fdef, GuidedPlanItem factItem,
        Dictionary<string, (GuidedPlanItem Item, Dictionary<string, string> Out, string Key)> dims, List<(GuidedRelationship Rel, GuidedPlanner.SourceInfo From, GuidedPlanner.SourceInfo To, int Depth)> hops,
        GuidedDestination? dest, string schema, bool star, string? periodColumn)
    {
        var n = new List<string>(); var w = new List<string>();
        var measures = GuidedPlanner.ChooseMeasures(d, fact);
        var period = d.Intent.Period;
        var name = $"Agg_{(period is null ? "" : period == "day" ? "Daily_" : GuidedPlanner.Cap(period) + "ly_")}{GuidedPlanner.Cap(d.Intent.MeasureWords.FirstOrDefault() ?? "Totals")}";
        var item = new GuidedPlanItem { Role = GuidedRole.Aggregate, Name = name, Level = factItem.Level + 1 };
        PipelineDefinition def;
        // Read the loaded fact and dimensions back when the destination can be read (reusable outputs); otherwise compute from the sources.
        var fromWarehouse = dest is { Readable: true } && dest.ConnectionId != Guid.Empty;
        var factFlow = PipelineAppService.AnalyzeFlow(fdef);
        if (fromWarehouse && factFlow.Ok)
        {
            def = new PipelineDefinition
            {
                Name = "", Description = $"Guided: {d.Request}", ProjectId = d.ProjectId,
                Source = new() { ConnectionId = dest!.ConnectionId, ObjectPath = ConnectorExtensions.JoinObjectPath(schema, fdef.Target.Table) },
                Columns = factFlow.Final.Select(c => new ColumnMapping { Include = true, SourceName = c.Name, SourceType = c.Type.ToString(), TargetName = c.Name, TargetType = c.Type, Nullable = true }).ToList(),
            };
            item.Reads.Add(fdef.Target.Table);
            item.DependsOn.Add(factItem.Id);
            n.Add($"Reads the loaded {fdef.Target.Table} and dimension tables back from the destination, so the summary always agrees with them.");
        }
        else
        {
            def = GuidedPlanner.NewDesign(d, fact);
            string Out0(string c) => def.Columns.FirstOrDefault(x => x.SourceName.Equals(c, StringComparison.OrdinalIgnoreCase))?.TargetName ?? c;
            def.Steps.AddRange(GuidedPlanner.FilterSteps(d, fact, Out0, n));
            if (periodColumn is not null && GuidedPlanner.DateColumn(fact) is { } dc)
                def.Steps.Add(new StepDefinition { Kind = StepKind.Derive, Name = $"{GuidedPlanner.Cap(period!)} of {dc}", OutputColumn = periodColumn, Expression = $"DATE_TRUNC('{period}', [{Out0(dc)}])", OutputType = new ColumnType(CanonicalType.Date) });
            item.Reads.Add(fact.Source.Name);
            n.Add("The destination cannot be read back, so the summary is computed from the source tables directly.");
        }
        // Look up the attributes the totals are split by. From the warehouse: the dimension tables; otherwise: the source tables (multi-hop).
        var outputs = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            [fact.Source.ObjectPath] = def.Columns.Where(c => c.Include).ToDictionary(c => fromWarehouse ? fdef.Columns.FirstOrDefault(x => x.TargetName == c.SourceName)?.SourceName ?? c.SourceName : c.SourceName, c => c.TargetName, StringComparer.OrdinalIgnoreCase),
        };
        foreach (var (r, from, to, depth) in hops)
        {
            if (!outputs.TryGetValue(from.Source.ObjectPath, out var fromCols)) continue;
            var joinKeys = r.LookupKeys(k => fromCols.TryGetValue(k, out var name) ? name : throw new ValidationException($"Missing join column {k}."), k => k);
            OtherSource other; List<ForeignColumn> bring;
            if (fromWarehouse)
            {
                // Which dimension table holds this table's columns (star: the direct dimension the hop runs through).
                var holder = dims.TryGetValue(to.Source.ObjectPath, out var dimHit) ? dimHit : default;
                if (holder.Item is null) continue; // folded into a star dimension: reached through that dimension's own lookup below
                var dflow = PipelineAppService.AnalyzeFlow(holder.Item.Design);
                if (!dflow.Ok) continue;
                other = new OtherSource { ConnectionId = dest!.ConnectionId, ObjectPath = ConnectorExtensions.JoinObjectPath(schema, holder.Item.Design.Target.Table), Columns = dflow.Final.Select(c => new ForeignColumn(c.Name, c.Type)).ToList() };
                joinKeys = r.LookupKeys(k => fromCols[k], k => holder.Out[k]);
                var used = GuidedPlanner.CurrentColumns(def);
                bring = dflow.Final.Where(c => !joinKeys.Any(k => k.Right.Equals(c.Name, StringComparison.OrdinalIgnoreCase))).Select(c => new ForeignColumn(c.Name, c.Type, used.Contains(c.Name) ? $"{GuidedPlanner.Stem(to.Source.Name)}_{c.Name}" : null)).ToList();
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var b in bring)
                {
                    var srcName = holder.Out.FirstOrDefault(kv => kv.Value.Equals(b.Name, StringComparison.OrdinalIgnoreCase)).Key ?? b.Name;
                    map[srcName.Contains('.') ? srcName[(srcName.LastIndexOf('.') + 1)..] : srcName] = b.OutputName;
                    if (srcName.Contains('.'))
                    {
                        var tobj = srcName[..srcName.LastIndexOf('.')];
                        if (!outputs.TryGetValue(tobj, out var tm)) outputs[tobj] = tm = new(StringComparer.OrdinalIgnoreCase);
                        // A table reached directly from the fact keeps its own columns; one folded into another dimension does not overwrite them.
                        tm.TryAdd(srcName[(srcName.LastIndexOf('.') + 1)..], b.OutputName);
                    }
                }
                foreach (var member in r.Members()) map[member.Target] = fromCols[member.Source];
                outputs[to.Source.ObjectPath] = map;
                item.Reads.Add(holder.Item.Design.Target.Table);
                if (!item.DependsOn.Contains(holder.Item.Id)) item.DependsOn.Add(holder.Item.Id);
            }
            else
            {
                other = to.Other;
                var used = GuidedPlanner.CurrentColumns(def);
                bring = to.Columns.Where(c => c.Include && !joinKeys.Any(k => k.Right.Equals(c.SourceName, StringComparison.OrdinalIgnoreCase))).Select(c => new ForeignColumn(c.SourceName, c.TargetType, used.Contains(c.TargetName) ? $"{GuidedPlanner.Stem(to.Source.Name)}_{c.TargetName}" : null)).ToList();
                outputs[to.Source.ObjectPath] = bring.ToDictionary(b => b.Name, b => b.OutputName, StringComparer.OrdinalIgnoreCase);
                foreach (var k in joinKeys) outputs[to.Source.ObjectPath][k.Right] = k.Left;
                item.Reads.Add(to.Source.Name);
            }
            def.Steps.Add(new StepDefinition { Kind = StepKind.Lookup, Name = $"Add {GuidedPlanner.Stem(other.ObjectPath)}", JoinType = JoinType.Left, Other = other, Keys = joinKeys, BringColumns = bring });
        }
        var groupBy = new List<string>();
        if (periodColumn is not null) groupBy.Add(periodColumn);
        var named = GuidedPlanner.ResolveGroupBy(d, sources, outputs, w);
        foreach (var g in named) if (!groupBy.Contains(g)) groupBy.Add(g);
        if (measures.Count == 0) w.Add($"No numeric column in {fact.Source.Name} matches the figure you asked for; only rows are counted. Edit the plan to pick one.");
        var factOut = outputs[fact.Source.ObjectPath];
        var aggs = measures.Select(m => new AggregateSpec($"total_{m}".ToLowerInvariant().Replace(' ', '_'), AggregateFunction.Sum, factOut.GetValueOrDefault(m) ?? m)).ToList();
        aggs.Add(new AggregateSpec("row_count", AggregateFunction.Count, null));
        def.Steps.Add(new StepDefinition { Kind = StepKind.Aggregate, Name = "Totals", Columns = groupBy, Aggregates = aggs });
        n.Add($"Totals: one row per {(groupBy.Count == 0 ? "everything" : string.Join(" and ", groupBy))}; {string.Join(", ", aggs.Select(a => a.Function == AggregateFunction.Count ? "number of rows" : $"sum of {a.Column}"))}.");
        def.Target = new PipelineTarget { ConnectionId = dest?.ConnectionId ?? Guid.Empty, Schema = schema, Table = name, CreateIfMissing = true, WriteMode = WriteMode.Replace };
        n.Add($"Destination: {name} is rebuilt on every run, which is right for a summary.");
        def.Name = $"{d.Title} · {name}";
        item.Design = def; item.Notes = n; item.Warnings = w;
        item.Warnings.AddRange(PipelineCompiler.Validate(def).Select(e => "Check: " + e));
        item.Reads = item.Reads.Distinct().ToList();
        return item;
    }

    /// <summary>Dimension and fact loads are keyed (updated in place) even when the request also asks for totals.</summary>
    static GuidedDraft KeyedDraft(GuidedDraft d)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<GuidedDraft>(System.Text.Json.JsonSerializer.Serialize(d))!;
        copy.Intent.Aggregate = false;
        return copy;
    }

    static string Cap(string s) => GuidedPlanner.Cap(s);
}
