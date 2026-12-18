using DataEngineering.Domain;

namespace DataEngineering.Connectors.Abstractions;

/// <summary>
/// What a connector plugin actually implements today. The UI and the compiler read these flags,
/// so a flag is only set once the behaviour exists (no claims ahead of the code).
/// </summary>
[Flags]
public enum ConnectorCapabilities
{
    None = 0,
    ConnectionTest = 1 << 0,
    SchemaDiscovery = 1 << 1,
    Read = 1 << 2,
    Write = 1 << 3,
    Query = 1 << 4,
    BulkRead = 1 << 5,
    BulkWrite = 1 << 6,
    IncrementalRead = 1 << 7,
    Cdc = 1 << 8,
    Transactions = 1 << 9,
    Pushdown = 1 << 10,
    /// <summary>MERGE/upsert on a business key.</summary>
    Upsert = 1 << 11,
    /// <summary>Removes rows by key in the load transaction (applies change-tracking deletes).</summary>
    Delete = 1 << 12,
    /// <summary>Keeps row history (slowly changing dimension type 2).</summary>
    History = 1 << 13,
    /// <summary>Change capture can deliver every change (not only the net change per row): SQL Server CDC.</summary>
    ChangeHistory = 1 << 14,
}

public enum FieldKind { Text, Number, Secret, Boolean, Url, Choice, UploadedFile }

/// <summary>One input on the connection form. The form is generated from these, never hard-coded per connector.</summary>
public sealed record ConnectorField(
    string Key,
    string Label,
    FieldKind Kind,
    bool Required = false,
    string? Default = null,
    string? Placeholder = null,
    string? Help = null,
    IReadOnlyList<string>? Choices = null,
    /// <summary>Show only when another field has a given value, e.g. "auth=SQL Login".</summary>
    string? VisibleWhen = null);

public sealed record ConnectorDescriptor(
    string Key,
    string DisplayName,
    string Category,
    ConnectionRole SupportedRoles,
    ConnectorCapabilities Capabilities,
    IReadOnlyList<ConnectorField> Fields,
    IReadOnlyList<string> FileExtensions,
    string Summary)
{
    public bool IsFileBased => FileExtensions.Count > 0;
    public ConnectorField? SecretField => Fields.FirstOrDefault(f => f.Kind == FieldKind.Secret);
    public bool Supports(ConnectorCapabilities c) => (Capabilities & c) == c;
}

/// <summary>Everything a connector needs for one call. Built server-side; the secret is decrypted only here.</summary>
public sealed class ConnectorContext
{
    public ConnectorContext(IReadOnlyDictionary<string, string> settings, string? secret, TimeSpan timeout)
    {
        Settings = settings;
        Secret = secret;
        Timeout = timeout;
    }

    public IReadOnlyDictionary<string, string> Settings { get; }
    public string? Secret { get; }
    public TimeSpan Timeout { get; }

    public string Get(string key, string fallback = "") =>
        Settings.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;

    public int? GetInt(string key) => int.TryParse(Get(key), out var v) ? v : null;

    public bool GetBool(string key, bool fallback = false) =>
        bool.TryParse(Get(key), out var v) ? v : fallback;
}

public sealed record ConnectionTestResult(bool Success, string Message, string? ServerVersion = null, TimeSpan Elapsed = default);

/// <summary>A discoverable object: a table, view, worksheet, file or dataset.</summary>
public sealed record CatalogObject(
    string Path,
    string Name,
    string Kind,
    string? Container,
    long? RowCount,
    int? ColumnCount);

public sealed record DiscoveryResult(IReadOnlyList<CatalogObject> Objects, bool Truncated, string? Note = null);


public sealed class WarehouseDeltaAudit
{
    // A trim is row-local and idempotent. Do not admit arbitrary text transformations,
    // key mutations, unknown mappings or a clean operation on every column.
    public static bool CanCompareTrimSteps(PipelineDefinition design) =>
        design.Steps.Where(s=>s.Enabled).All(s=>
            s.Kind==StepKind.Clean && s.Trim && s.Case==TextCase.None && s.CleanOptions.Count==0 &&
            string.IsNullOrEmpty(s.Find) && s.Columns.Count>0 &&
            s.Columns.All(name=>design.Columns.Any(c=>c.Include && !c.IsKey && c.TargetName==name &&
                name!=design.WatermarkColumn && c.SourceCanonical==CanonicalType.String &&
                c.TargetType.Type==CanonicalType.String && c.Nullable && c.Format==null)));
    public string? ControlMeasure { get; set; }
    public List<WarehousePeriodControl>? PeriodControls { get; set; }
    public Guid? SparseBaseline { get; set; }
    public bool SparseStage { get; set; }
    public string? FilteredAfter { get; set; }
    public long VerifiedInventoryRows { get; set; }
    public string? Boundary { get; set; }
    public long RepairedRows { get; set; }
    public long StagedRows { get; set; }
}

