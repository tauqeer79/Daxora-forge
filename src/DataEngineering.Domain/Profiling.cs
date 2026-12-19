namespace DataEngineering.Domain;

[Flags]
public enum ColumnFlags
{
    None = 0,
    PrimaryKeyCandidate = 1,
    Identifier = 2,
    Code = 4,
    Measure = 8,
    Dimension = 16,
    Date = 32,
    /// <summary>Looks like personal data (email, phone, ID numbers, names). Its values are never sent to the LLM.</summary>
    Sensitive = 64,
    Constant = 128,
}

public sealed record ValueCount(string Value, long Count);

public sealed class ColumnProfile
{
    public int Ordinal { get; set; }
    public string Name { get; set; } = "";
    public string SourceType { get; set; } = "";
    public ColumnType Type { get; set; } = ColumnType.Text();
    public string TypeEvidence { get; set; } = "";
    public long NonNull { get; set; }
    public long Nulls { get; set; }
    public double NullPct { get; set; }
    public long Distinct { get; set; }

    /// <summary>True when distinct values exceeded the tracking cap; Distinct is then a lower bound.</summary>
    public bool DistinctCapped { get; set; }
    public bool Unique { get; set; }
    public int ObservedDecimalScale { get; set; }
    public long IntegerTextRows { get; set; }
    public long IsoDateTextRows { get; set; }
    public long BlankTextRows { get; set; }
    public long PaddedTextRows { get; set; }
    public long CategoryCaseVariantRows { get; set; }
    public long Unconvertible { get; set; }
    public string? Min { get; set; }
    public string? Max { get; set; }
    public double? Mean { get; set; }
    public double? StdDev { get; set; }
    public int? MinLength { get; set; }
    public int? MaxLength { get; set; }
    public long Outliers { get; set; }
    public List<ValueCount> TopValues { get; set; } = [];
    public ColumnFlags Flags { get; set; }

    /// <summary>A hashed set of distinct values is stored for relationship evidence.</summary>
    public bool HasValueSet { get; set; }

    public bool Is(ColumnFlags f) => (Flags & f) == f;
}

public sealed record DeclaredColumn(string Name, string Type, int MaxLength, int Precision, int Scale, bool Nullable)
{
    public string? Description { get; init; }
}
public sealed record IndexMember(string Name, int Ordinal, bool Included);
public sealed record CatalogIndex(string Name, bool Primary, bool Unique, bool UniqueConstraint, bool Disabled, string? Filter, List<IndexMember> Columns);
public sealed record ForeignKeyMember(string Source, string Target);
public sealed record CatalogForeignKey(string Name, string TargetPath, bool Disabled, bool Untrusted, List<ForeignKeyMember> Columns);
public enum ConstraintCatalogCoverage { Unknown, VisibleCatalog, Unavailable }
public sealed record DeclaredSchema(List<DeclaredColumn> Columns, List<CatalogIndex> Indexes, List<CatalogForeignKey> ForeignKeys)
{
    public string? Description { get; init; }
    public ConstraintCatalogCoverage ConstraintCoverage { get; init; }
    public IReadOnlyList<string> PrimaryColumns() => Indexes.SingleOrDefault(i => i.Primary && !i.Disabled)?.Columns
        .Where(c => !c.Included && c.Ordinal > 0).OrderBy(c => c.Ordinal).Select(c => c.Name).ToArray() ?? [];
}

public sealed record PairSignature(string First, string Second, long NonNullRows, ulong[] Forward, ulong[] Reverse);
public sealed record CompositeLink(string Source, string Target, List<ForeignKeyMember> Columns, long ComparedRows, long NullRows, long DistinctTuples, long MatchedTuples, bool SourceUnique)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid DecisionId => new(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { Source, Target, Columns })).AsSpan(0, 16));
    public string? DeclaredConstraint { get; init; }
    public long? OrphanRows { get; init; }
    public string ReviewBasis => DistinctTuples == 0 ? "No non-null tuples"
        : MatchedTuples != DistinctTuples || OrphanRows > 0 ? "Unmatched tuples"
        : DeclaredConstraint is not null ? "Declared foreign key"
        : DistinctTuples < 3 ? "Insufficient distinct tuples"
        : SourceUnique ? "One-to-one direction needs review"
        : "Complete tuple coverage";
    public bool CanAccept => Columns.Count >= 2 && DistinctTuples >= (DeclaredConstraint is null ? 3 : 1)
        && MatchedTuples == DistinctTuples && !(OrphanRows > 0);
    public RelationshipStatus Status { get; set; } = RelationshipStatus.Proposed;
}

