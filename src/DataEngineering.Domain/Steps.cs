namespace DataEngineering.Domain;

/// <summary>Transformation steps applied, in order, after the column mapping. Each contributes to column lineage.</summary>
public enum StepKind
{
    Filter,        // keep rows where a condition is true
    Derive,        // add or replace a column from an expression (calculated, conditional, date/string/numeric functions)
    Rule,          // business rule: condition must hold, else reject the row or fail the run
    Select,        // keep and order columns
    Rename,
    Convert,       // datatype conversion
    Clean,         // trim, find/replace, upper/lower case
    NullHandling,  // replace NULLs with a value, or drop rows that have them
    Split,         // one text column into several
    Merge,         // several columns into one text column
    Deduplicate,
    Sort,
    Aggregate,     // group by + SUM/COUNT/COUNT DISTINCT/AVG/MIN/MAX
    Lookup,        // join another object (left or inner) and bring columns
    Union,         // append rows of another object
    Unpivot,
    Pivot,
    Window,        // per-row calculations over a partition: row number, rank, running total, previous/next value, moving average, share of total
    AiEnrich,      // LLM labels a text column: sentiment, category, language or summary (validated values only)
    Limit,         // keep the first N rows (streaming)
    Sql,           // SELECT … FROM input: translated into the steps above (never executed as SQL)
    Python,        // transform(df) in a guarded Python process; declared output columns
    Score,         // score rows with a registered model (portable form; no Data IQ code runs)
    Area,          // which zone (GeoJSON polygon) each latitude/longitude falls in; adds the zone's properties
    DimensionMember, // stable surrogate for a natural key and one reserved unknown member
    CalendarDimension,
    Forecast
}

public enum WindowFunction { RowNumber, Rank, DenseRank, RunningSum, RunningCount, Previous, Next, MovingAverage, GroupSum, GroupCount, GroupAvg, GroupMin, GroupMax, PercentOfGroup }

/// <summary>One window calculation. Size: offset for Previous/Next (default 1), rows for MovingAverage (default 3).</summary>
public sealed record WindowSpec(string Output, WindowFunction Function, string? Column = null, int? Size = null);

public enum AiTask { Sentiment, Classify, Language, Summarize, Standardize, Extract, Prompt }

public enum AiOnFailure { LeaveEmpty, RejectRow }

public enum AggregateFunction { Sum, Count, CountDistinct, Avg, Min, Max, Calculated }

public enum JoinType { Left, Inner }

public enum TextCase { None, Upper, Lower, Title }

public enum NullAction { Replace, DropRow }

public sealed record RenamePair(string From, string To);

public sealed record ConvertSpec(string Column, ColumnType Type, string? Format = null);

public sealed record SortKey(string Column, bool Descending = false);

public sealed record AggregateSpec(string Output, AggregateFunction Function, string? Column)
{
    public MeasureFormula? Calculation {get;init;}
}

public sealed record KeyPair(string Left, string Right);

/// <summary>A column of the other object with its type, so the compiler can type-check without reading data.</summary>
public sealed record ForeignColumn(string Name, ColumnType Type, string? Alias = null)
{
    public bool PreserveText { get; init; }
    public string OutputName => string.IsNullOrWhiteSpace(Alias) ? Name : Alias!;
}

public sealed class OtherSource
{
    public Guid ConnectionId { get; set; }
    public string ConnectionName { get; set; } = "";
    public string ConnectorKey { get; set; } = "";
    public string ObjectPath { get; set; } = "";
    /// <summary>All columns of the other object as profiled when the step was designed.</summary>
    public List<ForeignColumn> Columns { get; set; } = [];
    /// <summary>When the object cannot be read at run time, continue without it (left lookup: NULL columns; union: no extra rows).</summary>
    public bool Optional { get; set; }
    /// <summary>Set when a branch step reads another branch's output (or the main line's, PipelineBranch.MainId) instead of a stored object.</summary>
    public Guid? BranchId { get; set; }
}

