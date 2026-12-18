namespace DataEngineering.Domain;

/// <summary>Engine-neutral column types. Every source type maps to one of these and every target type is generated from one.</summary>
public enum CanonicalType
{
    String,
    Int32,
    Int64,
    Decimal,
    Double,
    Boolean,
    Date,
    DateTime,
    DateTimeOffset,
    Guid,
    Binary
}

public sealed record ColumnType(CanonicalType Type, int? Length = null, int? Precision = null, int? Scale = null)
{
    /// <summary>Require an exact decimal value when publishing generated warehouse mappings.</summary>
    public bool RequireExactDecimal { get; init; }

    public static ColumnType Text(int? length = null) => new(CanonicalType.String, length);

    public override string ToString() => Type switch
    {
        CanonicalType.String => Length is null or <= 0 ? "String(max)" : $"String({Length})",
        CanonicalType.Decimal => $"Decimal({Precision ?? 18},{Scale ?? 2})",
        _ => Type.ToString()
    };
}

public enum OnConversionError
{
    /// <summary>Skip the row, count it as rejected and log a sample.</summary>
    RejectRow,
    /// <summary>Write NULL for this value (only when the column is nullable).</summary>
    SetNull,
    /// <summary>Stop the run.</summary>
    FailRun
}

public enum WriteMode
{
    /// <summary>Add rows to the existing table.</summary>
    Append,
    /// <summary>Empty the table and load, in one transaction.</summary>
    Replace,
    /// <summary>Drop and recreate the table from the mapping, then load, in one transaction.</summary>
    Recreate,
    /// <summary>MERGE on the business key: update matching rows, insert new ones (staged, one transaction).</summary>
    Upsert,
    /// <summary>
    /// Slowly changing dimension type 2: a changed row closes the current version (valid_to, is_current = 0)
    /// and inserts a new one; unchanged rows are left alone; new keys are inserted. History is never overwritten.
    /// </summary>
    History
}

public static class WriteModes
{
    /// <summary>Modes that identify rows by a business key.</summary>
    public static bool UsesKey(WriteMode m) => m is WriteMode.Upsert or WriteMode.History;

    public const string ValidFrom = "valid_from";
    public const string ValidTo = "valid_to";
    public const string IsCurrent = "is_current";
    public const string HistoryId = "history_id";
    public static readonly string[] HistoryColumns = [HistoryId, ValidFrom, ValidTo, IsCurrent];
}

public enum LoadMode
{
    /// <summary>Read every source row on every run.</summary>
    Full,
    /// <summary>Read only rows whose watermark column is greater than the last successful run's maximum.</summary>
    Incremental,
    /// <summary>Native CDC (SQL Server Change Tracking, a PostgreSQL logical replication slot, or Oracle Flashback Version Query): net inserts, updates and deletes since the last synced position.</summary>
    ChangeTracking
}

public static class ChangeTrackingInfo
{
    /// <summary>Columns added to every row when a pipeline keeps every change (SQL Server CDC): I/U/D, commit time, order.</summary>
    public const string OperationColumn = "ChangeOperation", TimeColumn = "ChangeTime", SequenceColumn = "ChangeSequence";
    /// <summary>Their names in the source reader.</summary>
    public const string SourceOperation = "__de_operation", SourceTime = "__de_change_time", SourceSequence = "__de_change_seq";
    public static readonly IReadOnlyList<(string Name, ColumnType Type)> HistoryColumns =
        [(OperationColumn, ColumnType.Text(1)), (TimeColumn, new ColumnType(CanonicalType.DateTime)), (SequenceColumn, ColumnType.Text(50))];

    /// <summary>Watermark "column" under which the synced change-tracking version is stored.</summary>
    public const string VersionColumn = "SYS_CHANGE_VERSION";
}

/// <summary>One target column and where it comes from. Source names are preserved so lineage stays traceable.</summary>
public sealed class ColumnMapping
{
    public bool Include { get; set; } = true;
    public string SourceName { get; set; } = "";
    public string SourceType { get; set; } = "";
    public string TargetName { get; set; } = "";
    public ColumnType TargetType { get; set; } = ColumnType.Text();
    public bool Nullable { get; set; } = true;