public sealed class ObjectProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConnectionId { get; set; }
    public string ConnectionName { get; set; } = "";
    public string ConnectorKey { get; set; } = "";
    public string ObjectPath { get; set; } = "";
    public DateTimeOffset ProfiledAt { get; set; } = DateTimeOffset.UtcNow;
    public string ProfiledBy { get; set; } = "";
    public long RowsScanned { get; set; }

    /// <summary>True when every row was read; otherwise statistics describe the first RowsScanned rows.</summary>
    public bool IsComplete { get; set; }
    public List<PairSignature> PairSignatures { get; set; } = [];
    public List<string[]> ObservedCompositeKeys { get; set; } = [];
    public DeclaredSchema? DeclaredSchema { get; set; }
    public string? CatalogNote { get; set; }
    public long? RowCountEstimate { get; set; }
    public long DuplicateRows { get; set; }
    public long? DuplicateRowsChecked { get; set; }
    public double DuplicatePct { get; set; }
    public double Seconds { get; set; }
    public List<ColumnProfile> Columns { get; set; } = [];

    public string Key => $"{ConnectionId:N}|{ObjectPath}";
}

// ------------------------------------------------------------------ models

public enum ModelStyle { Star, Snowflake, Normalized, Denormalized, CuratedViews, MaterializedTables, AggregateLayer, Hybrid }

public enum EntityRole { Fact, Dimension, Bridge, Reference, Staging }

public enum ColumnSemantic { Identifier, ForeignKey, Measure, Attribute, Date, Code, Text, Flag }

public enum AggregationKind { None, Sum, Count, CountDistinct, Avg, Min, Max }

public enum RelationshipStatus { Proposed, Accepted, Rejected }

public enum RelationshipOrigin { Profiling, AI, Manual }

public enum Cardinality { ManyToOne, OneToOne, OneToMany, ManyToMany, Unknown }

/// <summary>Deterministic facts behind a relationship. Computed from stored value sets, never from the LLM.</summary>
public sealed class RelationshipEvidence
{
    public string? DeclaredConstraint { get; set; }
    public bool TypeCompatible { get; set; }
    public string TypeNote { get; set; } = "";
    public long? ComparedRows { get; set; }
    public long? OrphanRows { get; set; }
    public long? NullRows { get; set; }
    public long FromDistinct { get; set; }
    public long Matched { get; set; }
    public double Coverage { get; set; }
    public long Orphans { get; set; }
    public bool ToUnique { get; set; }
    public bool FromUnique { get; set; }
    public bool AmbiguousIdentity { get; set; }
    public double FromNullPct { get; set; }
    public double NameScore { get; set; }
    public Cardinality Cardinality { get; set; }

    /// <summary>False when either profile was sampled. Coverage can overestimate or underestimate population coverage.</summary>
    public bool Exact { get; set; }
    public DateTimeOffset ComputedAt { get; set; } = DateTimeOffset.UtcNow;

    public const double AcceptCoverage = 0.9;
    public bool Sufficient => TypeCompatible && ToUnique && Coverage >= AcceptCoverage;

    public string Summary =>
        $"{Coverage:P1} of {FromDistinct:N0} distinct values found ({Orphans:N0} orphans); target {(ToUnique ? "unique" : "NOT unique")}; " +
        $"{Cardinality}; nulls {FromNullPct:P1}; types {(TypeCompatible ? "compatible" : "incompatible")}{(Exact ? "" : "; sampled rows")}";
}

public sealed class ModelColumn
{
    public string? DeclinedPreparation { get; set; }
    public string? ApprovedPreparation { get; set; }
    public bool NameReviewed { get; set; }
    public bool SemanticReviewed { get; set; }
    public bool AggregationReviewed { get; set; }
    public bool ConfirmedRowAmount { get; set; }
    public string SourceName { get; set; } = "";
    public string FriendlyName { get; set; } = "";
    public string DescriptionSource { get; set; } = "";
    public string? MeasurementContext { get; set; }
    public ColumnSemantic Semantic { get; set; } = ColumnSemantic.Attribute;
    public AggregationKind Aggregation { get; set; }
    public bool Include { get; set; } = true;
    public string Description { get; set; } = "";
    public string? AiReasoning { get; set; }
    public double? AiConfidence { get; set; }
    public string? AiFriendlyName { get; set; }
    public ColumnSemantic? AiSemantic { get; set; }
    public AggregationKind? AiAggregation { get; set; }
}

