namespace DataEngineering.Domain;

// ------------------------------------------------------------------ data contracts

/// <summary>Draft: written down, not enforced. Active: a save that breaks it is refused. Retired: kept for history only.</summary>
public enum ContractStatus { Draft, Active, Retired }

/// <summary>One column a pipeline promises its consumers.</summary>
public sealed class ContractColumn
{
    public string Name { get; set; } = "";
    public ColumnType Type { get; set; } = ColumnType.Text();
    /// <summary>False: consumers may rely on the column never being empty.</summary>
    public bool Nullable { get; set; } = true;
    public string Description { get; set; } = "";
}

/// <summary>One published version of a contract and what changed in it.</summary>
public sealed class ContractChange
{
    public int Version { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string By { get; set; } = "";
    public string Note { get; set; } = "";
    /// <summary>The version removed, retyped, narrowed or loosened a promised column.</summary>
    public bool Breaking { get; set; }
    public List<string> Changes { get; set; } = [];
}

/// <summary>
/// What a pipeline's output promises the people and systems that read it: its columns, their types and whether they can
/// be empty, an owner, the consumers and a change log. While Active, a pipeline save that would break it is refused until
/// someone publishes a new version with a note.
/// </summary>
public sealed class DataContract
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PipelineId { get; set; }
    public string PipelineName { get; set; } = "";
    public Guid? ProjectId { get; set; }
    public string Owner { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Who reads the output: teams, reports or systems, as free text.</summary>
    public List<string> Consumers { get; set; } = [];
    public ContractStatus Status { get; set; } = ContractStatus.Draft;
    public int Version { get; set; } = 1;
    public List<ContractColumn> Columns { get; set; } = [];
    /// <summary>Optional promise: the output is refreshed at least this often (checked against successful runs).</summary>
    public double? FreshnessHours { get; set; }
    public List<ContractChange> ChangeLog { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string UpdatedBy { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

// ------------------------------------------------------------------ data products

public enum ProductStatus { Draft, Published, Retired }

public sealed class ProductChange
{
    public int Version { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string By { get; set; } = "";
    public string Note { get; set; } = "";
    /// <summary>The outputs (pipeline name and contract version) the version was published with.</summary>
    public List<string> Outputs { get; set; } = [];
}

/// <summary>
/// A named, owned set of pipeline outputs offered to consumers as one unit. Its interface is the outputs' data contracts:
/// a version can be published only when every output has an active contract, and the version records which contract
/// version each output had.
/// </summary>
public sealed class DataProduct
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Business area, e.g. Sales or Finance.</summary>
    public string Domain { get; set; } = "";
    public string Owner { get; set; } = "";
    public Guid? ProjectId { get; set; }
    public List<Guid> PipelineIds { get; set; } = [];
    public List<string> Consumers { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    public ProductStatus Status { get; set; } = ProductStatus.Draft;
    /// <summary>0 until the first version is published.</summary>
    public int Version { get; set; }
    public List<ProductChange> ChangeLog { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string UpdatedBy { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
