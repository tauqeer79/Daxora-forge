namespace DataEngineering.Domain.Ai;

// Data Intelligence Package: the only thing the LLM sees. Metadata, statistics, deterministic
// relationship evidence and (optionally) a few representative values. Never whole datasets,
// never values from columns flagged Sensitive.

public sealed record DipColumn(
    string Name,
    string Type,
    double NullPct,
    long Distinct,
    bool Unique,
    string? Min,
    string? Max,
    double? Mean,
    IReadOnlyList<string> Flags,
    IReadOnlyList<string>? SampleValues)
{
    public string? CatalogDescription { get; init; }
}

public sealed record DipObject(string Name, long RowsProfiled, bool CompleteScan, double DuplicateRowPct, IReadOnlyList<DipColumn> Columns)
{
    public string? CatalogDescription { get; init; }
    public string? RefreshEvidence { get; init; }
    public string? ChangeMarker { get; init; }
    public IReadOnlyList<WarehouseProfileFinding> QualityEvidence { get; init; } = [];
    public IReadOnlyList<string> DeclaredPrimaryKey { get; init; } = [];
}

public sealed record DipRelationship(string From, string To, double Coverage, string Cardinality, bool TargetUnique)
{
    public IReadOnlyList<ForeignKeyMember> Members { get; init; } = [];
    public string? DeclaredConstraint { get; init; }
    public bool Exact { get; init; }
    public long? OrphanRows { get; init; }
    public long? NullRows { get; init; }
    public string? ReviewStatus { get; init; }
}

public sealed record DataIntelligencePackage(
    string Purpose,
    IReadOnlyList<DipObject> Objects,
    IReadOnlyList<DipRelationship> MeasuredRelationships,
    bool SampleValuesIncluded);

// ------------------------------------------------------------------ validated AI output

public sealed record AiTable(string Object, string BusinessName, string Role, string Grain, string Description, double Confidence, string Reasoning)
{
    public MeasureFormula[] SuggestedMeasures {get;init;}=[];
    public WarehouseOperationalAdvice? OperationalAdvice { get; init; }
}

public sealed record AiColumn(string Object, string Column, string FriendlyName, string Semantic, string Aggregation, double Confidence, string Reasoning);

public sealed record AiRelationship(string FromObject, string FromColumn, string ToObject, string ToColumn, double Confidence, string Reasoning);

public sealed record AiAnalysis(
    IReadOnlyList<AiTable> Tables,
    IReadOnlyList<AiColumn> Columns,
    IReadOnlyList<AiRelationship> Relationships,
    IReadOnlyList<string> QualityConcerns,
    string? ModelStyle,
    string? ModelStyleReasoning,
    IReadOnlyList<string> ValidationNotes,
    string Model,
    double Seconds);
