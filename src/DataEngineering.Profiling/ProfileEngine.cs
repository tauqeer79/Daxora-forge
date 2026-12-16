using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using DataEngineering.Transformations;

namespace DataEngineering.Profiling;

public sealed record ProfileResult(ObjectProfile Profile, IReadOnlyDictionary<string, ulong[]> ValueSets);

/// <summary>
/// Deterministic, single-pass profiler. Memory is bounded: distinct tracking stops at DistinctCap per column,
/// top values at TopCap keys, quartiles from a fixed reservoir. Nothing here calls the LLM.
/// </summary>
public static class ProfileEngine
{
    public const int DistinctCap = 200_000;
    public const int TopCap = 5_000;
    public const int InferenceSample = 2_000;
    public const int Reservoir = 10_000;

    /// <summary>Column names that usually hold personal data (also used to mask values for users without sensitive access).</summary>
    public static bool LooksSensitive(string name) => SensitiveName.IsMatch(name);
    private static readonly Regex SensitiveName = new(@"(e[-_ ]?mail|phone|mobile|passport|emirates[-_ ]?id|national[-_ ]?id|\bssn\b|iban|card[-_ ]?(no|num)|\bdob\b|birth|address|first[-_ ]?name|last[-_ ]?name|full[-_ ]?name|customer[-_ ]?name|contact|salary|wage|password|tax[-_ ]?(no|number|id)|license[-_ ]?(no|number)|licence[-_ ]?(no|number))", RegexOptions.IgnoreCase);
    private static readonly Regex IdName = new(@"(^id$|[-_ ]id$|[a-z]Id$|^key$|[-_ ]key$|[-_ ](no|num|number)$|^code$|[-_ ]code$|uuid|guid)", RegexOptions.None);
    private static readonly Regex MeasureName = new(@"(amount|price|qty|quantity|total|cost|revenue|value|sales|sum|count|balance|fee|tax|discount|profit|mileage|weight|volume|duration|score)", RegexOptions.IgnoreCase);
    private static readonly Regex CodeName = new(@"(code|status|type|category|class|grade|flag)", RegexOptions.IgnoreCase);

    public static async Task<ProfileResult> ProfileAsync(IRowReader reader, long? maxRows, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var cols = reader.Columns;
        var acc = cols.Select((c, i) => new Accumulator(i, c)).ToArray();
        var rowHashes = new HashSet<Guid>();
        long duplicateRowsChecked = 0;
        long rows = 0, duplicates = 0;
        var buffered = new List<object?[]>(InferenceSample);
        var complete = true;

        await foreach (var row in reader.ReadAsync(ct))
        {
            rows++;
            if (rows <= InferenceSample) buffered.Add(row);
            else
            {
                if (rows == InferenceSample + 1) { Settle(acc, buffered); buffered.Clear(); }
                Feed(acc, row);
            }

            if (rowHashes.Count < 2_000_000)
            {
                if (!rowHashes.Add(HashRow(row))) duplicates++;
                duplicateRowsChecked++;
            }
            if (maxRows is { } m && rows >= m) { complete = false; break; }
        }
        if (rows <= InferenceSample) Settle(acc, buffered);

        var profile = new ObjectProfile
        {
            RowsScanned = rows,
            IsComplete = complete,
            DuplicateRows = duplicates,
            DuplicateRowsChecked = duplicateRowsChecked,
            DuplicatePct = rows == 0 ? 0 : (double)duplicates / rows,
            Seconds = (DateTimeOffset.UtcNow - started).TotalSeconds,
        };
        var sets = new Dictionary<string, ulong[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in acc)
        {
            var p = a.Finish(rows);
            profile.Columns.Add(p);
            if (p.HasValueSet) sets[p.Name] = a.ValueSet();
        }
        if (complete && rows <= InferenceSample)
        {
            profile.ObservedCompositeKeys = CompositeKeyProfiler.Find(profile.Columns, buffered);
            profile.PairSignatures = CompositeKeyProfiler.Signatures(profile.Columns, buffered);
        }
        return new(profile, sets);

        static void Settle(Accumulator[] acc, List<object?[]> buffered)
        {
            foreach (var a in acc) a.DecideType(buffered.Select(r => a.Ordinal < r.Length ? r[a.Ordinal] : null).ToList());
            foreach (var r in buffered) Feed(acc, r);

        }

        static void Feed(Accumulator[] acc, object?[] row)
        {
            foreach (var a in acc) a.Add(a.Ordinal < row.Length ? row[a.Ordinal] : null);
        }
    }

