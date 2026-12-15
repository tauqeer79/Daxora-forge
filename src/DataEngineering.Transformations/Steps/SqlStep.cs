using System.Text;
using System.Text.RegularExpressions;
using DataEngineering.Domain;

namespace DataEngineering.Transformations.Steps;

public sealed class SqlStepException(string message) : Exception(message);

/// <summary>
/// The SQL step: an engineer writes one <c>SELECT … FROM input</c> over the rows arriving at the step, and it is translated
/// into the ordinary steps (filter, derive, aggregate, window, sort, select, rename, deduplicate, keep first N). Nothing is
/// sent to a database and no SQL is executed: the query is parsed, checked against the columns and run by the same engine
/// as every other step, so previews, lineage, impact analysis, quality rules and the agent work unchanged.
///
/// Supported: SELECT [DISTINCT] [TOP n] items FROM input [alias] [WHERE …] [GROUP BY …] [HAVING …] [ORDER BY …] [LIMIT n].
/// Items: *, columns, expressions with AS, aggregates (SUM, AVG, MIN, MAX, COUNT, COUNT(DISTINCT …), also inside expressions),
/// window functions (ROW_NUMBER, RANK, DENSE_RANK, LAG, LEAD, SUM/COUNT/AVG/MIN/MAX … OVER (PARTITION BY … ORDER BY …)).
/// SQL spellings translated: LIKE (prefix/suffix/contains patterns), BETWEEN, CAST(x AS type), ISNULL/IFNULL/NVL, LENGTH,
/// SUBSTR, GETDATE(), CURRENT_DATE. Not supported (with a clear message): joins (use a Lookup step), sub-queries, UNION,
/// CTEs and anything that is not a SELECT.
/// </summary>
public static class SqlStep
{
    public const int MaxLength = 20_000;
    private const string P = "__q";

    private static readonly string[] Forbidden = ["JOIN", "UNION", "INTERSECT", "EXCEPT", "INTO", "INSERT", "UPDATE", "DELETE", "DROP", "ALTER", "CREATE",
        "EXEC", "EXECUTE", "MERGE", "TRUNCATE", "GRANT", "REVOKE", "DECLARE", "OFFSET", "PIVOT", "UNPIVOT", "APPLY"];
    private static readonly string[] Aggregates = ["SUM", "AVG", "MIN", "MAX", "COUNT"];
    private static readonly HashSet<string> NotAlias = new(StringComparer.OrdinalIgnoreCase) { "END", "NULL", "ASC", "DESC", "AND", "OR", "NOT", "ELSE", "THEN", "WHEN", "TRUE", "FALSE", "IS", "IN" };