public sealed record ForecastPlan(string Date, string? Measure, string Aggregation, string Grain, int Horizon, int? Season);
public sealed class StepDefinition
{
    public ForecastPlan? Forecast { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public StepKind Kind { get; set; }
    /// <summary>Set when the step was inserted from a step group: which group and which version of it.</summary>
    public Guid? GroupId { get; set; }
    public int? GroupVersion { get; set; }
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;

    // Filter, Derive, Rule
    public string? Expression { get; set; }
    public string? OutputColumn { get; set; }
    public ColumnType? OutputType { get; set; }
    public OnConversionError RuleAction { get; set; } = OnConversionError.RejectRow;

    // Select, Clean, NullHandling, Merge (inputs), Deduplicate (keys), Unpivot (value columns), Aggregate/Pivot (group by)
    public List<string> Columns { get; set; } = [];

    public List<RenamePair> Renames { get; set; } = [];
    public List<ConvertSpec> Converts { get; set; } = [];

    // Clean
    public bool Trim { get; set; } = true;
    public string? Find { get; set; }
    public string? ReplaceWith { get; set; }
    public TextCase Case { get; set; }
    /// <summary>Clean: one-click options (see CleanOps).</summary>
    public List<string> CleanOptions { get; set; } = [];

    // NullHandling
    public NullAction NullAction { get; set; } = NullAction.Replace;
    public string? NullValue { get; set; }

    // Split, Merge, Unpivot (name/value output columns)
    public string? Delimiter { get; set; }
    public List<string> OutputColumns { get; set; } = [];

    public bool KeepLast { get; set; }

    // Deduplicate, fuzzy: near-duplicates by similarity of the key columns (see FuzzyText)
    public bool Fuzzy { get; set; }
    /// <summary>Jaro–Winkler similarity (0–1) at or above which rows are the same; 0.9 is a good default for names.</summary>
    public double FuzzyThreshold { get; set; } = 0.9;
    /// <summary>Keep every row and add match_group / match_score instead of removing near-duplicates.</summary>
    public bool FuzzyMark { get; set; }
    public const string MatchGroupColumn = "match_group", MatchScoreColumn = "match_score";
    public List<SortKey> SortKeys { get; set; } = [];
    public List<AggregateSpec> Aggregates { get; set; } = [];

    // Lookup / Union
    public OtherSource? Other { get; set; }
    public const string UnknownMember = "UNKNOWN";
    public bool RequireUniqueLookup { get; set; }
    public bool PreserveKeyText { get; set; }
    public JoinType JoinType { get; set; } = JoinType.Left;
    public List<KeyPair> Keys { get; set; } = [];

    /// <summary>Lookup by location: Keys are [latitude pair, longitude pair]; the closest row of the other object is joined
    /// (straight-line distance), optionally only within MaxKm, and its distance is added as DistanceColumn.</summary>
    public bool Nearest { get; set; }

    /// <summary>Point-in-time lookup (feature store): for each input row, the latest row of the other object for its key
    /// whose <see cref="AsOfRight"/> is at or before the row's <see cref="AsOfLeft"/>. Rows dated after it are never used,
    /// so training rows only see values that were known at the time.</summary>
    public string? AsOfLeft { get; set; }
    public string? AsOfRight { get; set; }
    public bool IsAsOf() => !string.IsNullOrWhiteSpace(AsOfLeft) && !string.IsNullOrWhiteSpace(AsOfRight);

    /// <summary>Area step: the zones as GeoJSON (stored with the step), and which zone properties to add as columns. Columns = [latitude, longitude].</summary>
    public string? AreaGeoJson { get; set; }
    public List<string> AreaProperties { get; set; } = [];
    public double? MaxKm { get; set; }
    public string DistanceColumn { get; set; } = "distance_km";

    /// <summary>Lookup: columns to bring from the other object (Name = its column, Alias = output name).</summary>
    public List<ForeignColumn> BringColumns { get; set; } = [];

    // Pivot
    public string? PivotColumn { get; set; }
    public string? ValueColumn { get; set; }
    public AggregateFunction PivotFunction { get; set; } = AggregateFunction.Sum;
    public List<string> PivotValues { get; set; } = [];

    // Window: Columns = partition by, SortKeys = order within each partition
    public List<WindowSpec> Windows { get; set; } = [];

    // AiEnrich: Columns[0] is the text; output columns are named with OutputColumn as prefix.
    public AiTask AiTask { get; set; } = AiTask.Sentiment;
    /// <summary>Classify: the only labels the model may return. Standardize: optional list of standard values. Extract: the field names.</summary>
    public List<string> AiLabels { get; set; } = [];
    /// <summary>Optional plain-language guidance for the model (domain, what counts as negative…).</summary>
    public string? AiInstructions { get; set; }
    public AiOnFailure AiOnFailure { get; set; } = AiOnFailure.LeaveEmpty;
    /// <summary>AI enrich: the model connection (null = Default LLM settings).</summary>
    public Guid? AiProfileId { get; set; }
    /// <summary>AI enrich Prompt task: the template with {{Column}} placeholders, and what the answer is.</summary>
    public string? PromptTemplate { get; set; }
    public PromptOutput PromptOutput { get; set; }

    /// <summary>Python: the code (defines transform(df)), declared output columns, whether input columns are kept, data as pandas or rows.</summary>
    public string? Code { get; set; }
    public List<ConvertSpec> Outputs { get; set; } = [];
    public bool KeepInput { get; set; } = true;
    public bool UsePandas { get; set; } = true;
    /// <summary>Python: code-library modules the step imports, copied in when the pipeline is saved (so the package is self-contained).</summary>
    public Dictionary<string, string> Library { get; set; } = [];

    /// <summary>Score: the registered model (copied in when added, so the package is self-contained); OutputColumn is the column prefix.</summary>
    public ScoringModel? Model { get; set; }

    /// <summary>Limit: rows to keep.</summary>
    public int? Limit { get; set; }

    public string Describe() => Kind switch
    {
        StepKind.Filter => $"Filter: {Expression}",
        StepKind.Derive => $"{OutputColumn} = {Expression}",
        StepKind.Rule => $"Rule ({RuleAction}): {Expression}",
        StepKind.Select => $"Keep {Columns.Count} column(s)",
        StepKind.Rename => string.Join(", ", Renames.Select(r => $"{r.From}→{r.To}")),
        StepKind.Convert => string.Join(", ", Converts.Select(c => $"{c.Column}:{c.Type}")),
        StepKind.Clean => $"Clean {string.Join(", ", Columns)}{(CleanOptions.Count > 0 ? $" ({string.Join(", ", CleanOptions.Select(CleanOps.Label).Select(l => l.ToLowerInvariant()))})" : "")}",
        StepKind.NullHandling => NullAction == NullAction.DropRow ? $"Drop rows with NULL in {string.Join(", ", Columns)}" : $"NULL → '{NullValue}' in {string.Join(", ", Columns)}",
        StepKind.Split => $"Split {Columns.FirstOrDefault()} on '{Delimiter}'",
        StepKind.Merge => $"{OutputColumn} = {string.Join($" {Delimiter} ", Columns)}",
        StepKind.Deduplicate when Fuzzy => $"Fuzzy match on {string.Join(", ", Columns)} (similarity ≥ {FuzzyThreshold:0.00}; {(FuzzyMark ? "mark groups" : $"keep {(KeepLast ? "last" : "first")}")})",
        StepKind.Deduplicate => $"Deduplicate on {(Columns.Count == 0 ? "all columns" : string.Join(", ", Columns))} (keep {(KeepLast ? "last" : "first")})",
        StepKind.Sort => $"Sort by {string.Join(", ", SortKeys.Select(k => k.Column + (k.Descending ? " desc" : "")))}",
        StepKind.Aggregate => $"Group by {string.Join(", ", Columns)}: {string.Join(", ", Aggregates.Select(a => $"{a.Function}({a.Column ?? "*"})"))}",
        StepKind.Lookup when Fuzzy => $"Fuzzy lookup {Other?.ObjectPath} on {string.Join(", ", Keys.Select(k => $"{k.Left}~{k.Right}"))} (similarity ≥ {FuzzyThreshold:0.00}, + match_score)",
        StepKind.Lookup when Nearest => $"Nearest {Other?.ObjectPath} by location{(MaxKm is { } mk ? $" within {mk} km" : "")} (+ {DistanceColumn})",
        StepKind.Lookup when IsAsOf() => $"{JoinType} point-in-time lookup {Other?.ObjectPath} on {string.Join(", ", Keys.Select(k => $"{k.Left}={k.Right}"))}, latest {AsOfRight} at or before {AsOfLeft}",
        StepKind.Lookup => $"{JoinType} lookup {Other?.ObjectPath} on {string.Join(", ", Keys.Select(k => $"{k.Left}={k.Right}"))}",
        StepKind.Union => $"Union {Other?.ObjectPath}",
        StepKind.Unpivot => $"Unpivot {Columns.Count} column(s)",
        StepKind.Pivot => $"Pivot {PivotColumn} ({PivotFunction} of {ValueColumn})",
        StepKind.Window => $"Window{(Columns.Count > 0 ? " per " + string.Join(", ", Columns) : "")}: {string.Join(", ", Windows.Select(w => w.Output))}",
        StepKind.AiEnrich => $"AI {AiTask.ToString().ToLowerInvariant()} of {Columns.FirstOrDefault()} → {OutputColumn}_*",
        StepKind.Limit => $"Keep the first {Limit:N0} row(s)",
        StepKind.Forecast => $"Forecast {Forecast?.Measure ?? "rows"} by {Forecast?.Date} ({Forecast?.Grain})",
        StepKind.CalendarDimension => "Calendar days from " + string.Join(", ", Columns),
        StepKind.DimensionMember => $"Dimension key {string.Join(" + ",Columns)} → {OutputColumn}",
        StepKind.Area => $"Zone of {string.Join("/", Columns)} → {string.Join(", ", AreaProperties)}",
        StepKind.Score => $"Score with {Model?.Label ?? "a model"} → {OutputColumn}",
        StepKind.Python => $"Python: {(KeepInput ? "input + " : "")}{string.Join(", ", Outputs.Select(o => o.Column))}",
        StepKind.Sql => "SQL: " + ShortSql(Expression),
        _ => Kind.ToString()
    };

    private static string ShortSql(string? sql)
    {
        var q = System.Text.RegularExpressions.Regex.Replace(sql ?? "", @"\s+", " ").Trim();
        return q.Length > 90 ? q[..90] + "…" : q;
    }
}