    /// <summary>Exact date/time format (e.g. dd/MM/yyyy) for text sources; blank means ISO and invariant culture.</summary>
    public string? Format { get; set; }

    public bool Trim { get; set; } = true;
    public OnConversionError OnError { get; set; } = OnConversionError.RejectRow;

    /// <summary>Part of the business key used by Upsert.</summary>
    public bool IsKey { get; set; }

    /// <summary>Canonical type the source reports for typed sources; null for text files. Enables filter pushdown.</summary>
    public CanonicalType? SourceCanonical { get; set; }
    /// <summary>Source nullability and length when the design was made (typed sources), for drift detection.</summary>
    public bool? SourceNullable { get; set; }
    public int? SourceLength { get; set; }
}

public sealed class PipelineSource
{
    public Guid ConnectionId { get; set; }
    public string ObjectPath { get; set; } = "";

    /// <summary>Read-only SELECT used instead of a table (database sources only). ObjectPath is then "(query)".</summary>
    public string? Query { get; set; }
    public bool IsQuery => !string.IsNullOrWhiteSpace(Query);
}

public sealed class PipelineTarget
{
    public Guid ConnectionId { get; set; }
    public string Schema { get; set; } = "dbo";
    public string Table { get; set; } = "";
    public WriteMode WriteMode { get; set; } = WriteMode.Replace;
    public bool CreateIfMissing { get; set; } = true;

    /// <summary>Upsert key columns by final column name. Empty means the mapping columns ticked as Key.</summary>
    public List<string> KeyColumns { get; set; } = [];

    /// <summary>After loading (before commit) count the destination rows and total these numeric columns, and compare with what was sent.</summary>
    public bool Reconcile { get; set; } = true;
    public List<string> ReconcileColumns { get; set; } = [];
    /// <summary>On a mismatch, roll the load back and fail the run (otherwise warn).</summary>
    public bool ReconcileFailOnMismatch { get; set; }
}

/// <summary>The design-time pipeline. Saving it compiles an immutable, versioned package.</summary>
public sealed class PipelineDefinition
{
    /// <summary>Run inside the database (one INSERT … SELECT) when the source and destination share a SQL Server or PostgreSQL connection and every step translates exactly.</summary>
    public bool RunInDatabase { get; set; }
    public WarehouseDatasetSemantics? WarehouseSemantics { get; set; }

    /// <summary>Date column of the output that splits the table into partitions for backfills (Replace then reloads one range at a time).</summary>
    public string? PartitionColumn { get; set; }

    /// <summary>Workspace this item belongs to; null means shared with everyone who has the role to see it.</summary>
    public Guid? ProjectId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public PipelineSource Source { get; set; } = new();
    public List<ColumnMapping> Columns { get; set; } = [];
    public List<StepDefinition> Steps { get; set; } = [];
    /// <summary>Extra lines of the pipeline: each splits off the main line (or another branch) after a step, has its own steps and destination.</summary>
    public List<PipelineBranch> Branches { get; set; } = [];
    /// <summary>A formatted report of what each successful run loaded, emailed to recipients.</summary>
    public RunReportSettings Report { get; set; } = new();
    /// <summary>Values asked for when the pipeline is run from a run form; steps read them with PARAM('name').</summary>
    public List<RunInput> Inputs { get; set; } = [];
    public PipelineTarget Target { get; set; } = new();
    public int? BatchSize { get; set; }
    public LoadMode LoadMode { get; set; } = LoadMode.Full;
    /// <summary>Change tracking only: append every change as a row (SQL Server CDC) instead of applying the net change per key.</summary>
    public bool KeepChangeHistory { get; set; }

    /// <summary>Streaming (operational, not part of the design): change tracking runs again this many seconds after each run. Null = off.</summary>
    public int? StreamSeconds { get; set; }
    /// <summary>Why streaming paused (a run failed after its retries); empty while it streams.</summary>
    public string StreamPausedReason { get; set; } = "";

