namespace DataEngineering.Domain.Ir;

// ETL-IR v1: the engine-neutral, versioned description inside a .pipeline package.
// AI and designers produce PipelineDefinition; only the compiler produces these records;
// only the Runtime agent executes them.

public static class IrInfo
{
    public const string Format = "bi-de-pipeline";
    public const string Version = "1.5";
}

public sealed record PackageManifest(
    string Format,
    string IrVersion,
    Guid PipelineId,
    string PipelineName,
    int Version,
    DateTimeOffset CompiledAt,
    string CompiledBy,
    string CompilerVersion,
    IReadOnlyDictionary<string, string> FileHashes);

public sealed record IrSource(Guid ConnectionId, string ConnectorKey, string ConnectionName, string ObjectPath, string? Query = null);

public sealed record IrColumn(
    int Ordinal,
    string SourceName,
    string SourceType,
    string TargetName,
    ColumnType TargetType,
    bool Nullable,
    string? Format,
    bool Trim,
    OnConversionError OnError,
    bool IsKey = false,
    CanonicalType? SourceCanonical = null);

public sealed record IrTarget(
    Guid ConnectionId,
    string ConnectorKey,
    string ConnectionName,
    string Schema,
    string Table,
    WriteMode WriteMode,
    bool CreateIfMissing,
    bool Reconcile = true,
    IReadOnlyList<string>? ReconcileColumns = null,
    bool ReconcileFailOnMismatch = false);

public sealed record IrStep(string Id, string Kind, string Name, IReadOnlyList<string> DependsOn);

/// <summary>Mode "Full" or "Incremental". Incremental names the target watermark column; Upsert names the key columns.</summary>
public sealed record IrLoadPolicy(string Mode, string? WatermarkColumn = null, IReadOnlyList<string>? KeyColumns = null, bool ChangeHistory = false, int LookbackMinutes = 0);

/// <summary>pipeline.json</summary>
public sealed record IrPipeline(
    Guid PipelineId,
    string Name,
    int Version,
    IrSource Source,
    IrTarget Target,
    IReadOnlyList<IrStep> Steps,
    IrLoadPolicy Load)
{
    public bool RequireAccountedRows { get; init; }
    public bool CaptureWarehouseSchema { get; init; }
}

/// <summary>transformations.json</summary>
/// <summary>Columns = source mapping; Steps run after it in order; Output = final schema written to the target.</summary>
public sealed record IrTransformations(IReadOnlyList<IrColumn> Columns, IReadOnlyList<StepDefinition>? Steps = null, IReadOnlyList<IrOutputColumn>? Output = null);

public sealed record IrOutputColumn(string Name, ColumnType Type, bool Nullable);

/// <summary>lineage.json: one edge per target column, listing every operation applied on the way.</summary>
public sealed record IrLineageEdge(string From, string To, IReadOnlyList<string> Operations);

public sealed record IrLineage(IReadOnlyList<IrLineageEdge> Edges);

/// <summary>runtime.json</summary>
public sealed record IrRuntime(int BatchSize, int CommandTimeoutSeconds, int MaxRejectedSamples, int MaxRetries = 0, int RetryDelaySeconds = 30);

/// <summary>validation.json: checks done at compile time and checks the agent must repeat before writing.</summary>
public sealed record IrValidation(IReadOnlyList<string> CompileChecks, IReadOnlyList<string> PreflightChecks);

/// <summary>A source column as the design saw it; Mapped means the pipeline reads it.</summary>
public sealed record IrSourceColumn(string Name, string Type, CanonicalType? Canonical, bool Mapped, bool? Nullable = null, int? Length = null, bool Key = false);

/// <summary>quality.json (IR 1.3): quality rules on the output, the drift policy and the expected source schema.</summary>
public sealed record IrQuality(IReadOnlyList<QualityRule> Rules, DriftPolicy DriftPolicy, IReadOnlyList<IrSourceColumn> ExpectedSource)
{
    public static readonly IrQuality None = new([], DriftPolicy.FailOnBreaking, []);
}

/// <summary>
/// indatabase.json (IR 1.4): the whole pipeline as one SELECT run by the destination database (INSERT … SELECT in the
/// load transaction). Present only when the design asked for it and every part translates exactly; "{wm}" is the
/// committed watermark. Agents older than 1.4 ignore it and process the rows themselves, with the same result.
/// </summary>
public sealed record IrInDatabase(string Dialect, string Select, IReadOnlyList<string> Columns, string CountSource, string? RequiredCheck,
    bool FailOnRequired, string? WatermarkMax, IReadOnlyList<string> Notes);

public sealed record IrPackage(
    PackageManifest Manifest,
    IrPipeline Pipeline,
    IrTransformations Transformations,
    IrLineage Lineage,
    IrRuntime Runtime,
    IrValidation Validation,
    IrQuality? Quality = null,
    IrInDatabase? InDatabase = null,
    IReadOnlyList<IrBranch>? Branches = null);

/// <summary>
/// branches.json (IR 1.x, optional): a branch takes the rows after <c>SplitAfter</c> enabled steps of its parent
/// (main line when <c>FromBranch</c> is null), runs its own steps and loads its own target. Listed in run order.
/// </summary>
public sealed record IrBranch(Guid Id, string Name, Guid? FromBranch, int SplitAfter, IReadOnlyList<StepDefinition> Steps, IrTarget Target,
    IReadOnlyList<IrOutputColumn> Output, IReadOnlyList<string>? KeyColumns, IReadOnlyList<IrColumnInput> Input);

/// <summary>A column entering a branch (name, type and nullability at the split point).</summary>
public sealed record IrColumnInput(string Name, ColumnType Type, bool Nullable);