public interface IWarehouseDelta
{
    Task<long?> CheckDeltaFromAsync(IConnector sourceProvider, ConnectorContext source, ConnectorContext destination,
        PipelineDefinition design, Guid job, Guid? baseline, string? after, CancellationToken ct, WarehouseDeltaAudit? audit = null);
    Task<long?> CheckDeltaAsync(ConnectorContext source, ConnectorContext destination, PipelineDefinition design,
        Guid job, Guid? baseline, string? after, CancellationToken ct);
}

public interface IAtomicWarehousePublisher
{
    Task<PublishedWarehouse> ActivateAsync(ConnectorContext context, string schema, PublishedWarehouse publication, CancellationToken ct);
}

public sealed class WarehouseVersionConflict(string message) : InvalidOperationException(message);

public sealed record WarehouseVersionInfo(Guid Id, DateTimeOffset ValidatedAt, bool Active, long Rows, int Tables, long StorageBytes, bool Retained)
{
    public string? SharedSnapshotSchema { get; init; }
}
public sealed record WarehouseRetentionPolicy(bool Enabled = false, int KeepVersions = 3, int MinimumAgeDays = 30);

public interface IWarehouseVersionCatalog
{
    Task<IReadOnlyList<WarehouseVersionInfo>> VersionsAsync(ConnectorContext context, string schema, Guid model, CancellationToken ct);
    Task<WarehouseRetentionPolicy> RetentionAsync(ConnectorContext context, string schema, Guid model, CancellationToken ct);
    Task SetRetentionAsync(ConnectorContext context, string schema, Guid model, WarehouseRetentionPolicy policy, CancellationToken ct);
    Task RetireAsync(ConnectorContext context, string schema, Guid model, Guid target, Guid expectedActive, CancellationToken ct);
    Task RestoreAsync(ConnectorContext context, string schema, Guid model, Guid target, Guid expectedActive, CancellationToken ct);
}

public interface IWarehousePublicationSink
{
    Task<PublishedWarehouse> StorePublicationAsync(ConnectorContext context, string schema, PublishedWarehouse publication, CancellationToken ct);
}
public interface ICompositeEvidenceSource
{
    Task<CompositeLink?> VerifyCandidateAsync(ConnectorContext context, string source, string target, List<ForeignKeyMember> members, CancellationToken ct, bool includeEmpty = false);
    Task<CompositeLink?> MeasureAsync(ConnectorContext context, string path, CatalogForeignKey key, CancellationToken ct);
}

public interface IDeclaredSchemaSource
{
    Task<DeclaredSchema?> ReadDeclaredSchemaAsync(ConnectorContext context, string objectPath, CancellationToken ct);
}

public interface IConnector
{
    ConnectorDescriptor Descriptor { get; }
    Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct);
    Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct);
}

public interface IConnectorRegistry
{
    IReadOnlyList<ConnectorDescriptor> Descriptors { get; }
    bool TryGet(string key, out IConnector connector);
    IConnector Get(string key);
}

public sealed class ConnectorRegistry : IConnectorRegistry
{
    private readonly Dictionary<string, IConnector> _byKey;

    public ConnectorRegistry(IEnumerable<IConnector> connectors)
    {
        _byKey = new(StringComparer.OrdinalIgnoreCase);
        foreach (var c in connectors)
        {
            if (!_byKey.TryAdd(c.Descriptor.Key, c))
                throw new InvalidOperationException($"Two connectors registered the key '{c.Descriptor.Key}'.");
        }
        Descriptors = _byKey.Values.Select(c => c.Descriptor).OrderBy(d => d.Category).ThenBy(d => d.DisplayName).ToList();
    }

    public IReadOnlyList<ConnectorDescriptor> Descriptors { get; }

