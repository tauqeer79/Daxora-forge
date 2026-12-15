namespace DataEngineering.Domain;

public sealed record WarehouseSourceColumn(string SourceName, string BusinessName, string Description, string Role, string Aggregation)
{
    public string? DescriptionSource { get; init; }
    public string? CalendarTable { get; init; }
    public string? CalendarJoin { get; init; }
    public string? MeasurementContext { get; init; }
}
public sealed record WarehouseDatasetSemantics(Guid ModelId, string BusinessName, string Description, string Role,
    string Grain, List<WarehouseSourceColumn> SourceColumns)
{
    public string? DescriptionSource { get; init; }
    public string? FactPattern { get; init; }
    public string? FactPatternEvidence { get; init; }
    public IReadOnlyList<string> DeclaredSourceKey { get; init; } = [];
    public IReadOnlyList<WarehouseRelationship> Relationships { get; init; } = [];
    public WarehouseOrphanPolicy? OrphanPolicy { get; init; }
}
public sealed record WarehouseRelationship(string TargetSource, IReadOnlyList<ForeignKeyMember> Members, string Cardinality,
    long? ComparedDistinct, long? MatchedDistinct, bool CompleteEvidence)
{
    public bool Recursive { get; init; }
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
public sealed record PublishedWarehouseManifest(int ContractVersion, Guid RunId, Guid PipelineId, int PipelineVersion,
    string PackageSha256, DateTimeOffset? CompletedAt, string SourceObject, string DestinationSchema, string DestinationTable,
    WarehouseDatasetSemantics Semantics, IReadOnlyList<PublishedWarehouseColumn> OutputColumns, long RowsRead, long RowsWritten,
    long RowsRejected, double? QualityScore, bool? Reconciled)
{
    public IReadOnlyList<PublishedQualityCheck> QualityChecks { get; init; } = [];
    public DeclaredSchema? DestinationCatalog { get; init; }
    public string LoadMode { get; init; } = "";
    public string? Watermark { get; init; }
    public string? WatermarkColumn { get; init; }
}