    /// <summary>
    /// Values are normalised before hashing (numbers as invariant decimals, dates as ISO, text trimmed),
    /// so 42, 42.0 and "42" match across sources. FNV-1a 64-bit.
    /// </summary>
    public static ulong HashValue(object v)
    {
        var s = Normalise(v);
        var h = 14695981039346656037UL;
        foreach (var b in Encoding.UTF8.GetBytes(s)) { h ^= b; h *= 1099511628211UL; }
        return h;
    }

    public static string Normalise(object v) => v switch
    {
        string s => decimal.TryParse(s.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) && !s.Trim().StartsWith('0') || s.Trim() == "0"
            ? d.ToString("G29", CultureInfo.InvariantCulture)
            : s.Trim(),
        int or long or short or byte => Convert.ToDecimal(v, CultureInfo.InvariantCulture).ToString("G29", CultureInfo.InvariantCulture),
        decimal m => m.ToString("G29", CultureInfo.InvariantCulture),
        double dd when dd == Math.Floor(dd) && Math.Abs(dd) < 1e15 => ((decimal)dd).ToString("G29", CultureInfo.InvariantCulture),
        double dd => dd.ToString("R", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        Guid g => g.ToString("D"),
        bool b => b ? "true" : "false",
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
    };

    // Preserve the raw representation when comparing complete rows. Relationship
    // comparison separately normalizes values across independently typed sources.
    private static Guid HashRow(object?[] row)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
        foreach (var value in row)
        {
            if (value is null or DBNull) { writer.Write(""); continue; }
            writer.Write(value.GetType().FullName!);
            writer.Write(value switch {
                string text => text,
                byte[] bytes => Convert.ToBase64String(bytes),
                DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
                DateTimeOffset offset => offset.ToString("O", CultureInfo.InvariantCulture),
                IFormattable scalar => scalar.ToString(null, CultureInfo.InvariantCulture) ?? "",
                _ => value.ToString() ?? ""
            });
        }
        Span<byte> digest = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length)), digest);
        return new Guid(digest[..16]);
    }
    private sealed class Accumulator(int ordinal, SourceColumn source)
    {
        public int Ordinal { get; } = ordinal;
        private ColumnType _type = source.Type;
        private string _evidence = source.IsTyped ? $"source type {source.NativeType}" : "";
        private string? _format;
        private int _decimalScale;
        private long _nonNull, _nulls, _bad, _padded;
        private readonly HashSet<ulong> _distinct = [];
        private bool _capped;
        private readonly Dictionary<string, long> _top = new(StringComparer.Ordinal);
        private bool _topCapped;
        private object? _min, _max;
        private readonly NumericProfileStatistics _statistics = new();
        private long _integerText, _isoDateText, _blankText;
        private long _n => _statistics.Count;
        private int? _minLen, _maxLen;
        private readonly List<double> _reservoir = [];
        private readonly Random _rng = new(17);

        public void DecideType(List<object?> sample)
        {
            if (source.IsTyped) return;
            var inferred = TypeInference.FromSamples(source.Name, sample);
            _type = inferred.Type;
            _format = inferred.Format;
            _evidence = inferred.Evidence;
        }

        public void Add(object? raw)
        {
            if (raw is string literal && _type.Type == CanonicalType.String)
            {
                if (string.IsNullOrWhiteSpace(literal)) _blankText++;
                else if (literal.Length <= 20 && long.TryParse(literal,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var integer)
                    && integer.ToString(CultureInfo.InvariantCulture) == literal) _integerText++;
                else if (literal.Length == 10 && DateOnly.TryParseExact(literal,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)) _isoDateText++;
            }
            if (raw is string { Length: > 0 } original && (char.IsWhiteSpace(original[0]) || char.IsWhiteSpace(original[^1]))) _padded++;
            if (raw is null or DBNull || raw is string { Length: 0 } || raw is string s0 && s0.Trim().Length == 0) { _nulls++; return; }
            _nonNull++;
            if (raw is decimal exact) _decimalScale = Math.Max(_decimalScale, exact.Scale);

            var text = raw is string rs ? rs.Trim() : ValueText(raw);
            _minLen = _minLen is null ? text.Length : Math.Min(_minLen.Value, text.Length);
            _maxLen = _maxLen is null ? text.Length : Math.Max(_maxLen.Value, text.Length);

            if (!_capped)
            {
                _distinct.Add(HashValue(raw));
                if (_distinct.Count > DistinctCap) { _capped = true; _distinct.Clear(); }
            }
            if (_top.TryGetValue(text, out var c)) _top[text] = c + 1;
            else if (_top.Count < TopCap) _top[text] = 1;
            else _topCapped = true;

            object? typed = raw;
            if (_type.Type != CanonicalType.String)   // also non-text cells: an Excel number in a date column becomes a date (or counts as bad)
            {
                if (!ValueConverter.TryConvert(raw, _type, _format, true, out typed, out _)) { _bad++; return; }
            }
            if (typed is null) return;
            // Cells of one column can arrive as different kinds (an Excel date column with a few number or text cells):
            // only values of the same kind are compared, the rest count as not matching the type.
            if (_min is not null && typed.GetType() != _min.GetType())
            {
                if (ValueConverter.TryConvert(typed, _type, _format, true, out var again, out _) && again is not null && again.GetType() == _min.GetType()) typed = again;
                else { _bad++; return; }
            }
            if (typed is IComparable cmp && typed is not string)
            {
                if (_min is null || cmp.CompareTo(_min) < 0) _min = typed;
                if (_max is null || cmp.CompareTo(_max) > 0) _max = typed;
            }
            if (typed is int or long or decimal or double or float)
            {
                var d = Convert.ToDouble(typed, CultureInfo.InvariantCulture);
                _statistics.Add(d);
                if (_reservoir.Count < Reservoir) _reservoir.Add(d);
                else { var j = _rng.NextInt64(_n); if (j < Reservoir) _reservoir[(int)j] = d; }
            }
        }

        public ulong[] ValueSet()
        {
            var a = _distinct.ToArray();
            Array.Sort(a);
            return a;
        }

        public ColumnProfile Finish(long rows)
        {
            var p = new ColumnProfile
            {
                Ordinal = Ordinal,
                Name = source.Name,
                SourceType = source.IsTyped ? source.NativeType : "text",
                Type = _type,
                TypeEvidence = _evidence + (_format is null ? "" : $" (format {_format})"),
                NonNull = _nonNull,
                Nulls = _nulls,
                NullPct = rows == 0 ? 0 : (double)_nulls / rows,
                Distinct = _capped ? DistinctCap : _distinct.Count,
                DistinctCapped = _capped,
                Unconvertible = _bad,
                ObservedDecimalScale = _decimalScale,
                IntegerTextRows = _integerText, IsoDateTextRows = _isoDateText, BlankTextRows = _blankText,
                PaddedTextRows = _padded,
                MinLength = _minLen,
                MaxLength = _maxLen,
                Min = _min is null ? null : ValueText(_min),
                Max = _max is null ? null : ValueText(_max),
                TopValues = _top.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Take(5)
                    .Select(kv => new ValueCount(kv.Key.Length > 60 ? kv.Key[..60] + "…" : kv.Key, kv.Value)).ToList(),
            };
            if (_n > 0)
            {
                p.Mean = Math.Round(_statistics.Mean, 6);
                p.StdDev = Math.Round(_statistics.SampleDeviation, 6);
                p.Outliers = CountOutliers();
            }
            p.Unique = !_capped && _nonNull > 0 && _distinct.Count == _nonNull;
            p.Flags = Classify(p, rows);
            // Value sets are kept for key-like columns only (the ones relationships can join on).
            p.HasValueSet = !_capped && _distinct.Count > 0
                && p.Type.Type is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.String or CanonicalType.Guid or CanonicalType.Decimal
                && (p.Type.Type != CanonicalType.String || (_maxLen ?? 0) <= 100)
                && !p.Is(ColumnFlags.Sensitive) && !p.Is(ColumnFlags.Measure);
            if (!_topCapped && p.Is(ColumnFlags.Code) && !p.Is(ColumnFlags.Sensitive) && !p.Is(ColumnFlags.Identifier))
                p.CategoryCaseVariantRows = _top.GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                    .Where(group => group.Skip(1).Any()).Sum(group => group.Sum(pair => pair.Value));
            return p;
        }

        // Tukey's fences (1.5 × IQR) on the reservoir, scaled to the column's numeric count.
        private long CountOutliers()
        {
            if (_reservoir.Count < 20) return 0;
            var sorted = _reservoir.OrderBy(x => x).ToArray();
            double Q(double q) => sorted[(int)Math.Clamp(Math.Round(q * (sorted.Length - 1)), 0, sorted.Length - 1)];
            var q1 = Q(0.25); var q3 = Q(0.75); var iqr = q3 - q1;
            if (iqr <= 0) return 0;
            var lo = q1 - 1.5 * iqr; var hi = q3 + 1.5 * iqr;
            var inSample = sorted.Count(x => x < lo || x > hi);
            return (long)Math.Round((double)inSample / sorted.Length * _n);
        }

        private ColumnFlags Classify(ColumnProfile p, long rows)
        {
            var f = ColumnFlags.None;
            var name = p.Name;
            var t = p.Type.Type;
            var numeric = t is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double;
            var ratio = p.NonNull == 0 ? 0 : (double)p.Distinct / p.NonNull;

            if (SensitiveName.IsMatch(name)) f |= ColumnFlags.Sensitive;
            if (p.Distinct == 1 && p.NonNull > 1) f |= ColumnFlags.Constant;
            if (p.Unique && p.Nulls == 0 && p.NonNull > 1) f |= ColumnFlags.PrimaryKeyCandidate;
            var idLike = IdName.IsMatch(name) || IdName.IsMatch(name.ToLowerInvariant());
            var namedMeasure = numeric && MeasureName.IsMatch(name) && !idLike;
            if (f.HasFlag(ColumnFlags.PrimaryKeyCandidate) && !namedMeasure && (idLike || t is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Guid or CanonicalType.String))
                f |= ColumnFlags.Identifier;
            if (idLike && t is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.String or CanonicalType.Guid) f |= ColumnFlags.Identifier;
            if (t is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset) f |= ColumnFlags.Date;
            if (t == CanonicalType.String && (p.MaxLength ?? 0) <= 20 && (p.Distinct <= 1000 || CodeName.IsMatch(name)) && !f.HasFlag(ColumnFlags.Identifier))
                f |= ColumnFlags.Code;
            if (numeric && !f.HasFlag(ColumnFlags.Identifier) && (MeasureName.IsMatch(name) || (ratio > 0.05 && t is CanonicalType.Decimal or CanonicalType.Double)))
                f |= ColumnFlags.Measure;
            if (!f.HasFlag(ColumnFlags.Measure) && !f.HasFlag(ColumnFlags.Identifier) && !f.HasFlag(ColumnFlags.Date)
                && (t is CanonicalType.String or CanonicalType.Boolean || (numeric && p.Distinct <= 100))
                && p.Distinct <= Math.Max(50, rows / 20))
                f |= ColumnFlags.Dimension;
            return f;
        }

        private static string ValueText(object v) => v switch
        {
            DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            IFormattable fm => fm.ToString(null, CultureInfo.InvariantCulture),
            _ => v.ToString() ?? ""
        };
    }
}
