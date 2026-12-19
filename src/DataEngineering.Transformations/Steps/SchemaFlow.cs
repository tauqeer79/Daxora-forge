using DataEngineering.Domain;
using DataEngineering.Transformations.Expressions;

namespace DataEngineering.Transformations.Steps;

/// <summary>One column flowing through the pipeline, with where it came from and what was done to it.</summary>
public sealed record FlowColumn(string Name, ColumnType Type, bool Nullable, IReadOnlyList<string> Sources, IReadOnlyList<string> Ops)
{
    public FlowColumn With(string op) => this with { Ops = [.. Ops, op] };
}

/// <summary>One step's output. A SQL step also carries the steps it was translated into (<see cref="Inner"/>).</summary>
public sealed record StepSchema(StepDefinition Step, int Index, IReadOnlyList<FlowColumn> Output, IReadOnlyList<string> Errors, IReadOnlyList<StepSchema>? Inner = null);

public sealed record FlowResult(IReadOnlyList<StepSchema> Steps, IReadOnlyList<FlowColumn> Final, IReadOnlyList<string> Errors)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// Computes the schema after every step without reading data: names, types, nullability and lineage.
/// The compiler uses it to validate, the designer to show each step's output, the engine to run.
/// </summary>
public static class SchemaFlow
{
    public const int MaxBlockingRows = 5_000_000;

    public static FlowResult Analyze(IReadOnlyList<FlowColumn> input, IReadOnlyList<StepDefinition> steps, Func<OtherSource, string> otherName)
    {
        var current = input.ToList();
        var results = new List<StepSchema>();
        var all = new List<string>();
        var i = 0;
        foreach (var step in steps)
        {
            i++;
            var errors = new List<string>();
            if (!step.Enabled)
            {
                results.Add(new(step, i, current, []));
                continue;
            }
            List<FlowColumn> next;
            IReadOnlyList<StepSchema>? inner = null;
            if (step.Kind == StepKind.Sql)
            {
                try
                {
                    var expanded = SqlStep.Expand(step.Expression ?? "", current.Select(c => c.Name).ToList());
                    var sub = Analyze(current, expanded, otherName);
                    errors.AddRange(sub.Errors.Select(e => System.Text.RegularExpressions.Regex.Replace(e.TrimEnd('.'), @"^Step \d+ \(SQL: ([^)]*)\): ", "$1: ")));
                    inner = sub.Steps;
                    next = sub.Final.Select(c => c.With("sql")).ToList();
                }
                catch (SqlStepException ex) { errors.Add(ex.Message.TrimEnd('.')); next = current; }
                var label0 = $"Step {i} ({(string.IsNullOrWhiteSpace(step.Name) ? "SQL" : step.Name)})";
                all.AddRange(errors.Select(e => $"{label0}: {e}."));
                results.Add(new(step, i, next, errors, inner));
                current = errors.Count == 0 ? next : current;
                continue;
            }
            try { next = Apply(step, current, otherName, errors); }
            catch (ExpressionException ex) { errors.Add($"expression error at position {ex.Position + 1}: {ex.Message}"); next = current; }
            var dup = next.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (dup is not null) errors.Add($"produces two columns named '{dup.Key}'");
            if (next.Count == 0) errors.Add("leaves no columns");
            var label = $"Step {i} ({(string.IsNullOrWhiteSpace(step.Name) ? step.Kind.ToString() : step.Name)})";
            all.AddRange(errors.Select(e => $"{label}: {e}."));
            results.Add(new(step, i, next, errors));
            current = errors.Count == 0 ? next : current;
        }
        return new(results, current, all);
    }

    private static List<FlowColumn> Apply(StepDefinition s, List<FlowColumn> cols, Func<OtherSource, string> otherName, List<string> errors)
    {
        FlowColumn? Find(string name)
        {
            var c = cols.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (c is null) errors.Add($"column '{name}' does not exist here (available: {string.Join(", ", cols.Select(x => x.Name).Take(12))}{(cols.Count > 12 ? ", …" : "")})");
            return c;
        }
        IReadOnlyList<ExprColumn> Schema() => cols.Select(c => new ExprColumn(c.Name, c.Type)).ToList();
        IReadOnlyList<string> SourcesOf(IEnumerable<string> names) =>
            names.SelectMany(n => cols.First(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase)).Sources).Distinct().ToList();