    public bool TryGet(string key, out IConnector connector) => _byKey.TryGetValue(key, out connector!);

    public IConnector Get(string key) =>
        TryGet(key, out var c) ? c : throw new KeyNotFoundException($"No connector plugin is registered for '{key}'.");
}

/// <summary>Limits applied by every connector so one call cannot flood the UI.</summary>
public static class ConnectorLimits
{
    public const int MaxDiscoveredObjects = 10_000;
}

// ------------------------------------------------------------------ data movement (slice 1)

public sealed record SourceColumn(string Name, ColumnType Type, bool Nullable, string NativeType, bool IsTyped);

/// <summary>Forward-only stream of rows. Values are .NET primitives (or strings for untyped files).</summary>
public interface IRowReader : IAsyncDisposable
{
    IReadOnlyList<SourceColumn> Columns { get; }

    /// <summary>True when the source applied ReadOptions.FilterColumn itself (pushdown); otherwise the caller must filter.</summary>
    bool FilterPushedDown { get; }
    IAsyncEnumerable<object?[]> ReadAsync(CancellationToken ct);
}

/// <summary>
/// MaxRows limits previews and samples. FilterColumn/FilterAfter ask for rows where the source column is greater
/// than the value (incremental loads); FilterAfter is already typed (DateTime, long, decimal…).
/// </summary>
public sealed record ReadOptions(long? MaxRows = null, string? FilterColumn = null, object? FilterAfter = null)
{
    public static ReadOptions Limit(long rows) => new(rows);
    public bool HasFilter => FilterColumn is not null && FilterAfter is not null;

    /// <summary>Validated read-only SELECT to read instead of the object.</summary>
    public string? Query { get; init; }

    /// <summary>Predicate generated by SqlTranslator (never user text). The caller re-applies the exact filter.</summary>
    public string? Where { get; init; }

    /// <summary>Native change data capture: read net changes since this version (null: initial full read).</summary>
    public bool ChangeTracking { get; init; }
    public long? ChangesSince { get; init; }
    /// <summary>A stable name for this pipeline's change stream (PostgreSQL: the replication slot).</summary>
    public string? ChangeStream { get; init; }
    /// <summary>The stored position as text (positions that do not fit a number, e.g. SQL Server CDC LSNs).</summary>
    public string? ChangesSinceText { get; init; }
    /// <summary>Every change in order, each with its operation, commit time and sequence (no net-change folding, no deletes applied).</summary>
    public bool ChangeHistory { get; init; }
}

/// <summary>
/// Reader for native change tracking. Each row carries the operation in column <see cref="OperationColumn"/>
/// ('I', 'U' or 'D'); deleted rows carry only their key values. SyncVersion is the version to resume from next time.
/// </summary>
/// <summary>A change stream Daxora ETL keeps on a source (PostgreSQL: a replication slot), as seen on the source.</summary>
public sealed record ChangeStreamInfo(string Name, long RetainedBytes, bool Active, string Position);

/// <summary>Sources whose change capture keeps state on the source itself, which must be watched and cleaned up.</summary>
public interface IChangeStreamAdmin
{
    Task<IReadOnlyList<ChangeStreamInfo>> ListStreamsAsync(ConnectorContext context, CancellationToken ct);
    Task DropStreamAsync(ConnectorContext context, string name, CancellationToken ct);
}

/// <summary>Optional on a change reader: one line for the run log about what it read and what it keeps on the source.</summary>
public interface IChangeDescription
{
    string Describe { get; }
}

public interface IChangeReader : IRowReader
{
    const string OperationColumn = "__de_operation";
    long SyncVersion { get; }
    /// <summary>The position stored as the watermark; the version number unless a reader needs text.</summary>
    string SyncPosition => SyncVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
    bool IsInitialLoad { get; }
    IReadOnlyList<string> KeyColumns { get; }
}

/// <summary>Writers that can remove rows by key inside the same transaction as the load (used by change tracking).</summary>
public interface IKeyDeleteWriter
{
    /// <summary>Keys are in the order of TargetTableSpec.KeyColumns. Applied by CompleteAsync before commit.</summary>
    Task StageDeletesAsync(IReadOnlyList<object?[]> keys, CancellationToken ct);
}

public interface ISourceConnector
{
    Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct);
}

public sealed record TargetColumn(string Name, ColumnType Type, bool Nullable);

