using System.Globalization;
using System.Text;
using DataEngineering.Domain;
using DataEngineering.Transformations.Expressions;

namespace DataEngineering.Transformations.Steps;

public enum DbDialect { SqlServer, PostgreSql }

/// <summary>
/// The in-database plan of a pipeline: one SELECT that produces exactly the rows the engine would produce, run by the
/// destination database as INSERT … SELECT inside the load transaction. <see cref="WatermarkToken"/> marks where the
/// committed watermark goes; <see cref="RequiredCheck"/> counts rows a NOT NULL column would reject.
/// </summary>
public sealed record InDatabasePlan(
    DbDialect Dialect,
    string Select,
    IReadOnlyList<string> Columns,
    string CountSource,
    string? RequiredCheck,
    bool FailOnRequired,
    string? WatermarkMax,
    IReadOnlyList<string> Notes)
{
    public const string WatermarkToken = "{wm}";
}

public sealed record InDatabaseAnswer(InDatabasePlan? Plan, IReadOnlyList<string> Reasons)
{
    public bool Ok => Plan is not null;
}

/// <summary>
/// Decides whether a pipeline can run inside its database and writes the SQL. Only constructs whose SQL result is
/// IDENTICAL to the engine's are translated (text equality is made exact and case-sensitive, division by zero gives
/// NULL, empty text becomes NULL, decimals round half away from zero as the engine does). Anything else is listed as a
/// reason and the pipeline runs in the engine as before. Identifiers are quoted and literals escaped here; no user
/// text is pasted into SQL except a source query that already passed the read-only query guard.
/// </summary>
public static class InDatabasePlanner
{
    /// <summary>Every character .NET's string.Trim() removes, so TRIM in SQL removes exactly the same.</summary>
    private static readonly string Whitespace = new(Enumerable.Range(0, 0x3001).Select(i => (char)i).Where(char.IsWhiteSpace).ToArray());