    /// <summary>Target column name used as the watermark for incremental loads (a date/time or number column).</summary>
    public int LookbackMinutes { get; set; }
    public string? WatermarkColumn { get; set; }
    /// <summary>When the watermark was last reset (UTC ticks): destination ledger commits before it are not used to resume.</summary>
    public long WatermarkResetEpoch { get; set; }
    public bool IsDisabled { get; set; }
    public Guid OwnerId { get; set; }
    public string OwnerName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int CurrentVersion { get; set; }

    /// <summary>Version released to this environment. Schedules always run it; in QA and Production, Run now does too.</summary>
    public int? DeployedVersion { get; set; }

    /// <summary>Extra alert recipients for this pipeline (comma or semicolon separated), on top of Email Settings.</summary>
    public string AlertRecipients { get; set; } = "";

    /// <summary>Per-pipeline notification choices (failure, recovery, success; owner, operators, chosen members). Null = the platform defaults.</summary>
    public PipelineNotifications? Notifications { get; set; }

    public List<QualityRule> QualityRules { get; set; } = [];

    /// <summary>Runtime pool that runs this pipeline (e.g. "production"); blank means any agent.</summary>
    public string AgentPool { get; set; } = "";
    public DriftPolicy DriftPolicy { get; set; } = DriftPolicy.FailOnBreaking;

    /// <summary>The destination should be loaded successfully at least this often (hours); null = no freshness target.</summary>
    public int? FreshnessHours { get; set; }
    /// <summary>When the stale alert for the current outage went out; cleared by the next successful load.</summary>
    public DateTimeOffset? StaleAlertedAt { get; set; }

    /// <summary>A deploy waiting for a second person's approval (when Runtime Settings require it).</summary>
    public DeployRequest? PendingDeploy { get; set; }
}

public sealed class DeployRequest
{
    public int Version { get; set; }
    public string RequestedBy { get; set; } = "";
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;
    public string Note { get; set; } = "";
}

public sealed class PipelineVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PipelineId { get; set; }
    public int Version { get; set; }
    public string Sha256 { get; set; } = "";

    /// <summary>Hash of the design inputs; an unchanged save does not create a new version.</summary>
    public string DesignHash { get; set; } = "";
    public long SizeBytes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string CreatedBy { get; set; } = "";

    /// <summary>The design that compiled this version (JSON), so a release can carry exactly what was deployed.</summary>
    public string? DesignJson { get; set; }

    /// <summary>Why this version exists when a tool made it: an applied advice or a restore.</summary>
    public string? ChangeNote { get; set; }
}

public enum RunStatus { Queued, Running, Succeeded, Failed, Cancelled }

public sealed class RunRecord
{
    public Guid? ScenarioId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PipelineId { get; set; }
    public string PipelineName { get; set; } = "";
    public int Version { get; set; }
    public string Trigger { get; set; } = "Manual";
    public string Pool { get; set; } = "";
    public string RequestedBy { get; set; } = "";
    public RunStatus Status { get; set; } = RunStatus.Queued;
    public DateTimeOffset QueuedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public Guid? AgentId { get; set; }
    public string AgentName { get; set; } = "";
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public string CurrentStep { get; set; } = "";
    /// <summary>The step the run was in when it failed or was cancelled.</summary>
    public string FailedStep { get; set; } = "";
    /// <summary>Short reference quoted in alerts and support requests; matches the start of the run id.</summary>
    public string DiagnosticsRef => "DE-" + Id.ToString("N")[..8].ToUpperInvariant();
    public long RowsRead { get; set; }
    public long RowsWritten { get; set; }
    public long RowsRejected { get; set; }
    public string Error { get; set; } = "";
    public bool CancelRequested { get; set; }

