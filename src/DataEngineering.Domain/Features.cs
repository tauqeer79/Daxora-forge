namespace DataEngineering.Domain;

/// <summary>
/// A registered set of features (offline feature store): the output table of one pipeline, read by entity key. With a
/// timestamp column the table holds every version of each entity's values, and training sets join it point-in-time.
/// </summary>
public sealed class FeatureSet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public Guid PipelineId { get; set; }
    public string PipelineName { get; set; } = "";
    public Guid? ProjectId { get; set; }
    /// <summary>Output columns that identify the entity (customer_id, …).</summary>
    public List<string> EntityKeys { get; set; } = [];
    /// <summary>Output column holding when each version became known; null when the table holds current values only.</summary>
    public string? TimestampColumn { get; set; }
    public List<string> Features { get; set; } = [];
    public string Owner { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string UpdatedBy { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
