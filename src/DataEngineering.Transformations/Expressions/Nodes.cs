using System.Globalization;
using DataEngineering.Transformations;

namespace DataEngineering.Transformations.Expressions;

/// <summary>A type-checked expression node. Kind/Op/Children are kept so the pushdown translator can walk the tree.</summary>
internal sealed class Node
{
    public required string Kind { get; init; }
    public string Op { get; init; } = "";
    public ExprType Type { get; init; }
    public IReadOnlyList<Node> Children { get; init; } = [];
    public object? Value { get; init; }
    public int ColumnIndex { get; init; } = -1;
    public required Func<object?[], EvalContext, object?> Fn { get; init; }

    public object? Eval(object?[] row, EvalContext ctx) => Fn(row, ctx);

    // ---------------------------------------------------------------- factories

    public static Node Literal(object? v, ExprType t) => new() { Kind = "lit", Type = t, Value = v, Fn = (_, _) => v };

    public static Node Column(int index, ExprType t) => new()
    {
        Kind = "col", Type = t, ColumnIndex = index,
        Fn = (r, _) => index < r.Length ? Expression.Normalize(r[index]) : null
    };

    public static Node Logical(string op, Node a, Node b, int pos)
    {
        RequireBool(a, op, pos); RequireBool(b, op, pos);
        return new()
        {
            Kind = "logic", Op = op, Type = ExprType.Bool, Children = [a, b],
            // SQL three-valued logic.
            Fn = op == "AND"
                ? (r, c) => { var x = a.Eval(r, c); if (x is false) return false; var y = b.Eval(r, c); if (y is false) return false; return x is null || y is null ? null : true; }
                : (r, c) => { var x = a.Eval(r, c); if (x is true) return true; var y = b.Eval(r, c); if (y is true) return true; return x is null || y is null ? null : false; }
        };
    }

    public static Node Not(Node a, int pos)
    {
        RequireBool(a, "NOT", pos);
        return new() { Kind = "not", Type = ExprType.Bool, Children = [a], Fn = (r, c) => a.Eval(r, c) is bool v ? !v : null };
    }

    public static Node IsNull(Node a, bool negate, int pos) => new()
    {
        Kind = "isnull", Op = negate ? "IS NOT NULL" : "IS NULL", Type = ExprType.Bool, Children = [a],
        Fn = (r, c) => (a.Eval(r, c) is null) != negate
    };

    public static Node In(Node a, List<Node> items, bool negate, int pos)
    {
        foreach (var i in items) RequireComparable(a, i, "IN", pos);
        return new()
        {
            Kind = "in", Op = negate ? "NOT IN" : "IN", Type = ExprType.Bool, Children = [a, .. items],
            Fn = (r, c) =>
            {
                var v = a.Eval(r, c);
                if (v is null) return null;
                var hit = items.Any(i => i.Eval(r, c) is { } x && Values.Compare(v, x) == 0);
                return hit != negate;
            }
        };
    }

    public static Node Compare(string op, Node a, Node b, int pos)
    {
        RequireComparable(a, b, op, pos);
        return new()
        {
            Kind = "cmp", Op = op, Type = ExprType.Bool, Children = [a, b],
            Fn = (r, c) =>
            {
                var x = a.Eval(r, c); var y = b.Eval(r, c);
                if (x is null || y is null) return null;
                var k = Values.Compare(x, y);
                return op switch { "=" => k == 0, "<>" => k != 0, "<" => k < 0, "<=" => k <= 0, ">" => k > 0, _ => k >= 0 };
            }
        };
    }

    public static Node Concat(Node a, Node b, int pos) => new()
    {
        Kind = "concat", Type = ExprType.String, Children = [a, b],
        Fn = (r, c) => { var x = a.Eval(r, c); var y = b.Eval(r, c); return x is null || y is null ? null : Values.Text(x) + Values.Text(y); }
    };

