using System.Globalization;
using System.Text.RegularExpressions;
using DataEngineering.Domain;
using DataEngineering.Transformations;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.Pipelines;

/// <summary>One suggested change for a column (or a clicked value), as an ordinary pipeline step.</summary>
public sealed record PrepareAction(string Group, string Label, StepDefinition Step);

/// <summary>What the preview shows about one column: emptiness, distinct values, the most common ones and what the text looks like.</summary>
public sealed record ColumnProfileLite(string Name, ColumnType Type, int Rows, int Empty, int Distinct, IReadOnlyList<(string Value, int Count)> Top, string? LooksLike);

/// <summary>
/// Dataiku-style "Prepare": click a column (or a cell) in the preview grid and get suggestions read from its values:
/// trim / case / find-replace, fill or drop empty values, keep or remove a value, parse numbers and dates (format detected),
/// split on a delimiter, round, extract date parts, remove or rename the column, remove duplicate rows. Every suggestion is
/// a normal step, so it is versioned, explained and runs on the agent like any other.
/// </summary>
public static class Prepare
{
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd/MM/yyyy", "MM/dd/yyyy", "dd-MM-yyyy", "dd.MM.yyyy", "yyyyMMdd", "yyyy/MM/dd", "d/M/yyyy", "M/d/yyyy", "dd-MMM-yyyy", "dd MMM yyyy", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "dd/MM/yyyy HH:mm"];

