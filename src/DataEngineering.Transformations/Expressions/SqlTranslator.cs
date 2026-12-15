using System.Globalization;
using DataEngineering.Domain;

namespace DataEngineering.Transformations.Expressions;

public enum SqlDialect { SqlServer, Oracle, Postgres }

/// <summary>
/// Translates a filter expression into a source-side WHERE clause, or returns null.
/// Only constructs whose database result is a SUPERSET of the exact in-agent result are emitted
/// (numeric/date/boolean comparisons, NULL tests, AND/OR, and text equality, which case-insensitive
/// collations can only widen). The agent always re-applies the filter, so pushdown reduces rows read
/// without ever changing the outcome. Identifiers are quoted and literals escaped by this class;
/// no user text is pasted into SQL.
/// Text the mapping trims is compared after trimming on the agent, so the source gets a containment test
/// (LIKE '%value%'), which keeps every row whose trimmed text could equal the value. Blank text becomes NULL
/// on the agent, so IS NULL on a text column is never pushed (the source would miss the blanks).
/// </summary>
public static class SqlTranslator
{
    /// <param name="trimmed">Per column: true when the mapping trims that text column (the default for text).</param>
    public static string? TryTranslate(CompiledExpression expr, IReadOnlyList<string?> sourceNames, SqlDialect dialect, IReadOnlyList<bool>? trimmed = null)
    {
        try { return Walk(expr.Root, sourceNames, dialect, negated: false, trimmed ?? []); }
        catch (NotSupportedException) { return null; }
    }

    private static bool Trimmed(Node n, IReadOnlyList<bool> trimmed) =>
        n.Kind == "col" && n.Type == ExprType.String && n.ColumnIndex < trimmed.Count && trimmed[n.ColumnIndex];

    /// <summary>col LIKE '%value%': true for every value that equals the literal once trimmed.</summary>
    private static string Contains(Node col, Node lit, IReadOnlyList<string?> names, SqlDialect d)
    {
        if (lit.Kind != "lit" || lit.Value is not string v) throw new NotSupportedException();
        var esc = v.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        if (d == SqlDialect.SqlServer) esc = esc.Replace("[", "\\[");
        var q = d == SqlDialect.SqlServer ? "N'" : "'";
        return $"({Operand(col, names, d, null)} LIKE {q}%{esc.Replace("'", "''")}%' ESCAPE '\\')";
    }

    private static string Walk(Node n, IReadOnlyList<string?> names, SqlDialect d, bool negated, IReadOnlyList<bool> trimmed)
    {
        switch (n.Kind)
        {
            case "logic":
                return $"({Walk(n.Children[0], names, d, negated, trimmed)} {n.Op} {Walk(n.Children[1], names, d, negated, trimmed)})";
            case "not":
                return $"(NOT {Walk(n.Children[0], names, d, !negated, trimmed)})";
            case "isnull":
                // A blank text becomes NULL on the agent: "IS NULL" at the source would miss it ("IS NOT NULL" only widens).
                if (n.Children[0].Type == ExprType.String && (n.Op == "IS NULL") != negated) throw new NotSupportedException();
                return $"({Operand(n.Children[0], names, d, null)} {n.Op})";
            case "cmp":
            {
                var a = n.Children[0]; var b = n.Children[1];
                var text = a.Type == ExprType.String && b.Type == ExprType.String;
                // Text: only equality outside NOT (a case-insensitive "=" matches more rows, never fewer).
                if (text && (n.Op != "=" || negated)) throw new NotSupportedException();
                if (text && Trimmed(a, trimmed)) return Trimmed(b, trimmed) ? throw new NotSupportedException() : Contains(a, b, names, d);
                if (text && Trimmed(b, trimmed)) return Contains(b, a, names, d);
                if (n.Type == ExprType.Bool && (a.Type == ExprType.Bool || b.Type == ExprType.Bool) && n.Op is not ("=" or "<>")) throw new NotSupportedException();
                var hint = a.Type == ExprType.Date || b.Type == ExprType.Date ? ExprType.Date : (ExprType?)null;
                return $"({Operand(a, names, d, hint)} {n.Op} {Operand(b, names, d, hint)})";
            }
            case "in":
            {
                var a = n.Children[0];
                if (n.Op == "NOT IN" || negated && a.Type == ExprType.String) throw new NotSupportedException();
                if (Trimmed(a, trimmed)) return "(" + string.Join(" OR ", n.Children.Skip(1).Select(x => Contains(a, x, names, d))) + ")";
                var hint = a.Type == ExprType.Date ? ExprType.Date : (ExprType?)null;
                return $"({Operand(a, names, d, hint)} IN ({string.Join(", ", n.Children.Skip(1).Select(x => Operand(x, names, d, hint)))}))";
            }
            default:
                if (n.Type == ExprType.Bool && n.Kind == "col") return $"({Operand(n, names, d, null)} = {(d == SqlDialect.Postgres ? "TRUE" : "1")})";
                throw new NotSupportedException();
        }
    }

    private static string Operand(Node n, IReadOnlyList<string?> names, SqlDialect d, ExprType? hint)
    {
        if (n.Kind == "col")
        {
            var name = n.ColumnIndex < names.Count ? names[n.ColumnIndex] : null;
            if (name is null) throw new NotSupportedException();
            return d == SqlDialect.SqlServer ? "[" + name.Replace("]", "]]") + "]" : "\"" + name.Replace("\"", "\"\"") + "\"";
        }
        if (n.Kind != "lit") throw new NotSupportedException();
        return n.Value switch
        {
            null => "NULL",
            bool b when d == SqlDialect.Postgres => b ? "TRUE" : "FALSE",
            bool b => b ? "1" : "0",
            long l => l.ToString(CultureInfo.InvariantCulture),
            decimal m => m.ToString(CultureInfo.InvariantCulture),
            double x => x.ToString("R", CultureInfo.InvariantCulture),
            string s when hint == ExprType.Date && Values.TryDate(s, out var dt) => DateLiteral(dt, d),
            string s => (d == SqlDialect.SqlServer ? "N'" : "'") + s.Replace("'", "''") + "'",
            DateTime dt => DateLiteral(dt, d),
            _ => throw new NotSupportedException()
        };
    }

    private static string DateLiteral(DateTime dt, SqlDialect d) => d switch
    {
        SqlDialect.SqlServer => $"CONVERT(datetime2, '{dt:yyyy-MM-ddTHH:mm:ss.fffffff}', 126)",
        // PostgreSQL keeps microseconds: a finer literal would be rounded and could move a boundary, so it is not pushed.
        SqlDialect.Postgres when dt.Ticks % 10 != 0 => throw new NotSupportedException(),
        SqlDialect.Postgres => $"TIMESTAMP '{dt:yyyy-MM-dd HH:mm:ss.ffffff}'",
        _ => $"TIMESTAMP '{dt:yyyy-MM-dd HH:mm:ss.fffffff}'",
    };
}