    public static InDatabaseAnswer Plan(PipelineDefinition d, IReadOnlyList<StepSchema> flowSteps, IReadOnlyList<FlowColumn> final, string sourceConnectorKey, string targetConnectorKey)
    {
        var reasons = new List<string>();
        DbDialect dialect;
        switch (sourceConnectorKey)
        {
            case "sqlserver": dialect = DbDialect.SqlServer; break;
            case "postgresql": dialect = DbDialect.PostgreSql; break;
            default: return new(null, [$"In-database runs are available for SQL Server and PostgreSQL; this source is {sourceConnectorKey}."]);
        }
        if (d.Source.ConnectionId != d.Target.ConnectionId || sourceConnectorKey != targetConnectorKey)
            reasons.Add("The source and the destination must use the same connection (same server and database).");
        if (d.Columns.Any(c => c.Include && c.TargetType.RequireExactDecimal))
            reasons.Add("Exact warehouse decimals require a per-value precision check before the destination write.");
        if (d.LoadMode == LoadMode.ChangeTracking) reasons.Add("Change tracking reads row changes, so it runs in the engine.");
        if (d.QualityRules.Any(r => r.Enabled)) reasons.Add("Quality rules check every row in the engine; turn them off or keep the engine run.");
        // Branches read the main line's rows from spool files on the agent; an in-database run never streams those rows.
        if (d.Branches.Any(b => b.Enabled)) reasons.Add("The pipeline has branches, which are fed with rows streamed through the engine.");
        if (!d.Source.IsQuery && SameObject(d.Source.ObjectPath, d.Target.Schema, d.Target.Table))
            reasons.Add("The pipeline reads and writes the same table.");
        if (reasons.Count > 0) return new(null, reasons);

        var w = new Writer(dialect, reasons);
        var notes = new List<string>();
        // ---- mapping: source → typed, trimmed, renamed columns
        var included = d.Columns.Where(c => c.Include).ToList();
        var exprs = new List<string>();
        var required = new List<string>();
        var failOnRequired = false;
        foreach (var m in included)
        {
            var e = w.MapColumn(m);
            if (e is null) continue;
            exprs.Add($"{e} AS {w.Q(m.TargetName.Trim())}");
            if (!m.Nullable)
            {
                required.Add(w.Q(m.TargetName.Trim()));
                if (m.OnError == OnConversionError.FailRun) failOnRequired = true;
            }
        }
        if (reasons.Count > 0) return new(null, reasons);
        var from = d.Source.IsQuery ? $"({d.Source.Query!.Trim().TrimEnd(';')}) AS src" : w.Object(d.Source.ObjectPath) + " AS src";
        var mapped = $"SELECT {string.Join(", ", exprs)} FROM {from}";
        string? wmCol = null;
        if (d.LoadMode == LoadMode.Incremental && !string.IsNullOrWhiteSpace(d.WatermarkColumn)) wmCol = w.Q(d.WatermarkColumn.Trim());
        var countSource = $"SELECT COUNT(*) FROM {from}";

        var current = included.Select(m => new FlowColumn(m.TargetName.Trim(), m.TargetType, m.Nullable, [], [])).ToList();
        // Rows the mapping keeps: required columns present and, for incremental loads, above the watermark.
        var conds = new List<string>();
        if (required.Count > 0) conds.Add(string.Join(" AND ", required.Select(r => $"{r} IS NOT NULL")));
        if (wmCol is not null) conds.Add($"({InDatabasePlan.WatermarkToken} IS NULL OR {wmCol} > {InDatabasePlan.WatermarkToken})");
        var rel = conds.Count == 0 ? mapped : $"SELECT * FROM ({mapped}) AS m WHERE {string.Join(" AND ", conds)}";
        var requiredCheck = required.Count == 0 ? null
            : $"SELECT COUNT(*) FROM ({mapped}) AS m WHERE ({string.Join(" OR ", required.Select(r => $"{r} IS NULL"))})"
              + (wmCol is null ? "" : $" AND ({InDatabasePlan.WatermarkToken} IS NULL OR {wmCol} > {InDatabasePlan.WatermarkToken})");
        var wmMax = wmCol is null ? null : $"SELECT MAX({wmCol}) FROM ({rel}) AS w";

        // ---- steps (a SQL step contributes the steps it was translated into)
        var n = 0;
        string? groupPrefix=null,unchanged=null;
        foreach (var s in flowSteps.Where(x => x.Step.Enabled))
        {
            var list = s.Inner is { } inner ? inner.Where(x => x.Step.Enabled).ToList() : [s];
            foreach (var x in list)
            {
                if (x.Step.Kind==StepKind.Aggregate && dialect==DbDialect.PostgreSql &&
                    d.WarehouseSemantics?.Summary is { PriorSnapshot: Guid prior } summary &&
                    summary.Dimensions.Count>0 && summary.Dimensions.SequenceEqual(x.Step.Columns) &&
                    d.Source.ObjectPath==d.Target.Schema+"."+summary.DetailTable &&
                    d.Target.Schema.StartsWith("dx_stage_",StringComparison.Ordinal) &&
                    d.Steps.LastOrDefault()==x.Step && d.Steps.Count==(summary.PeriodColumn==null?1:2) &&
                    included.All(c=>c.SourceName==c.TargetName && !c.Trim) &&
                    (summary.PeriodColumn==null || (summary.DetailDate!=null &&
                        summary.TimeLevel is "day" or "week" or "month" or "quarter" or "year")))
                {
                    // Compare complete row multisets, including multiplicity, before grouping.
                    // Both sides of a moved record contribute a key. A vanished group produces no replacement.
                    var old=w.Q("dx_release_"+prior.ToString("N"))+".";
                    var fields=string.Join(", ",included.Select(c=>w.Q(c.SourceName)));
                    var newRows=$"SELECT {fields} FROM {w.Object(d.Source.ObjectPath)}";
                    var oldRows=$"SELECT {fields} FROM {old}{w.Q(summary.DetailTable)}";
                    var keys=string.Join(", ",summary.Dimensions.Select(k=>k==summary.PeriodColumn
                        ? $"date_trunc('{summary.TimeLevel}', {w.Q(summary.DetailDate!)})::date AS {w.Q(k)}" : w.Q(k)));
                    groupPrefix=$"WITH dx_diff AS (({newRows} EXCEPT ALL {oldRows}) UNION ALL ({oldRows} EXCEPT ALL {newRows})), "+
                        $"dx_groups AS MATERIALIZED (SELECT DISTINCT {keys} FROM dx_diff) ";
                    string Match(string alias)=>string.Join(" AND ",summary.Dimensions.Select(k=>
                        $"g.{w.Q(k)} IS NOT DISTINCT FROM {alias}.{w.Q(k)}"));
                    rel=$"SELECT fresh.* FROM ({rel}) AS fresh WHERE EXISTS (SELECT 1 FROM dx_groups g WHERE {Match("fresh")})";
                    unchanged=$"SELECT {string.Join(", ",final.Select(c=>"kept."+w.Q(c.Name)))} FROM {old}{w.Q(d.Target.Table)} kept "+
                        $"WHERE NOT EXISTS (SELECT 1 FROM dx_groups g WHERE {Match("kept")})";
                    notes.Add("Compare full staged and previous detail. Recompute affected groups and copy untouched groups from the previous release.");
                }
                var next = w.Step(x.Step, current, x.Output, rel, ++n, d.Source.ConnectionId);
                if (next is null) break;
                rel = next;
                current = x.Output.ToList();
            }
            if (reasons.Count > 0) break;
        }
        if (reasons.Count > 0) return new(null, reasons.Distinct().ToList());
        var select = $"SELECT {string.Join(", ", final.Select(c => w.Q(c.Name)))} FROM ({rel}) AS r";
        if(groupPrefix!=null) select=groupPrefix+select+" UNION ALL "+unchanged;
        notes.Add(dialect == DbDialect.SqlServer
            ? "Text comparisons use exact binary equality (case and trailing spaces count), as in the engine."
            : "Text comparisons use the \"C\" collation (exact, case-sensitive), as in the engine.");
        notes.Add("A value too large for its column stops the run (the engine would reject that row instead).");
        return new(new InDatabasePlan(dialect, select, final.Select(c => c.Name).ToList(), countSource, requiredCheck, failOnRequired, wmMax, notes), []);
    }