public sealed record TargetTableSpec(
    string Schema,
    string Table,
    IReadOnlyList<TargetColumn> Columns,
    WriteMode WriteMode,
    bool CreateIfMissing,
    int BatchSize,
    int CommandTimeoutSeconds,
    IReadOnlyList<string>? KeyColumns = null,
    ReconcileSpec? Reconcile = null,
    CommitFence? Fence = null);

/// <summary>
/// Effectively-once loading. Every attempt of a run carries the run's load key (the first attempt's id, shared by its retries)
/// and an epoch handed out by the control plane when the attempt was leased (later attempts have higher epochs).
/// A writer that supports it keeps a commit ledger in the destination database and, inside the load transaction:
/// locks the fence row for the table, refuses the load when this load key already committed (another attempt did it) or when
/// a newer attempt has committed, and records this attempt with its new watermark in the same transaction as the rows.
/// </summary>
public sealed class CommitFence(Guid pipelineId, Guid loadKey, Guid attemptId, long epoch, string? partition = null)
{
    public Guid PipelineId { get; } = pipelineId;
    public Guid LoadKey { get; } = loadKey;
    public Guid AttemptId { get; } = attemptId;
    public long Epoch { get; } = epoch;
    /// <summary>Backfill partitions of one pipeline load in parallel: each range is fenced on its own.</summary>
    public string? Partition { get; } = partition;
    /// <summary>The watermark this load commits (set by the executor before CompleteAsync); stored in the ledger row.</summary>
    public string? Watermark { get; set; }
    /// <summary>Set by the writer when the ledger was used for this load.</summary>
    public bool Applied { get; set; }

    public string KeyFor(string schema, string table) =>
        $"{PipelineId:N}|{schema}.{table}".ToLowerInvariant() + (Partition is null ? "" : "|" + Partition);
}

/// <summary>One committed load, as recorded in the destination's ledger in the load's own transaction.</summary>
public sealed record LedgerCommit(Guid LoadKey, Guid AttemptId, long Epoch, string? Watermark, long Inserted, long Updated, long Deleted, DateTime CommittedAt);

/// <summary>What the destination ledger knows about a table: the commit of this load (if any) and the newest commit.</summary>
public sealed record LedgerState(LedgerCommit? ThisLoad, LedgerCommit? Latest);

/// <summary>This load was already committed by another attempt; nothing was written by this one.</summary>
public sealed class LoadAlreadyCommittedException(LedgerCommit commit)
    : Exception($"This load was already committed by attempt {commit.AttemptId:N} at {commit.CommittedAt:yyyy-MM-dd HH:mm:ss} UTC; nothing was written again.")
{
    public LedgerCommit Commit { get; } = commit;
}

/// <summary>A newer attempt of this pipeline already committed to this table; this older attempt must not overwrite it.</summary>
public sealed class StaleAttemptException(long mine, long committed)
    : Exception($"A newer run of this pipeline has already committed to this table (epoch {committed} is newer than this attempt's {mine}); this attempt was rolled back so it cannot overwrite newer data.")
{
    public long Mine { get; } = mine;
    public long Committed { get; } = committed;
}

/// <summary>
/// Fault points around a destination commit, for reliability tests (crash right after COMMIT, lost acknowledgement).
/// Nothing is registered in a normal process; the agent registers one only when DAXORA_TEST_FAULT is set.
/// </summary>
public static class LoadFaults
{
    public const string BeforePrepare = "before-prepare";
    public const string BeforeCommit = "before-commit";
    public const string AfterCommit = "after-commit";
    public static Func<string, Task>? Hook { get; set; }
    public static Task AtAsync(string point) => Hook?.Invoke(point) ?? Task.CompletedTask;
}

/// <summary>Targets with a commit ledger: read it before a run, so a retry of a committed load writes nothing.</summary>
public interface IFencedTarget
{
    /// <summary>False where this connector's writer does not keep the ledger (warehouses with other transaction rules).</summary>
    bool Fences { get; }
    Task<LedgerState> ReadLedgerAsync(ConnectorContext context, string schema, string table, CommitFence fence, CancellationToken ct);
}

/// <summary>Destination check inside the load transaction: rows and column totals before vs after, against what was sent.</summary>
public sealed record ReconcileSpec(IReadOnlyList<string> SumColumns, bool FailOnMismatch);

