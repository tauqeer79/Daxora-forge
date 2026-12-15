namespace DataEngineering.Domain;

public enum AggGrain { Day, Week, Month, Quarter, Year }

public enum WeekStart { Monday, Sunday, Saturday }

public sealed class AggMeasure
{
    public AggregateFunction Function { get; set; } = AggregateFunction.Sum;
    /// <summary>Source column (empty for Count of rows).</summary>
    public string? Column { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>Refresh state of one grain: everything before FinalThrough is final and is not recomputed.</summary>
public sealed class AggGrainState
{
    public AggGrain Grain { get; set; }
    public Guid PipelineId { get; set; }
    /// <summary>Start of the first period that is not final yet (null = nothing built).</summary>
    public DateTime? FinalThrough { get; set; }
    public Guid? LastRunId { get; set; }
    public DateTimeOffset? LastQueuedAt { get; set; }
    public DateTimeOffset? LastSucceededAt { get; set; }
    public DateTime? LastFrom { get; set; }
    public DateTime? LastTo { get; set; }
    public long LastRows { get; set; }
    /// <summary>Why the last refresh was not queued (not deployed, still running…); empty when it was.</summary>
    public string? LastNote { get; set; }
}

/// <summary>
/// Rolling aggregates: summary tables per grain (day, week, month…) of one fact table. Each refresh recomputes only the
/// open period (today, this week…) and periods that closed since the last successful refresh; closed periods then become
/// final and are never recomputed (unless a late-data window re-opens the last N periods).
/// </summary>
public sealed class AggregateDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public Guid SourceConnectionId { get; set; }
    public string SourceObject { get; set; } = "";
    public string DateColumn { get; set; } = "";
    public List<string> GroupBy { get; set; } = [];
    public List<AggMeasure> Measures { get; set; } = [];
    public List<AggGrain> Grains { get; set; } = [AggGrain.Day];
    public WeekStart WeekStart { get; set; } = WeekStart.Monday;
    /// <summary>IANA time zone that decides when a day ends (dates in the data are read as local times of this zone).</summary>
    public string TimeZone { get; set; } = "Asia/Dubai";
    public int RefreshMinutes { get; set; } = 15;
    /// <summary>How many closed periods to recompute again each refresh, for late-arriving rows (0 = closed means final).</summary>
    public int LatePeriods { get; set; }
    /// <summary>Daily table only: Hijri year and month, Ramadan, UAE public holiday and weekend columns, for "this Ramadan vs last Ramadan".</summary>
    public bool GulfCalendar { get; set; }
    /// <summary>Listed in the BI catalog (/api/bi/v1/datasets) so NxtBI or another BI tool can find the summary tables.</summary>
    public bool PublishToBi { get; set; }
    public Guid TargetConnectionId { get; set; }
    public string TargetSchema { get; set; } = "";
    public string TablePrefix { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public List<AggGrainState> State { get; set; } = [];
    public string CreatedBy { get; set; } = "";
    public string UpdatedBy { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Period arithmetic for rolling aggregates (pure, unit-tested).</summary>
public static class AggPeriods
{
    public static readonly DateTime Beginning = new(1900, 1, 1);

    public static string TruncUnit(AggGrain g, WeekStart ws) => g switch
    {
        AggGrain.Day => "day",
        AggGrain.Week => ws switch { WeekStart.Sunday => "week_sunday", WeekStart.Saturday => "week_saturday", _ => "week" },
        AggGrain.Month => "month",
        AggGrain.Quarter => "quarter",
        _ => "year",
    };

    public static string AddUnit(AggGrain g) => g switch { AggGrain.Day => "day", AggGrain.Week => "week", AggGrain.Month => "month", AggGrain.Quarter => "quarter", _ => "year" };

    public static DateTime Start(AggGrain g, WeekStart ws, DateTime t) => g switch
    {
        AggGrain.Day => t.Date,
        AggGrain.Week => t.Date.AddDays(-(((int)t.DayOfWeek - (int)(ws switch { WeekStart.Sunday => DayOfWeek.Sunday, WeekStart.Saturday => DayOfWeek.Saturday, _ => DayOfWeek.Monday }) + 7) % 7)),
        AggGrain.Month => new DateTime(t.Year, t.Month, 1),
        AggGrain.Quarter => new DateTime(t.Year, (t.Month - 1) / 3 * 3 + 1, 1),
        _ => new DateTime(t.Year, 1, 1),
    };

    public static DateTime Next(AggGrain g, DateTime start, int n = 1) => g switch
    {
        AggGrain.Day => start.AddDays(n),
        AggGrain.Week => start.AddDays(7 * n),
        AggGrain.Month => start.AddMonths(n),
        AggGrain.Quarter => start.AddMonths(3 * n),
        _ => start.AddYears(n),
    };

    public static DateTime LocalNow(string timeZone, DateTimeOffset utcNow)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        return TimeZoneInfo.ConvertTime(utcNow, tz).DateTime;
    }

    public static bool ValidTimeZone(string id)
    {
        try { TimeZoneInfo.FindSystemTimeZoneById(id); return true; } catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return false; }
    }

    /// <summary>
    /// What one refresh recomputes: from the first non-final period (minus the late-data window) up to the end of the open period.
    /// The first refresh builds all history.
    /// </summary>
    public static (DateTime From, DateTime To, DateTime OpenFrom) Range(AggGrain g, WeekStart ws, DateTime localNow, DateTime? finalThrough, int latePeriods)
    {
        var open = Start(g, ws, localNow);
        var to = Next(g, open);
        if (finalThrough is null) return (Beginning, to, open);
        var from = Next(g, Start(g, ws, finalThrough.Value), -Math.Max(0, latePeriods));
        if (from > open) from = open;
        return (from, to, open);
    }

    public static string Label(AggGrain g, DateTime start) => g switch
    {
        AggGrain.Day => start.ToString("ddd dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
        AggGrain.Week => "week of " + start.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
        AggGrain.Month => start.ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
        AggGrain.Quarter => $"Q{(start.Month - 1) / 3 + 1} {start.Year}",
        _ => start.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    public static string TableSuffix(AggGrain g) => g switch { AggGrain.Day => "Daily", AggGrain.Week => "Weekly", AggGrain.Month => "Monthly", AggGrain.Quarter => "Quarterly", _ => "Yearly" };
}