    public long RowsInserted { get; set; }
    public long RowsUpdated { get; set; }
    public int Attempt { get; set; } = 1;
    public int MaxAttempts { get; set; } = 1;
    public Guid? RetryOfRunId { get; set; }
    /// <summary>The logical load this attempt belongs to: the first attempt's id, shared by its retries (null on a first attempt).</summary>
    public Guid? LoadKey { get; set; }
    /// <summary>Fencing epoch given when the attempt was leased; later attempts have higher epochs (0: leased before 1.64.1).</summary>
    public long FenceEpoch { get; set; }
    /// <summary>The destination recorded this attempt's commit in its commit ledger (effectively-once loading).</summary>
    public bool Fenced { get; set; }
    public Guid EffectiveLoadKey => LoadKey ?? Id;

    /// <summary>Queued runs are not leased before this time (retry delay).</summary>
    public DateTimeOffset? NotBefore { get; set; }
    public string? WatermarkColumn { get; set; }
    /// <summary>Backfill runs load one partition: rows with PartitionFrom ≤ value &lt; PartitionTo.</summary>
    public Guid? BackfillId { get; set; }
    /// <summary>Rolling aggregate refresh this run belongs to (its state moves only when the run succeeds).</summary>
    public Guid? AggregateId { get; set; }
    /// <summary>Run parameters, readable in expressions with PARAM('name').</summary>
    public Dictionary<string, string>? Params { get; set; }
    public string? PartitionColumn { get; set; }
    public DateTime? PartitionFrom { get; set; }
    public DateTime? PartitionTo { get; set; }
    /// <summary>Backfill runs: at most this many of the same backfill run at once.</summary>
    public int MaxParallel { get; set; }
    public List<QualityResult> Quality { get; set; } = [];
    /// <summary>Share of enabled quality rules that passed (0–100); null when the pipeline has no rules or the run did not reach them.</summary>
    public double? QualityScore { get; set; }
    public List<SchemaChange> Drift { get; set; } = [];
    /// <summary>Destination reconciliation lines (rows and totals before vs after); null when not checked.</summary>
    public List<string>? Reconciliation { get; set; }
    public DeclaredSchema? PublishedSchema { get; set; }
    public bool? ReconcilePassed { get; set; }
    /// <summary>Per Score step: input and prediction distributions seen in this run (drift monitoring).</summary>
    public List<ModelScoreStats> ModelScores { get; set; } = [];
    public string? WatermarkFrom { get; set; }
    public string? WatermarkTo { get; set; }
    /// <summary>Stage-by-stage figures measured by the agent (null for runs from agents before 1.63).</summary>
    public RunMetrics? Metrics { get; set; }

    public bool IsFinished => Status is RunStatus.Succeeded or RunStatus.Failed or RunStatus.Cancelled;
    public TimeSpan? Duration => StartedAt is null ? null : (EndedAt ?? DateTimeOffset.UtcNow) - StartedAt.Value;
}

public enum RunLogLevel { Info, Warning, Error }

public sealed record RunLogEntry(DateTimeOffset At, RunLogLevel Level, string Message);

public sealed class RuntimeAgent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public string TokenHint { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset? LastSeenAt { get; set; }
    public string Version { get; set; } = "";
    public string Host { get; set; } = "";
    public string Os { get; set; } = "";
    public bool IsRevoked { get; set; }

    /// <summary>Set when an "agent offline" alert went out for the current outage; cleared when the agent reports again.</summary>
    public DateTimeOffset? OfflineAlertedAt { get; set; }

    /// <summary>Pool this agent serves (set by an administrator). Runs of a pooled pipeline go only to agents of that pool.</summary>
    public string Pool { get; set; } = "";

    /// <summary>The agent said it can train models (Data IQ AutoML and retraining run there instead of on the web server).</summary>
    public bool CanTrain { get; set; }
    public bool Draining { get; set; }
    public int? Slots { get; set; }
    public int? ActiveRuns { get; set; }
    public long? WorkingSetMiB { get; set; }
    public double? CpuPercent { get; set; }

    public static readonly TimeSpan OnlineWindow = TimeSpan.FromSeconds(60);
    public bool IsOnline => !IsRevoked && LastSeenAt is { } s && DateTimeOffset.UtcNow - s < OnlineWindow;
}

