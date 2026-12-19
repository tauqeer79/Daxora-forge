namespace DataEngineering.Domain;

public sealed record WarehouseSourceColumn(string SourceName, string BusinessName, string Description, string Role, string Aggregation)
{
    public string? DescriptionSource { get; init; }
    public string? TextPreparation { get; init; }
    public long? ObservedPaddedRows { get; init; }
    public string? CalendarTable { get; init; }
    public string? CalendarJoin { get; init; }
    public string? MeasureIdentity { get; init; }
    public string? MeasurementContext { get; init; }
    /// <summary>Advisory ISO currency explicitly labelled on a numeric source measure. Does not enable conversions or aggregation.</summary>
    public string? CurrencyCodeHint { get; init; }
    public IReadOnlyList<string> AggregationContextSources { get; init; } = [];
    public string? DateRole { get; init; }
}
public sealed record WarehouseProfileFinding(string Kind, IReadOnlyList<string> SourceColumns, long Count, string CountUnit,
    long ProfiledRows, bool CompleteProfile, string RecommendedAction);

public sealed record WarehouseOperationalAdvice(string Refresh, string RefreshReason, string Preparation, string Aggregation);

public sealed record SummaryMeasure(string Identity,string Source,string Output,string Function,string Rollup,
    string? Numerator=null,string? Denominator=null,string? DetailColumn=null)
{
    public MeasureFormula? Calculation {get;init;}
}
public sealed record SummaryMapping(int Version,string DetailTable,string DetailGrain,string TimeLevel,
    IReadOnlyList<string> Dimensions,IReadOnlyList<string> FilterColumns,IReadOnlyList<string> ValidRollups,
    IReadOnlyList<SummaryMeasure> Measures,string Limitation,string? DetailDate=null,string? PeriodColumn=null,string? DetailSource=null,string Execution="Pipeline")
{
    // Signed into a generated refresh only. Always refers to an immutable physical release.
    public Guid? PriorSnapshot {get;init;}
}
// Sources in one family are alternative presentations of the same observations.
public sealed record AnalyticalSourcePolicy(int Version,string DetailTable,string DetailGrain,
    IReadOnlyList<string> AlternativeTables,IReadOnlyList<string> RelatedFacts,
    string CombinationRule="Choose one family member per measure. Preaggregate related facts independently at a compatible grain. Never add overlapping totals.");
public sealed record WarehouseDatasetSemantics(Guid ModelId, string BusinessName, string Description, string Role,
    string Grain, List<WarehouseSourceColumn> SourceColumns)
{
    public string? DescriptionSource { get; init; }
    public WarehouseOperationalAdvice? OperationalAdvice { get; init; }
    public IReadOnlyList<WarehouseProfileFinding> ProfileFindings { get; init; } = [];
    public AnalyticalSourcePolicy? SourcePolicy { get; init; }
    public SummaryMapping? Summary { get; init; }
    public string? FactPattern { get; init; }
    public string? FactPatternEvidence { get; init; }
    public ConstraintCatalogCoverage SourceConstraintCoverage { get; init; }
    public string? CatalogNote { get; init; }
    public IReadOnlyList<string> DeclaredSourceKey { get; init; } = [];
    public IReadOnlyList<WarehouseRelationship> Relationships { get; init; } = [];
    public WarehouseOrphanPolicy? OrphanPolicy { get; init; }
}
public sealed record WarehouseRelationship(string TargetSource, IReadOnlyList<ForeignKeyMember> Members, string Cardinality,
    long? ComparedDistinct, long? MatchedDistinct, bool CompleteEvidence)
{
    public bool Recursive { get; init; }
    public IReadOnlyList<ForeignKeyMember> DestinationMembers { get; init; } = [];
    public string DestinationConstraintState { get; init; } = "Unknown";
    public string? DestinationConstraintName { get; init; }
    public long? ComparedRows { get; init; }
    public long? NullRows { get; init; }
    public long? OrphanRows { get; init; }
    public string? PublishedTarget { get; init; }
    public string? PublishedForeignKey { get; init; }
    public string? PublishedTargetKey { get; init; }
}
public sealed record PublishedQualityCheck(string Name, string Kind, string Severity, long Checked, long Failed, bool Passed);
public sealed record PublishedWarehouseColumn(string Name, string CanonicalType, bool Nullable,
    IReadOnlyList<string> Sources, IReadOnlyList<string> Operations);
public sealed record WarehousePeriodControl(string Period, long Rows, long NonNull, string KeyChecksum, string? Total);
public sealed record PublishedWarehouseManifest(int ContractVersion, Guid RunId, Guid PipelineId, int PipelineVersion,
    string PackageSha256, DateTimeOffset? CompletedAt, string SourceObject, string DestinationSchema, string DestinationTable,
    WarehouseDatasetSemantics Semantics, IReadOnlyList<PublishedWarehouseColumn> OutputColumns, long RowsRead, long RowsWritten,
    long RowsRejected, double? QualityScore, bool? Reconciled)
{
    public string? ControlMeasure { get; init; }
    public IReadOnlyList<WarehousePeriodControl>? PeriodControls { get; init; }
    public string[] SnapshotKeys { get; init; } = [];
    public int PatchDepth { get; init; }
    // Set only by the publisher. Older receipts continue to use the bounded view chain.
    public Guid? PatchBaseVersion { get; init; }
    public long? PatchRows { get; init; }
    public bool RecentOnly { get; init; }
    public long? HistoricalRepairRows { get; init; }
    public long? StagingCopyRows { get; init; }
    public long? InventoryRowsScanned { get; init; }
    public long? DeltaWrites { get; init; }
    public Guid? BranchId { get; init; }
    public string? StartedAfter { get; init; }
    public long QuarantinedRows { get; init; }
    public double? ExecutionSeconds { get; init; }
    public long? AgentPeakMemoryMb { get; init; }
    public IReadOnlyList<PublishedQualityCheck> QualityChecks { get; init; } = [];
    public DeclaredSchema? DestinationCatalog { get; init; }
    public string LoadMode { get; init; } = "";
    public string? Watermark { get; init; }
    public string? WatermarkColumn { get; init; }
}

public sealed record PublishedReferenceCheck(string Source, string Target, IReadOnlyList<ForeignKeyMember> Members,
    long ComparedRows, long? OrphanRows, long NullRows, long DistinctKeys, long MatchedKeys);
public sealed record PublishedWarehouse(int ContractVersion, Guid PublicationId, Guid ModelId, Guid ExecutionId,
    DateTimeOffset ValidatedAt, IReadOnlyList<PublishedWarehouseManifest> Tables,
    IReadOnlyList<PublishedReferenceCheck> ReferenceChecks)
{
    public DateTimeOffset? RequestedAt { get; init; }
    public Guid? PreviousPublicationId { get; init; }
    public string? ReleaseSchema { get; init; }
    /// <summary>Immutable physical release backing this version when native row equality was proved for every table.</summary>
    public string? SharedSnapshotSchema { get; init; }
}
