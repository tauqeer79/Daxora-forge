using System.Globalization;
using System.Text;
using DataEngineering.Domain;

namespace DataEngineering.Transformations.Expressions;

/// <summary>
/// The pipeline expression language. Small, deterministic and side-effect free: column references,
/// literals, arithmetic, comparison, AND/OR/NOT, IS NULL, IN, CASE and a fixed function library.
/// It is parsed and type-checked at compile time and evaluated in-process by the agent; it never
/// becomes SQL except through the restricted pushdown translator.
/// </summary>
public enum ExprType { Null, Bool, Int, Decimal, Double, String, Date }

public sealed record ExprColumn(string Name, ColumnType Type);

public sealed class ExpressionException(string message, int position) : Exception(message)
{
    public int Position { get; } = position;
}

/// <summary>A compiled expression: its result type, the columns it reads, and an evaluator over a row.</summary>
public sealed class CompiledExpression
{
    internal CompiledExpression(Node root, IReadOnlyList<string> columns, string text)
    {
        Root = root;
        Columns = columns;
        Text = text;
    }

    internal Node Root { get; }
    public string Text { get; }
    public ExprType Type => Root.Type;
    public IReadOnlyList<string> Columns { get; }
    public object? Evaluate(object?[] row, EvalContext ctx) => Root.Eval(row, ctx);

    public ColumnType ResultColumnType => Type switch
    {
        ExprType.Bool => new(CanonicalType.Boolean),
        ExprType.Int => new(CanonicalType.Int64),
        ExprType.Decimal => new(CanonicalType.Decimal, null, 28, 8),
        ExprType.Double => new(CanonicalType.Double),
        ExprType.Date => new(CanonicalType.DateTime),
        _ => ColumnType.Text()
    };

    /// <summary>True when the value counts as "true" in a filter or rule; NULL is not true.</summary>
    public static bool IsTrue(object? v) => v is true;
}

/// <summary>Values fixed for the whole run so TODAY() and NOW() are deterministic within a run.</summary>
public sealed class EvalContext
{
    public DateTime Now { get; init; } = DateTime.UtcNow;
    /// <summary>Run parameters (PARAM('name')): set by the control plane per run, e.g. the open period of a rolling aggregate.</summary>
    public IReadOnlyDictionary<string, string> Params { get; init; } = new Dictionary<string, string>();
    /// <summary>Official holiday dates (yyyy-MM-dd → name, "" = not a holiday) that override the calculated Gulf calendar.</summary>
    public IReadOnlyDictionary<string, string> Holidays { get; init; } = new Dictionary<string, string>();
}

public static class Expression
{
    public static CompiledExpression Compile(string text, IReadOnlyList<ExprColumn> schema)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ExpressionException("The expression is empty.", 0);
        if (text.Length > 4000) throw new ExpressionException("The expression is longer than 4,000 characters.", 0);
        var parser = new Parser(Lexer.Tokenize(text), schema);
        var node = parser.ParseExpression();
        parser.ExpectEnd();
        return new CompiledExpression(node, parser.ColumnsUsed.ToList(), text);
    }

    public static ExprType FromColumnType(ColumnType t) => t.Type switch
    {
        CanonicalType.Boolean => ExprType.Bool,
        CanonicalType.Int32 or CanonicalType.Int64 => ExprType.Int,
        CanonicalType.Decimal => ExprType.Decimal,
        CanonicalType.Double => ExprType.Double,
        CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset => ExprType.Date,
        _ => ExprType.String
    };

    /// <summary>Normalises a row value to the expression runtime: long, decimal, double, string, bool or DateTime.</summary>
    internal static object? Normalize(object? v) => v switch
    {
        null or DBNull => null,
        int i => (long)i,
        short s => (long)s,
        byte b => (long)b,
        float f => (double)f,
        DateTimeOffset o => o.UtcDateTime,
        Guid g => g.ToString("D"),
        byte[] bytes => Convert.ToBase64String(bytes),
        _ => v
    };

    public static readonly IReadOnlyList<string> FunctionNames = Functions.Names;
}

// ------------------------------------------------------------------ lexer

internal enum Tok { Ident, Number, String, Op, LParen, RParen, Comma, End }

internal sealed record Token(Tok Kind, string Text, int Pos);