public sealed record ReconcileResult(bool Passed, IReadOnlyList<string> Lines);

/// <summary>
/// Shared reconciliation logic for SQL writers: sums what the writer sent, measures the table with one
/// COUNT/SUM query before the load and again before commit, and compares the difference with the expectation.
/// </summary>
public sealed class TargetReconciler
{
    private readonly ReconcileSpec _spec;
    private readonly int[] _ix;
    private readonly decimal[] _sent;
    private readonly bool[] _overflow;
    public (long Rows, decimal?[] Sums)? Before { get; set; }

    public TargetReconciler(ReconcileSpec spec, IReadOnlyList<TargetColumn> columns)
    {
        _spec = spec;
        _ix = spec.SumColumns.Select(n => columns.ToList().FindIndex(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase))).Where(i => i >= 0).ToArray();
        Columns = _ix.Select(i => columns[i].Name).ToList();
        _sent = new decimal[_ix.Length];
        _overflow = new bool[_ix.Length];
    }

    public IReadOnlyList<string> Columns { get; }
    public bool FailOnMismatch => _spec.FailOnMismatch;

    /// <summary>Adds totals measured in the database (in-database loads send no rows through the agent).</summary>
    public void AddTotals(decimal?[] sums)
    {
        for (var k = 0; k < _sent.Length && k < sums.Length; k++)
            if (sums[k] is { } v && !_overflow[k]) { try { _sent[k] += v; } catch (OverflowException) { _overflow[k] = true; } }
    }

    public void Observe(IReadOnlyList<object?[]> rows)
    {
        foreach (var r in rows)
            for (var k = 0; k < _ix.Length; k++)
            {
                if (r[_ix[k]] is null || _overflow[k]) continue;
                try { _sent[k] += Convert.ToDecimal(r[_ix[k]], System.Globalization.CultureInfo.InvariantCulture); }
                catch (OverflowException) { _overflow[k] = true; }
            }
    }

    /// <summary>SELECT COUNT(*), SUM(a), SUM(b) FROM table, with the dialect's identifier quoting.</summary>
    public string MeasureSql(string table, Func<string, string> quote, string? where = null) =>
        $"SELECT COUNT(*){string.Concat(Columns.Select(c => $", SUM({quote(c)})"))} FROM {table}{(where is null ? "" : " WHERE " + where)}";

    public (long Rows, decimal?[] Sums) Read(System.Data.Common.DbDataReader r)
    {
        var sums = new decimal?[Columns.Count];
        for (var k = 0; k < sums.Length; k++)
            sums[k] = r.IsDBNull(k + 1) ? null : Convert.ToDecimal(r.GetValue(k + 1), System.Globalization.CultureInfo.InvariantCulture);
        return (Convert.ToInt64(r.GetValue(0), System.Globalization.CultureInfo.InvariantCulture), sums);
    }

    /// <summary>
    /// expectedRowDelta: rows the load should have added (Append/Replace/Recreate: rows sent; Upsert: inserted; History: new versions).
    /// compareSums: only when the destination change equals the rows sent (Append, Replace, Recreate).
    /// </summary>
    public ReconcileResult Evaluate((long Rows, decimal?[] Sums) after, long expectedRowDelta, bool compareSums, string modeNote)
    {
        var before = Before ?? (0L, new decimal?[Columns.Count]);
        var lines = new List<string>();
        var ok = true;
        var delta = after.Rows - before.Rows;
        if (delta == expectedRowDelta) lines.Add($"Rows: destination changed by {delta:N0}, as expected ({modeNote}).");
        else { ok = false; lines.Add($"Rows MISMATCH: destination changed by {delta:N0}, expected {expectedRowDelta:N0} ({modeNote})."); }
        for (var k = 0; k < Columns.Count; k++)
        {
            if (!compareSums) { lines.Add($"Total of {Columns[k]}: not compared for {modeNote} (updates change existing rows)."); continue; }
            if (_overflow[k]) { lines.Add($"Total of {Columns[k]}: too large to compare."); continue; }
            var d = (after.Sums[k] ?? 0) - (before.Sums[k] ?? 0);
            // Allow for rounding of floating-point columns.
            var tolerance = Math.Max(0.000001m, Math.Abs(_sent[k]) * 0.0000001m);
            if (Math.Abs(d - _sent[k]) <= tolerance) lines.Add($"Total of {Columns[k]}: {d:N2} loaded = {_sent[k]:N2} sent.");
            else { ok = false; lines.Add($"Total of {Columns[k]} MISMATCH: destination changed by {d:N2}, sent {_sent[k]:N2}."); }
        }
        return new(ok, lines);
    }
}