/// <summary>Last successfully loaded watermark for an incremental pipeline. Advanced only after a committed run.</summary>
public sealed class PipelineWatermark
{
    public Guid PipelineId { get; set; }
    public string Column { get; set; } = "";
    public CanonicalType Type { get; set; }

    /// <summary>Invariant-culture value (ISO 8601 for dates).</summary>
    public string Value { get; set; } = "";
    public Guid RunId { get; set; }
    /// <summary>Fencing epoch of the attempt that set this value; a result from an older attempt never moves it back.</summary>
    public long Epoch { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}


// ------------------------------------------------------------------ backfill

public enum PartitionGrain { Day, Week, Month, Year }

public enum BackfillStatus { Running, Succeeded, Failed, Cancelled }

/// <summary>A backfill: one run per partition of [From, To), queued together and run up to MaxParallel at a time.</summary>
public sealed class Backfill
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PipelineId { get; set; }
    public string PipelineName { get; set; } = "";
    public int Version { get; set; }
    public string PartitionColumn { get; set; } = "";
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public PartitionGrain Grain { get; set; }
    public int MaxParallel { get; set; } = 2;
    public int Partitions { get; set; }
    public BackfillStatus Status { get; set; } = BackfillStatus.Running;
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAt { get; set; }
}

public static class Partitions
{
    public const int Max = 1000;

    /// <summary>[from, to) cut at grain boundaries (weeks start on Monday); the first and last parts may be partial.</summary>
    public static List<(DateTime From, DateTime To)> Split(DateTime from, DateTime to, PartitionGrain grain)
    {
        from = from.Date; to = to.Date;
        if (to <= from) throw new ArgumentException("The end date must be after the start date.");
        var list = new List<(DateTime, DateTime)>();
        var start = from;
        while (start < to)
        {
            var next = grain switch
            {
                PartitionGrain.Day => start.AddDays(1),
                PartitionGrain.Week => start.AddDays(7 - (((int)start.DayOfWeek + 6) % 7)),
                PartitionGrain.Month => new DateTime(start.Year, start.Month, 1).AddMonths(1),
                _ => new DateTime(start.Year + 1, 1, 1),
            };
            if (next > to) next = to;
            list.Add((start, next));
            if (list.Count > Max) throw new ArgumentException($"That is more than {Max} partitions; choose a coarser grain or a shorter range.");
            start = next;
        }
        return list;
    }

    public static string Label(DateTime from, DateTime to, PartitionGrain grain) => grain switch
    {
        PartitionGrain.Month when from.Day == 1 && to == from.AddMonths(1) => from.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture),
        PartitionGrain.Year when from.DayOfYear == 1 && to == from.AddYears(1) => from.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
        PartitionGrain.Day => from.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        _ => $"{from:yyyy-MM-dd} – {to.AddDays(-1):yyyy-MM-dd}",
    };

    /// <summary>The agent's rule: a row belongs to the partition when from ≤ value &lt; to (no value: not in any partition).</summary>
    public static bool Contains(object? value, DateTime from, DateTime to) => value switch
    {
        DateTime d => d >= from && d < to,
        DateTimeOffset o => o.UtcDateTime >= from && o.UtcDateTime < to,
        _ => false,
    };
}


public enum RunInputType { Text, Number, Date, Choice }

/// <summary>A run-form field: steps read it with PARAM('Name') (text; TO_DECIMAL / TO_DATE for numbers and dates).</summary>
public sealed class RunInput
{
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public RunInputType Type { get; set; }
    public List<string> Choices { get; set; } = [];
    public string? Default { get; set; }
    public bool Required { get; set; }
    public string? Help { get; set; }

    public static readonly System.Text.RegularExpressions.Regex NamePattern = new("^[A-Za-z][A-Za-z0-9_]{0,40}$");

