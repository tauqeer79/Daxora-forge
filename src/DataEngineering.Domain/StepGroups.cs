namespace DataEngineering.Domain;

/// <summary>
/// A reusable, named set of pipeline steps (like an Alteryx macro). Inserting it copies the steps into a pipeline, tagged
/// with the group and version; when the group changes, pipelines can be updated in one action.
/// </summary>
public sealed class StepGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<StepDefinition> Steps { get; set; } = [];
    /// <summary>Raised every time the steps change.</summary>
    public int Version { get; set; } = 1;
    public string CreatedBy { get; set; } = "";
    public string UpdatedBy { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