/// <summary>What the commit did. For plain inserts Inserted equals the rows written.</summary>
public sealed record WriteSummary(long Inserted, long Updated)
{
    public long Deleted { get; init; }
    /// <summary>Destination reconciliation, when the writer supports it and it was asked for.</summary>
    public ReconcileResult? Reconciliation { get; init; }
}

/// <summary>
/// Writes one table. PrepareAsync runs the preflight (exists, compatible, create/truncate/recreate);
/// CompleteAsync commits. Disposing without completing rolls back where the engine supports it.
/// </summary>
public interface ITableWriter : IAsyncDisposable
{
    Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct);
    Task WriteBatchAsync(IReadOnlyList<object?[]> rows, CancellationToken ct);
    Task<WriteSummary> CompleteAsync(CancellationToken ct);
}

/// <summary>
/// A writer that can load from a SELECT run by the same database (in-database pipelines), inside its load transaction.
/// "{wm}" in the SQL is replaced by the committed watermark as a parameter, or by NULL on a first load.
/// </summary>
public interface IInDatabaseWriter
{
    Task<object?> ScalarAsync(string sql, object? watermark, CancellationToken ct);
    /// <summary>INSERT INTO the target (or its stage for upsert/history) SELECT …; returns the rows inserted. Reconciliation totals are taken from the SELECT.</summary>
    Task<long> InsertSelectAsync(string select, IReadOnlyList<string> columns, object? watermark, CancellationToken ct);
}

/// <summary>Writers that can replace one date range of a table (backfills) instead of the whole table.</summary>
public interface IPartitionWriter
{
    /// <summary>Called before PrepareAsync: Replace then deletes only rows with from ≤ column &lt; to, inside the load transaction.</summary>
    void ReplaceRange(string column, DateTime from, DateTime to);
}

public interface ITargetConnector
{
    /// <summary>The DDL type this engine uses for a canonical type (shown in the designer).</summary>
    string NativeTypeFor(ColumnType type);
    Task<ITableWriter> OpenWriterAsync(ConnectorContext context, TargetTableSpec spec, CancellationToken ct);
}

public sealed record PreviewResult(IReadOnlyList<SourceColumn> Columns, IReadOnlyList<object?[]> Rows);

public static class ConnectorExtensions
{
    public static async Task<PreviewResult> PreviewAsync(this ISourceConnector source, ConnectorContext ctx, string objectPath, int rows, CancellationToken ct)
    {
        await using var reader = await source.OpenReaderAsync(ctx, objectPath, ReadOptions.Limit(rows), ct);
        var list = new List<object?[]>(rows);
        await foreach (var row in reader.ReadAsync(ct))
        {
            list.Add(row);
            if (list.Count >= rows) break;
        }
        return new(reader.Columns, list);
    }

    /// <summary>Validates and splits "schema.table"; each part may be bracketed or quoted.</summary>
    /// <summary>
    /// "dbo.Sales" → (dbo, Sales). Names that contain a dot are written in brackets or double quotes:
    /// "[dbo.DubaiLand].[transactions]" or "\"dbo.DubaiLand\".\"transactions\"" → (dbo.DubaiLand, transactions).
    /// </summary>
    public static (string Schema, string Name) SplitObjectPath(string path)
    {
        path = path.Trim();
        var parts = new List<string>();
        var i = 0;
        while (i < path.Length)
        {
            if (path[i] is '[' or '"' or '`')
            {
                var close = path[i] == '[' ? ']' : path[i];
                var sb = new System.Text.StringBuilder();
                i++;
                while (i < path.Length)
                {
                    if (path[i] == close)
                    {
                        if (i + 1 < path.Length && path[i + 1] == close) { sb.Append(close); i += 2; continue; }   // ]] or "" inside a name
                        i++; break;
                    }
                    sb.Append(path[i++]);
                }
                parts.Add(sb.ToString());
                if (i < path.Length && path[i] == '.') i++;
            }
            else
            {
                var dot = path.IndexOf('.', i);
                // An unquoted remainder after the schema keeps its dots as part of the name (old behaviour: split at the first dot).
                if (parts.Count == 1 || dot < 0) { parts.Add(path[i..]); break; }
                parts.Add(path[i..dot]); i = dot + 1;
            }
        }
        if (parts.Count != 2 || parts[0].Length == 0 || parts[1].Length == 0) throw new ArgumentException($"'{path}' is not a schema.table name.");
        return (parts[0], parts[1]);
    }