    /// <summary>Translates the query into steps for rows with the given columns. Throws <see cref="SqlStepException"/> with a readable message.</summary>
    public static List<StepDefinition> Expand(string sql, IReadOnlyList<string> columns)
    {
        if (string.IsNullOrWhiteSpace(sql)) throw new SqlStepException("Write a SELECT … FROM input query.");
        if (sql.Length > MaxLength) throw new SqlStepException($"The query is longer than {MaxLength:N0} characters.");
        var q = StripComments(sql).Trim();
        while (q.EndsWith(';')) q = q[..^1].TrimEnd();
        var words = Words(q);
        if (words.Count == 0) throw new SqlStepException("Write a SELECT … FROM input query.");
        if (words[0].Word.Equals("WITH", StringComparison.OrdinalIgnoreCase)) throw new SqlStepException("WITH (common table expressions) is not supported: add one SQL step per stage instead.");
        foreach (var w in words)
        {
            if (Forbidden.Contains(w.Word, StringComparer.OrdinalIgnoreCase))
                throw new SqlStepException(w.Word.Equals("JOIN", StringComparison.OrdinalIgnoreCase)
                    ? "JOIN is not supported in a SQL step: add a Lookup step to bring columns from another table, then use SQL on the result."
                    : $"{w.Word.ToUpperInvariant()} is not supported in a SQL step (only one SELECT over the step's input).");
            if (w.Word.Equals("SELECT", StringComparison.OrdinalIgnoreCase) && w.Depth > 0)
                throw new SqlStepException("Sub-queries are not supported: chain two SQL steps instead.");
        }
        if (!words[0].Word.Equals("SELECT", StringComparison.OrdinalIgnoreCase)) throw new SqlStepException("The query must start with SELECT.");
        if (words.Any(w => w.Word == ";")) throw new SqlStepException("Write one SELECT statement (no semicolons).");

        // ---- clauses (top level only)
        int Find(string kw, string? next = null)
        {
            for (var i = 0; i < words.Count; i++)
                if (words[i].Depth == 0 && words[i].Word.Equals(kw, StringComparison.OrdinalIgnoreCase)
                    && (next is null || (i + 1 < words.Count && words[i + 1].Word.Equals(next, StringComparison.OrdinalIgnoreCase))))
                    return i;
            return -1;
        }
        var marks = new List<(string Name, int Start, int BodyStart)>();
        void Mark(string name, string kw, string? next = null)
        {
            var i = Find(kw, next);
            if (i < 0) return;
            var body = next is null ? words[i].Pos + words[i].Word.Length : words[i + 1].Pos + words[i + 1].Word.Length;
            marks.Add((name, words[i].Pos, body));
        }
        Mark("select", "SELECT"); Mark("from", "FROM"); Mark("where", "WHERE"); Mark("group", "GROUP", "BY"); Mark("having", "HAVING"); Mark("order", "ORDER", "BY"); Mark("limit", "LIMIT");
        var expected = new[] { "select", "from", "where", "group", "having", "order", "limit" };
        var ordered = marks.OrderBy(m => m.Start).ToList();
        if (!ordered.Select(m => Array.IndexOf(expected, m.Name)).SequenceEqual(ordered.Select(m => Array.IndexOf(expected, m.Name)).Order()))
            throw new SqlStepException("Clauses are out of order: use SELECT … FROM … WHERE … GROUP BY … HAVING … ORDER BY … LIMIT ….");
        string? Part(string name)
        {
            var i = ordered.FindIndex(m => m.Name == name);
            if (i < 0) return null;
            var end = i + 1 < ordered.Count ? ordered[i + 1].Start : q.Length;
            return q[ordered[i].BodyStart..end].Trim();
        }
        var from = Part("from") ?? throw new SqlStepException("Add FROM input (the rows arriving at this step).");
        var fm = Regex.Match(from, @"^(input|previous|this)(?:\s+(?:AS\s+)?([A-Za-z_][A-Za-z0-9_]*))?$", RegexOptions.IgnoreCase);
        if (!fm.Success) throw new SqlStepException($"FROM must name 'input' (the rows arriving at this step), not '{from}'. To combine another table, add a Lookup or Union step before this one.");
        var aliases = new List<string> { fm.Groups[1].Value };
        if (fm.Groups[2].Success) aliases.Add(fm.Groups[2].Value);

        string Clean(string? text) => text is null ? "" : Rewrite(StripQualifiers(text, aliases));

        var selectText = Clean(Part("select"));
        var distinct = false;
        int? limit = null;
        var dm = Regex.Match(selectText, @"^DISTINCT\b\s*", RegexOptions.IgnoreCase);
        if (dm.Success) { distinct = true; selectText = selectText[dm.Length..]; }
        var tm = Regex.Match(selectText, @"^TOP\s*\(?\s*(\d+)\s*\)?\s+", RegexOptions.IgnoreCase);
        if (tm.Success) { limit = int.Parse(tm.Groups[1].Value); selectText = selectText[tm.Length..]; }
        if (Part("limit") is { } lim)
        {
            var lm = Regex.Match(lim, @"^(\d+)$");
            if (!lm.Success) throw new SqlStepException("LIMIT takes a whole number (OFFSET is not supported).");
            limit = int.Parse(lm.Groups[1].Value);
        }
        if (limit is <= 0) throw new SqlStepException("LIMIT must be at least 1.");
        if (selectText.Length == 0) throw new SqlStepException("List the columns to return after SELECT (or *).");

        var where = Clean(Part("where"));
        var groupText = Clean(Part("group"));
        var having = Clean(Part("having"));
        var orderText = Clean(Part("order"));
        if (having.Length > 0 && groupText.Length == 0 && !HasAggregate(selectText) && !HasAggregate(having)) throw new SqlStepException("HAVING needs GROUP BY or an aggregate.");

        var steps = new List<StepDefinition>();
        var used = new HashSet<string>(columns, StringComparer.OrdinalIgnoreCase);
        var n = 0;
        string Temp(string kind) { string name; do name = $"{P}{kind}{++n}"; while (!used.Add(name)); return name; }
        string Ref(string name) => "[" + name + "]";

        if (where.Length > 0)
        {
            if (HasAggregate(where)) throw new SqlStepException("Aggregates are not allowed in WHERE: use HAVING.");
            steps.Add(new StepDefinition { Kind = StepKind.Filter, Name = "SQL: where", Expression = where });
        }

        // ---- select items
        var items = new List<Item>();
        foreach (var raw in SplitTop(selectText))
        {
            var t = raw.Trim();
            if (t == "*") { items.AddRange(columns.Select(c => new Item(c, c, IsColumn: true))); continue; }
            var (expr, alias) = SplitAlias(t);
            var col = PlainColumn(expr);
            if (col is not null && alias is null) { items.Add(new Item(t, col, IsColumn: true)); continue; }
            items.Add(new Item(expr, alias ?? (col ?? throw new SqlStepException($"Give '{Short(expr)}' a name with AS."))));
        }
        var dupName = items.GroupBy(i => i.Output, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dupName is not null) throw new SqlStepException($"Two result columns are named '{dupName.Key}': rename one with AS.");

        var grouped = groupText.Length > 0 || items.Any(i => !i.IsColumn && HasAggregate(i.Expr)) || HasAggregate(having);
        var final = new List<(string Current, string Output)>();
        var sortKeys = new List<SortKey>();

        if (grouped)
        {
            if (items.Any(i => !i.IsColumn && HasWindow(i.Expr))) throw new SqlStepException("Window functions cannot be combined with GROUP BY in one SQL step: add a second SQL step for them.");
            // GROUP BY: columns, select-list positions or expressions (derived first).
            var groupCols = new List<string>();
            var groupExpr = new Dictionary<string, string>(StringComparer.Ordinal);
            var derivedGroups = new List<(string Text, string Temp)>();
            foreach (var g0 in SplitTop(groupText).Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                var g = g0;
                if (int.TryParse(g, out var pos))
                {
                    if (pos < 1 || pos > items.Count) throw new SqlStepException($"GROUP BY {pos}: there are only {items.Count} result columns.");
                    g = items[pos - 1].Expr;
                }
                else if (PlainColumn(g) is { } maybeAlias && !columns.Contains(maybeAlias, StringComparer.OrdinalIgnoreCase)
                         && items.FirstOrDefault(i => !i.IsColumn && i.Output.Equals(maybeAlias, StringComparison.OrdinalIgnoreCase)) is { } byAlias)
                    g = byAlias.Expr;   // GROUP BY a result name (as several databases allow)
                if (groupExpr.ContainsKey(Key(g))) continue;
                if (PlainColumn(g) is { } c) { groupCols.Add(c); groupExpr[Key(g)] = c; continue; }
                if (HasAggregate(g)) throw new SqlStepException("GROUP BY cannot contain an aggregate.");
                var tmp = Temp("g");
                steps.Add(new StepDefinition { Kind = StepKind.Derive, Name = "SQL: group key", Expression = g, OutputColumn = tmp });
                groupCols.Add(tmp); groupExpr[Key(g)] = tmp; derivedGroups.Add((g.Trim(), tmp));
            }

            var aggs = new List<AggregateSpec>();
            var aggByKey = new Dictionary<string, string>(StringComparer.Ordinal);
            string ReplaceAggregates(string text) => ReplaceAggregateCalls(text, (fn, isDistinct, inner) =>
            {
                var key = $"{fn}|{isDistinct}|{Key(inner)}";
                if (aggByKey.TryGetValue(key, out var existing)) return Ref(existing);
                if (isDistinct && fn != "COUNT") throw new SqlStepException($"{fn}(DISTINCT …) is not supported; COUNT(DISTINCT …) is.");
                var f = fn switch
                {
                    "SUM" => AggregateFunction.Sum, "AVG" => AggregateFunction.Avg, "MIN" => AggregateFunction.Min, "MAX" => AggregateFunction.Max,
                    _ => isDistinct ? AggregateFunction.CountDistinct : AggregateFunction.Count,
                };
                string? column = null;
                if (inner.Trim() == "*") { if (fn != "COUNT" || isDistinct) throw new SqlStepException($"{fn}(*) is not valid; use a column."); }
                else if (PlainColumn(inner) is { } pc) column = pc;
                else
                {
                    if (HasAggregate(inner)) throw new SqlStepException("Aggregates cannot be nested.");
                    column = Temp("e");
                    steps.Add(new StepDefinition { Kind = StepKind.Derive, Name = "SQL: aggregate input", Expression = inner, OutputColumn = column });
                }
                var output = Temp("a");
                aggs.Add(new AggregateSpec(output, f, column));
                aggByKey[key] = output;
                return Ref(output);
            });
            // A group key used inside a result expression is referenced by its (possibly derived) name after grouping.
            string AfterGroup(string text) => derivedGroups.OrderByDescending(d => d.Text.Length)
                .Aggregate(ReplaceAggregates(text), (acc, d) => acc.Replace(d.Text, Ref(d.Temp), StringComparison.OrdinalIgnoreCase));

            // Each result column in terms of group keys and aggregate outputs.
            var post = new List<(Item Item, string Expr)>();
            foreach (var i in items)
            {
                if (groupExpr.TryGetValue(Key(i.Expr), out var gk)) { post.Add((i, Ref(gk))); continue; }
                if (i.IsColumn || PlainColumn(i.Expr) is not null) throw new SqlStepException($"'{i.Output}' must be in GROUP BY or inside an aggregate such as SUM or COUNT.");
                post.Add((i, AfterGroup(i.Expr)));
            }
            var havingExpr = having.Length > 0 ? AfterGroup(having) : "";
            // ORDER BY: a result position or name, a group key, or an expression over them and aggregates.
            var orderPlan = new List<(bool Desc, string? Output, string? Column, string? Expr)>();
            foreach (var k in SplitTop(orderText).Select(x => x.Trim()).Where(x => x.Length > 0).Select(ParseOrderItem))
            {
                if (int.TryParse(k.Expr, out var pos))
                {
                    if (pos < 1 || pos > items.Count) throw new SqlStepException($"ORDER BY {pos}: there are only {items.Count} result columns.");
                    orderPlan.Add((k.Desc, items[pos - 1].Output, null, null));
                }
                else if (PlainColumn(k.Expr) is { } on && items.FirstOrDefault(i => i.Output.Equals(on, StringComparison.OrdinalIgnoreCase)) is { } byName)
                    orderPlan.Add((k.Desc, byName.Output, null, null));
                else if (items.FirstOrDefault(i => Key(i.Expr) == Key(k.Expr)) is { } sameExpr)
                    orderPlan.Add((k.Desc, sameExpr.Output, null, null));
                else if (groupExpr.TryGetValue(Key(k.Expr), out var g))
                    orderPlan.Add((k.Desc, null, g, null));
                else
                    orderPlan.Add((k.Desc, null, null, AfterGroup(k.Expr)));
            }
            if (aggs.Count == 0 && groupCols.Count == 0) throw new SqlStepException("Nothing to group.");
            steps.Add(new StepDefinition { Kind = StepKind.Aggregate, Name = "SQL: group by", Columns = groupCols, Aggregates = aggs });

            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (i, e) in post)
            {
                var plain = PlainColumn(e);
                if (plain is not null && taken.Add(plain)) { final.Add((plain, i.Output)); continue; }
                var tmp = Temp("s");
                steps.Add(new StepDefinition { Kind = StepKind.Derive, Name = $"SQL: {i.Output}", Expression = e, OutputColumn = tmp });
                final.Add((tmp, i.Output));
            }
            if (havingExpr.Length > 0) steps.Add(new StepDefinition { Kind = StepKind.Filter, Name = "SQL: having", Expression = havingExpr });
            foreach (var (desc, output, column, expr) in orderPlan)
            {
                string key;
                if (output is not null) key = final.First(f => f.Output.Equals(output, StringComparison.OrdinalIgnoreCase)).Current;
                else if (column is not null) key = column;
                else if (PlainColumn(expr!) is { } pc) key = pc;
                else
                {
                    key = Temp("o");
                    steps.Add(new StepDefinition { Kind = StepKind.Derive, Name = "SQL: order key", Expression = expr, OutputColumn = key });
                }
                sortKeys.Add(new SortKey(key, desc));
            }
        }
        else
        {
            if (having.Length > 0) throw new SqlStepException("HAVING needs GROUP BY.");
            foreach (var i in items)
            {
                if (i.IsColumn) { final.Add((i.Output, i.Output)); continue; }
                if (TryWindow(i.Expr) is { } w)
                {
                    var tmp = Temp("w");
                    steps.Add(new StepDefinition
                    {
                        Kind = StepKind.Window, Name = $"SQL: {i.Output}", Columns = w.Partition, SortKeys = w.Order,
                        Windows = [new WindowSpec(tmp, w.Function, w.Column, w.Size)],
                    });
                    final.Add((tmp, i.Output));
                    continue;
                }
                if (HasWindow(i.Expr)) throw new SqlStepException($"Use a window function on its own in '{Short(i.Expr)}' (for example ROW_NUMBER() OVER (…) AS rn), then calculate with it in a second SQL step.");
                var col = PlainColumn(i.Expr);
                if (col is not null && columns.Contains(col, StringComparer.OrdinalIgnoreCase) && !items.Any(o => o != i && PlainColumn(o.Expr) is { } oc && oc.Equals(col, StringComparison.OrdinalIgnoreCase)))
                { final.Add((col, i.Output)); continue; }
                var t = Temp("s");
                steps.Add(new StepDefinition { Kind = StepKind.Derive, Name = $"SQL: {i.Output}", Expression = i.Expr, OutputColumn = t });
                final.Add((t, i.Output));
            }
            foreach (var k in SplitTop(orderText).Select(x => x.Trim()).Where(x => x.Length > 0).Select(ParseOrderItem))
            {
                string? key = null;
                if (int.TryParse(k.Expr, out var pos))
                {
                    if (pos < 1 || pos > final.Count) throw new SqlStepException($"ORDER BY {pos}: there are only {final.Count} result columns.");
                    key = final[pos - 1].Current;
                }
                else if (PlainColumn(k.Expr) is { } pc)
                    key = final.FirstOrDefault(f => f.Output.Equals(pc, StringComparison.OrdinalIgnoreCase)).Current ?? pc;
                else if (final.FirstOrDefault(f => items.Any(i => i.Output == f.Output && Norm(i.Expr) == Norm(k.Expr))) is { Current: { } c } && c is not null) key = c;
                else
                {
                    if (HasWindow(k.Expr) || HasAggregate(k.Expr)) throw new SqlStepException("ORDER BY an aggregate or window function needs it in the result (with AS), then ORDER BY its name.");
                    key = Temp("o");
                    steps.Add(new StepDefinition { Kind = StepKind.Derive, Name = "SQL: order key", Expression = k.Expr, OutputColumn = key });
                }
                sortKeys.Add(new SortKey(key, k.Desc));
            }
        }