/// <summary>
/// The WHERE clause a run sends to its source: leading Filter steps (and a backfill range) whose columns map to
/// typed source columns of the same family. Shared by the agent and the execution planner, so the plan shows
/// exactly what the run will push.
/// </summary>
public static class SourcePushdown
{
    public sealed record Column(string SourceName, CanonicalType? SourceCanonical, string TargetName, ColumnType TargetType, bool Trim);

    public static SqlDialect? DialectOf(string connectorKey) => connectorKey switch
    {
        "sqlserver" => SqlDialect.SqlServer,
        "oracle" => SqlDialect.Oracle,
        "postgresql" => SqlDialect.Postgres,
        _ => null,
    };

    public static string? Where(SqlDialect dialect, IReadOnlyList<Column> cols, IEnumerable<StepDefinition> steps, (string Column, DateTime From, DateTime To)? partition = null)
    {
        var schema = cols.Select(c => new ExprColumn(c.TargetName, c.TargetType)).ToList();
        var names = cols.Select(c => c.SourceCanonical is { } sc && Family(sc) == Family(c.TargetType.Type) ? c.SourceName : null).ToList();
        var trimmed = cols.Select(c => c.TargetType.Type == CanonicalType.String && c.Trim).ToList();
        var parts = new List<string>();
        if (partition is { } p)
        {
            // Backfill partition: the source reads only the range (the agent still checks every row).
            var expr = $"[{p.Column}] >= '{p.From:yyyy-MM-dd HH:mm:ss}' AND [{p.Column}] < '{p.To:yyyy-MM-dd HH:mm:ss}'";
            try { if (SqlTranslator.TryTranslate(Expression.Compile(expr, schema), names, dialect, trimmed) is { } sql) parts.Add(sql); }
            catch (ExpressionException) { }
        }
        foreach (var step in steps.Where(x => x.Enabled))
        {
            if (step.Kind != StepKind.Filter) break;
            try
            {
                var sql = SqlTranslator.TryTranslate(Expression.Compile(step.Expression!, schema), names, dialect, trimmed);
                if (sql is not null) parts.Add(sql);
            }
            catch (ExpressionException) { break; }
        }
        return parts.Count == 0 ? null : string.Join(" AND ", parts);
    }

    public static string Family(CanonicalType t) => t switch
    {
        CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double => "number",
        CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset => "date",
        CanonicalType.Boolean => "bool",
        _ => "text"
    };
}