public enum WarehouseRefresh { Default, Replace, Upsert, IncrementalUpsert, IncrementalAppend, ChangeCapture }

public sealed record GuidedClean(Guid Id, string Source, string Operation, string? Find=null, string? Replacement=null, bool Enabled=true);

public sealed class ModelEntity
{
    public List<GuidedClean> Cleaning { get; set; } = [];
    public bool BusinessNameReviewed { get; set; }
    public bool RoleReviewed { get; set; }
    public bool GrainReviewed { get; set; }
    public WarehouseRefresh Refresh { get; set; }
    public string? WatermarkSource { get; set; }
    public string RefreshReason { get; set; } = "";
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConnectionId { get; set; }
    public string ObjectPath { get; set; } = "";
    public Guid ProfileId { get; set; }
    public string FriendlyName { get; set; } = "";
    public EntityRole Role { get; set; } = EntityRole.Dimension;
    public string Grain { get; set; } = "";
    public string Description { get; set; } = "";
    public string DescriptionSource { get; set; } = "";
    public string? AiDescription { get; set; }
    public MeasureFormula[] SuggestedMeasures {get;set;}=[];
    public WarehouseOperationalAdvice? OperationalAdvice { get; set; }
    public List<WarehouseProfileFinding> ProfileFindings { get; set; } = [];
    public string? FactPattern { get; set; }
    public string? FactPatternEvidence { get; set; }
    public string RoleReason { get; set; } = "";
    /// <summary>Load as history (SCD Type 2): changed rows get a new version instead of overwriting. Off until a person turns it on.</summary>
    public bool KeepHistory { get; set; }
    /// <summary>Why history is recommended for this dimension (measured from the profile), or empty.</summary>
    public string HistoryReason { get; set; } = "";
    public string? AiReasoning { get; set; }
    public double? AiConfidence { get; set; }
    public EntityRole? AiRole { get; set; }
    public string? AiName { get; set; }
    public string? AiGrain { get; set; }
    public List<ModelColumn> Columns { get; set; } = [];
}

public sealed class ModelRelationship
{
    public IReadOnlyList<ForeignKeyMember> JoinColumns { get; init; } = [];
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FromEntityId { get; set; }
    public string FromColumn { get; set; } = "";
    public Guid ToEntityId { get; set; }
    public string ToColumn { get; set; } = "";
    public RelationshipOrigin Origin { get; set; }
    public RelationshipStatus Status { get; set; } = RelationshipStatus.Proposed;
    public RelationshipEvidence? Evidence { get; set; }
    public double Confidence { get; set; }
    public string? AiReasoning { get; set; }
    public double? AiConfidence { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>Required to accept a relationship whose evidence is insufficient.</summary>
    public string? OverrideReason { get; set; }
}

public enum WarehouseTextPolicy { Preserve, TrimDescriptiveText }

public enum WarehouseOrphanPolicy { Defer, Quarantine, Strict, UnknownMember }

public sealed record SummarySelection(Guid EntityId, string[] Dimensions, string[] Levels)
{
    public MeasureFormula[] Formulas {get;init;}=[];
}
public sealed record AnalyticalPreferences(string Usage, List<SummarySelection> Selections)
{
    public bool ApproveDetailLoss {get;init;}
}
public sealed record WarehouseGraphBinding(Guid PipelineId, int Version, string PackageHash, Guid[] GuidedSteps);
public sealed class DataModel
{
    public Dictionary<Guid,WarehouseGraphBinding> GraphBindings { get; set; } = [];
    public AnalyticalPreferences? Analytics { get; set; }
    public WarehouseTextPolicy? TextPolicy { get; set; }
    public bool IncludeCalendar { get; set; }
    public WarehouseOrphanPolicy? OrphanPolicy { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public ModelStyle Style { get; set; } = ModelStyle.Star;
    public string StyleReason { get; set; } = "";
    public string? AiStyle { get; set; }
    public string? AiStyleReasoning { get; set; }
    public List<ModelEntity> Entities { get; set; } = [];
    public List<CompositeLink> CompositeCandidates { get; set; } = [];
    public List<ModelRelationship> Relationships { get; set; } = [];
    public List<string> QualityConcerns { get; set; } = [];
    public Guid OwnerId { get; set; }
    public string OwnerName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? LastAnalysisJob { get; set; }
    public DateTimeOffset? AiAnalyzedAt { get; set; }
    public string? AiModel { get; set; }
    public List<string> AiNotes { get; set; } = [];
    public bool AiSampleValuesShared { get; set; }
}