        if (sortKeys.Count > 0) steps.Add(new StepDefinition { Kind = StepKind.Sort, Name = "SQL: order by", SortKeys = sortKeys });
        // Renames that collide with another result's current name (e.g. swapping two names) go through a copy first.
        for (var k = 0; k < final.Count; k++)
        {
            var (cur, output) = final[k];
            if (cur.Equals(output, StringComparison.OrdinalIgnoreCase) || cur.StartsWith(P, StringComparison.Ordinal)) continue;
            if (!final.Where((f, j) => j != k).Any(f => f.Current.Equals(output, StringComparison.OrdinalIgnoreCase) || f.Output.Equals(cur, StringComparison.OrdinalIgnoreCase))) continue;
            var copy = Temp("c");
            steps.Add(new StepDefinition { Kind = StepKind.Derive, Name = $"SQL: {output}", Expression = Ref(cur), OutputColumn = copy });
            final[k] = (copy, output);
        }
        steps.Add(new StepDefinition { Kind = StepKind.Select, Name = "SQL: result columns", Columns = final.Select(f => f.Current).ToList() });
        var renames = final.Where(f => !f.Current.Equals(f.Output, StringComparison.Ordinal)).Select(f => new RenamePair(f.Current, f.Output)).ToList();
        if (renames.Count > 0) steps.Add(new StepDefinition { Kind = StepKind.Rename, Name = "SQL: names", Renames = renames });
        if (distinct) steps.Add(new StepDefinition { Kind = StepKind.Deduplicate, Name = "SQL: distinct" });
        if (limit is { } l) steps.Add(new StepDefinition { Kind = StepKind.Limit, Name = "SQL: limit", Limit = l });
        return steps;
    }

    private sealed record Item(string Expr, string Output, bool IsColumn = false);
    private sealed record Window(WindowFunction Function, string? Column, int? Size, List<string> Partition, List<SortKey> Order);

    // ---------------------------------------------------------------- order by

    private static (string Expr, bool Desc) ParseOrderItem(string t)
    {
        var m = Regex.Match(t, @"^(.*?)\s+(ASC|DESC)(\s+NULLS\s+(FIRST|LAST))?$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return m.Success ? (m.Groups[1].Value.Trim(), m.Groups[2].Value.Equals("DESC", StringComparison.OrdinalIgnoreCase)) : (t, false);
    }

    // ---------------------------------------------------------------- windows

    private static bool HasWindow(string text) => Words(text).Any(w => w.Word.Equals("OVER", StringComparison.OrdinalIgnoreCase));

    private static Window? TryWindow(string expr)
    {
        var m = Regex.Match(expr.Trim(), @"^([A-Za-z_]+)\s*\((.*?)\)\s*OVER\s*\((.*)\)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!m.Success) return null;
        var fn = m.Groups[1].Value.ToUpperInvariant();
        var args = SplitTop(m.Groups[2].Value).Select(a => a.Trim()).Where(a => a.Length > 0).ToList();
        var over = m.Groups[3].Value.Trim();
        var om = Regex.Match(over, @"^(?:PARTITION\s+BY\s+(.*?))?\s*(?:ORDER\s+BY\s+(.*?))?\s*(?:ROWS\s+BETWEEN\s+(\d+)\s+PRECEDING\s+AND\s+CURRENT\s+ROW)?$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!om.Success) throw new SqlStepException($"Could not read OVER ({over}). Use OVER (PARTITION BY … ORDER BY …).");
        var partition = om.Groups[1].Success ? SplitTop(om.Groups[1].Value).Select(x => PlainColumn(x) ?? throw new SqlStepException("PARTITION BY takes column names.")).ToList() : [];
        var order = om.Groups[2].Success ? SplitTop(om.Groups[2].Value).Select(x => ParseOrderItem(x.Trim())).Select(k => new SortKey(PlainColumn(k.Expr) ?? throw new SqlStepException("ORDER BY inside OVER takes column names."), k.Desc)).ToList() : [];
        int? frame = om.Groups[3].Success ? int.Parse(om.Groups[3].Value) + 1 : null;
        string? Arg(int i) => i < args.Count ? (args[i] == "*" ? null : PlainColumn(args[i]) ?? throw new SqlStepException($"{fn}() takes a column name.")) : null;
        int? Offset() => args.Count > 1 && int.TryParse(args[1], out var o) && o > 0 ? o : null;
        var hasOrder = order.Count > 0;
        WindowFunction f = fn switch
        {
            "ROW_NUMBER" => WindowFunction.RowNumber,
            "RANK" => WindowFunction.Rank,
            "DENSE_RANK" => WindowFunction.DenseRank,
            "LAG" => WindowFunction.Previous,
            "LEAD" => WindowFunction.Next,
            "SUM" => hasOrder ? WindowFunction.RunningSum : WindowFunction.GroupSum,
            "COUNT" => hasOrder ? WindowFunction.RunningCount : WindowFunction.GroupCount,
            "AVG" when frame is not null => WindowFunction.MovingAverage,
            "AVG" when !hasOrder => WindowFunction.GroupAvg,
            "MIN" when !hasOrder => WindowFunction.GroupMin,
            "MAX" when !hasOrder => WindowFunction.GroupMax,
            _ => throw new SqlStepException($"{fn}(…) OVER (…) is not supported. Use ROW_NUMBER, RANK, DENSE_RANK, LAG, LEAD, SUM, COUNT, AVG (or AVG with ROWS BETWEEN n PRECEDING AND CURRENT ROW), MIN or MAX."),
        };
        if (f is WindowFunction.RowNumber or WindowFunction.Rank or WindowFunction.DenseRank or WindowFunction.Previous or WindowFunction.Next or WindowFunction.RunningSum or WindowFunction.RunningCount or WindowFunction.MovingAverage && !hasOrder)
            throw new SqlStepException($"{fn}() OVER needs ORDER BY inside OVER (…).");
        var column = f is WindowFunction.RowNumber or WindowFunction.Rank or WindowFunction.DenseRank or WindowFunction.RunningCount or WindowFunction.GroupCount ? null : Arg(0);
        if (column is null && f is not (WindowFunction.RowNumber or WindowFunction.Rank or WindowFunction.DenseRank or WindowFunction.RunningCount or WindowFunction.GroupCount))
            throw new SqlStepException($"{fn}() OVER needs a column.");
        var size = f switch { WindowFunction.Previous or WindowFunction.Next => Offset(), WindowFunction.MovingAverage => frame, _ => null };
        return new Window(f, column, size, partition, order);
    }

    // ---------------------------------------------------------------- aggregates

    /// <summary>True when the text calls SUM, AVG, MIN, MAX or COUNT outside a window (OVER) and outside literals.</summary>
    private static bool HasAggregate(string text)
    {
        var found = false;
        ReplaceAggregateCalls(text, (_, _, _) => { found = true; return "0"; });
        return found;
    }

    /// <summary>Replaces aggregate calls (not window functions) outside text literals.</summary>
    private static string ReplaceAggregateCalls(string text, Func<string, bool, string, string> replace, bool skipWindows = true)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c is '\'' or '"' or '[') { var end = SkipQuoted(text, i); sb.Append(text, i, end - i); i = end; continue; }
            if ((char.IsLetter(c) || c == '_') && (i == 0 || !(char.IsLetterOrDigit(text[i - 1]) || text[i - 1] == '_')))
            {
                var j = i;
                while (j < text.Length && (char.IsLetterOrDigit(text[j]) || text[j] == '_')) j++;
                var word = text[i..j].ToUpperInvariant();
                var k = j;
                while (k < text.Length && char.IsWhiteSpace(text[k])) k++;
                if (Aggregates.Contains(word) && k < text.Length && text[k] == '(')
                {
                    var close = MatchParen(text, k);
                    var after = close + 1;
                    while (after < text.Length && char.IsWhiteSpace(text[after])) after++;
                    var isWindow = after + 4 <= text.Length && text.Substring(after, 4).Equals("OVER", StringComparison.OrdinalIgnoreCase);
                    if (!(isWindow && skipWindows))
                    {
                        var inner = text[(k + 1)..close].Trim();
                        var dm = Regex.Match(inner, @"^DISTINCT\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                        sb.Append(replace(word, dm.Success, dm.Success ? dm.Groups[1].Value.Trim() : inner));
                        i = close + 1;
                        continue;
                    }
                }
                sb.Append(text, i, j - i);
                i = j;
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    // ---------------------------------------------------------------- SQL spellings → expression language

    private static string Rewrite(string text)
    {
        // CAST(x AS type) → TO_*(x)
        text = RewriteCalls(text, "CAST", inner =>
        {
            var m = Regex.Match(inner, @"^(.*)\s+AS\s+([A-Za-z]+)(\s*\(.*\))?$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) throw new SqlStepException($"Could not read CAST({inner}). Use CAST(value AS INT | DECIMAL | FLOAT | VARCHAR | DATE | BIT).");
            var fn = m.Groups[2].Value.ToUpperInvariant() switch
            {
                "INT" or "INTEGER" or "BIGINT" or "SMALLINT" or "TINYINT" => "TO_INT",
                "DECIMAL" or "NUMERIC" or "MONEY" => "TO_DECIMAL",
                "FLOAT" or "REAL" or "DOUBLE" => "TO_DOUBLE",
                "VARCHAR" or "NVARCHAR" or "CHAR" or "NCHAR" or "TEXT" or "STRING" => "TO_TEXT",
                "DATE" or "DATETIME" or "DATETIME2" or "TIMESTAMP" => "TO_DATE",
                "BIT" or "BOOLEAN" or "BOOL" => "TO_BOOL",
                var other => throw new SqlStepException($"CAST to {other} is not supported."),
            };
            return $"{fn}({m.Groups[1].Value.Trim()})";
        });
        text = OutsideLiterals(text, s =>
        {
            s = Regex.Replace(s, @"\b(ISNULL|IFNULL|NVL)\s*\(", "COALESCE(", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bLENGTH\s*\(", "LEN(", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bSUBSTR\s*\(", "SUBSTRING(", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b(GETDATE|SYSDATETIME|GETUTCDATE)\s*\(\s*\)", "NOW()", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bCURRENT_TIMESTAMP\b", "NOW()", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bCURRENT_DATE\b", "TODAY()", RegexOptions.IgnoreCase);
            return s;
        });
        const string operand = @"([A-Za-z_][A-Za-z0-9_]*\s*\((?:[^()]|\([^()]*\))*\)|\[[^\]]+\]|""[^""]+""|[A-Za-z_][A-Za-z0-9_]*|'(?:[^']|'')*'|-?\d+(?:\.\d+)?)";
        text = Regex.Replace(text, operand + @"\s+(NOT\s+)?BETWEEN\s+" + operand + @"\s+AND\s+" + operand, m =>
        {
            var e = $"({m.Groups[1].Value} >= {m.Groups[3].Value} AND {m.Groups[1].Value} <= {m.Groups[4].Value})";
            return m.Groups[2].Success ? $"NOT {e}" : e;
        }, RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"(\[[^\]]+\]|""[^""]+""|[A-Za-z_][A-Za-z0-9_]*)\s+(NOT\s+)?LIKE\s+'((?:[^']|'')*)'", m =>
        {
            var col = m.Groups[1].Value;
            var pat = m.Groups[3].Value;
            var core = pat.Trim('%');
            if (core.Contains('%') || core.Contains('_') && !core.Contains("\\_"))
                throw new SqlStepException($"LIKE '{pat}' is not supported: use 'text%', '%text', '%text%' or an exact value (or CONTAINS / STARTSWITH / ENDSWITH).");
            var lit = "'" + core + "'";
            var e = pat.StartsWith('%') && pat.EndsWith('%') && pat.Length > 1 ? $"CONTAINS({col}, {lit})"
                : pat.EndsWith('%') ? $"STARTSWITH({col}, {lit})"
                : pat.StartsWith('%') ? $"ENDSWITH({col}, {lit})"
                : $"{col} = {lit}";
            return m.Groups[2].Success ? $"NOT ({e})" : e;
        }, RegexOptions.IgnoreCase);
        if (Words(text).Any(w => w.Word.Equals("LIKE", StringComparison.OrdinalIgnoreCase)))
            throw new SqlStepException("LIKE needs a column on the left and a text pattern on the right.");
        return text;
    }

    private static string RewriteCalls(string text, string name, Func<string, string> map)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c is '\'' or '"' or '[') { var end = SkipQuoted(text, i); sb.Append(text, i, end - i); i = end; continue; }
            if (i + name.Length <= text.Length && text.Substring(i, name.Length).Equals(name, StringComparison.OrdinalIgnoreCase)
                && (i == 0 || !(char.IsLetterOrDigit(text[i - 1]) || text[i - 1] == '_')))
            {
                var k = i + name.Length;
                while (k < text.Length && char.IsWhiteSpace(text[k])) k++;
                if (k < text.Length && text[k] == '(')
                {
                    var close = MatchParen(text, k);
                    sb.Append(map(RewriteCalls(text[(k + 1)..close], name, map)));
                    i = close + 1;
                    continue;
                }
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static string OutsideLiterals(string text, Func<string, string> map)
    {
        var sb = new StringBuilder();
        var seg = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c is '\'' or '"' or '[')
            {
                sb.Append(map(seg.ToString())); seg.Clear();
                var end = SkipQuoted(text, i);
                sb.Append(text, i, end - i);
                i = end;
                continue;
            }
            seg.Append(c);
            i++;
        }
        sb.Append(map(seg.ToString()));
        return sb.ToString();
    }

    /// <summary>Removes "input." and "alias." qualifiers before column names (outside literals).</summary>
    private static string StripQualifiers(string text, IReadOnlyList<string> aliases) =>
        OutsideLiterals(text, s => aliases.Aggregate(s, (acc, a) => Regex.Replace(acc, $@"\b{Regex.Escape(a)}\s*\.\s*", "", RegexOptions.IgnoreCase)));

    // ---------------------------------------------------------------- lexical helpers

    private sealed record WordAt(string Word, int Pos, int Depth);

    /// <summary>Words outside literals and quoted names, with their parenthesis depth. ";" is reported as a word.</summary>
    private static List<WordAt> Words(string s)
    {
        var list = new List<WordAt>();
        var depth = 0;
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c is '\'' or '"' or '[') { i = SkipQuoted(s, i); continue; }
            if (c == '(') { depth++; i++; continue; }
            if (c == ')') { depth--; i++; continue; }
            if (c == ';') { list.Add(new(";", i, depth)); i++; continue; }
            if (char.IsLetter(c) || c == '_')
            {
                var j = i;
                while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
                list.Add(new(s[i..j], i, depth));
                i = j;
                continue;
            }
            i++;
        }
        if (depth != 0) throw new SqlStepException("Parentheses do not match.");
        return list;
    }

    private static int SkipQuoted(string s, int i)
    {
        var close = s[i] == '[' ? ']' : s[i];
        var j = i + 1;
        while (j < s.Length)
        {
            if (s[j] == close)
            {
                if (close == '\'' && j + 1 < s.Length && s[j + 1] == '\'') { j += 2; continue; }
                return j + 1;
            }
            j++;
        }
        throw new SqlStepException(close == '\'' ? "A text value is missing its closing quote." : $"A quoted name is missing its closing {close}.");
    }

    private static int MatchParen(string s, int open)
    {
        var depth = 0;
        for (var i = open; i < s.Length; i++)
        {
            var c = s[i];
            if (c is '\'' or '"' or '[') { i = SkipQuoted(s, i) - 1; continue; }
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return i;
        }
        throw new SqlStepException("Parentheses do not match.");
    }

    private static List<string> SplitTop(string s)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c is '\'' or '"' or '[') { i = SkipQuoted(s, i) - 1; continue; }
            if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == ',' && depth == 0) { parts.Add(s[start..i]); start = i + 1; }
        }
        parts.Add(s[start..]);
        return parts.Where(p => p.Trim().Length > 0).ToList();
    }

    private static (string Expr, string? Alias) SplitAlias(string t)
    {
        var m = Regex.Match(t, @"^(.*\S)\s+AS\s+(\[[^\]]+\]|""[^""]+""|'[^']+'|[A-Za-z_][A-Za-z0-9_]*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (m.Success) return (m.Groups[1].Value.Trim(), Unquote(m.Groups[2].Value.Trim('\'')));
        m = Regex.Match(t, @"^(.*[\w\)\]""'])\s+(\[[^\]]+\]|""[^""]+""|[A-Za-z_][A-Za-z0-9_]*)$", RegexOptions.Singleline);
        if (m.Success && !NotAlias.Contains(m.Groups[2].Value) && !Regex.IsMatch(m.Groups[1].Value, @"(\bCASE\b(?![\s\S]*\bEND\b)|[-+*/%=<>]\s*$)", RegexOptions.IgnoreCase))
            return (m.Groups[1].Value.Trim(), Unquote(m.Groups[2].Value));
        return (t, null);
    }

    private static string? PlainColumn(string t)
    {
        var m = Regex.Match(t.Trim(), @"^(\[[^\]]+\]|""[^""]+""|[A-Za-z_][A-Za-z0-9_]*)$");
        return m.Success && !NotAlias.Contains(m.Value) ? Unquote(m.Value) : null;
    }

    private static string Unquote(string t) => t.Length >= 2 && ((t[0] == '[' && t[^1] == ']') || (t[0] == '"' && t[^1] == '"')) ? t[1..^1] : t;

    private static string Norm(string t) => Regex.Replace(t, @"\s+", "").ToLowerInvariant();

    /// <summary>Comparison key for an expression: a column however it is quoted, otherwise the text without spaces.</summary>
    private static string Key(string t) => PlainColumn(t) is { } c ? "col:" + c.ToLowerInvariant() : Norm(t);

    private static string Short(string t) => t.Length > 40 ? t[..40] + "…" : t;

    private static string StripComments(string s)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c is '\'' or '"' or '[') { var end = SkipQuoted(s, i); sb.Append(s, i, end - i); i = end; continue; }
            if (c == '-' && i + 1 < s.Length && s[i + 1] == '-') { while (i < s.Length && s[i] != '\n') i++; sb.Append(' '); continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
            {
                var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) throw new SqlStepException("A /* comment is not closed.");
                i = end + 2; sb.Append(' '); continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }
}