    /// <summary>The path for a schema and name, in brackets when either part contains a dot (so it splits back correctly).</summary>
    public static string JoinObjectPath(string schema, string name) =>
        schema.Contains('.') || name.Contains('.') ? $"[{schema.Replace("]", "]]")}].[{name.Replace("]", "]]")}]" : $"{schema}.{name}";
}


/// <summary>Writers that widen a text column in the destination when a value is longer than the column (a minor change, logged as a warning).</summary>
public interface ITextWideningWriter
{
    /// <summary>Warnings about columns widened since the last call.</summary>
    IReadOnlyList<string> TakeWideningNotes();
}

/// <summary>Tracks each text column's current length in the destination and works out which columns a batch needs widened.</summary>
public sealed class TextWidths(IReadOnlyList<TargetColumn> columns)
{
    private readonly int?[] _len = columns.Select(c => c.Type.Type == CanonicalType.String && c.Type.Length is > 0 ? c.Type.Length : null).ToArray();
    private static readonly int[] Steps = [100, 255, 500, 1000, 2000, 4000];
    public readonly List<string> Notes = [];

    /// <summary>Columns whose new type is needed for these rows: (index, new type with Length null for unlimited, old length, longest value).</summary>
    public List<(int Index, ColumnType Type, int From, int Longest)> Needed(IReadOnlyList<object?[]> rows)
    {
        var result = new List<(int, ColumnType, int, int)>();
        for (var i = 0; i < _len.Length; i++)
        {
            if (_len[i] is not { } cur) continue;
            var longest = 0;
            foreach (var r in rows) if (i < r.Length && r[i] is string s && s.Length > longest) longest = s.Length;
            if (longest <= cur) continue;
            int? next = Steps.Where(x => x >= longest).Select(x => (int?)x).FirstOrDefault();
            result.Add((i, columns[i].Type with { Length = next }, cur, longest));
            _len[i] = next;
        }
        return result;
    }

    /// <summary>The column's real length in the destination (null = unlimited), when it is already wide enough.</summary>
    public void Set(int index, int? length) => _len[index] = length;

    /// <summary>Reads a length from information_schema-style results: null, 0 or -1 mean unlimited.</summary>
    public static int? Actual(object? v) => v is null or DBNull ? null : Convert.ToInt64(v) is var n && n > 0 && n < int.MaxValue ? (int)n : null;

    public void Note(string column, int from, int longest, ColumnType to) =>
        Notes.Add($"Column {column}: a value of {longest} characters is longer than the destination column ({from}); widened it to {(to.Length is { } n ? n.ToString() : "unlimited")} characters. Update the pipeline's column size to match.");

    public IReadOnlyList<string> Take() { var n = Notes.ToList(); Notes.Clear(); return n; }
}

// ------------------------------------------------------------------ statistics for the execution planner (1.63)

public sealed record SourceIndex(string Name, IReadOnlyList<string> Columns, bool Unique, bool Clustered);

/// <param name="Rows">Rows in the table according to the database's own statistics (not a COUNT).</param>
/// <param name="EstimatedRows">Rows the database's optimizer expects the WHERE clause (or query) to return.</param>
/// <param name="Basis">Where the figures come from, in words, for the plan's labels.</param>
public sealed record SourceStatistics(long? Rows, long? Bytes, IReadOnlyList<SourceIndex> Indexes, long? EstimatedRows, string Basis,
    DateTimeOffset? StatisticsUpdated = null, string? Server = null);

/// <summary>
/// Read-only figures a database already keeps: catalog row counts and sizes, indexes, and its optimizer's estimate
/// for a WHERE clause. Nothing is counted or scanned.
/// </summary>
public interface ISourceStatistics
{
    Task<SourceStatistics> StatisticsAsync(ConnectorContext context, string objectPath, string? query, string? where, CancellationToken ct);
}
