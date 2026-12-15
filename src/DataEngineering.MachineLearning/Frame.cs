using System.Globalization;

namespace DataEngineering.Intelligence;

public enum IqKind { Numeric, Date, Category, Text, Boolean }

/// <summary>One column held column-wise. Numeric and boolean values live in Num (NaN = missing), dates in Dates, everything as text in Str.</summary>
public sealed class IqColumn
{
    public string Name { get; init; } = "";
    public IqKind Kind { get; set; }
    public double[] Num { get; set; } = [];
    public DateTime?[] Dates { get; set; } = [];
    public string?[] Str { get; init; } = [];
    /// <summary>Values that did not parse as the column's type (at most 2% of non-empty values); they count as missing.</summary>
    public int Unparsed { get; set; }
    public int Count => Str.Length;
    public bool IsMissing(int i) => Kind switch
    {
        IqKind.Numeric or IqKind.Boolean => double.IsNaN(Num[i]),
        IqKind.Date => Dates[i] is null,
        _ => string.IsNullOrEmpty(Str[i]),
    };
}

/// <summary>
/// An in-memory, column-wise table for Data IQ. Types are decided from the values: a column is numeric when every
/// non-empty value parses as a number (invariant culture), a date when every value parses as a date, boolean for
/// true/false/yes/no/0/1 with two distinct values, a category when it has few distinct values, otherwise text.
/// </summary>
public sealed class Frame
{
    public IReadOnlyList<IqColumn> Columns { get; }
    public int Rows { get; }
    public long SourceRows { get; init; }
    public bool Sampled { get; init; }

    private Frame(IReadOnlyList<IqColumn> columns, int rows) { Columns = columns; Rows = rows; }

    public IqColumn this[string name] => Columns.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
                                         ?? throw new ArgumentException($"Column '{name}' is not in the dataset.");

    /// <summary>Identifier-like names (id, customer_id, OrderId) are poor default measures.</summary>
    public static bool LooksLikeId(string name) => System.Text.RegularExpressions.Regex.IsMatch(name, @"(^id$|_id$|[a-z]Id$|^code$|_code$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public bool Has(string name) => Columns.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A short SHA-256 of the column names and every value as read (in row order): the same data gives the same
    /// fingerprint, so runs can show whether they trained on identical data. Sampled frames fingerprint the sample.
    /// </summary>
    public string Fingerprint()
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        void Add(string? s) { sha.AppendData(System.Text.Encoding.UTF8.GetBytes(s ?? "\u0000")); sha.AppendData([0x1F]); }
        foreach (var c in Columns) Add(c.Name);
        for (var r = 0; r < Rows; r++) foreach (var c in Columns) Add(c.Str[r]);
        return Convert.ToHexString(sha.GetHashAndReset())[..16].ToLowerInvariant();
    }

    private static readonly string[] DateFormats = ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss.fffffff", "dd/MM/yyyy", "MM/dd/yyyy", "yyyy/MM/dd", "dd-MM-yyyy", "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ"];

    /// <summary>
    /// Reads every row and keeps a reservoir sample of at most <paramref name="maxRows"/> (Algorithm R, fixed seed): every row
    /// has the same chance, and the same data gives the same sample, wherever it is read (web server or agent).
    /// </summary>
    public static async Task<Frame> SampleAsync(IReadOnlyList<string> names, IAsyncEnumerable<object?[]> source, int maxRows, CancellationToken ct = default)
    {
        var rng = new Random(12345);
        var rows = new List<object?[]>(Math.Min(maxRows, 10_000));
        long seen = 0;
        await foreach (var r in source.WithCancellation(ct))
        {
            seen++;
            if (rows.Count < maxRows) rows.Add(r);
            else { var j = (long)(rng.NextDouble() * seen); if (j < maxRows) rows[(int)j] = r; }
        }
        return FromRows(names, rows, seen, seen > rows.Count);
    }

    public static Frame FromRows(IReadOnlyList<string> names, IReadOnlyList<object?[]> rows, long sourceRows = -1, bool sampled = false)
    {
        var cols = new List<IqColumn>();
        for (var c = 0; c < names.Count; c++)
        {
            var raw = new object?[rows.Count];
            for (var r = 0; r < rows.Count; r++) raw[r] = c < rows[r].Length ? rows[r][c] : null;
            cols.Add(Build(names[c], raw));
        }
        return new Frame(cols, rows.Count) { SourceRows = sourceRows < 0 ? rows.Count : sourceRows, Sampled = sampled };
    }

    /// <summary>A new frame with extra columns appended (same rows).</summary>
    public Frame With(IEnumerable<IqColumn> extra) => new([.. Columns, .. extra], Rows) { SourceRows = SourceRows, Sampled = Sampled };