    private static bool SameObject(string path, string schema, string table)
    {
        var parts = path.Replace("[", "").Replace("]", "").Replace("\"", "").Split('.');
        var t = parts[^1];
        var s = parts.Length > 1 ? parts[^2] : "dbo";
        return t.Equals(table.Trim(), StringComparison.OrdinalIgnoreCase) && (parts.Length == 1 || s.Equals(schema.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------------------------------ SQL writer

    private sealed class Writer(DbDialect d, List<string> reasons)
    {
        private bool Ss => d == DbDialect.SqlServer;

        public string Q(string name) => Ss ? "[" + name.Replace("]", "]]") + "]" : "\"" + name.Replace("\"", "\"\"") + "\"";

        public string Object(string path) => string.Join(".", path.Split('.').Select(p => Q(p.Trim().Trim('[', ']', '"'))));

        private string? No(string why) { reasons.Add(why); return null; }

        public string Ddl(ColumnType t) => t.Type switch
        {
            CanonicalType.Int32 => Ss ? "int" : "integer",
            CanonicalType.Int64 => "bigint",
            CanonicalType.Decimal => $"decimal({t.Precision ?? 18},{t.Scale ?? 2})",
            CanonicalType.Double => Ss ? "float" : "double precision",
            CanonicalType.Boolean => Ss ? "bit" : "boolean",
            CanonicalType.Date => "date",
            CanonicalType.DateTime => Ss ? "datetime2(7)" : "timestamp",
            CanonicalType.DateTimeOffset => Ss ? "datetimeoffset(7)" : "timestamptz",
            CanonicalType.Guid => Ss ? "uniqueidentifier" : "uuid",
            CanonicalType.Binary => Ss ? "varbinary(max)" : "bytea",
            _ => Ss ? (t.Length is > 0 and <= 4000 ? $"nvarchar({t.Length})" : "nvarchar(max)") : (t.Length is > 0 ? $"varchar({t.Length})" : "text"),
        };

        /// <summary>The mapping's conversion of one source column, or null (with a reason) when it is not exact in SQL.</summary>
        public string? MapColumn(ColumnMapping m)
        {
            var src = "src." + Q(m.SourceName);
            var to = m.TargetType.Type;
            var name = m.TargetName.Trim();
            if (m.SourceCanonical is not { } from) return No($"Column {name}: the source type is not known (refresh columns from the source).");
            bool Is(params CanonicalType[] ts) => ts.Contains(from);
            switch (to)
            {
                case CanonicalType.String:
                    if (from != CanonicalType.String) return No($"Column {name}: {from} to text is formatted by the engine; keep the source type or run in the engine.");
                    if (m.TargetType.Length is > 0 && (m.SourceLength is null or <= 0 || m.SourceLength > m.TargetType.Length))
                        return No($"Column {name}: the source text may be longer than {m.TargetType}; the engine would reject such rows.");
                    // Binary collation: trims exactly the characters the engine trims, and is many times faster than a linguistic one.
                    var s = m.Trim ? (Ss ? $"TRIM({Text(Whitespace)} FROM {src} COLLATE Latin1_General_BIN2)" : $"btrim({src}, {Text(Whitespace)})") : src;
                    // Empty text is NULL, as in the engine (SQL Server's NULLIF would also treat "   " as empty, so compare bytes).
                    return Ss ? $"(CASE WHEN DATALENGTH({s}) = 0 THEN NULL ELSE {s} END)" : $"NULLIF({s}, {Text("")})";
                case CanonicalType.Int32 when Is(CanonicalType.Int32):
                case CanonicalType.Int64 when Is(CanonicalType.Int32, CanonicalType.Int64):
                case CanonicalType.Decimal when Is(CanonicalType.Int32, CanonicalType.Int64, CanonicalType.Decimal):
                case CanonicalType.Double when Is(CanonicalType.Int32, CanonicalType.Int64, CanonicalType.Decimal, CanonicalType.Double):
                case CanonicalType.Boolean when Is(CanonicalType.Boolean):
                case CanonicalType.Date when Is(CanonicalType.Date, CanonicalType.DateTime):
                case CanonicalType.DateTime when Is(CanonicalType.Date, CanonicalType.DateTime):
                case CanonicalType.DateTimeOffset when Is(CanonicalType.DateTimeOffset):
                case CanonicalType.Guid when Is(CanonicalType.Guid):
                    return $"CAST({src} AS {Ddl(m.TargetType)})";
                default:
                    return No($"Column {name}: converting {from} to {to} can reject rows in the engine; it is not done in the database.");
            }
        }

        public string Text(string s) => Ss
            ? "N'" + s.Replace("'", "''") + "'"
            : "'" + s.Replace("'", "''") + "'";

        // ---------------------------------------------------------------- steps

        public string? Step(StepDefinition s, List<FlowColumn> cols, IReadOnlyList<FlowColumn> outCols, string rel, int n, Guid connection)
        {
            var t = $"s{n}";
            var label = string.IsNullOrWhiteSpace(s.Name) ? s.Kind.ToString() : s.Name;
            string Col(string name) => Q(cols.First(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Name);
            bool IsText(string name) => cols.First(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Type.Type == CanonicalType.String;
            var schema = cols.Select(c => new ExprColumn(c.Name, c.Type)).ToList();
            var names = cols.Select(c => Q(c.Name)).ToList();
            string? Expr(string text, bool predicate)
            {
                try
                {
                    var e = Expression.Compile(text, schema);
                    return predicate ? ExactSql.Predicate(e, names, d) : ExactSql.Value(e, names, d);
                }
                catch (NotSupportedException ex) { return No($"Step '{label}': {ex.Message}"); }
                catch (ExpressionException ex) { return No($"Step '{label}': {ex.Message}"); }
            }
            string All(IEnumerable<FlowColumn> cs) => string.Join(", ", cs.Select(c => Q(c.Name)));

            switch (s.Kind)
            {
                case StepKind.Filter:
                {
                    var p = Expr(s.Expression ?? "", true);
                    return p is null ? null : $"SELECT {All(cols)} FROM ({rel}) AS {t} WHERE {p}";
                }
                case StepKind.Derive:
                {
                    var v = Expr(s.Expression ?? "", false);
                    if (v is null) return null;
                    var outName = s.OutputColumn!.Trim();
                    var outCol = outCols.First(c => c.Name.Equals(outName, StringComparison.OrdinalIgnoreCase));
                    var exprType = Expression.Compile(s.Expression!, schema).ResultColumnType;
                    if (s.OutputType is { } ot && Family(ot.Type) != Family(exprType.Type)) return No($"Step '{label}': converting the result to {ot} is done by the engine.");
                    var parts = outCols.Select(c => c.Name.Equals(outName, StringComparison.OrdinalIgnoreCase) ? $"{v} AS {Q(c.Name)}" : Q(c.Name));
                    _ = outCol;
                    return $"SELECT {string.Join(", ", parts)} FROM ({rel}) AS {t}";
                }
                case StepKind.Select:
                    return $"SELECT {All(outCols)} FROM ({rel}) AS {t}";
                case StepKind.Rename:
                {
                    var map = s.Renames.ToDictionary(r => r.From, r => r.To.Trim(), StringComparer.OrdinalIgnoreCase);
                    return $"SELECT {string.Join(", ", cols.Select(c => map.TryGetValue(c.Name, out var to) ? $"{Q(c.Name)} AS {Q(to)}" : Q(c.Name)))} FROM ({rel}) AS {t}";
                }
                case StepKind.NullHandling when s.NullAction == NullAction.DropRow:
                    return $"SELECT {All(cols)} FROM ({rel}) AS {t} WHERE {string.Join(" AND ", s.Columns.Select(c => $"{Col(c)} IS NOT NULL"))}";
                case StepKind.NullHandling:
                {
                    var set = s.Columns.ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var parts = new List<string>();
                    foreach (var c in cols)
                    {
                        if (!set.Contains(c.Name)) { parts.Add(Q(c.Name)); continue; }
                        if (!ValueConverter.TryConvert(s.NullValue ?? "", c.Type, null, true, out var v, out _)) v = null;
                        var lit = Literal(v, c.Type);
                        if (lit is null) return No($"Step '{label}': the replacement value cannot be written as a {c.Type} literal.");
                        parts.Add($"COALESCE({Q(c.Name)}, {lit}) AS {Q(c.Name)}");
                    }
                    return $"SELECT {string.Join(", ", parts)} FROM ({rel}) AS {t}";
                }
                case StepKind.Deduplicate when s.Columns.Count == 0:
                    if (Ss && cols.Any(c => c.Type.Type == CanonicalType.String)) return No($"Step '{label}': SQL Server compares text without case when removing duplicates; the engine is exact.");
                    return $"SELECT DISTINCT {All(cols)} FROM ({rel}) AS {t}";
                case StepKind.Sort:
                    return rel;   // row order does not matter for a load
                case StepKind.Aggregate:
                {
                    if (Ss && s.Columns.Any(IsText)) return No($"Step '{label}': SQL Server groups text without case; the engine is exact.");
                    var parts = s.Columns.Select(Col).ToList();
                    foreach (var a in s.Aggregates)
                    {
                        var col = a.Column is null ? null : Col(a.Column);
                        var textArg = a.Column is not null && IsText(a.Column);
                        string? sql = a.Function switch
                        {
                            AggregateFunction.Calculated when d==DbDialect.PostgreSql => a.Calculation?.PostgreSql(Col),
                            AggregateFunction.Count => col is null ? (Ss ? "COUNT_BIG(*)" : "COUNT(*)") : (Ss ? $"COUNT_BIG({col})" : $"COUNT({col})"),
                            AggregateFunction.CountDistinct when !(Ss && textArg) => Ss ? $"COUNT_BIG(DISTINCT {col})" : $"COUNT(DISTINCT {col})",
                            AggregateFunction.Sum => outCols.First(o => o.Name == a.Output).Type.Type == CanonicalType.Int64 ? $"SUM(CAST({col} AS bigint))" : $"SUM({col})",
                            AggregateFunction.Min or AggregateFunction.Max when !textArg => $"{a.Function.ToString().ToUpperInvariant()}({col})",
                            _ => null,
                        };
                        if (sql is null) return No($"Step '{label}': {a.Function}{(textArg ? " on text" : "")} is computed by the engine (rounding or text ordering differs in the database).");
                        parts.Add($"{sql} AS {Q(a.Output)}");
                    }
                    return $"SELECT {string.Join(", ", parts)} FROM ({rel}) AS {t}" + (s.Columns.Count > 0 ? $" GROUP BY {string.Join(", ", s.Columns.Select(Col))}" : "");
                }
                case StepKind.Window:
                {
                    if (Ss && s.Columns.Any(IsText)) return No($"Step '{label}': SQL Server partitions text without case; the engine is exact.");
                    var extra = new List<string>();
                    var partition = s.Columns.Count == 0 ? "" : "PARTITION BY " + string.Join(", ", s.Columns.Select(Col));
                    foreach (var wdef in s.Windows)
                    {
                        string? f = wdef.Function switch
                        {
                            WindowFunction.GroupSum => $"SUM({Col(wdef.Column!)})",
                            WindowFunction.GroupCount => Ss ? "COUNT_BIG(*)" : "COUNT(*)",
                            WindowFunction.GroupMin when !IsText(wdef.Column!) => $"MIN({Col(wdef.Column!)})",
                            WindowFunction.GroupMax when !IsText(wdef.Column!) => $"MAX({Col(wdef.Column!)})",
                            WindowFunction.Rank or WindowFunction.DenseRank when s.SortKeys.Count > 0 && !s.SortKeys.Any(k => IsText(k.Column)) =>
                                wdef.Function == WindowFunction.Rank ? "RANK()" : "DENSE_RANK()",
                            _ => null,
                        };
                        if (f is null) return No($"Step '{label}': {wdef.Function} depends on row order and is computed by the engine.");
                        var order = wdef.Function is WindowFunction.Rank or WindowFunction.DenseRank
                            ? " ORDER BY " + string.Join(", ", s.SortKeys.Select(k => Col(k.Column) + (k.Descending ? " DESC" : " ASC")))
                            : "";
                        extra.Add($"{f} OVER ({partition}{order}) AS {Q(wdef.Output)}");
                    }
                    return $"SELECT {All(cols)}, {string.Join(", ", extra)} FROM ({rel}) AS {t}";
                }
                default:
                    return No($"Step '{label}' ({s.Kind}) is run by the engine.");
            }
        }

        private static string Family(CanonicalType t) => t switch
        {
            CanonicalType.Int32 or CanonicalType.Int64 => "int",
            CanonicalType.Decimal or CanonicalType.Double => "num",
            CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset => "date",
            _ => t.ToString(),
        };

        public string? Literal(object? v, ColumnType t) => v switch
        {
            null => "NULL",
            string s => Text(s),
            int i => i.ToString(CultureInfo.InvariantCulture),
            long l => l.ToString(CultureInfo.InvariantCulture),
            decimal m => $"CAST({m.ToString(CultureInfo.InvariantCulture)} AS {Ddl(t)})",
            double x => $"CAST({x.ToString("R", CultureInfo.InvariantCulture)} AS {Ddl(t)})",
            bool b => Ss ? $"CAST({(b ? 1 : 0)} AS bit)" : (b ? "TRUE" : "FALSE"),
            DateTime dt => Ss ? $"CONVERT(datetime2, '{dt:yyyy-MM-ddTHH:mm:ss.fffffff}', 126)" : $"TIMESTAMP '{dt:yyyy-MM-dd HH:mm:ss.ffffff}'",
            _ => null,
        };
    }
}

/// <summary>
/// Exact SQL for the expression language (the in-database counterpart of <see cref="SqlTranslator"/>, which only widens).
/// Throws NotSupportedException with a readable reason when the database would not give the engine's result.
/// </summary>
public static class ExactSql
{
    public static string Value(CompiledExpression e, IReadOnlyList<string> columns, DbDialect d) => new W(columns, d).Value(e.Root);
    public static string Predicate(CompiledExpression e, IReadOnlyList<string> columns, DbDialect d) => new W(columns, d).Pred(e.Root);

    private sealed class W(IReadOnlyList<string> cols, DbDialect d)
    {
        private bool Ss => d == DbDialect.SqlServer;

        public string Pred(Node n)
        {
            switch (n.Kind)
            {
                case "logic": return $"({Pred(n.Children[0])} {n.Op} {Pred(n.Children[1])})";
                case "not": return $"(NOT {Pred(n.Children[0])})";
                case "isnull": return $"({Value(n.Children[0])} {n.Op})";
                case "cmp": return Compare(n);
                case "in": return In(n);
                case "lit" when n.Value is bool b: return b ? "(1 = 1)" : "(1 = 0)";
                case "lit" when n.Value is null: return "(NULL = 1)";
            }
            if (n.Type != ExprType.Bool) throw new NotSupportedException("a condition must be true or false");
            var v = Value(n);
            return Ss ? $"({v} = 1)" : $"({v})";
        }

        public string Value(Node n)
        {
            if (n.Type == ExprType.Bool && n.Kind is "logic" or "not" or "isnull" or "cmp" or "in")
            {
                var p = Pred(n);
                return Ss ? $"(CASE WHEN {p} THEN CAST(1 AS bit) WHEN NOT {p} THEN CAST(0 AS bit) END)" : $"({p})";
            }
            switch (n.Kind)
            {
                case "col":
                    return n.ColumnIndex < cols.Count ? cols[n.ColumnIndex] : throw new NotSupportedException("unknown column");
                case "lit":
                    return Lit(n.Value, n.Type);
                case "arith":
                {
                    var a = n.Children[0]; var b = n.Children[1];
                    var x = Value(a); var y = Value(b);
                    switch (n.Type)
                    {
                        case ExprType.Int:
                            x = $"CAST({x} AS bigint)"; y = $"CAST({y} AS bigint)";
                            break;
                        case ExprType.Decimal when n.Op == "/":
                            if (Ss) throw new NotSupportedException("SQL Server rounds decimal division to 6 places; the engine keeps 28 digits");
                            x = $"CAST({x} AS numeric)"; y = $"CAST({y} AS numeric)";
                            break;
                        case ExprType.Double:
                            x = $"CAST({x} AS {(Ss ? "float" : "double precision")})"; y = $"CAST({y} AS {(Ss ? "float" : "double precision")})";
                            break;
                    }
                    return n.Op is "/" or "%" ? $"({x} {n.Op} NULLIF({y}, 0))" : $"({x} {n.Op} {y})";
                }
                case "concat":
                    if (n.Children.Any(c => c.Type is not (ExprType.String or ExprType.Null))) throw new NotSupportedException("joining text with numbers or dates is formatted by the engine");
                    return Ss ? $"(CAST({Value(n.Children[0])} AS nvarchar(max)) + CAST({Value(n.Children[1])} AS nvarchar(max)))" : $"({Value(n.Children[0])} || {Value(n.Children[1])})";
                case "case":
                {
                    var sb = new StringBuilder("(CASE");
                    var ch = n.Children;
                    var pairs = ch.Count / 2;
                    for (var i = 0; i < pairs; i++) sb.Append($" WHEN {Pred(ch[2 * i])} THEN {Value(ch[2 * i + 1])}");
                    if (ch.Count % 2 == 1) sb.Append($" ELSE {Value(ch[^1])}");
                    return sb.Append(" END)").ToString();
                }
                case "fn":
                    return Fn(n);
            }
            throw new NotSupportedException($"'{n.Kind}' is computed by the engine");
        }

        private string Fn(Node n)
        {
            var a = n.Children;
            switch (n.Op)
            {
                case "COALESCE":
                    if (a.Select(x => x.Type).Where(t => t != ExprType.Null).Distinct().Count() > 1) throw new NotSupportedException("COALESCE of mixed types is converted by the engine");
                    return $"COALESCE({string.Join(", ", a.Select(Value))})";
                case "NULLIF" when a[0].Type is not ExprType.String:
                    return $"NULLIF({Value(a[0])}, {Value(a[1])})";
                case "UPPER" or "LOWER":
                    return $"{n.Op}({Value(a[0])})";
                case "ABS":
                    return $"ABS({Value(a[0])})";
                case "DATE_TRUNC" when !Ss && a[0].Value is string unit &&
                    unit is "day" or "week" or "month" or "quarter" or "year":
                    return $"CAST(date_trunc('{unit}',{Value(a[1])}) AS date)";
                case "YEAR" or "MONTH" or "DAY":
                    return Ss ? $"CAST({n.Op}({Value(a[0])}) AS bigint)" : $"CAST(EXTRACT({n.Op} FROM {Value(a[0])}) AS bigint)";
            }
            throw new NotSupportedException($"{n.Op}() is computed by the engine");
        }

        private string Compare(Node n)
        {
            var a = n.Children[0]; var b = n.Children[1];
            var text = a.Type == ExprType.String || b.Type == ExprType.String;
            if (text)
            {
                if (a.Type is not (ExprType.String or ExprType.Null) || b.Type is not (ExprType.String or ExprType.Null)) throw new NotSupportedException("comparing text with other types is done by the engine");
                if (n.Op is not ("=" or "<>")) throw new NotSupportedException("ordering text (< or >) follows the database collation; only = and <> are exact");
                return $"({ExactText(a)} {n.Op} {ExactText(b)})";
            }
            if (a.Type == ExprType.Date && b.Kind == "lit" && b.Value is string sb && Values.TryDate(sb, out var db)) return $"({Value(a)} {n.Op} {Lit(db, ExprType.Date)})";
            if (b.Type == ExprType.Date && a.Kind == "lit" && a.Value is string sa && Values.TryDate(sa, out var da)) return $"({Lit(da, ExprType.Date)} {n.Op} {Value(b)})";
            if ((a.Type == ExprType.Date) != (b.Type == ExprType.Date) && a.Type != ExprType.Null && b.Type != ExprType.Null) throw new NotSupportedException("comparing dates with other types is done by the engine");
            return $"({Value(a)} {n.Op} {Value(b)})";
        }

        private string In(Node n)
        {
            var a = n.Children[0];
            var items = n.Children.Skip(1).ToList();
            if (items.Any(i => i.Kind != "lit" || i.Value is null)) throw new NotSupportedException("IN with columns or NULL in the list is evaluated by the engine");
            var text = a.Type == ExprType.String;
            if (text && items.Any(i => i.Type != ExprType.String)) throw new NotSupportedException("IN mixing text and other types is evaluated by the engine");
            var left = text ? ExactText(a) : Value(a);
            return $"({left} {n.Op} ({string.Join(", ", items.Select(i => text ? ExactText(i) : Value(i)))}))";
        }

        /// <summary>Text compared exactly: SQL Server by UTF-16 bytes (case and trailing spaces count), PostgreSQL in the "C" collation.</summary>
        private string ExactText(Node n) => Ss
            ? $"CAST(CAST({Value(n)} AS nvarchar(max)) AS varbinary(max))"
            : $"({Value(n)} COLLATE \"C\")";

        private string Lit(object? v, ExprType t) => v switch
        {
            null => "NULL",
            bool b => Ss ? $"CAST({(b ? 1 : 0)} AS bit)" : (b ? "TRUE" : "FALSE"),
            long l => $"CAST({l.ToString(CultureInfo.InvariantCulture)} AS bigint)",
            int i => $"CAST({i.ToString(CultureInfo.InvariantCulture)} AS bigint)",
            decimal m => m.ToString(CultureInfo.InvariantCulture).Contains('.') ? m.ToString(CultureInfo.InvariantCulture) : m.ToString(CultureInfo.InvariantCulture) + ".0",
            double x => $"CAST({x.ToString("R", CultureInfo.InvariantCulture)} AS {(Ss ? "float" : "double precision")})",
            DateTime dt => Ss ? $"CONVERT(datetime2, '{dt:yyyy-MM-ddTHH:mm:ss.fffffff}', 126)" : $"TIMESTAMP '{dt:yyyy-MM-dd HH:mm:ss.ffffff}'",
            string s when t == ExprType.Date && Values.TryDate(s, out var dt2) => Lit(dt2, ExprType.Date),
            string s => Ss ? "N'" + s.Replace("'", "''") + "'" : "'" + s.Replace("'", "''") + "'",
            _ => throw new NotSupportedException("this value is computed by the engine"),
        };
    }
}
