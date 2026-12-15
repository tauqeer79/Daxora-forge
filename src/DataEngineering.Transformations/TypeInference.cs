using System.Text;
using System.Globalization;
using DataEngineering.Domain;

namespace DataEngineering.Transformations;

public sealed record InferredColumn(string Name, ColumnType Type, bool Nullable, string? Format, int NonEmpty, int Sampled, string Evidence);

/// <summary>
/// Suggests a target type from sampled values. Deterministic: the narrowest type that every non-empty
/// sampled value converts to. The suggestion is shown to the user, who decides.
/// </summary>
public static class TypeInference
{
    public static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm",
        "dd/MM/yyyy", "MM/dd/yyyy", "dd-MM-yyyy", "dd.MM.yyyy", "dd/MM/yyyy HH:mm", "MM/dd/yyyy HH:mm", "d/M/yyyy", "M/d/yyyy"
    ];

    /// <summary>For typed sources (databases), the native type is authoritative and is kept.</summary>
    public static InferredColumn FromTyped(string name, ColumnType type, bool nullable) =>
        new(name, type, nullable, null, 0, 0, "source type");

    public static InferredColumn FromSamples(string name, IReadOnlyList<object?> values)
    {
        var texts = new List<string>(values.Count);
        var nonEmpty = 0;
        var nulls = 0;
        var typedKinds = new HashSet<Type>();
        foreach (var v in values)
        {
            if (v is null or DBNull) { nulls++; continue; }
            if (v is string s)
            {
                s = s.Trim();
                if (s.Length == 0) { nulls++; continue; }
                texts.Add(s);
            }
            else
            {
                typedKinds.Add(v.GetType());
                texts.Add(Convert.ToString(v, CultureInfo.InvariantCulture) ?? "");
            }
            nonEmpty++;
        }

        var nullable = true;
        var sampled = values.Count;
        if (nonEmpty == 0)
            return new(name, ColumnType.Text(255), nullable, null, 0, sampled, "no values in sample; defaulted to text");

        // Typed cells from Excel: trust the cell type when all agree.
        if (typedKinds.Count == 1 && texts.Count == nonEmpty && values.All(v => v is null or DBNull || v is not string))
        {
            var t = typedKinds.First();
            if (t == typeof(DateTime))
            {
                var allDates = values.OfType<DateTime>().All(d => d.TimeOfDay == TimeSpan.Zero);
                return new(name, new(allDates ? CanonicalType.Date : CanonicalType.DateTime), nullable, null, nonEmpty, sampled, "date cells");
            }
            if (t == typeof(bool)) return new(name, new(CanonicalType.Boolean), nullable, null, nonEmpty, sampled, "boolean cells");
            if (t == typeof(double))
            {
                var ds = values.OfType<double>().ToList();
                if (ds.All(d => d == Math.Floor(d) && Math.Abs(d) < int.MaxValue)) return new(name, new(CanonicalType.Int32), nullable, null, nonEmpty, sampled, "whole-number cells");
                if (ds.All(d => d == Math.Floor(d) && Math.Abs(d) < 9e15)) return new(name, new(CanonicalType.Int64), nullable, null, nonEmpty, sampled, "whole-number cells");
                return new(name, DecimalFor(texts), nullable, null, nonEmpty, sampled, "numeric cells");
            }
        }

        var inv = CultureInfo.InvariantCulture;
        if (texts.All(s => int.TryParse(s, NumberStyles.AllowLeadingSign, inv, out _)) && !HasLeadingZeros(texts))
            return new(name, new(CanonicalType.Int32), nullable, null, nonEmpty, sampled, $"all {nonEmpty} values are whole numbers");
        if (texts.All(s => long.TryParse(s, NumberStyles.AllowLeadingSign, inv, out _)) && !HasLeadingZeros(texts))
            return new(name, new(CanonicalType.Int64), nullable, null, nonEmpty, sampled, $"all {nonEmpty} values are whole numbers");
        if (texts.All(s => !s.Contains(',') && decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, inv, out _)) && !HasLeadingZeros(texts))
            return new(name, DecimalFor(texts), nullable, null, nonEmpty, sampled, $"all {nonEmpty} values are decimal numbers");
        if (texts.All(s => ValueConverter.TryBool(s, out _)) && texts.Any(s => !(s is "0" or "1")))
            return new(name, new(CanonicalType.Boolean), nullable, null, nonEmpty, sampled, "all values are true/false");
        if (texts.All(s => Guid.TryParse(s, out _)))
            return new(name, new(CanonicalType.Guid), nullable, null, nonEmpty, sampled, "all values are GUIDs");

        foreach (var f in DateFormats)
        {
            if (!texts.All(s => DateTime.TryParseExact(s, f, inv, DateTimeStyles.None, out _))) continue;
            // dd/MM vs MM/dd: if both fit every value the format is ambiguous; say so instead of guessing silently.
            var twin = f.StartsWith("dd/MM") ? f.Replace("dd/MM", "MM/dd") : f.StartsWith("MM/dd") ? f.Replace("MM/dd", "dd/MM") : null;
            var ambiguous = twin is not null && texts.All(s => DateTime.TryParseExact(s, twin, inv, DateTimeStyles.None, out _));
            var hasTime = f.Contains("HH");
            return new(name, new(hasTime ? CanonicalType.DateTime : CanonicalType.Date), nullable, f, nonEmpty, sampled,
                ambiguous ? $"dates match both {f} and {twin}; check the format" : $"all values match {f}");
        }

        var max = texts.Max(s => s.Length);
        var length = max <= 50 ? 50 : max <= 100 ? 100 : max <= 255 ? 255 : max <= 1000 ? 1000 : max <= 4000 ? 4000 : 0;
        return new(name, ColumnType.Text(length == 0 ? null : length), nullable, null, nonEmpty, sampled,
            $"longest value {max} characters");
    }

    // "007" or "0123" are codes, not numbers: keep them as text so leading zeros survive.
    private static bool HasLeadingZeros(List<string> texts) =>
        texts.Any(s => s.Length > 1 && s.TrimStart('-')[0] == '0' && s.TrimStart('-').Length > 1 && char.IsDigit(s.TrimStart('-')[1]));

    private static ColumnType DecimalFor(List<string> texts)
    {
        var scale = 0;
        var intDigits = 1;
        foreach (var s in texts)
        {
            var t = s.TrimStart('-', '+');
            var dot = t.IndexOf('.');
            var whole = dot < 0 ? t : t[..dot];
            var frac = dot < 0 ? 0 : t.Length - dot - 1;
            scale = Math.Max(scale, frac);
            intDigits = Math.Max(intDigits, whole.TrimStart('0').Length);
        }
        scale = Math.Min(Math.Max(scale, 2), 10);
        var precision = Math.Min(38, Math.Max(18, intDigits + scale + 4));
        return new(CanonicalType.Decimal, null, precision, scale);
    }

    /// <summary>Makes a safe, unique target column name; source names are kept in lineage.</summary>
    public static string SuggestTargetName(string sourceName, ISet<string> used, int? maxUtf8Bytes = null)
    {
        var chars = sourceName.Trim().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        var name = new string(chars).Trim('_');
        while (name.Contains("__")) name = name.Replace("__", "_");
        if (name.Length == 0) name = "Column";
        if (char.IsDigit(name[0])) name = "C_" + name;
        if (maxUtf8Bytes is > 0) name = FitIdentifier(name, maxUtf8Bytes.Value);
        else if (name.Length > 120) name = name[..120];
        var candidate = name;
        for (var i = 2; !used.Add(candidate); i++)
            candidate = maxUtf8Bytes is > 0 ? FitIdentifier($"{name}_{i}", maxUtf8Bytes.Value) : $"{name}_{i}";
        return candidate;
    }
    /// <summary>PostgreSQL stores identifiers in 63 UTF-8 bytes. Keep a readable prefix and a stable suffix when shortening.</summary>
    public static string FitIdentifier(string name, int maxBytes)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(name) <= maxBytes) return name;
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name));
        var suffix = "_" + Convert.ToHexString(hash.AsSpan(0, 5)).ToLowerInvariant();
        var available = maxBytes - suffix.Length;
        if (available < 1) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        var prefix = new System.Text.StringBuilder();
        foreach (var rune in name.EnumerateRunes())
        {
            if (rune.Utf8SequenceLength > available) break;
            prefix.Append(rune.ToString());
            available -= rune.Utf8SequenceLength;
        }
        return prefix.Append(suffix).ToString();
    }
}