    public static Node Arith(string op, Node a, Node b, int pos)
    {
        if (op == "+" && (a.Type == ExprType.String || b.Type == ExprType.String)) return Concat(a, b, pos);
        if (!IsNumeric(a.Type) || !IsNumeric(b.Type))
            throw new ExpressionException($"'{op}' needs numbers; got {a.Type} and {b.Type}. Use DATEADD/DATEDIFF for dates and || or CONCAT for text.", pos);
        var t = Widen(a.Type, b.Type);
        if (op == "/" && t == ExprType.Int) t = ExprType.Decimal;
        return new()
        {
            Kind = "arith", Op = op, Type = t, Children = [a, b],
            Fn = (r, c) =>
            {
                var x = a.Eval(r, c); var y = b.Eval(r, c);
                if (x is null || y is null) return null;
                return Values.Arith(op, x, y, t);
            }
        };
    }

    public static Node Case(List<(Node Cond, Node Value)> whens, Node? otherwise, int pos)
    {
        foreach (var w in whens) RequireBool(w.Cond, "WHEN", pos);
        var branches = whens.Select(w => w.Value).Append(otherwise ?? Literal(null, ExprType.Null)).ToList();
        var t = Common(branches.Select(b => b.Type), pos, "CASE");
        return new()
        {
            Kind = "case", Type = t, Children = [.. whens.SelectMany(w => new[] { w.Cond, w.Value }), .. otherwise is null ? Array.Empty<Node>() : [otherwise]],
            Fn = (r, c) =>
            {
                foreach (var (cond, value) in whens)
                    if (cond.Eval(r, c) is true) return Values.Coerce(value.Eval(r, c), t);
                return otherwise is null ? null : Values.Coerce(otherwise.Eval(r, c), t);
            }
        };
    }

    // ---------------------------------------------------------------- type rules

    public static bool IsNumeric(ExprType t) => t is ExprType.Int or ExprType.Decimal or ExprType.Double or ExprType.Null;

    public static ExprType Widen(ExprType a, ExprType b) =>
        a == ExprType.Double || b == ExprType.Double ? ExprType.Double
        : a == ExprType.Decimal || b == ExprType.Decimal ? ExprType.Decimal
        : a == ExprType.Null ? b : b == ExprType.Null ? a : ExprType.Int;

    public static ExprType Common(IEnumerable<ExprType> types, int pos, string what)
    {
        var list = types.Where(t => t != ExprType.Null).Distinct().ToList();
        if (list.Count == 0) return ExprType.Null;
        if (list.Count == 1) return list[0];
        if (list.All(IsNumeric)) return list.Aggregate(Widen);
        throw new ExpressionException($"{what} mixes {string.Join(" and ", list)}; convert them to one type (TO_TEXT, TO_DECIMAL…).", pos);
    }

    public static void RequireBool(Node n, string what, int pos)
    {
        if (n.Type is not (ExprType.Bool or ExprType.Null)) throw new ExpressionException($"{what} needs a true/false condition, not {n.Type}.", pos);
    }

    public static void RequireComparable(Node a, Node b, string op, int pos)
    {
        if (a.Type == ExprType.Null || b.Type == ExprType.Null) return;
        if (a.Type == b.Type || (IsNumeric(a.Type) && IsNumeric(b.Type))) return;
        if (a.Type == ExprType.Date && b.Type == ExprType.String && b.Kind == "lit" && Values.TryDate((string)b.Value!, out _)) return;
        if (b.Type == ExprType.Date && a.Type == ExprType.String && a.Kind == "lit" && Values.TryDate((string)a.Value!, out _)) return;
        throw new ExpressionException($"Cannot compare {a.Type} with {b.Type} using {op}.", pos);
    }
}

/// <summary>Runtime value helpers shared by nodes and functions.</summary>
internal static class Values
{
    public static string Text(object v) => v switch
    {
        string s => s,
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? ""
    };

    public static bool TryDate(string s, out DateTime d) =>
        ValueConverter.TryDate(s, null, out d);

    public static int Compare(object x, object y)
    {
        switch (x, y)
        {
            case (string a, string b): return string.CompareOrdinal(a, b);
            case (DateTime a, DateTime b): return a.CompareTo(b);
            case (DateTime a, string b) when TryDate(b, out var db): return a.CompareTo(db);
            case (string a, DateTime b) when TryDate(a, out var da): return da.CompareTo(b);
            case (bool a, bool b): return a.CompareTo(b);
            case (double or decimal or long, double or decimal or long):
                if (x is double || y is double) return Convert.ToDouble(x, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(y, CultureInfo.InvariantCulture));
                return Convert.ToDecimal(x, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(y, CultureInfo.InvariantCulture));
            default:
                return string.CompareOrdinal(Text(x), Text(y));
        }
    }