    /// <summary>Redact sensitive fields without duplicating unaffected columns or retaining numeric/date values.</summary>
    public Frame RedactColumns(IReadOnlySet<string> hidden, Func<string?,string?> mask) =>
        new(Columns.Select(c => hidden.Contains(c.Name) ? new IqColumn { Name=c.Name, Kind=IqKind.Text, Str=c.Str.Select(mask).ToArray() } : c).ToList(), Rows)
        { SourceRows=SourceRows, Sampled=Sampled };

    /// <summary>A new frame with the selected rows (indexes into this frame), keeping column types.</summary>
    public Frame Take(IReadOnlyList<int> rows)
    {
        var cols = Columns.Select(c => new IqColumn
        {
            Name = c.Name, Kind = c.Kind,
            Str = rows.Select(i => c.Str[i]).ToArray(),
            Num = c.Num.Length == 0 ? [] : rows.Select(i => c.Num[i]).ToArray(),
            Dates = c.Dates.Length == 0 ? [] : rows.Select(i => c.Dates[i]).ToArray(),
        }).ToList();
        return new Frame(cols, rows.Count) { SourceRows = SourceRows, Sampled = true };
    }

    private static IqColumn Build(string name, object?[] raw)
    {
        var n = raw.Length;
        var str = new string?[n];
        var num = new double[n];
        var dates = new DateTime?[n];
        bool allBool = true;
        int nonEmpty = 0, numOk = 0, dateOk = 0;
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < n; i++)
        {
            var v = raw[i];
            switch (v)
            {
                case null: str[i] = null; num[i] = double.NaN; continue;
                case string s when s.Trim().Length == 0: str[i] = null; num[i] = double.NaN; continue;
            }
            nonEmpty++;
            string text;
            double d = double.NaN;
            DateTime? dt = null;
            switch (v)
            {
                case bool b: text = b ? "true" : "false"; d = b ? 1 : 0; numOk++; break;
                case DateTime x: text = x.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); dt = x; dateOk++; allBool = false; break;
                case DateTimeOffset o: text = o.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); dt = o.UtcDateTime; dateOk++; allBool = false; break;
                case IConvertible when v is int or long or decimal or double or float or short or byte:
                    d = Convert.ToDouble(v, CultureInfo.InvariantCulture); text = d.ToString(CultureInfo.InvariantCulture); numOk++;
                    if (d is not (0 or 1)) allBool = false;
                    break;
                default:
                    text = (v.ToString() ?? "").Trim();
                    if (double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var p)) { d = p; numOk++; }
                    if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var pd)) { dt = pd; dateOk++; }
                    var lower = text.ToLowerInvariant();
                    if (lower is not ("true" or "false" or "yes" or "no" or "0" or "1" or "y" or "n")) allBool = false;
                    else d = lower is "true" or "yes" or "1" or "y" ? 1 : 0;
                    break;
            }
            str[i] = text;
            num[i] = d;
            dates[i] = dt;
            if (distinct.Count <= 1000) distinct.Add(text);
        }
        // A column takes a type when at least 98% of its values parse; the rest (e.g. "Call for price") become missing.
        bool Mostly(int ok) => nonEmpty > 0 && ok >= Math.Ceiling(nonEmpty * 0.98);
        IqKind kind;
        var unparsed = 0;
        if (nonEmpty == 0) kind = IqKind.Text;
        else if (allBool && distinct.Count == 2) kind = IqKind.Boolean;
        else if (Mostly(numOk)) { kind = IqKind.Numeric; unparsed = nonEmpty - numOk; }
        else if (Mostly(dateOk)) { kind = IqKind.Date; unparsed = nonEmpty - dateOk; }
        else kind = distinct.Count <= Math.Max(30, Math.Min(200, nonEmpty / 20)) ? IqKind.Category : IqKind.Text;

        // Numbers that are really codes (few distinct whole values, e.g. 1..5 ratings or IDs) stay numeric: the user decides.
        if (kind is not (IqKind.Numeric or IqKind.Boolean)) for (var i = 0; i < n; i++) num[i] = double.NaN;
        if (kind == IqKind.Boolean && numOk < nonEmpty)
            for (var i = 0; i < n; i++) if (str[i] is { } s) num[i] = s.ToLowerInvariant() is "true" or "yes" or "1" or "y" ? 1 : 0;
        return new IqColumn { Name = name, Kind = kind, Str = str, Num = num, Dates = kind == IqKind.Date ? dates : [], Unparsed = unparsed };
    }

    /// <summary>Rows as text, for CSV download of a sample.</summary>
    public string ToCsv()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.Join(",", Columns.Select(c => Esc(c.Name))));
        for (var r = 0; r < Rows; r++) sb.AppendLine(string.Join(",", Columns.Select(c => Esc(c.Str[r] ?? ""))));
        return sb.ToString();
    }

    private static string Esc(string s) => s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
