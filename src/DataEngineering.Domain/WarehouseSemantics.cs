namespace DataEngineering.Domain;

public sealed record WarehouseSourceColumn(string SourceName, string BusinessName, string Description, string Role, string Aggregation);
public sealed record WarehouseDatasetSemantics(Guid ModelId, string BusinessName, string Description, string Role,
    string Grain, List<WarehouseSourceColumn> SourceColumns);
public sealed record PublishedWarehouseColumn(string Name, string CanonicalType, bool Nullable,
    IReadOnlyList<string> Sources, IReadOnlyList<string> Operations);
public sealed record PublishedWarehouseManifest(int ContractVersion, Guid RunId, Guid PipelineId, int PipelineVersion,
    string PackageSha256, DateTimeOffset? CompletedAt, string SourceObject, string DestinationSchema, string DestinationTable,
    WarehouseDatasetSemantics Semantics, IReadOnlyList<PublishedWarehouseColumn> OutputColumns, long RowsRead, long RowsWritten,
    long RowsRejected, double? QualityScore, bool? Reconciled);