    /// <summary>Division by zero and overflow give NULL rather than stopping the run; use a Rule step to reject such rows.</summary>
    public static object? Arith(string op, object x, object y, ExprType t)
    {
        try
        {
            switch (t)
            {
                case ExprType.Int:
                {
                    long a = Convert.ToInt64(x, CultureInfo.InvariantCulture), b = Convert.ToInt64(y, CultureInfo.InvariantCulture);
                    return op switch { "+" => checked(a + b), "-" => checked(a - b), "*" => checked(a * b), "%" => b == 0 ? null : a % b, _ => b == 0 ? null : (object)((decimal)a / b) };
                }
                case ExprType.Decimal:
                {
                    decimal a = Convert.ToDecimal(x, CultureInfo.InvariantCulture), b = Convert.ToDecimal(y, CultureInfo.InvariantCulture);
                    return op switch { "+" => a + b, "-" => a - b, "*" => a * b, "%" => b == 0 ? null : a % b, _ => b == 0 ? null : a / b };
                }
                default:
                {
                    double a = Convert.ToDouble(x, CultureInfo.InvariantCulture), b = Convert.ToDouble(y, CultureInfo.InvariantCulture);
                    var r = op switch { "+" => a + b, "-" => a - b, "*" => a * b, "%" => b == 0 ? double.NaN : a % b, _ => b == 0 ? double.NaN : a / b };
                    return double.IsNaN(r) || double.IsInfinity(r) ? null : r;
                }
            }
        }
        catch (OverflowException) { return null; }
    }

    public static object? Coerce(object? v, ExprType t) => v is null ? null : t switch
    {
        ExprType.Decimal when v is long l => (decimal)l,
        ExprType.Double when v is long or decimal => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        _ => v
    };
}

internal static partial class Functions
{
    private delegate Node Builder(List<Node> args, int pos);

