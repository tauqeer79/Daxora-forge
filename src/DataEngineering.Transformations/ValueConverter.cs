using System.Globalization;
using DataEngineering.Domain;

namespace DataEngineering.Transformations;

/// <summary>
/// Deterministic conversion of one value to a canonical type. Culture is always invariant;
/// dates use the column's explicit format when one is set, never the server's regional settings.
/// </summary>
public static class ValueConverter
{
    private static readonly string[] IsoDateFormats =
    [
        "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ssK", "yyyy-MM-ddTHH:mm:ss.FFFFFFFK"
    ];

    public static bool TryConvert(object? value, ColumnType target, string? format, bool trim, out object? result, out string? error)
    {
        result = null;
        error = null;
        if (value is null || value is DBNull) return true;

        if (value is string s)
        {
            if (trim) s = s.Trim();
            // Delimited files cannot tell "empty" from "missing", so an empty value is NULL for every type.
            if (s.Length == 0) return true;
            return FromString(s, target, format, out result, out error);
        }

        try
        {
            switch (target.Type)
            {
                case CanonicalType.String:
                    var text = value switch
                    {
                        DateTime d => d.ToString(d.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
                        DateTimeOffset o => o.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
                        byte[] b => Convert.ToBase64String(b),
                        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                        _ => value.ToString() ?? ""
                    };
                    if (trim) text = text.Trim();
                    return CheckLength(text, target, out result, out error);
                case CanonicalType.Int32: result = checked(Convert.ToInt32(RequireWhole(value), CultureInfo.InvariantCulture)); return true;
                case CanonicalType.Int64: result = checked(Convert.ToInt64(RequireWhole(value), CultureInfo.InvariantCulture)); return true;
                case CanonicalType.Decimal:
                    var dec = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                    return CheckDecimal(dec, target, out result, out error);
                case CanonicalType.Double: result = Convert.ToDouble(value, CultureInfo.InvariantCulture); return true;
                case CanonicalType.Boolean: result = Convert.ToBoolean(value, CultureInfo.InvariantCulture); return true;
                case CanonicalType.Date: result = (value is DateTimeOffset dto ? dto.DateTime : Convert.ToDateTime(value, CultureInfo.InvariantCulture)).Date; return true;
                case CanonicalType.DateTime: result = value is DateTimeOffset dto2 ? dto2.DateTime : Convert.ToDateTime(value, CultureInfo.InvariantCulture); return true;
                case CanonicalType.DateTimeOffset:
                    result = value is DateTimeOffset o2 ? o2 : new DateTimeOffset(DateTime.SpecifyKind(Convert.ToDateTime(value, CultureInfo.InvariantCulture), DateTimeKind.Utc));
                    return true;
                case CanonicalType.Guid: result = value is Guid g ? g : Guid.Parse(value.ToString()!); return true;
                case CanonicalType.Binary: result = value as byte[] ?? throw new InvalidCastException("not binary"); return true;
            }
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            error = $"cannot convert {Describe(value)} to {target}";
            return false;
        }
        error = $"unsupported target type {target.Type}";
        return false;
    }

    private static object RequireWhole(object v) => v switch
    {
        double d when d != Math.Floor(d) => throw new InvalidCastException(),
        float f when f != MathF.Floor(f) => throw new InvalidCastException(),
        decimal m when m != decimal.Floor(m) => throw new InvalidCastException(),
        _ => v
    };

    private static bool FromString(string s, ColumnType target, string? format, out object? result, out string? error)
    {
        result = null;
        error = null;
        var inv = CultureInfo.InvariantCulture;
        bool ok;
        switch (target.Type)
        {
            case CanonicalType.String:
                return CheckLength(s, target, out result, out error);
            case CanonicalType.Int32:
                ok = int.TryParse(s, NumberStyles.AllowLeadingSign, inv, out var i); result = i; break;
            case CanonicalType.Int64:
                ok = long.TryParse(s, NumberStyles.AllowLeadingSign, inv, out var l); result = l; break;
            case CanonicalType.Decimal:
                if (decimal.TryParse(s, NumberStyles.Number | NumberStyles.AllowExponent, inv, out var m) && !s.Contains(','))
                    return CheckDecimal(m, target, out result, out error);
                ok = false; break;
            case CanonicalType.Double:
                ok = double.TryParse(s, NumberStyles.Float, inv, out var d) && !double.IsNaN(d) && !double.IsInfinity(d); result = d; break;
            case CanonicalType.Boolean:
                ok = TryBool(s, out var b); result = b; break;
            case CanonicalType.Date:
            case CanonicalType.DateTime:
                ok = TryDate(s, format, out var dt);
                result = target.Type == CanonicalType.Date ? dt.Date : dt;
                break;
            case CanonicalType.DateTimeOffset:
                ok = string.IsNullOrEmpty(format)
                    ? DateTimeOffset.TryParse(s, inv, DateTimeStyles.AssumeUniversal, out var dto)
                    : DateTimeOffset.TryParseExact(s, format, inv, DateTimeStyles.AssumeUniversal, out dto);
                result = dto; break;
            case CanonicalType.Guid:
                ok = Guid.TryParse(s, out var g); result = g; break;
            case CanonicalType.Binary:
                try { result = Convert.FromBase64String(s); ok = true; } catch (FormatException) { ok = false; }
                break;
            default:
                ok = false; break;
        }
        if (!ok)
        {
            result = null;
            error = $"cannot convert {Describe(s)} to {target}{(format is { Length: > 0 } ? $" using format {format}" : "")}";
        }
        return ok;
    }

    public static bool TryBool(string s, out bool value)
    {
        switch (s.Trim().ToLowerInvariant())
        {
            case "true" or "t" or "yes" or "y" or "1": value = true; return true;
            case "false" or "f" or "no" or "n" or "0": value = false; return true;
            default: value = false; return false;
        }
    }

    public static bool TryDate(string s, string? format, out DateTime value)
    {
        var inv = CultureInfo.InvariantCulture;
        if (!string.IsNullOrEmpty(format))
            return DateTime.TryParseExact(s, format, inv, DateTimeStyles.AllowWhiteSpaces, out value);
        return DateTime.TryParseExact(s, IsoDateFormats, inv, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AdjustToUniversal, out value);
    }

    private static bool CheckLength(string s, ColumnType t, out object? result, out string? error)
    {
        result = s;
        error = null;
        if (t.Length is > 0 && s.Length > t.Length)
        {
            error = $"text of {s.Length} characters exceeds {t}";
            result = null;
            return false;
        }
        return true;
    }

    private static bool CheckDecimal(decimal m, ColumnType t, out object? result, out string? error)
    {
        result = m;
        error = null;
        var precision = t.Precision ?? 18;
        var scale = t.Scale ?? 2;
        // CLR decimal values have at most 28 fractional digits.
        var rounded = Math.Round(m, Math.Min(scale, 28), MidpointRounding.AwayFromZero);
        if (t.RequireExactDecimal && m != rounded)
        {
            error = $"The value would lose precision in {t}. Re-profile and review its scale.";
            result = null;
            return false;
        }
        var integerDigits = Math.Truncate(Math.Abs(rounded)).ToString(CultureInfo.InvariantCulture).TrimStart('0').Length;
        if (integerDigits > precision - scale)
        {
            error = $"{m.ToString(CultureInfo.InvariantCulture)} does not fit {t}";
            result = null;
            return false;
        }
        result = rounded;
        return true;
    }

    private static string Describe(object v)
    {
        var s = v.ToString() ?? "";
        return "'" + (s.Length > 40 ? s[..40] + "…" : s) + "'";
    }
}
