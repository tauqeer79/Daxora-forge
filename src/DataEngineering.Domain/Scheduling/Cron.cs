namespace DataEngineering.Domain.Scheduling;

/// <summary>
/// Standard five-field cron (minute hour day-of-month month day-of-week). Supports *, lists, ranges, steps,
/// month and day names, and 7 as Sunday. When both day fields are restricted a day matches either (classic cron).
/// Times are evaluated in the schedule's time zone; local times that do not exist (DST gaps) are skipped.
/// </summary>
public sealed class Cron
{
    private readonly bool[] _min = new bool[60], _hour = new bool[24], _dom = new bool[32], _mon = new bool[13], _dow = new bool[7];
    private readonly bool _domAny, _dowAny;
    public string Expression { get; }

    private static readonly string[] Months = ["", "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];
    private static readonly string[] Days = ["SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT"];

    private Cron(string expr, bool domAny, bool dowAny) { Expression = expr; _domAny = domAny; _dowAny = dowAny; }

    public static Cron Parse(string expression)
    {
        var parts = (expression ?? "").Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5) throw new FormatException("A schedule needs five fields: minute hour day-of-month month day-of-week, e.g. \"30 2 * * *\".");
        var c = new Cron(string.Join(' ', parts), parts[2] == "*" || parts[2] == "?", parts[4] == "*" || parts[4] == "?");
        Fill(parts[0], c._min, 0, 59, null, "minute");
        Fill(parts[1], c._hour, 0, 23, null, "hour");
        Fill(parts[2], c._dom, 1, 31, null, "day of month");
        Fill(parts[3], c._mon, 1, 12, Months, "month");
        var dow = new bool[8];
        Fill(parts[4], dow, 0, 7, Days, "day of week");
        for (var i = 0; i < 7; i++) c._dow[i] = dow[i];
        if (dow[7]) c._dow[0] = true;
        return c;
    }

    public static bool TryParse(string expression, out Cron? cron, out string error)
    {
        try { cron = Parse(expression); error = ""; return true; }
        catch (FormatException ex) { cron = null; error = ex.Message; return false; }
    }

    private static void Fill(string field, bool[] set, int lo, int hi, string[]? names, string what)
    {
        foreach (var raw in field.Split(','))
        {
            var part = raw.Trim().ToUpperInvariant();
            if (part.Length == 0) throw new FormatException($"Empty value in the {what} field.");
            var step = 1;
            var slash = part.IndexOf('/');
            if (slash >= 0)
            {
                if (!int.TryParse(part[(slash + 1)..], out step) || step < 1) throw new FormatException($"Bad step '{part}' in the {what} field.");
                part = part[..slash];
            }
            int from, to;
            if (part is "*" or "?") { from = lo; to = hi; }
            else
            {
                var dash = part.IndexOf('-');
                from = Value(dash < 0 ? part : part[..dash], lo, hi, names, what);
                to = dash < 0 ? (slash >= 0 ? hi : from) : Value(part[(dash + 1)..], lo, hi, names, what);
                if (to < from) throw new FormatException($"Range '{raw.Trim()}' in the {what} field runs backwards.");
            }
            for (var v = from; v <= to; v += step) set[v] = true;
        }
    }

    private static int Value(string s, int lo, int hi, string[]? names, string what)
    {
        if (names is not null)
        {
            var i = Array.IndexOf(names, s);
            if (i >= 0 && s.Length > 0) return i;
        }
        if (!int.TryParse(s, out var v) || v < lo || v > hi) throw new FormatException($"'{s}' is not valid in the {what} field (allowed {lo}-{hi}).");
        return v;
    }

    private bool DayMatches(DateTime d)
    {
        var dom = _dom[d.Day];
        var dow = _dow[(int)d.DayOfWeek];
        if (_domAny && _dowAny) return true;
        if (_domAny) return dow;
        if (_dowAny) return dom;
        return dom || dow;
    }

    /// <summary>The first occurrence strictly after <paramref name="after"/>; null if none within five years.</summary>
    public DateTimeOffset? Next(DateTimeOffset after, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(after, zone).DateTime;
        var t = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0).AddMinutes(1);
        var limit = t.AddYears(5);
        while (t < limit)
        {
            if (!_mon[t.Month]) { t = new DateTime(t.Year, t.Month, 1).AddMonths(1); continue; }
            if (!DayMatches(t)) { t = t.Date.AddDays(1); continue; }
            if (!_hour[t.Hour]) { t = new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0).AddHours(1); continue; }
            if (!_min[t.Minute]) { t = t.AddMinutes(1); continue; }
            if (zone.IsInvalidTime(t))
            {
                // The clocks jump over this time (spring forward): fire at the first moment after the jump, so a daily
                // 01:30 still runs that day instead of being skipped.
                while (zone.IsInvalidTime(t)) t = t.AddMinutes(1);
                return new DateTimeOffset(t, zone.GetUtcOffset(t)).ToUniversalTime();
            }
            var offset = zone.GetUtcOffset(t);
            return new DateTimeOffset(t, offset).ToUniversalTime();
        }
        return null;
    }

    public IReadOnlyList<DateTimeOffset> NextN(DateTimeOffset after, TimeZoneInfo zone, int count)
    {
        var list = new List<DateTimeOffset>();
        var cursor = after;
        while (list.Count < count && Next(cursor, zone) is { } n) { list.Add(n); cursor = n; }
        return list;
    }

    /// <summary>Plain-English summary for common shapes; falls back to the expression.</summary>
    public static string Describe(string expression)
    {
        var p = expression.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length != 5) return expression;
        string At() => int.TryParse(p[1], out var h) && int.TryParse(p[0], out var m) ? $"{h:00}:{m:00}" : "";
        if (p[0].StartsWith("*/") && p[1] == "*" && p[2] == "*" && p[3] == "*" && p[4] == "*") return $"Every {p[0][2..]} minutes";
        if (int.TryParse(p[0], out var em) && p[1].StartsWith("*/") && p[2] == "*" && p[3] == "*" && p[4] == "*") return $"Every {p[1][2..]} hours at :{em:00}";
        if (p[1] == "*" && p[2] == "*" && p[3] == "*" && p[4] == "*" && int.TryParse(p[0], out var mm)) return $"Hourly at :{mm:00}";
        if (At() != "" && p[2] == "*" && p[3] == "*")
        {
            if (p[4] == "*") return $"Daily at {At()}";
            if (p[4] is "1-5" or "MON-FRI") return $"Weekdays (Mon–Fri) at {At()}";
            if (p[4] is "0-4" or "SUN-THU") return $"Sun–Thu at {At()}";
            return $"At {At()} on days {p[4]}";
        }
        if (At() != "" && p[3] == "*" && p[4] == "*" && int.TryParse(p[2], out var dd)) return $"Monthly on day {dd} at {At()}";
        return expression;
    }
}