    private static readonly Dictionary<string, (int Min, int Max, Builder Build, string Help)> Table = new()
    {
        ["UPPER"] = (1, 1, (a, p) => Str1(a, p, s => s.ToUpperInvariant()), "UPPER(text)"),
        ["LOWER"] = (1, 1, (a, p) => Str1(a, p, s => s.ToLowerInvariant()), "LOWER(text)"),
        ["TRIM"] = (1, 1, (a, p) => Str1(a, p, s => s.Trim()), "TRIM(text)"),
        ["LTRIM"] = (1, 1, (a, p) => Str1(a, p, s => s.TrimStart()), "LTRIM(text)"),
        ["RTRIM"] = (1, 1, (a, p) => Str1(a, p, s => s.TrimEnd()), "RTRIM(text)"),
        ["LEN"] = (1, 1, (a, p) => Make(ExprType.Int, a, v => (long)Values.Text(v[0]!).Length), "LEN(text)"),
        ["LEFT"] = (2, 2, (a, p) => { Int(a[1], p); return Make(ExprType.String, a, v => { var s = Values.Text(v[0]!); var n = (int)Math.Clamp(Convert.ToInt64(v[1]), 0, s.Length); return s[..n]; }); }, "LEFT(text, n)"),
        ["RIGHT"] = (2, 2, (a, p) => { Int(a[1], p); return Make(ExprType.String, a, v => { var s = Values.Text(v[0]!); var n = (int)Math.Clamp(Convert.ToInt64(v[1]), 0, s.Length); return s[^n..]; }); }, "RIGHT(text, n)"),
        ["SUBSTRING"] = (3, 3, (a, p) => { Int(a[1], p); Int(a[2], p); return Make(ExprType.String, a, v =>
            {
                var s = Values.Text(v[0]!); var start = (int)Math.Max(1, Convert.ToInt64(v[1])) - 1; var len = (int)Math.Max(0, Convert.ToInt64(v[2]));
                return start >= s.Length ? "" : s.Substring(start, Math.Min(len, s.Length - start));
            }); }, "SUBSTRING(text, start (1-based), length)"),
        ["REPLACE"] = (3, 3, (a, p) => Make(ExprType.String, a, v => { var f = Values.Text(v[1]!); return f.Length == 0 ? Values.Text(v[0]!) : Values.Text(v[0]!).Replace(f, Values.Text(v[2]!)); }), "REPLACE(text, find, with)"),
        ["REGEX_MATCH"] = (2, 2, (a, p) => Make(ExprType.Bool, a, v => Parse.Rx(Values.Text(v[1]!)).IsMatch(Values.Text(v[0]!))), "REGEX_MATCH(text, pattern) — true when the pattern is found"),
        ["REGEX_EXTRACT"] = (2, 3, (a, p) => { if (a.Count == 3) Int(a[2], p); return Make(ExprType.String, a, v =>
            {
                var m = Parse.Rx(Values.Text(v[1]!)).Match(Values.Text(v[0]!));
                var g = v.Length > 2 ? (int)Convert.ToInt64(v[2]) : (m.Groups.Count > 1 ? 1 : 0);
                return m.Success && g < m.Groups.Count && m.Groups[g].Success ? m.Groups[g].Value : null;
            }); }, "REGEX_EXTRACT(text, pattern [, group]) — first match (group 1 if the pattern has one), NULL if none"),
        ["REGEX_REPLACE"] = (3, 3, (a, p) => Make(ExprType.String, a, v => Parse.Rx(Values.Text(v[1]!)).Replace(Values.Text(v[0]!), Values.Text(v[2]!))), "REGEX_REPLACE(text, pattern, with) — $1 refers to a group"),
        ["SPLIT_PART"] = (3, 3, (a, p) => { Int(a[2], p); return Make(ExprType.String, a, v =>
            {
                var d = Values.Text(v[1]!); var n = (int)Convert.ToInt64(v[2]);
                var parts = d.Length == 0 ? [Values.Text(v[0]!)] : Values.Text(v[0]!).Split(d);
                var i = n > 0 ? n - 1 : parts.Length + n;   // negative counts from the end
                return n != 0 && i >= 0 && i < parts.Length ? parts[i].Trim() : null;
            }); }, "SPLIT_PART(text, delimiter, n) — n-th part (1-based; -1 = last), trimmed"),
        ["JSON_VALUE"] = (2, 2, (a, p) => Make(ExprType.String, a, v => Parse.Json(Values.Text(v[0]!), Values.Text(v[1]!))), "JSON_VALUE(json, 'path') — e.g. 'customer.address.city' or '$.items[0].sku'; NULL if missing"),
        ["CONTAINS"] = (2, 2, (a, p) => Make(ExprType.Bool, a, v => Values.Text(v[0]!).Contains(Values.Text(v[1]!), StringComparison.OrdinalIgnoreCase)), "CONTAINS(text, part) — case-insensitive"),
        ["STARTSWITH"] = (2, 2, (a, p) => Make(ExprType.Bool, a, v => Values.Text(v[0]!).StartsWith(Values.Text(v[1]!), StringComparison.OrdinalIgnoreCase)), "STARTSWITH(text, prefix)"),
        ["ENDSWITH"] = (2, 2, (a, p) => Make(ExprType.Bool, a, v => Values.Text(v[0]!).EndsWith(Values.Text(v[1]!), StringComparison.OrdinalIgnoreCase)), "ENDSWITH(text, suffix)"),
        ["INDEXOF"] = (2, 2, (a, p) => Make(ExprType.Int, a, v => (long)Values.Text(v[0]!).IndexOf(Values.Text(v[1]!), StringComparison.OrdinalIgnoreCase) + 1), "INDEXOF(text, part) — 1-based, 0 if absent"),
        ["CONCAT"] = (1, 20, (a, p) => new Node { Kind = "fn", Op = "CONCAT", Type = ExprType.String, Children = a, Fn = (r, c) => string.Concat(a.Select(x => x.Eval(r, c) is { } v ? Values.Text(v) : "")) }, "CONCAT(a, b, …) — NULLs count as empty"),
        ["COALESCE"] = (2, 20, (a, p) => { var t = Node.Common(a.Select(x => x.Type), p, "COALESCE"); return new Node { Kind = "fn", Op = "COALESCE", Type = t, Children = a, Fn = (r, c) => { foreach (var x in a) if (x.Eval(r, c) is { } v) return Values.Coerce(v, t); return null; } }; }, "COALESCE(a, b, …)"),
        ["NULLIF"] = (2, 2, (a, p) => new Node { Kind = "fn", Op = "NULLIF", Type = a[0].Type, Children = a, Fn = (r, c) => { var x = a[0].Eval(r, c); var y = a[1].Eval(r, c); return x is not null && y is not null && Values.Compare(x, y) == 0 ? null : x; } }, "NULLIF(a, b)"),
        ["IIF"] = (3, 3, (a, p) => Node.Case([(a[0], a[1])], a[2], p), "IIF(condition, then, else)"),
        ["DISTANCE_KM"] = (4, 4, (a, p) => { Numeric(a, p); return Make(ExprType.Double, a, v =>
            {
                var c = v.Select(x => Convert.ToDouble(x, CultureInfo.InvariantCulture)).ToArray();
                return Domain.Geo.Valid(c[0], c[1]) && Domain.Geo.Valid(c[2], c[3]) ? Math.Round(Domain.Geo.DistanceKm(c[0], c[1], c[2], c[3]), 4) : null;
            }); }, "DISTANCE_KM(lat1, lon1, lat2, lon2) — straight-line distance in km; NULL for invalid coordinates"),
        ["WITHIN_KM"] = (5, 5, (a, p) => { Numeric(a, p); return Make(ExprType.Bool, a, v =>
            {
                var c = v.Select(x => Convert.ToDouble(x, CultureInfo.InvariantCulture)).ToArray();
                return Domain.Geo.Valid(c[0], c[1]) && Domain.Geo.Valid(c[2], c[3]) ? Domain.Geo.DistanceKm(c[0], c[1], c[2], c[3]) <= c[4] : null;
            }); }, "WITHIN_KM(lat, lon, centre_lat, centre_lon, km) — true inside the radius"),
        ["GEOHASH"] = (2, 3, (a, p) => { Numeric(a.Take(2).ToList(), p); if (a.Count == 3) Int(a[2], p); return Make(ExprType.String, a, v =>
            {
                double la = Convert.ToDouble(v[0], CultureInfo.InvariantCulture), lo = Convert.ToDouble(v[1], CultureInfo.InvariantCulture);
                return Domain.Geo.Valid(la, lo) ? Domain.Geo.Geohash(la, lo, v.Length > 2 ? (int)Convert.ToInt64(v[2]) : 7) : null;
            }); }, "GEOHASH(lat, lon [, precision]) — grid cell code (7 ≈ 150 m); group by it to map density"),
        ["ABS"] = (1, 1, (a, p) => Num1(a, p, a[0].Type, v => v switch { long l => Math.Abs(l), decimal d => Math.Abs(d), double x => Math.Abs(x), _ => v }), "ABS(n)"),
        ["ROUND"] = (1, 2, (a, p) =>
        {
            Numeric(a.Take(1).ToList(), p);
            if (a.Count == 2) Int(a[1], p);
            var t = a[0].Type == ExprType.Null ? ExprType.Decimal : a[0].Type;
            return new Node
            {
                Kind = "fn", Type = t, Children = a,
                Fn = (r, c) =>
                {
                    var x = a[0].Eval(r, c);
                    if (x is null) return null;
                    var d = a.Count == 2 ? (int)Math.Clamp(Convert.ToInt64(a[1].Eval(r, c) ?? 0L), 0, 15) : 0;
                    return x switch { decimal m => Math.Round(m, d, MidpointRounding.AwayFromZero), double y => Math.Round(y, d, MidpointRounding.AwayFromZero), _ => x };
                }
            };
        }, "ROUND(n [, digits]) — half away from zero"),
        ["FLOOR"] = (1, 1, (a, p) => Num1(a, p, a[0].Type, v => v switch { decimal d => Math.Floor(d), double x => Math.Floor(x), _ => v }), "FLOOR(n)"),
        ["CEILING"] = (1, 1, (a, p) => Num1(a, p, a[0].Type, v => v switch { decimal d => Math.Ceiling(d), double x => Math.Ceiling(x), _ => v }), "CEILING(n)"),
        ["POWER"] = (2, 2, (a, p) => { Numeric(a, p); return Make(ExprType.Double, a, v => Math.Pow(Convert.ToDouble(v[0]), Convert.ToDouble(v[1]))); }, "POWER(x, y)"),
        ["SQRT"] = (1, 1, (a, p) => { Numeric(a, p); return Make(ExprType.Double, a, v => Convert.ToDouble(v[0]) < 0 ? null : Math.Sqrt(Convert.ToDouble(v[0]))); }, "SQRT(x)"),
        ["YEAR"] = (1, 1, (a, p) => Date1(a, p, d => (long)d.Year), "YEAR(date)"),
        ["MONTH"] = (1, 1, (a, p) => Date1(a, p, d => (long)d.Month), "MONTH(date)"),
        ["DAY"] = (1, 1, (a, p) => Date1(a, p, d => (long)d.Day), "DAY(date)"),
        ["QUARTER"] = (1, 1, (a, p) => Date1(a, p, d => (long)((d.Month - 1) / 3 + 1)), "QUARTER(date)"),
        ["WEEKDAY"] = (1, 1, (a, p) => Date1(a, p, d => (long)((int)d.DayOfWeek == 0 ? 7 : (int)d.DayOfWeek)), "WEEKDAY(date) — 1 Monday … 7 Sunday"),
        ["HOUR"] = (1, 1, (a, p) => Date1(a, p, d => (long)d.Hour), "HOUR(date)"),
        ["DATE"] = (1, 1, (a, p) => a[0].Type == ExprType.String
            ? Make(ExprType.Date, a, v => Values.TryDate(Values.Text(v[0]!), out var d) ? d.Date : null)
            : DateOut(a, p, d => d.Date), "DATE(date or 'yyyy-MM-dd') — drops the time"),
        ["DATE_TRUNC"] = (2, 2, (a, p) => { Lit(a[0], p, "day", "week", "week_sunday", "week_saturday", "month", "quarter", "year"); var unit = ((string)a[0].Value!).ToLowerInvariant(); return Make(ExprType.Date, a, v => Trunc(unit, (DateTime)v[1]!)); }, "DATE_TRUNC('day'|'week'|'week_sunday'|'week_saturday'|'month'|'quarter'|'year', date) — 'week' starts on Monday"),
        ["PARAM"] = (1, 1, (a, p) =>
        {
            Lit(a[0], p);
            var key = (string)a[0].Value!;
            return new Node { Kind = "fn", Op = "PARAM", Type = ExprType.String, Fn = (_, c) => c.Params.TryGetValue(key, out var v) ? v : null };
        }, "PARAM('name') — a run parameter as text (NULL when the run has none)"),
        ["DATEADD"] = (3, 3, (a, p) => { Lit(a[0], p, "day", "week", "month", "quarter", "year", "hour", "minute"); Int(a[1], p); var unit = ((string)a[0].Value!).ToLowerInvariant(); return Make(ExprType.Date, a, v => Add(unit, Convert.ToInt32(v[1]), (DateTime)v[2]!)); }, "DATEADD('day'|'week'|'month'|'year'|'hour'|'minute', n, date)"),
        ["DATEDIFF"] = (3, 3, (a, p) => { Lit(a[0], p, "day", "week", "month", "year", "hour", "minute"); var unit = ((string)a[0].Value!).ToLowerInvariant(); return Make(ExprType.Int, a, v => Diff(unit, (DateTime)v[1]!, (DateTime)v[2]!)); }, "DATEDIFF('day'|…, start, end) — whole units, end minus start"),
        ["TODAY"] = (0, 0, (a, p) => new Node { Kind = "fn", Op = "TODAY", Type = ExprType.Date, Fn = (_, c) => c.Now.Date }, "TODAY() — fixed at run start (UTC)"),
        ["NOW"] = (0, 0, (a, p) => new Node { Kind = "fn", Op = "NOW", Type = ExprType.Date, Fn = (_, c) => c.Now }, "NOW() — fixed at run start (UTC)"),
        ["TO_TEXT"] = (1, 2, (a, p) => { if (a.Count == 2) Lit(a[1], p); return Make(ExprType.String, a, v => a.Count == 2 && v[0] is IFormattable f ? f.ToString((string)v[1]!, CultureInfo.InvariantCulture) : Values.Text(v[0]!)); }, "TO_TEXT(x [, '.NET format'])"),
        ["TO_INT"] = (1, 1, (a, p) => Conv(a, ExprType.Int, new Domain.ColumnType(Domain.CanonicalType.Int64)), "TO_INT(x) — NULL when not a whole number"),
        ["TO_DECIMAL"] = (1, 1, (a, p) => Conv(a, ExprType.Decimal, new Domain.ColumnType(Domain.CanonicalType.Decimal, null, 28, 8)), "TO_DECIMAL(x)"),
        ["TO_DOUBLE"] = (1, 1, (a, p) => Conv(a, ExprType.Double, new Domain.ColumnType(Domain.CanonicalType.Double)), "TO_DOUBLE(x)"),
        ["TO_BOOL"] = (1, 1, (a, p) => Conv(a, ExprType.Bool, new Domain.ColumnType(Domain.CanonicalType.Boolean)), "TO_BOOL(x) — true/false, yes/no, 1/0"),
        ["TO_DATE"] = (1, 2, (a, p) =>
        {
            if (a.Count == 2) Lit(a[1], p);
            var fmt = a.Count == 2 ? (string)a[1].Value! : null;
            return Make(ExprType.Date, a, v => v[0] is DateTime d ? d : ValueConverter.TryDate(Values.Text(v[0]!), fmt, out var x) ? x : null);
        }, "TO_DATE(text [, 'dd/MM/yyyy']) — NULL when it does not parse"),
    };