internal static class Lexer
{
    public static List<Token> Tokenize(string s)
    {
        var list = new List<Token>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            var start = i;
            if (char.IsLetter(c) || c == '_')
            {
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                list.Add(new(Tok.Ident, s[start..i], start));
            }
            else if (c == '[')
            {
                var end = s.IndexOf(']', i + 1);
                if (end < 0) throw new ExpressionException("Missing ] after a column name.", i);
                list.Add(new(Tok.Ident, "\u0001" + s[(i + 1)..end], start));
                i = end + 1;
            }
            else if (c == '"')
            {
                var end = s.IndexOf('"', i + 1);
                if (end < 0) throw new ExpressionException("Missing closing \" after a column name.", i);
                list.Add(new(Tok.Ident, "\u0001" + s[(i + 1)..end], start));
                i = end + 1;
            }
            else if (char.IsDigit(c) || (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1])))
            {
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                list.Add(new(Tok.Number, s[start..i], start));
            }
            else if (c == '\'')
            {
                var sb = new StringBuilder();
                i++;
                while (true)
                {
                    if (i >= s.Length) throw new ExpressionException("Missing closing quote in a text value.", start);
                    if (s[i] == '\'')
                    {
                        if (i + 1 < s.Length && s[i + 1] == '\'') { sb.Append('\''); i += 2; continue; }
                        i++;
                        break;
                    }
                    sb.Append(s[i++]);
                }
                list.Add(new(Tok.String, sb.ToString(), start));
            }
            else if (c == '(') { list.Add(new(Tok.LParen, "(", i++)); }
            else if (c == ')') { list.Add(new(Tok.RParen, ")", i++)); }
            else if (c == ',') { list.Add(new(Tok.Comma, ",", i++)); }
            else
            {
                var two = i + 1 < s.Length ? s.Substring(i, 2) : "";
                if (two is "<=" or ">=" or "<>" or "!=" or "||" or "==") { list.Add(new(Tok.Op, two, i)); i += 2; }
                else if ("+-*/%=<>".Contains(c)) { list.Add(new(Tok.Op, c.ToString(), i++)); }
                else throw new ExpressionException($"Unexpected character '{c}'.", i);
            }
        }
        list.Add(new(Tok.End, "", s.Length));
        return list;
    }
}

// ------------------------------------------------------------------ parser (recursive descent with type checking)

internal sealed class Parser(List<Token> tokens, IReadOnlyList<ExprColumn> schema)
{
    private int _i;
    public HashSet<string> ColumnsUsed { get; } = new(StringComparer.OrdinalIgnoreCase);
    private Token Peek => tokens[_i];
    private Token Next() => tokens[_i++];
    private bool IsKeyword(string k) => Peek.Kind == Tok.Ident && !Peek.Text.StartsWith('\u0001') && Peek.Text.Equals(k, StringComparison.OrdinalIgnoreCase);

    public void ExpectEnd()
    {
        if (Peek.Kind != Tok.End) throw new ExpressionException($"Unexpected '{Peek.Text}'.", Peek.Pos);
    }

    private void Expect(Tok kind, string what)
    {
        if (Peek.Kind != kind) throw new ExpressionException($"Expected {what} but found '{(Peek.Kind == Tok.End ? "end" : Peek.Text)}'.", Peek.Pos);
        _i++;
    }

    private void ExpectKeyword(string k)
    {
        if (!IsKeyword(k)) throw new ExpressionException($"Expected {k}.", Peek.Pos);
        _i++;
    }

    public Node ParseExpression() => ParseOr();

    private Node ParseOr()
    {
        var left = ParseAnd();
        while (IsKeyword("OR")) { var p = Next().Pos; left = Node.Logical("OR", left, ParseAnd(), p); }
        return left;
    }

    private Node ParseAnd()
    {
        var left = ParseNot();
        while (IsKeyword("AND")) { var p = Next().Pos; left = Node.Logical("AND", left, ParseNot(), p); }
        return left;
    }

    private Node ParseNot()
    {
        if (IsKeyword("NOT")) { var p = Next().Pos; return Node.Not(ParseNot(), p); }
        return ParseComparison();
    }

    private Node ParseComparison()
    {
        var left = ParseAdditive();
        if (IsKeyword("IS"))
        {
            var p = Next().Pos;
            var negate = false;
            if (IsKeyword("NOT")) { Next(); negate = true; }
            ExpectKeyword("NULL");
            return Node.IsNull(left, negate, p);
        }
        var notIn = false;
        if (IsKeyword("NOT") && tokens[_i + 1].Kind == Tok.Ident && tokens[_i + 1].Text.Equals("IN", StringComparison.OrdinalIgnoreCase)) { Next(); notIn = true; }
        if (IsKeyword("IN"))
        {
            var p = Next().Pos;
            Expect(Tok.LParen, "(");
            var items = new List<Node> { ParseAdditive() };
            while (Peek.Kind == Tok.Comma) { Next(); items.Add(ParseAdditive()); }
            Expect(Tok.RParen, ")");
            return Node.In(left, items, notIn, p);
        }
        if (Peek.Kind == Tok.Op && Peek.Text is "=" or "==" or "<>" or "!=" or "<" or "<=" or ">" or ">=")
        {
            var op = Next();
            return Node.Compare(op.Text == "==" ? "=" : op.Text == "!=" ? "<>" : op.Text, left, ParseAdditive(), op.Pos);
        }
        return left;
    }

    private Node ParseAdditive()
    {
        var left = ParseMultiplicative();
        while (Peek.Kind == Tok.Op && Peek.Text is "+" or "-" or "||")
        {
            var op = Next();
            left = op.Text == "||" ? Node.Concat(left, ParseMultiplicative(), op.Pos) : Node.Arith(op.Text, left, ParseMultiplicative(), op.Pos);
        }
        return left;
    }