    public static string Lit(string v) => "'" + v.Replace("'", "''") + "'";
    public static string Col(string c) => "[" + c + "]";
    private static string Text(object? v) => v switch { null => "", DateTime d => d.ToString(d.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => v.ToString() ?? "" };
    private static bool Numeric(ColumnType t) => t.Type is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double;
    private static bool Dateish(ColumnType t) => t.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset;

    public static string? DetectDateFormat(IEnumerable<string> values)
    {
        var vals = values.Where(v => v.Length > 0).Take(200).ToList();
        if (vals.Count == 0) return null;
        var formats = DateFormats.Where(f => vals.All(v => DateTime.TryParseExact(v.Trim(), f, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))).ToArray();
        if (formats.Length == 0) return null;
        foreach (var value in vals)
        {
            var dates = formats.Select(f => DateTime.ParseExact(value.Trim(), f, CultureInfo.InvariantCulture));
            if (dates.Distinct().Skip(1).Any()) return null;
        }
        return formats[0];
    }

    private static (ColumnType Type, string? Decoration)? NumberFormat(List<string> values)
    {
        // The expression engine uses invariant numbers. Only strip a single consistent unit or currency.
        var normalized = new List<object?>(values.Count);
        string? marker = null;
        var decorated = false;
        foreach (var value in values)
        {
            var match = Regex.Match(value.Trim(), @"^(?<prefix>[A-Za-z]{3}|\p{Sc})? *(?<n>[+-]?(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]+)?) *(?<suffix>[A-Za-z]{3}|\p{Sc})?$",
                RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
            if (!match.Success || match.Groups["prefix"].Success && match.Groups["suffix"].Success) return null;
            var unit = match.Groups["prefix"].Value + match.Groups["suffix"].Value;
            if (marker is not null && marker != unit) return null;
            marker = unit;
            var text = match.Groups["n"].Value;
            decorated |= unit.Length > 0 || text.Contains(',');
            normalized.Add(text.Replace(",", ""));
        }
        var type = TypeInference.FromSamples("", normalized).Type;
        if (!Numeric(type)) return null;
        if (type.Type == CanonicalType.Decimal && normalized.Cast<string>().Any(v =>
            v.Contains('.') && v.TrimEnd('0').Length - v.IndexOf('.') - 1 > type.Scale)) return null;
        if (type.Type is CanonicalType.Int32 or CanonicalType.Int64) type = new(CanonicalType.Decimal, null, 20, 0);
        return (type, decorated ? marker : null);
    }

    public static ColumnProfileLite Profile(FlowColumn c, IReadOnlyList<object?> values)
    {
        var texts = values.Select(Text).ToList();
        var empty = texts.Count(t => t.Length == 0);
        var top = texts.Where(t => t.Length > 0).GroupBy(t => t).OrderByDescending(g => g.Count()).Take(8).Select(g => (g.Key, g.Count())).ToList();
        string? looks = null;
        if (c.Type.Type == CanonicalType.String && texts.Count(t => t.Length > 0) > 0)
        {
            var nonEmpty = texts.Where(t => t.Length > 0).ToList();
            if (DetectDateFormat(nonEmpty) is { } f) looks = $"dates ({f})";
            else if (NumberFormat(nonEmpty) is not null) looks = "numbers";
            else if (nonEmpty.All(t => Regex.IsMatch(t, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))) looks = "email addresses";
        }
        return new(c.Name, c.Type, values.Count, empty, texts.Where(t => t.Length > 0).Distinct().Count(), top, looks);
    }

    public static List<PrepareAction> Suggest(FlowColumn c, IReadOnlyList<object?> values, object? clicked, IReadOnlyList<FlowColumn> all)
    {
        var a = new List<PrepareAction>();
        var name = c.Name;
        var texts = values.Select(Text).ToList();
        var nonEmpty = texts.Where(t => t.Length > 0).ToList();
        var empties = texts.Count - nonEmpty.Count;
        StepDefinition Filter(string label, string expr) => new() { Kind = StepKind.Filter, Name = label, Expression = expr };
        StepDefinition Derive(string label, string output, string expr, ColumnType? type = null) => new() { Kind = StepKind.Derive, Name = label, OutputColumn = output, Expression = expr, OutputType = type };

        // A clicked value: keep or remove it (and, for numbers and dates, keep a range).
        if (clicked is not null && Text(clicked) is { Length: > 0 } cv)
        {
            var lit = Numeric(c.Type) ? cv : Dateish(c.Type) ? $"TO_DATE({Lit(cv[..Math.Min(10, cv.Length)])}, 'yyyy-MM-dd')" : Lit(cv);
            a.Add(new("This value", $"Keep only rows where {name} = {cv}", Filter($"Keep {name} = {cv}", $"{Col(name)} = {lit}")));
            a.Add(new("This value", $"Remove rows where {name} = {cv}", Filter($"Remove {name} = {cv}", $"{Col(name)} <> {lit} OR {Col(name)} IS NULL")));
            if (Numeric(c.Type) || Dateish(c.Type))
            {
                a.Add(new("This value", $"Keep rows where {name} ≥ {cv}", Filter($"Keep {name} ≥ {cv}", $"{Col(name)} >= {lit}")));
                a.Add(new("This value", $"Keep rows where {name} ≤ {cv}", Filter($"Keep {name} ≤ {cv}", $"{Col(name)} <= {lit}")));
            }
        }

        // Empty values.
        if (empties > 0)
        {
            a.Add(new("Empty values", $"Remove rows where {name} is empty ({empties} in preview)", new() { Kind = StepKind.NullHandling, Name = $"Drop empty {name}", Columns = [name], NullAction = NullAction.DropRow }));
            if (Numeric(c.Type))
            {
                var nums = nonEmpty.Select(t => decimal.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : (decimal?)null).OfType<decimal>().OrderBy(x => x).ToList();
                a.Add(new("Empty values", $"Fill empty {name} with 0", new() { Kind = StepKind.NullHandling, Name = $"Fill {name} with 0", Columns = [name], NullValue = "0" }));
                if (nums.Count > 0)
                {
                    var lower = nums[(nums.Count - 1) / 2];
                    var upper = nums[nums.Count / 2];
                    // Decimal source values can exceed the exact integer range of a binary64 median.
                    var median = Math.Sign(lower) == Math.Sign(upper) ? lower + (upper - lower) / 2m : (lower + upper) / 2m;
                    if (c.Type.Type is not (CanonicalType.Int32 or CanonicalType.Int64) || median == decimal.Truncate(median))
                    a.Add(new("Empty values", $"Fill empty {name} with the median ({median:G29})", new() { Kind = StepKind.NullHandling, Name = $"Fill {name} with median", Columns = [name], NullValue = median.ToString(CultureInfo.InvariantCulture) }));
                }
            }
            else if (c.Type.Type == CanonicalType.String)
            {
                a.Add(new("Empty values", $"Fill empty {name} with 'Unknown'", new() { Kind = StepKind.NullHandling, Name = $"Fill {name}", Columns = [name], NullValue = "Unknown" }));
                if (nonEmpty.Count > 0)
                {
                    var mode = nonEmpty.GroupBy(t => t).MaxBy(g => g.Count())!.Key;
                    a.Add(new("Empty values", $"Fill empty {name} with the most common value ('{mode}')", new() { Kind = StepKind.NullHandling, Name = $"Fill {name} with mode", Columns = [name], NullValue = mode }));
                }
            }
        }

        if (c.Type.Type == CanonicalType.String && nonEmpty.Count > 0)
        {
            if (nonEmpty.Any(t => t != t.Trim() || t.Contains("  ")))
                a.Add(new("Clean", "Trim spaces", new() { Kind = StepKind.Clean, Name = $"Trim {name}", Columns = [name], Trim = true }));
            var letters = nonEmpty.Where(t => t.Any(char.IsLetter)).ToList();
            if (letters.Count > 0)
            {
                if (letters.Any(t => t != t.ToUpperInvariant())) a.Add(new("Clean", "UPPER CASE", new() { Kind = StepKind.Clean, Name = $"Upper {name}", Columns = [name], Trim = false, Case = TextCase.Upper }));
                if (letters.Any(t => t != t.ToLowerInvariant())) a.Add(new("Clean", "lower case", new() { Kind = StepKind.Clean, Name = $"Lower {name}", Columns = [name], Trim = false, Case = TextCase.Lower }));
                if (letters.Any(t => t != CultureInfo.InvariantCulture.TextInfo.ToTitleCase(t.ToLowerInvariant())) && letters.Count(t => t == t.ToUpperInvariant() || t == t.ToLowerInvariant()) > letters.Count / 3)
                    a.Add(new("Clean", "Same spelling for case variants (e.g. 'DUBAI' and 'dubai' → 'Dubai')", Derive($"Proper case {name}", name,
                        $"CONCAT(UPPER(LEFT({Col(name)}, 1)), LOWER(SUBSTRING({Col(name)}, 2, 1000)))")));
            }
            // Parse as a date (format detected) or a number.
            if (DetectDateFormat(nonEmpty) is { } fmt)
                a.Add(new("Type", $"Parse as date ({fmt})", new() { Kind = StepKind.Convert, Name = $"{name} as date", Converts = [new(name, fmt.Contains('H') ? new(CanonicalType.DateTime) : new(CanonicalType.Date), fmt)] }));
            else if (NumberFormat(nonEmpty) is { } number)
            {
                if (number.Decoration is null)
                    a.Add(new("Type", "Parse as number", new() { Kind = StepKind.Convert, Name = $"{name} as number", Converts = [new(name, number.Type)] }));
                else
                {
                    var cleaned = $"REPLACE(TRIM({Col(name)}), ',', '')";
                    if (number.Decoration.Length > 0) cleaned = $"TRIM(REPLACE({cleaned}, {Lit(number.Decoration)}, ''))";
                    a.Add(new("Type", "Parse as number (remove thousands separators and currency text)", Derive($"{name} as number", name,
                        $"TO_DECIMAL({cleaned})", number.Type)));
                }
            }
            // Split on a delimiter present in (almost) every value, the same number of times.
            foreach (var d in new[] { ";", "|", ",", " - ", "/", "-", " " })
            {
                var counts = nonEmpty.Select(t => t.Split(d).Length - 1).ToList();
                if (counts.Count(n => n > 0) < nonEmpty.Count * 0.9 || counts.Distinct().Count() > 2) continue;
                var parts = counts.Max() + 1;
                if (parts is < 2 or > 6) continue;
                a.Add(new("Split", $"Split on '{d}' into {parts} columns", new()
                {
                    Kind = StepKind.Split, Name = $"Split {name}", Columns = [name], Delimiter = d,
                    OutputColumns = Enumerable.Range(1, parts).Select(i => Unique($"{name}_{i}", all)).ToList(),
                }));
                break;
            }
            if (nonEmpty.All(t => Regex.IsMatch(t, @"^[^@\s]+@[^@\s]+$")))
                a.Add(new("Extract", "Extract the email domain", Derive($"{name} domain", Unique($"{name}_domain", all), $"LOWER(SUBSTRING({Col(name)}, INDEXOF({Col(name)}, '@') + 1, 255))", ColumnType.Text(255))));
        }

        if (Numeric(c.Type) && c.Type.Type is CanonicalType.Decimal or CanonicalType.Double)
            a.Add(new("Numbers", "Round to 2 decimals", Derive($"Round {name}", name, $"ROUND({Col(name)}, 2)")));
        if (Numeric(c.Type) && nonEmpty.Any(t => t.StartsWith('-')))
            a.Add(new("Numbers", "Remove rows with negative values", Filter($"No negative {name}", $"{Col(name)} >= 0 OR {Col(name)} IS NULL")));

        if (Dateish(c.Type))
        {
            a.Add(new("Dates", "Add year", Derive($"{name} year", Unique($"{name}_Year", all), $"YEAR({Col(name)})", new(CanonicalType.Int32))));
            a.Add(new("Dates", "Add month (first day)", Derive($"{name} month", Unique($"{name}_Month", all), $"DATE_TRUNC('month', {Col(name)})", new(CanonicalType.Date))));
            a.Add(new("Dates", "Add day of week", Derive($"{name} weekday", Unique($"{name}_Weekday", all), $"WEEKDAY({Col(name)})", new(CanonicalType.Int32))));
            a.Add(new("Dates", "Add age in days", Derive($"{name} age", Unique($"{name}_AgeDays", all), $"DATEDIFF('day', {Col(name)}, TODAY())", new(CanonicalType.Int64))));
        }

        a.Add(new("Column", $"Remove column {name}", new() { Kind = StepKind.Select, Name = $"Remove {name}", Columns = all.Where(x => x.Name != name).Select(x => x.Name).ToList() }));
        return a;
    }

    public static StepDefinition Rename(string from, string to) => new() { Kind = StepKind.Rename, Name = $"Rename {from}", Renames = [new(from, to)] };
    public static StepDefinition FindReplace(string col, string find, string with) => new() { Kind = StepKind.Clean, Name = $"Replace in {col}", Columns = [col], Trim = false, Find = find, ReplaceWith = with };
    public static StepDefinition Dedupe() => new() { Kind = StepKind.Deduplicate, Name = "Remove duplicate rows" };

    private static string Unique(string name, IReadOnlyList<FlowColumn> all)
    {
        var n = name; for (var i = 2; all.Any(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase)); i++) n = $"{name}{i}";
        return n;
    }
}
