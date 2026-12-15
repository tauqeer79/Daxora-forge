namespace DataEngineering.Domain;

public enum FilterKind { Equals, AtLeast, AtMost, Contains }

/// <summary>A filter a question may set on one result column. AllowedValues, when given, are the only accepted values.</summary>
public sealed class QueryParameter
{
    public string Column { get; set; } = "";
    public FilterKind Kind { get; set; } = FilterKind.Equals;
    public string Description { get; set; } = "";
    public List<string> AllowedValues { get; set; } = [];
}

/// <summary>
/// A reviewed, read-only query that plain-English questions may be answered with. The AI only chooses which approved
/// query to run and fills its declared filters; it never writes or changes SQL.
/// </summary>
public sealed class ApprovedQuery
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    /// <summary>What it answers, in business words; the AI matches questions against this.</summary>
    public string Description { get; set; } = "";
    public List<string> ExampleQuestions { get; set; } = [];
    public Guid ConnectionId { get; set; }
    /// <summary>A table, view or file of the connection; or blank when Sql is used.</summary>
    public string ObjectPath { get; set; } = "";
    /// <summary>Read-only SELECT (checked by the query guard), written and reviewed by people.</summary>
    public string? Sql { get; set; }
    public List<QueryParameter> Parameters { get; set; } = [];
    public string? SortColumn { get; set; }
    public bool SortDescending { get; set; } = true;
    public int DefaultLimit { get; set; } = 100;

    public bool Approved { get; set; }
    public string ApprovedBy { get; set; } = "";
    public DateTimeOffset? ApprovedAt { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum ChartType { Bar, StackedBar, HorizontalBar, Line, Area, Pie, Donut, Scatter, Heatmap, Kpi, Table, Funnel, Map }

public enum ChartAgg { Count, Sum, Avg, Min, Max, CountDistinct }

public enum ChartGrain { None, Day, Week, Month, Quarter, Year }

public enum FilterOp { Equals, NotEquals, In, AtLeast, AtMost, Contains, NotEmpty }

public sealed class ChartMeasure
{
    /// <summary>Blank with Count: count of rows.</summary>
    public string? Column { get; set; }
    public ChartAgg Agg { get; set; } = ChartAgg.Sum;
    public string? Label { get; set; }
}

public sealed class ChartFilter
{
    public string Column { get; set; } = "";
    public FilterOp Op { get; set; } = FilterOp.Equals;
    /// <summary>In: comma separated.</summary>
    public string Value { get; set; } = "";
}

/// <summary>A saved chart over any readable table, file or API object. Aggregation runs on the server; ECharts draws it.</summary>
public sealed class ChartDefinition
{
    /// <summary>Workspace this item belongs to; null means shared with everyone who has the role to see it.</summary>
    public Guid? ProjectId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public Guid ConnectionId { get; set; }
    public string ObjectPath { get; set; } = "";
    public ChartType Type { get; set; } = ChartType.Bar;
    /// <summary>Category / x-axis column (blank for a KPI).</summary>
    public string? X { get; set; }
    /// <summary>Title shown on the category axis and as the first column header (blank = the column name).</summary>
    public string? XTitle { get; set; }
    public ChartGrain Grain { get; set; } = ChartGrain.None;
    /// <summary>Optional breakdown into several series (or the y-axis of a heatmap).</summary>
    public string? Series { get; set; }
    public List<ChartMeasure> Measures { get; set; } = [new() { Agg = ChartAgg.Count }];
    public List<ChartFilter> Filters { get; set; } = [];
    public bool SortByValue { get; set; }
    public bool Descending { get; set; } = true;
    public int? TopN { get; set; }
    public bool ShowLabels { get; set; }
    /// <summary>
    /// Off (default): a table larger than the chart limit is refused, because totals over the first rows would be wrong.
    /// On: the chart shows figures from the first rows only, clearly labelled as such.
    /// </summary>
    public bool AllowPartialData { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class DashboardTile
{
    public Guid ChartId { get; set; }
    /// <summary>Columns of a 12-column grid (3 to 12).</summary>
    public int Width { get; set; } = 6;
    public int Height { get; set; } = 320;
}

public sealed class Dashboard
{
    /// <summary>Workspace this item belongs to; null means shared with everyone who has the role to see it.</summary>
    public Guid? ProjectId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<DashboardTile> Tiles { get; set; } = [];
    /// <summary>Scheduled e-mails of this dashboard (daily, weekly or monthly digests).</summary>
    public List<DashboardSubscription> Subscriptions { get; set; } = [];
    /// <summary>Columns offered as dashboard-wide filters (applied to every tile whose data has the column).</summary>
    public List<string> FilterColumns { get; set; } = [];
    /// <summary>Minutes between automatic refreshes while open; 0 = off.</summary>
    public int RefreshMinutes { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}


// ------------------------------------------------------------------ code library and notebooks

public enum CodeLanguage { Python, Sql }

/// <summary>
/// Reusable code: a Python module (imported by Python steps and notebooks as <c>import lib_name</c>) or a SQL snippet
/// (inserted into SQL steps). Shared when ProjectId is null, otherwise visible to the project's members.
/// </summary>
public sealed class CodeSnippet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ProjectId { get; set; }
    public string Name { get; set; } = "";
    public CodeLanguage Language { get; set; }
    public string Description { get; set; } = "";
    public string Code { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public string UpdatedBy { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum NotebookCellKind { Note, Sql, Python }

public sealed class NotebookCell
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public NotebookCellKind Kind { get; set; }
    public string Source { get; set; } = "";
    // Last result (kept so the notebook opens with its outputs).
    public string? Output { get; set; }
    public string? Error { get; set; }
    public List<string> Columns { get; set; } = [];
    public List<List<string?>> Rows { get; set; } = [];
    public long? Total { get; set; }
    public DateTimeOffset? RanAt { get; set; }
    /// <summary>Python cells: the columns of df after the cell ran ("name|dtype"), used to turn the cell into a step.</summary>
    public List<string> Frame { get; set; } = [];
}

/// <summary>A notebook over a sample of one dataset: SQL, Python and note cells. It only reads; nothing is written anywhere.</summary>
public sealed class Notebook
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ProjectId { get; set; }
    public string Name { get; set; } = "";
    public Guid ConnectionId { get; set; }
    public string ObjectPath { get; set; } = "";
    public int SampleRows { get; set; } = 1000;
    public List<NotebookCell> Cells { get; set; } = [];
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}


public enum DigestFrequency { Daily, Weekly, Monthly }

/// <summary>
/// E-mails a dashboard on a schedule: KPIs and each chart's figures as an e-mail-safe table with bars, plus an Excel
/// workbook with every tile's data. Runs with the owner's current permissions; sensitive columns are always masked.
/// </summary>
public sealed class DashboardSubscription
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Comma or semicolon separated e-mail addresses.</summary>
    public string Recipients { get; set; } = "";
    public DigestFrequency Frequency { get; set; } = DigestFrequency.Daily;
    /// <summary>Local time (platform time zone) the e-mail goes out.</summary>
    public int Hour { get; set; } = 7;
    public int Minute { get; set; }
    /// <summary>Weekly: the day it is sent.</summary>
    public DayOfWeek WeekDay { get; set; } = DayOfWeek.Monday;
    /// <summary>Monthly: day of the month (1 to 28, so every month has it).</summary>
    public int MonthDay { get; set; } = 1;
    /// <summary>Daily only: skip these days (e.g. the weekend).</summary>
    public List<DayOfWeek> SkipDays { get; set; } = [];
    public bool AttachExcel { get; set; } = true;
    /// <summary>Bar, line, pie and scatter tiles as pictures in the e-mail body (the table stays under each picture).</summary>
    public bool ChartImages { get; set; } = true;
    /// <summary>Short text at the top of the e-mail.</summary>
    public string Note { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public Guid OwnerId { get; set; }
    public string OwnerName { get; set; } = "";
    public DateTimeOffset? LastSentAt { get; set; }
    /// <summary>The scheduled time the last attempt was for (so each occurrence is tried once).</summary>
    public DateTimeOffset? LastDueAt { get; set; }
    public string LastResult { get; set; } = "";
    public bool LastFailed { get; set; }
}

public static class DigestSchedule
{
    /// <summary>The latest scheduled moment at or before <paramref name="localNow"/> (in the same local time), looking back up to 40 days.</summary>
    public static DateTime? LastDue(DashboardSubscription s, DateTime localNow)
    {
        for (var day = localNow.Date; day >= localNow.Date.AddDays(-40); day = day.AddDays(-1))
        {
            var at = day.AddHours(Math.Clamp(s.Hour, 0, 23)).AddMinutes(Math.Clamp(s.Minute, 0, 59));
            if (at > localNow || !Matches(s, day)) continue;
            return at;
        }
        return null;
    }

    /// <summary>The next scheduled moment after <paramref name="localNow"/>.</summary>
    public static DateTime? Next(DashboardSubscription s, DateTime localNow)
    {
        for (var day = localNow.Date; day <= localNow.Date.AddDays(40); day = day.AddDays(1))
        {
            var at = day.AddHours(Math.Clamp(s.Hour, 0, 23)).AddMinutes(Math.Clamp(s.Minute, 0, 59));
            if (at <= localNow || !Matches(s, day)) continue;
            return at;
        }
        return null;
    }

    public static bool Matches(DashboardSubscription s, DateTime day) => s.Frequency switch
    {
        DigestFrequency.Weekly => day.DayOfWeek == s.WeekDay,
        DigestFrequency.Monthly => day.Day == Math.Clamp(s.MonthDay, 1, 28),
        _ => !s.SkipDays.Contains(day.DayOfWeek),
    };

    public static string Describe(DashboardSubscription s)
    {
        var time = $"{Math.Clamp(s.Hour, 0, 23):00}:{Math.Clamp(s.Minute, 0, 59):00}";
        return s.Frequency switch
        {
            DigestFrequency.Weekly => $"Every {s.WeekDay} at {time}",
            DigestFrequency.Monthly => $"Monthly on day {Math.Clamp(s.MonthDay, 1, 28)} at {time}",
            _ => s.SkipDays.Count == 0 ? $"Every day at {time}" : $"Daily at {time}, except {string.Join(", ", s.SkipDays.Select(d => d.ToString()[..3]))}",
        };
    }
}