    private Node ParseMultiplicative()
    {
        var left = ParseUnary();
        while (Peek.Kind == Tok.Op && Peek.Text is "*" or "/" or "%")
        {
            var op = Next();
            left = Node.Arith(op.Text, left, ParseUnary(), op.Pos);
        }
        return left;
    }

    private Node ParseUnary()
    {
        if (Peek.Kind == Tok.Op && Peek.Text == "-")
        {
            var p = Next().Pos;
            return Node.Arith("-", Node.Literal(0L, ExprType.Int), ParseUnary(), p);
        }
        return ParsePrimary();
    }

    private Node ParsePrimary()
    {
        var t = Peek;
        switch (t.Kind)
        {
            case Tok.Number:
                Next();
                if (t.Text.Contains('.'))
                {
                    if (!decimal.TryParse(t.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d))
                        throw new ExpressionException($"'{t.Text}' is not a number.", t.Pos);
                    return Node.Literal(d, ExprType.Decimal);
                }
                if (!long.TryParse(t.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var l))
                    throw new ExpressionException($"'{t.Text}' is too large.", t.Pos);
                return Node.Literal(l, ExprType.Int);
            case Tok.String:
                Next();
                return Node.Literal(t.Text, ExprType.String);
            case Tok.LParen:
                Next();
                var inner = ParseExpression();
                Expect(Tok.RParen, ")");
                return inner;
            case Tok.Ident:
                var quoted = t.Text.StartsWith('\u0001');
                var name = quoted ? t.Text[1..] : t.Text;
                if (!quoted)
                {
                    if (name.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) { Next(); return Node.Literal(true, ExprType.Bool); }
                    if (name.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) { Next(); return Node.Literal(false, ExprType.Bool); }
                    if (name.Equals("NULL", StringComparison.OrdinalIgnoreCase)) { Next(); return Node.Literal(null, ExprType.Null); }
                    if (name.Equals("CASE", StringComparison.OrdinalIgnoreCase)) return ParseCase();
                    if (tokens[_i + 1].Kind == Tok.LParen) return ParseCall();
                }
                Next();
                var idx = -1;
                for (var k = 0; k < schema.Count; k++)
                    if (string.Equals(schema[k].Name, name, StringComparison.OrdinalIgnoreCase)) { idx = k; break; }
                if (idx < 0)
                {
                    static string Norm(string s) => s.Replace("_", "").Replace(" ", "").ToLowerInvariant();
                    static int Lev(string a, string b)
                    {
                        var d = new int[a.Length + 1, b.Length + 1];
                        for (var x = 0; x <= a.Length; x++) d[x, 0] = x;
                        for (var y = 0; y <= b.Length; y++) d[0, y] = y;
                        for (var x = 1; x <= a.Length; x++)
                            for (var y = 1; y <= b.Length; y++)
                                d[x, y] = Math.Min(Math.Min(d[x - 1, y] + 1, d[x, y - 1] + 1), d[x - 1, y - 1] + (a[x - 1] == b[y - 1] ? 0 : 1));
                        return d[a.Length, b.Length];
                    }
                    var hint = schema.Select(c => (c.Name, D: Lev(Norm(c.Name), Norm(name))))
                        .Where(x => x.D <= Math.Min(2, Math.Max(0, Norm(name).Length / 3)) || x.D == 0)
                        .OrderBy(x => x.D).Select(x => x.Name).FirstOrDefault();
                    throw new ExpressionException($"Unknown column '{name}'.{(hint is null ? "" : $" Did you mean {hint}?")} Use [brackets] for names with spaces.", t.Pos);
                }
                ColumnsUsed.Add(schema[idx].Name);
                return Node.Column(idx, Expression.FromColumnType(schema[idx].Type));
            default:
                throw new ExpressionException($"Unexpected '{(t.Kind == Tok.End ? "end of expression" : t.Text)}'.", t.Pos);
        }
    }

    private Node ParseCase()
    {
        var p = Next().Pos;
        var whens = new List<(Node Cond, Node Value)>();
        while (IsKeyword("WHEN"))
        {
            Next();
            var cond = ParseExpression();
            ExpectKeyword("THEN");
            whens.Add((cond, ParseExpression()));
        }
        if (whens.Count == 0) throw new ExpressionException("CASE needs at least one WHEN.", p);
        Node? otherwise = null;
        if (IsKeyword("ELSE")) { Next(); otherwise = ParseExpression(); }
        ExpectKeyword("END");
        return Node.Case(whens, otherwise, p);
    }

    private Node ParseCall()
    {
        var name = Next();
        Expect(Tok.LParen, "(");
        var args = new List<Node>();
        if (Peek.Kind != Tok.RParen)
        {
            args.Add(ParseExpression());
            while (Peek.Kind == Tok.Comma) { Next(); args.Add(ParseExpression()); }
        }
        Expect(Tok.RParen, ")");
        return Functions.Build(name.Text.ToUpperInvariant(), args, name.Pos);
    }
}