        switch (s.Kind)
        {
            case StepKind.Forecast:
            {
                if(s.Forecast is not {} plan || plan.Horizon is <1 or >120 || plan.Season is <2 or >366 ||
                   !Enum.TryParse<Intelligence.TimeGrain>(plan.Grain,out var grain) || !Enum.IsDefined(grain) ||
                   !Enum.TryParse<Intelligence.Agg>(plan.Aggregation,out var agg) || !Enum.IsDefined(agg) ||
                   (agg==Intelligence.Agg.Count)!=(plan.Measure==null))
                { errors.Add("Invalid forecast settings"); return cols; }
                var date=Find(plan.Date);
                var value=plan.Measure==null?null:Find(plan.Measure);
                if(date==null || (plan.Measure!=null && value==null)) return cols;
                var sources=SourcesOf(plan.Measure==null?[plan.Date]:[plan.Date,plan.Measure]);
                FlowColumn Result(string name,ColumnType type)=>new(name,type,false,sources,["Forecast "+plan.Grain]);
                return [Result("Period",new(CanonicalType.Date)),Result("Prediction",new(CanonicalType.Double)),
                    Result("Lower_Bound",new(CanonicalType.Double)),Result("Upper_Bound",new(CanonicalType.Double)),
                    Result("Method",ColumnType.Text(128)),Result("Measure",ColumnType.Text(256)),
                    Result("Time_Grain",ColumnType.Text(16)),Result("Aggregation",ColumnType.Text(16))];
            }
            case StepKind.CalendarDimension:
            {
                if (s.Columns.Count == 0 || s.Columns.Any(name => Find(name)?.Type.Type is not (CanonicalType.Date or CanonicalType.DateTime)))
                    errors.Add("Select a date or local timestamp. Normalize time zones before calendar generation.");
                var sources = SourcesOf(s.Columns);
                return CalendarDimension.Attributes.Select((name, i) => new FlowColumn(name,
                    new(i == 0 ? CanonicalType.Date : CanonicalType.Int32), false, sources, ["Gregorian calendar range, ISO week and week-year"])).ToList();
            }
            case StepKind.DimensionMember:
            {
                if (s.Columns.Count==0 || s.Columns.Any(c=>Find(c) is null)) { errors.Add("choose the natural key of the dimension"); return cols; }
                if (string.IsNullOrWhiteSpace(s.OutputColumn) || cols.Any(c=>string.Equals(c.Name,s.OutputColumn,StringComparison.OrdinalIgnoreCase)))
                { errors.Add("choose an unused surrogate key column name"); return cols; }
                return [..cols.Select(c=>c with { Nullable=true }), new FlowColumn(s.OutputColumn,ColumnType.Text(64),false,SourcesOf(s.Columns),
                    ["SHA-256 of the ordered natural key; reserved unknown member"])];
            }
            case StepKind.Limit:
                if (s.Limit is null or < 1) errors.Add("keep at least 1 row");
                return cols;
            case StepKind.Python:
            {
                if (string.IsNullOrWhiteSpace(s.Code) || !System.Text.RegularExpressions.Regex.IsMatch(s.Code, @"^\s*def\s+transform\s*\(", System.Text.RegularExpressions.RegexOptions.Multiline))
                    errors.Add("define a function transform(df) that returns the rows");
                if (!s.KeepInput && s.Outputs.Count == 0) errors.Add("declare the output columns (or keep the input columns)");
                foreach (var g in s.Outputs.GroupBy(o => o.Column.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) errors.Add($"output column '{g.Key}' is declared twice");
                foreach (var o in s.Outputs.Where(o => string.IsNullOrWhiteSpace(o.Column))) errors.Add("an output column has no name");
                // Python can read any input column, so every output depends on all of them.
                var all = cols.SelectMany(c => c.Sources).Distinct().ToList();
                var outs = s.Outputs.Where(o => !string.IsNullOrWhiteSpace(o.Column)).Select(o => new FlowColumn(o.Column.Trim(), o.Type, true, all, ["python"])).ToList();
                if (!s.KeepInput) return outs;
                var result = cols.Select(c => outs.FirstOrDefault(o => o.Name.Equals(c.Name, StringComparison.OrdinalIgnoreCase)) ?? c.With("python")).ToList();
                result.AddRange(outs.Where(o => !cols.Any(c => c.Name.Equals(o.Name, StringComparison.OrdinalIgnoreCase))));
                return result;
            }
            case StepKind.Area:
            {
                if (s.Columns.Count != 2) { errors.Add("choose the latitude and longitude columns"); return cols; }
                foreach (var c in s.Columns) { var f = Find(c); if (f is not null && Family(f.Type.Type) != Family(CanonicalType.Double)) errors.Add($"'{c}' must be a number (degrees)"); }
                GeoAreas? areas = null;
                try { areas = GeoAreas.Parse(s.AreaGeoJson ?? ""); } catch (ArgumentException ex) { errors.Add(ex.Message.TrimEnd('.')); }
                if (s.AreaProperties.Count == 0) errors.Add("choose at least one zone property to add (for example its name)");
                var list = cols.ToList();
                foreach (var prop in s.AreaProperties)
                {
                    if (areas is not null && !areas.PropertyNames.Contains(prop, StringComparer.OrdinalIgnoreCase)) errors.Add($"the zones have no property '{prop}'");
                    if (list.Any(c => string.Equals(c.Name, prop, StringComparison.OrdinalIgnoreCase))) { errors.Add($"a column named {prop} already exists"); continue; }
                    list.Add(new FlowColumn(prop, ColumnType.Text(), true, [.. s.Columns.SelectMany(c => cols.Where(x => string.Equals(x.Name, c, StringComparison.OrdinalIgnoreCase)).SelectMany(x => x.Sources))],
                        [$"zone property {prop} where {string.Join("/", s.Columns)} falls"]));
                }
                return list;
            }
            case StepKind.Score:
            {
                if (s.Model is not { } m) { errors.Add("choose a registered model"); return cols; }
                var prefix = (s.OutputColumn ?? "").Trim();
                if (!System.Text.RegularExpressions.Regex.IsMatch(prefix, "^[A-Za-z][A-Za-z0-9_]{0,40}$")) { errors.Add("the output name must start with a letter and use letters, digits or _ (up to 41 characters)"); return cols; }
                var missing = m.Features.Select(f => f.Input).Where(c => !cols.Any(x => string.Equals(x.Name, c, StringComparison.OrdinalIgnoreCase))).Distinct().ToList();
                if (missing.Count > 0) { errors.Add($"the model needs column(s) {string.Join(", ", missing)}, which are not in the flow here"); return cols; }
                var used = cols.Where(c => m.Features.Any(f => string.Equals(f.Column, c.Name, StringComparison.OrdinalIgnoreCase))).SelectMany(c => c.Sources).Distinct().ToList();
                var names = m.OutputNames(prefix);
                foreach (var n in names.Where(n => cols.Any(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase)))) errors.Add($"column '{n}' already exists; choose another output name");
                if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count) errors.Add("two classes map to the same column name");
                var how = $"score {m.Label}";
                var list = cols.ToList();
                foreach (var n in names)
                {
                    var type = n.EndsWith("_model", StringComparison.Ordinal) && n.Length == prefix.Length + 6 ? ColumnType.Text(120)
                        : n == prefix + "_label" ? ColumnType.Text(100) : new ColumnType(CanonicalType.Double);
                    list.Add(new FlowColumn(n, type, true, n == prefix + "_model" ? [] : used, [how]));
                }
                return list;
            }
            case StepKind.Filter:
            case StepKind.Rule:
            {
                var e = Expression.Compile(s.Expression ?? "", Schema());
                if (e.Type is not (ExprType.Bool or ExprType.Null)) errors.Add($"the condition returns {e.Type}, not true/false");
                return cols;
            }
            case StepKind.Derive:
            {
                var name = (s.OutputColumn ?? "").Trim();
                if (name.Length is 0 or > 128) { errors.Add("give the new column a name (1 to 128 characters)"); return cols; }
                var e = Expression.Compile(s.Expression ?? "", Schema());
                var type = s.OutputType ?? e.ResultColumnType;
                var col = new FlowColumn(name, type, true, SourcesOf(e.Columns), [$"derive {name} = {Clip(e.Text)}"]);
                var idx = cols.FindIndex(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                var list = cols.ToList();
                if (idx >= 0) list[idx] = col with { Ops = [.. cols[idx].Ops, $"replaced by {Clip(e.Text)}"] }; else list.Add(col);
                return list;
            }
            case StepKind.Select:
            {
                if (s.Columns.Count == 0) { errors.Add("choose at least one column to keep"); return cols; }
                return s.Columns.Select(Find).OfType<FlowColumn>().ToList();
            }
            case StepKind.Rename:
            {
                var list = cols.ToList();
                foreach (var r in s.Renames)
                {
                    var i = list.FindIndex(c => string.Equals(c.Name, r.From, StringComparison.OrdinalIgnoreCase));
                    if (i < 0) { Find(r.From); continue; }
                    if (string.IsNullOrWhiteSpace(r.To)) { errors.Add($"new name for '{r.From}' is empty"); continue; }
                    list[i] = list[i] with { Name = r.To.Trim(), Ops = [.. list[i].Ops, $"rename {r.From} -> {r.To.Trim()}"] };
                }
                return list;
            }
            case StepKind.Convert:
            {
                var list = cols.ToList();
                foreach (var c in s.Converts)
                {
                    var i = list.FindIndex(x => string.Equals(x.Name, c.Column, StringComparison.OrdinalIgnoreCase));
                    if (i < 0) { Find(c.Column); continue; }
                    list[i] = list[i] with { Type = c.Type, Ops = [.. list[i].Ops, $"convert {list[i].Type} -> {c.Type}{(c.Format is null ? "" : $" using {c.Format}")}"] };
                }
                return list;
            }
            case StepKind.Clean:
            {
                var list = cols.ToList();
                foreach (var name in s.Columns)
                {
                    var c = Find(name);
                    if (c is null) continue;
                    if (c.Type.Type != CanonicalType.String) { errors.Add($"'{name}' is {c.Type}; Clean works on text columns"); continue; }
                    var ops = new List<string>();
                    foreach (var o in s.CleanOptions) { if (CleanOps.All.Contains(o)) ops.Add(CleanOps.Label(o).ToLowerInvariant()); else errors.Add($"unknown clean option '{o}'"); }
                    if (s.Trim) ops.Add("trim");
                    if (!string.IsNullOrEmpty(s.Find)) ops.Add($"replace '{s.Find}' with '{s.ReplaceWith}'");
                    if (s.Case != TextCase.None) ops.Add(s.Case.ToString().ToLowerInvariant());
                    var i = list.IndexOf(c);
                    list[i] = c with { Nullable = c.Nullable || s.CleanOptions.Contains(CleanOps.EmptyToNull), Ops = [.. c.Ops, $"clean: {string.Join(", ", ops)}"] };
                }
                return list;
            }
            case StepKind.NullHandling:
            {
                var list = cols.ToList();
                foreach (var name in s.Columns)
                {
                    var c = Find(name);
                    if (c is null) continue;
                    if (s.NullAction == NullAction.Replace && !ValueConverter.TryConvert(s.NullValue ?? "", c.Type, null, true, out var v, out var err))
                        errors.Add($"replacement '{s.NullValue}' is not a valid {c.Type} for '{name}': {err}");
                    var i = list.IndexOf(c);
                    list[i] = c with
                    {
                        Nullable = s.NullAction == NullAction.Replace && !string.IsNullOrEmpty(s.NullValue) ? false : s.NullAction == NullAction.DropRow ? false : c.Nullable,
                        Ops = [.. c.Ops, s.NullAction == NullAction.DropRow ? "rows with NULL dropped" : $"NULL -> '{s.NullValue}'"]
                    };
                }
                return list;
            }
            case StepKind.Split:
            {
                var c = s.Columns.Count == 1 ? Find(s.Columns[0]) : null;
                if (s.Columns.Count != 1) errors.Add("choose one column to split");
                if (string.IsNullOrEmpty(s.Delimiter)) errors.Add("give a delimiter");
                if (s.OutputColumns.Count is < 2 or > 20) errors.Add("name between 2 and 20 output columns");
                if (c is null || errors.Count > 0) return cols;
                var list = cols.ToList();
                list.AddRange(s.OutputColumns.Select((o, k) => new FlowColumn(o.Trim(), ColumnType.Text(), true, c.Sources, [.. c.Ops, $"split on '{s.Delimiter}' part {k + 1}"])));
                return list;
            }
            case StepKind.Merge:
            {
                if (s.Columns.Count < 2) errors.Add("choose at least two columns to merge");
                if (string.IsNullOrWhiteSpace(s.OutputColumn)) errors.Add("give the merged column a name");
                var found = s.Columns.Select(Find).OfType<FlowColumn>().ToList();
                if (errors.Count > 0) return cols;
                var list = cols.ToList();
                list.Add(new FlowColumn(s.OutputColumn!.Trim(), ColumnType.Text(), true, found.SelectMany(f => f.Sources).Distinct().ToList(),
                    [$"merge {string.Join(", ", s.Columns)} with '{s.Delimiter}'"]));
                return list;
            }
            case StepKind.AiEnrich:
            {
                errors.AddRange(AiEnrichProtocol.Validate(s));
                if (s.AiTask == AiTask.Prompt)
                {
                    var used = AiEnrichProtocol.Placeholders(s.PromptTemplate).Select(c => (Name: c, Col: Find(c))).ToList();
                    foreach (var u in used.Where(u => u.Col is null)) errors.Add($"the prompt uses {{{{{u.Name}}}}}, which is not a column here");
                    var srcs = used.Where(u => u.Col is not null).SelectMany(u => u.Col!.Sources).Distinct().ToList();
                    var plist = cols.ToList();
                    foreach (var (name, type) in AiEnrichProtocol.OutputColumns(s))
                    {
                        if (plist.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))) { errors.Add($"a column named '{name}' already exists; change the output name"); continue; }
                        plist.Add(new FlowColumn(name, type, true, srcs, [$"AI prompt over {string.Join(", ", used.Select(u => u.Name))}"]));
                    }
                    return plist;
                }
                if (s.Columns.Count != 1) return cols;
                var src = Find(s.Columns[0]);
                if (src is null) return cols;
                if (src.Type.Type != CanonicalType.String) errors.Add($"'{src.Name}' is {src.Type.Type}; AI enrich needs a text column");
                var list = cols.ToList();
                foreach (var (name, type) in AiEnrichProtocol.OutputColumns(s))
                {
                    if (list.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))) { errors.Add($"a column named '{name}' already exists; change the output name"); continue; }
                    list.Add(new FlowColumn(name, type, true, src.Sources, [$"AI {s.AiTask.ToString().ToLowerInvariant()} of {src.Name}"]));
                }
                return list;
            }
            case StepKind.Window:
            {
                var parts = s.Columns.Select(Find).OfType<FlowColumn>().ToList();
                foreach (var k in s.SortKeys) Find(k.Column);
                if (s.Windows.Count == 0) errors.Add("add at least one calculation");
                var output = cols.ToList();
                var over = (parts.Count > 0 ? " per " + string.Join(", ", parts.Select(p => p.Name)) : "")
                         + (s.SortKeys.Count > 0 ? " by " + string.Join(", ", s.SortKeys.Select(k => k.Column + (k.Descending ? " desc" : ""))) : "");
                foreach (var w in s.Windows)
                {
                    if (string.IsNullOrWhiteSpace(w.Output)) { errors.Add("every calculation needs an output name"); continue; }
                    var ordered = w.Function is WindowFunction.RowNumber or WindowFunction.Rank or WindowFunction.DenseRank or WindowFunction.RunningSum
                        or WindowFunction.RunningCount or WindowFunction.Previous or WindowFunction.Next or WindowFunction.MovingAverage;
                    if (ordered && s.SortKeys.Count == 0) errors.Add($"'{w.Output}' ({w.Function}) needs a sort order");
                    if (w.Size is < 1 or > 1000) errors.Add($"'{w.Output}': size must be between 1 and 1000");
                    FlowColumn? input = null;
                    var needsColumn = w.Function is not (WindowFunction.RowNumber or WindowFunction.Rank or WindowFunction.DenseRank or WindowFunction.RunningCount or WindowFunction.GroupCount);
                    if (needsColumn)
                    {
                        if (string.IsNullOrEmpty(w.Column)) { errors.Add($"'{w.Output}' needs a column"); continue; }
                        input = Find(w.Column);
                        if (input is null) continue;
                    }
                    ColumnType t; var nullable = true;
                    switch (w.Function)
                    {
                        case WindowFunction.RowNumber or WindowFunction.Rank or WindowFunction.DenseRank or WindowFunction.RunningCount or WindowFunction.GroupCount:
                            t = new(CanonicalType.Int64); nullable = false; break;
                        case WindowFunction.RunningSum or WindowFunction.GroupSum:
                            t = AggregateType(AggregateFunction.Sum, input!.Type, errors, w.Output); break;
                        case WindowFunction.MovingAverage or WindowFunction.GroupAvg:
                            t = AggregateType(AggregateFunction.Avg, input!.Type, errors, w.Output); break;
                        case WindowFunction.PercentOfGroup:
                            AggregateType(AggregateFunction.Sum, input!.Type, errors, w.Output);
                            t = new(CanonicalType.Decimal, null, 38, 4); break;
                        default:
                            t = input!.Type; break;
                    }
                    var label = WindowLabel(w) + over;
                    output.Add(new FlowColumn(w.Output.Trim(), t, nullable,
                        [.. input?.Sources ?? [], .. parts.SelectMany(p => p.Sources)], [.. input?.Ops ?? [], label]));
                }
                return output;
            }
            case StepKind.Deduplicate:
            {
                foreach (var k in s.Columns) Find(k);
                if (!s.Fuzzy) return cols;
                if (s.Columns.Count == 0) errors.Add("fuzzy matching needs at least one column to compare (for example a name)");
                if (s.FuzzyThreshold is < 0.5 or > 1) errors.Add("similarity must be between 0.5 and 1");
                if (!s.FuzzyMark) return cols;
                foreach (var name in new[] { StepDefinition.MatchGroupColumn, StepDefinition.MatchScoreColumn })
                    if (cols.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))) errors.Add($"a column named {name} already exists");
                var src = cols.Where(c => s.Columns.Contains(c.Name, StringComparer.OrdinalIgnoreCase)).SelectMany(c => c.Sources).ToList();
                return [.. cols,
                    new FlowColumn(StepDefinition.MatchGroupColumn, new(CanonicalType.Int64), false, src, ["fuzzy match group"]),
                    new FlowColumn(StepDefinition.MatchScoreColumn, new(CanonicalType.Double), false, src, ["similarity to the group's first row"])];
            }
            case StepKind.Sort:
            {
                if (s.SortKeys.Count == 0) errors.Add("add at least one sort column");
                foreach (var k in s.SortKeys) Find(k.Column);
                return cols;
            }
            case StepKind.Aggregate:
            {
                var groups = s.Columns.Select(Find).OfType<FlowColumn>().ToList();
                if (s.Aggregates.Count == 0) errors.Add("add at least one aggregation");
                var output = groups.Select(g => g with { Ops = [.. g.Ops, "group by"] }).ToList();
                foreach (var a in s.Aggregates)
                {
                    if (string.IsNullOrWhiteSpace(a.Output)) { errors.Add("every aggregation needs an output name"); continue; }
                    FlowColumn? input = null;
                    if (a.Function != AggregateFunction.Count || !string.IsNullOrEmpty(a.Column))
                    {
                        if (string.IsNullOrEmpty(a.Column)) { errors.Add($"{a.Function} for '{a.Output}' needs a column"); continue; }
                        input = Find(a.Column);
                        if (input is null) continue;
                    }
                    if(a.Function==AggregateFunction.Calculated)
                    {
                        if(a.Calculation is not {} calc || calc.Value!=a.Column || calc.Output!=a.Output)
                        { errors.Add("Invalid measure binding."); continue; }
                        try { calc.Validate(n=>Find(n)?.Type.Type ?? throw new InvalidOperationException("Measure input missing.")); }
                        catch(InvalidOperationException ex){errors.Add(ex.Message);continue;}
                        var other=calc.By==null?null:Find(calc.By);
                        output.Add(new FlowColumn(a.Output,calc.Distinct?new(CanonicalType.Int64):calc.Snapshot?input!.Type:new(CanonicalType.Decimal,Precision:38,Scale:10),
                            !calc.Distinct,[.. input!.Sources,.. other?.Sources??[]],[calc.Kind.ToString()]));
                        continue;
                    }
                    var t = AggregateType(a.Function, input?.Type, errors, a.Output);
                    output.Add(new FlowColumn(a.Output.Trim(), t, a.Function is not (AggregateFunction.Count or AggregateFunction.CountDistinct),
                        input?.Sources ?? [], [.. input?.Ops ?? [], $"{FunctionSql(a.Function)}({a.Column ?? "*"})"]));
                }
                return output;
            }
            case StepKind.Lookup:
            {
                if (s.Other is null || (s.Other.BranchId is null && (s.Other.ConnectionId == Guid.Empty || string.IsNullOrEmpty(s.Other.ObjectPath)))) { errors.Add("choose the object to look up"); return cols; }
                if (s.Keys.Count == 0) errors.Add("add at least one key pair");
                if (s.Nearest)
                {
                    if (s.Keys.Count != 2) errors.Add("nearest by location needs exactly two pairs: latitude, then longitude");
                    if (s.MaxKm is <= 0) errors.Add("the maximum distance must be above 0 km");
                    if (string.IsNullOrWhiteSpace(s.DistanceColumn)) errors.Add("name the distance column");
                    else if (cols.Any(c => string.Equals(c.Name, s.DistanceColumn.Trim(), StringComparison.OrdinalIgnoreCase))) errors.Add($"a column named {s.DistanceColumn} already exists");
                    foreach (var k in s.Keys)
                    {
                        var l = Find(k.Left);
                        var r = s.Other.Columns.FirstOrDefault(c => string.Equals(c.Name, k.Right, StringComparison.OrdinalIgnoreCase));
                        if (l is not null && Family(l.Type.Type) != Family(CanonicalType.Double)) errors.Add($"'{k.Left}' must be a number (latitude/longitude in degrees)");
                        if (r is not null && Family(r.Type.Type) != Family(CanonicalType.Double)) errors.Add($"'{k.Right}' must be a number (latitude/longitude in degrees)");
                    }
                }
                if (s.IsAsOf())
                {
                    if (s.Nearest || s.Fuzzy) errors.Add("a point-in-time lookup matches equal keys; turn off nearest location and similar names");
                    var l = Find(s.AsOfLeft!);
                    var r = s.Other.Columns.FirstOrDefault(c => string.Equals(c.Name, s.AsOfRight, StringComparison.OrdinalIgnoreCase));
                    if (l is null) errors.Add($"'{s.AsOfLeft}' (the date of each row) is not an input column");
                    if (r is null) errors.Add($"'{s.AsOfRight}' (the date each value became known) is not a column of {s.Other.ObjectPath}");
                    if (l is not null && r is not null)
                    {
                        if (Family(l.Type.Type) != Family(r.Type.Type)) errors.Add($"point-in-time columns differ: {s.AsOfLeft} is {l.Type}, {s.AsOfRight} is {r.Type}");
                        else if (Family(l.Type.Type) != Family(CanonicalType.DateTime) && Family(l.Type.Type) != Family(CanonicalType.Double))
                            errors.Add($"point-in-time columns must be dates or numbers; {s.AsOfLeft} is {l.Type}");
                    }
                }
                else if (!string.IsNullOrWhiteSpace(s.AsOfLeft) || !string.IsNullOrWhiteSpace(s.AsOfRight)) errors.Add("a point-in-time lookup needs both dates: the row's date and the date each value became known");
                var prefix = otherName(s.Other);
                foreach (var k in s.Keys)
                {
                    var left = Find(k.Left);
                    var right = s.Other.Columns.FirstOrDefault(c => string.Equals(c.Name, k.Right, StringComparison.OrdinalIgnoreCase));
                    if (right is null) errors.Add($"'{k.Right}' is not a column of {s.Other.ObjectPath}");
                    else if (!s.Nearest && !s.Fuzzy && left is not null && Family(left.Type.Type) != Family(right.Type.Type)) errors.Add($"key types differ: {k.Left} is {left.Type}, {k.Right} is {right.Type}");
                }
                if (s.BringColumns.Count == 0) errors.Add("choose at least one column to bring back");
                var list = cols.ToList();
                foreach (var b in s.BringColumns)
                {
                    var src = s.Other.Columns.FirstOrDefault(c => string.Equals(c.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                    if (src is null) { errors.Add($"'{b.Name}' is not a column of {s.Other.ObjectPath}"); continue; }
                    list.Add(new FlowColumn(b.OutputName.Trim(), src.Type, true, [$"{prefix}.{src.Name}"],
                        [s.Nearest ? $"nearest {s.Other.ObjectPath} by location{(s.MaxKm is { } mk ? $" within {mk} km" : "")}"
                                   : s.Fuzzy ? $"fuzzy lookup on {string.Join(", ", s.Keys.Select(k => $"{k.Left}~{k.Right}"))} (≥ {s.FuzzyThreshold:0.00})"
                                   : $"{s.JoinType.ToString().ToLowerInvariant()} lookup on {string.Join(", ", s.Keys.Select(k => $"{k.Left}={k.Right}"))}"]));
                }
                if (s.Fuzzy)
                {
                    if (s.Nearest) errors.Add("choose either nearest location or similar names, not both");
                    if (s.FuzzyThreshold is < 0.5 or > 1) errors.Add("similarity must be between 0.5 and 1");
                    if (list.Any(c => string.Equals(c.Name, StepDefinition.MatchScoreColumn, StringComparison.OrdinalIgnoreCase))) errors.Add($"a column named {StepDefinition.MatchScoreColumn} already exists");
                    else list.Add(new FlowColumn(StepDefinition.MatchScoreColumn, new(CanonicalType.Double), true,
                        [.. s.Keys.Select(k => $"{prefix}.{k.Right}")], ["similarity of the matched key (1 = same after cleaning)"]));
                }
                if (s.Nearest && !string.IsNullOrWhiteSpace(s.DistanceColumn))
                    list.Add(new FlowColumn(s.DistanceColumn.Trim(), new(CanonicalType.Double), true,
                        [.. s.Keys.SelectMany(k => cols.Where(c => string.Equals(c.Name, k.Left, StringComparison.OrdinalIgnoreCase)).SelectMany(c => c.Sources)), .. s.Keys.Select(k => $"{prefix}.{k.Right}")],
                        ["straight-line distance in km to the nearest match"]));
                return list;
            }
            case StepKind.Union:
            {
                if (s.Other is null || (s.Other.BranchId is null && s.Other.ConnectionId == Guid.Empty)) { errors.Add("choose the object to append"); return cols; }
                var prefix = otherName(s.Other);
                var list = new List<FlowColumn>();
                foreach (var c in cols)
                {
                    var other = s.Other.Columns.FirstOrDefault(o => string.Equals(o.Name, c.Name, StringComparison.OrdinalIgnoreCase));
                    if (other is null) { errors.Add($"{s.Other.ObjectPath} has no column '{c.Name}'"); continue; }
                    list.Add(c with { Nullable = true, Sources = [.. c.Sources, $"{prefix}.{other.Name}"], Ops = [.. c.Ops, $"union {s.Other.ObjectPath}"] });
                }
                return list;
            }
            case StepKind.Unpivot:
            {
                if (s.Columns.Count < 1) errors.Add("choose the columns to turn into rows");
                if (s.OutputColumns.Count != 2) errors.Add("name the two output columns (attribute name, value)");
                var values = s.Columns.Select(Find).OfType<FlowColumn>().ToList();
                if (errors.Count > 0) return cols;
                var types = values.Select(v => v.Type.Type).Distinct().ToList();
                var valueType = types.Count == 1 ? values[0].Type : ColumnType.Text();
                var keep = cols.Where(c => !values.Contains(c)).ToList();
                keep.Add(new FlowColumn(s.OutputColumns[0].Trim(), ColumnType.Text(128), false, [], ["unpivot: column name"]));
                keep.Add(new FlowColumn(s.OutputColumns[1].Trim(), valueType, true, values.SelectMany(v => v.Sources).Distinct().ToList(),
                    [$"unpivot {string.Join(", ", s.Columns)}"]));
                return keep;
            }
            case StepKind.Pivot:
            {
                var groups = s.Columns.Select(Find).OfType<FlowColumn>().ToList();
                var pivot = string.IsNullOrEmpty(s.PivotColumn) ? null : Find(s.PivotColumn);
                var value = string.IsNullOrEmpty(s.ValueColumn) ? null : Find(s.ValueColumn);
                if (pivot is null || value is null) { errors.Add("choose the pivot column and the value column"); return cols; }
                if (s.PivotValues.Count is 0 or > 200) errors.Add("list the pivot values that become columns (1 to 200)");
                var t = AggregateType(s.PivotFunction, value.Type, errors, "pivot");
                var output = groups.Select(g => g with { Ops = [.. g.Ops, "group by"] }).ToList();
                output.AddRange(s.PivotValues.Select(v => new FlowColumn(v.Trim(), t, true, [.. value.Sources, .. pivot.Sources],
                    [$"{FunctionSql(s.PivotFunction)}({value.Name}) where {pivot.Name} = '{v}'"])));
                return output;
            }
        }
        errors.Add($"unknown step kind {s.Kind}");
        return cols;
    }

    public static ColumnType AggregateType(AggregateFunction f, ColumnType? input, List<string> errors, string output)
    {
        var t = input?.Type;
        var numeric = t is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double;
        switch (f)
        {
            case AggregateFunction.Count:
            case AggregateFunction.CountDistinct:
                return new(CanonicalType.Int64);
            case AggregateFunction.Sum:
                if (!numeric) errors.Add($"SUM for '{output}' needs a numeric column");
                return t is CanonicalType.Int32 or CanonicalType.Int64 ? new(CanonicalType.Int64)
                    : t == CanonicalType.Double ? new(CanonicalType.Double) : new(CanonicalType.Decimal, null, 38, input?.Scale ?? 2);
            case AggregateFunction.Avg:
                if (!numeric) errors.Add($"AVG for '{output}' needs a numeric column");
                return t == CanonicalType.Double ? new(CanonicalType.Double) : new(CanonicalType.Decimal, null, 38, Math.Max(4, input?.Scale ?? 0));
            default:
                return input ?? ColumnType.Text();
        }
    }

    public static string WindowLabel(WindowSpec w) => w.Function switch
    {
        WindowFunction.RowNumber => "row number",
        WindowFunction.Rank => "rank",
        WindowFunction.DenseRank => "dense rank",
        WindowFunction.RunningSum => $"running total of {w.Column}",
        WindowFunction.RunningCount => "running count",
        WindowFunction.Previous => $"{w.Column} {w.Size ?? 1} row(s) before",
        WindowFunction.Next => $"{w.Column} {w.Size ?? 1} row(s) after",
        WindowFunction.MovingAverage => $"moving average of {w.Column} over {w.Size ?? 3} rows",
        WindowFunction.GroupSum => $"group total of {w.Column}",
        WindowFunction.GroupCount => "group row count",
        WindowFunction.GroupAvg => $"group average of {w.Column}",
        WindowFunction.GroupMin => $"group minimum of {w.Column}",
        WindowFunction.GroupMax => $"group maximum of {w.Column}",
        WindowFunction.PercentOfGroup => $"{w.Column} as % of group total",
        _ => w.Function.ToString()
    };

    public static string FunctionSql(AggregateFunction f) => f switch
    {
        AggregateFunction.CountDistinct => "COUNT DISTINCT",
        _ => f.ToString().ToUpperInvariant()
    };

    private static string Family(CanonicalType t) => t switch
    {
        CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double => "number",
        CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset => "date",
        _ => t == CanonicalType.Boolean ? "bool" : "text"
    };

    private static string Clip(string s) => s.Length <= 80 ? s : s[..80] + "…";
}