    public static IReadOnlyList<string> Names => Table.Select(kv => kv.Value.Help).OrderBy(x => x).ToList();

    public static Node Build(string name, List<Node> args, int pos)
    {
        if (!Table.TryGetValue(name, out var f)) throw new ExpressionException($"Unknown function {name}. Available: {string.Join(", ", Table.Keys.Order())}.", pos);
        if (args.Count < f.Min || args.Count > f.Max)
            throw new ExpressionException($"{name} takes {(f.Min == f.Max ? f.Min.ToString() : $"{f.Min} to {f.Max}")} argument(s): {f.Help}.", pos);
        var n = f.Build(args, pos);
        return new Node { Kind = "fn", Op = name, Type = n.Type, Children = args, Value = n.Value, Fn = n.Fn };
    }

    // Most functions return NULL when any argument is NULL (SQL semantics).
    private static Node Make(ExprType t, List<Node> a, Func<object?[], object?> fn) => new()
    {
        Kind = "fn", Type = t, Children = a,
        Fn = (r, c) =>
        {
            var v = new object?[a.Count];
            for (var i = 0; i < a.Count; i++) { v[i] = a[i].Eval(r, c); if (v[i] is null) return null; }
            try { return fn(v); }
            catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ArgumentException) { return null; }
        }
    };

    private static Node Str1(List<Node> a, int p, Func<string, string> f) => Make(ExprType.String, a, v => f(Values.Text(v[0]!)));
    private static Node Num1(List<Node> a, int p, ExprType t, Func<object, object?> f) { Numeric(a.Take(1).ToList(), p); return Make(t == ExprType.Null ? ExprType.Decimal : t, a, v => f(v[0]!)); }
    private static Node Date1(List<Node> a, int p, Func<DateTime, object> f) { DateArg(a[0], p); return Make(ExprType.Int, a, v => f((DateTime)v[0]!)); }
    private static Node DateOut(List<Node> a, int p, Func<DateTime, object> f) { DateArg(a[0], p); return Make(ExprType.Date, a, v => f((DateTime)v[0]!)); }

    private static Node Conv(List<Node> a, ExprType t, Domain.ColumnType target) =>
        Make(t, a, v => ValueConverter.TryConvert(v[0] is DateTime or bool or long or decimal or double ? v[0] : Values.Text(v[0]!), target, null, true, out var r, out _)
            ? Expression.Normalize(r) : null);

    private static void Numeric(List<Node> a, int p)
    {
        foreach (var n in a) if (!Node.IsNumeric(n.Type)) throw new ExpressionException($"Expected a number, got {n.Type}.", p);
    }

    private static void Int(Node n, int p)
    {
        if (n.Type is not (ExprType.Int or ExprType.Null)) throw new ExpressionException($"Expected a whole number, got {n.Type}.", p);
    }

    private static void DateArg(Node n, int p)
    {
        if (n.Type is not (ExprType.Date or ExprType.Null)) throw new ExpressionException($"Expected a date, got {n.Type}. Use TO_DATE(text, 'format') first.", p);
    }

    private static void Lit(Node n, int p, params string[] allowed)
    {
        if (n.Kind != "lit" || n.Value is not string s) throw new ExpressionException("This argument must be a text literal in quotes.", p);
        if (allowed.Length > 0 && !allowed.Contains(s.ToLowerInvariant())) throw new ExpressionException($"'{s}' must be one of: {string.Join(", ", allowed)}.", p);
    }

    private static DateTime Trunc(string unit, DateTime d) => unit switch
    {
        "day" => d.Date,
        "week" => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7)),
        "week_sunday" => d.Date.AddDays(-(int)d.DayOfWeek),
        "week_saturday" => d.Date.AddDays(-(((int)d.DayOfWeek + 1) % 7)),
        "month" => new DateTime(d.Year, d.Month, 1),
        "quarter" => new DateTime(d.Year, (d.Month - 1) / 3 * 3 + 1, 1),
        _ => new DateTime(d.Year, 1, 1)
    };

    private static DateTime Add(string unit, int n, DateTime d) => unit switch
    {
        "day" => d.AddDays(n), "week" => d.AddDays(7 * n), "month" => d.AddMonths(n), "quarter" => d.AddMonths(3 * n), "year" => d.AddYears(n), "hour" => d.AddHours(n), _ => d.AddMinutes(n)
    };

    private static long Diff(string unit, DateTime a, DateTime b) => unit switch
    {
        "day" => (long)(b.Date - a.Date).TotalDays,
        "week" => (long)(b.Date - a.Date).TotalDays / 7,
        "month" => (b.Year - a.Year) * 12 + b.Month - a.Month,
        "year" => b.Year - a.Year,
        "hour" => (long)(b - a).TotalHours,
        _ => (long)(b - a).TotalMinutes
    };
}


