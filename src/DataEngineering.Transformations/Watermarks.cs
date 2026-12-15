using System.Globalization;
using DataEngineering.Domain;

namespace DataEngineering.Transformations;

/// <summary>Watermark values travel as invariant strings so they survive JSON and compare exactly.</summary>
public static class Watermarks
{
    public static bool IsSupported(CanonicalType t) =>
        t is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset or CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal;

    public static string Format(object value) => value switch
    {
        DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.ToString("O", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };

    public static object Parse(string value, CanonicalType type) => type switch
    {
        CanonicalType.Date or CanonicalType.DateTime => DateTime.ParseExact(value, "yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture),
        CanonicalType.DateTimeOffset => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        CanonicalType.Int32 => int.Parse(value, CultureInfo.InvariantCulture),
        CanonicalType.Int64 => long.Parse(value, CultureInfo.InvariantCulture),
        CanonicalType.Decimal => decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture),
        _ => throw new ArgumentException($"{type} cannot be a watermark.")
    };

    /// <summary>Compares two values of the same watermark type (ints and longs compare across widths).</summary>
    public static int Compare(object a, object b) => (a, b) switch
    {
        (int x, long y) => ((long)x).CompareTo(y),
        (long x, int y) => x.CompareTo((long)y),
        _ => ((IComparable)a).CompareTo(b)
    };
}
