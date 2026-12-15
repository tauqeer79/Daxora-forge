namespace DataEngineering.Domain;

/// <summary>What a saved connection may be used for. Sources and destinations stay separate concepts.</summary>
[Flags]
public enum ConnectionRole
{
    None = 0,
    Source = 1,
    Destination = 2,
    Both = Source | Destination
}

/// <summary>
/// A saved connection. Non-secret settings live in <see cref="Settings"/>; the single secret
/// (password, token, API key) is stored only in protected form and never leaves the server.
/// </summary>
public sealed class Connection
{
    /// <summary>Workspace this item belongs to; null means shared with everyone who has the role to see it.</summary>
    public Guid? ProjectId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>Key of the connector plugin, e.g. "sqlserver". Not an enum, so new plugins need no domain change.</summary>
    public string ConnectorKey { get; set; } = "";

    public ConnectionRole Role { get; set; } = ConnectionRole.Source;
    public Dictionary<string, string> Settings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Encrypted secret (Data Protection payload). Null when the connector needs no secret.</summary>
    public string? ProtectedSecret { get; set; }

    public bool IsDisabled { get; set; }
    public Guid OwnerId { get; set; }
    public string OwnerName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? LastTestedAt { get; set; }
    public bool? LastTestSucceeded { get; set; }
    public string? LastTestMessage { get; set; }

    /// <summary>A destination database can be read back too (its loaded tables feed charts, aggregates and later pipelines); whether the connector can read is checked when it is opened.</summary>
    public bool CanRead => Role.HasFlag(ConnectionRole.Source) || Role.HasFlag(ConnectionRole.Destination);
    public bool CanWrite => Role.HasFlag(ConnectionRole.Destination);
}