/// <summary>Helpers for the parse functions: cached regexes with a time limit, and a small JSON path reader.</summary>
internal static class Parse
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Text.RegularExpressions.Regex> Cache = new();

    /// <summary>Compiled once per pattern; a pattern that runs longer than 1 second on a value fails the row instead of hanging the run.</summary>
    public static System.Text.RegularExpressions.Regex Rx(string pattern)
    {
        if (Cache.Count > 500) Cache.Clear();
        return Cache.GetOrAdd(pattern, pt => new System.Text.RegularExpressions.Regex(pt, System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
    }

    /// <summary>Reads a value at a dotted path ("a.b[0].c", optional leading "$."). Objects and arrays come back as JSON text.</summary>
    public static string? Json(string json, string path)
    {
        System.Text.Json.JsonDocument doc;
        try { doc = System.Text.Json.JsonDocument.Parse(json); } catch (System.Text.Json.JsonException) { return null; }
        using (doc)
        {
            var e = doc.RootElement;
            var p = path.Trim();
            if (p.StartsWith('$')) p = p[1..];
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(p, @"\.?([^.\[\]]+)|\[(\d+)\]"))
            {
                if (m.Groups[2].Success)
                {
                    var i = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    if (e.ValueKind != System.Text.Json.JsonValueKind.Array || i >= e.GetArrayLength()) return null;
                    e = e[i];
                }
                else
                {
                    var name = m.Groups[1].Value;
                    if (e.ValueKind == System.Text.Json.JsonValueKind.Array && int.TryParse(name, out var k) && k < e.GetArrayLength()) { e = e[k]; continue; }
                    if (e.ValueKind != System.Text.Json.JsonValueKind.Object || !e.TryGetProperty(name, out var next)) return null;
                    e = next;
                }
            }
            return e.ValueKind switch
            {
                System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined => null,
                System.Text.Json.JsonValueKind.String => e.GetString(),
                System.Text.Json.JsonValueKind.True => "true",
                System.Text.Json.JsonValueKind.False => "false",
                _ => e.GetRawText(),
            };
        }
    }
}