    /// <summary>Problems with the definition itself (designer-time).</summary>
    public static List<string> Check(IReadOnlyList<RunInput> inputs)
    {
        var errors = new List<string>();
        foreach (var i in inputs)
        {
            if (!NamePattern.IsMatch(i.Name)) errors.Add($"Run input '{i.Name}': the name must start with a letter and use letters, digits or _.");
            if (i.Type == RunInputType.Choice && i.Choices.Count == 0) errors.Add($"Run input '{i.Name}': list the choices.");
            if (!string.IsNullOrEmpty(i.Default) && Normalize(i, i.Default, out var why) is null) errors.Add($"Run input '{i.Name}': the default {why}.");
        }
        foreach (var d in inputs.GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) errors.Add($"Run input '{d.Key}' is defined twice.");
        return errors;
    }

    /// <summary>The value in its canonical text form (numbers invariant, dates yyyy-MM-dd), or null with the reason.</summary>
    public static string? Normalize(RunInput i, string value, out string why)
    {
        why = "";
        var v = value.Trim();
        switch (i.Type)
        {
            case RunInputType.Number:
                if (decimal.TryParse(v, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d)) return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
                why = "must be a number"; return null;
            case RunInputType.Date:
                if (DateTime.TryParseExact(v, ["yyyy-MM-dd", "dd/MM/yyyy"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt)) return dt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                why = "must be a date (yyyy-MM-dd)"; return null;
            case RunInputType.Choice:
                var c = i.Choices.FirstOrDefault(x => string.Equals(x, v, StringComparison.OrdinalIgnoreCase));
                if (c is not null) return c;
                why = $"must be one of: {string.Join(", ", i.Choices)}"; return null;
            default:
                if (v.Length <= 500) return v;
                why = "is longer than 500 characters"; return null;
        }
    }

    /// <summary>Run parameters from the form values: defaults fill gaps; every problem is listed.</summary>
    public static Dictionary<string, string> Resolve(IReadOnlyList<RunInput> inputs, IReadOnlyDictionary<string, string>? values, out List<string> errors)
    {
        errors = [];
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in inputs)
        {
            var given = values is not null && values.TryGetValue(i.Name, out var raw) && !string.IsNullOrWhiteSpace(raw) ? raw : i.Default;
            if (string.IsNullOrWhiteSpace(given)) { if (i.Required) errors.Add($"{(string.IsNullOrWhiteSpace(i.Label) ? i.Name : i.Label)} is required."); continue; }
            var n = Normalize(i, given, out var why);
            if (n is null) errors.Add($"{(string.IsNullOrWhiteSpace(i.Label) ? i.Name : i.Label)} {why}.");
            else result[i.Name] = n;
        }
        return result;
    }
}


/// <summary>
/// A branch of a pipeline: rows as they are after step AfterStep of the main line (FromBranch null) or of another branch
/// go through this branch's own steps into its own destination. Lookup and Union steps in a branch can read another
/// branch's output (OtherSource.BranchId), which is how branches join again.
/// </summary>
public sealed class PipelineBranch
{
    /// <summary>OtherSource.BranchId meaning "the main line's output".</summary>
    public static readonly Guid MainId = new("00000000-0000-0000-0000-00000000aa01");

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    /// <summary>Branch this one splits from; null = the main line.</summary>
    public Guid? FromBranch { get; set; }
    /// <summary>Step (of the parent) after which rows are taken; null = right after the column mapping.</summary>
    public Guid? AfterStep { get; set; }
    public List<StepDefinition> Steps { get; set; } = [];
    public PipelineTarget Target { get; set; } = new();
    public bool Enabled { get; set; } = true;
}


public enum ReportFormat { Excel, Pdf }

/// <summary>After each successful run, the rows loaded into the main destination (up to MaxRows) are emailed as a formatted report.</summary>
public sealed class RunReportSettings
{
    public bool Enabled { get; set; }
    public string Recipients { get; set; } = "";
    /// <summary>Report title; blank = the pipeline name.</summary>
    public string Title { get; set; } = "";
    public ReportFormat Format { get; set; } = ReportFormat.Excel;
    public int MaxRows { get; set; } = 1000;
    public const int RowLimit = 20_000;
}
