namespace DataEngineering.Domain;

/// <summary>One model call through the gateway (or one run's calls, reported by an agent). Prompts and answers are not stored.</summary>
public sealed class LlmUsage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string User { get; set; } = "";
    /// <summary>What asked: ask, explain, prompt-studio, knowledge, pipeline-draft, pipeline run …</summary>
    public string Purpose { get; set; } = "";
    public string Profile { get; set; } = "Default";
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public int Calls { get; set; } = 1;
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    /// <summary>True when the provider did not report tokens and they were estimated (about 4 characters per token).</summary>
    public bool Estimated { get; set; }
    public long Milliseconds { get; set; }
    public bool Ok { get; set; } = true;
    public string? Error { get; set; }
    public int Redactions { get; set; }
    public Guid? RunId { get; set; }
}

public enum PromptOutput { Text, Label, Fields }

/// <summary>A prompt template over a dataset's columns ({{Column}} placeholders), tested in Prompt Studio and usable as a pipeline step.</summary>
public sealed class PromptTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public Guid ConnectionId { get; set; }
    public string ObjectPath { get; set; } = "";
    public string Template { get; set; } = "";
    /// <summary>Optional guidance added to the system prompt (tone, domain rules).</summary>
    public string? Instructions { get; set; }
    public PromptOutput Output { get; set; }
    /// <summary>Label: the allowed labels. Fields: the field names.</summary>
    public List<string> Labels { get; set; } = [];
    /// <summary>The model connection: null = Default, otherwise an LLM profile id.</summary>
    public Guid? ProfileId { get; set; }
    public string OutputName { get; set; } = "ai";
    public string CreatedBy { get; set; } = "";
    public string UpdatedBy { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class KnowledgeDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public long Characters { get; set; }
    public int Chunks { get; set; }
    public string Sha256 { get; set; } = "";
    public string AddedBy { get; set; } = "";
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A searchable set of documents for grounded answers (retrieval-augmented generation).</summary>
public sealed class KnowledgeBank
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>The model connection for answers (and embeddings, when it has an embedding model): null = Default.</summary>
    public Guid? ProfileId { get; set; }
    /// <summary>Embedding model the chunks were embedded with (empty = keyword search only).</summary>
    public string EmbeddedWith { get; set; } = "";
    public List<KnowledgeDocument> Documents { get; set; } = [];
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class KnowledgeChunk
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BankId { get; set; }
    public Guid DocumentId { get; set; }
    public string Document { get; set; } = "";
    public int Index { get; set; }
    public string Text { get; set; } = "";
    public float[]? Vector { get; set; }
}

/// <summary>A project's Git repository: designs are committed to and pulled from a branch (HTTPS with a personal access token).</summary>
public sealed class GitLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The project whose pipelines and scenarios are versioned (null = items outside any project).</summary>
    public Guid? ProjectId { get; set; }
    public string RemoteUrl { get; set; } = "";
    public string Branch { get; set; } = "main";
    /// <summary>Folder inside the repository that holds the designs.</summary>
    public string Folder { get; set; } = "dataforge";
    public string? ProtectedToken { get; set; }
    /// <summary>SSH addresses: the deploy key (private key, encrypted at rest).</summary>
    public string? ProtectedSshKey { get; set; }
    /// <summary>SSH addresses: the server's host key line(s) in known_hosts format; connections to any other key are refused.</summary>
    public string KnownHosts { get; set; } = "";
    public string? LastCommit { get; set; }
    public string? LastPushedBy { get; set; }
    public DateTimeOffset? LastPushAt { get; set; }
    public DateTimeOffset? LastPullAt { get; set; }
    public string UpdatedBy { get; set; } = "";
}

/// <summary>A comment in a discussion about one object (pipeline, aggregate, prompt…). Replies point to the first comment.</summary>
public sealed class Comment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ObjectType { get; set; } = "";
    public string ObjectId { get; set; } = "";
    public string ObjectName { get; set; } = "";
    public Guid? ProjectId { get; set; }
    public Guid? ThreadId { get; set; }
    public string Author { get; set; } = "";
    public string Text { get; set; } = "";
    public List<string> Mentions { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EditedAt { get; set; }
    public string? ResolvedBy { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
}

/// <summary>An item in a user's inbox (mentions and replies).</summary>
public sealed class InboxItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserName { get; set; } = "";
    public string Kind { get; set; } = "";
    public string From { get; set; } = "";
    public string Text { get; set; } = "";
    public string Link { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReadAt { get; set; }
}

public sealed class PluginParam
{
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>column, columns, text, number or choice.</summary>
    public string Type { get; set; } = "text";
    public List<string> Choices { get; set; } = [];
    public string? Default { get; set; }
    public bool Required { get; set; } = true;
    public string? Help { get; set; }
}

/// <summary>A reusable sequence of steps with parameters (${name} placeholders in the step JSON).</summary>
public sealed class PluginStepTemplate
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<PluginParam> Params { get; set; } = [];
    /// <summary>A JSON array of pipeline steps; strings may contain ${param}.</summary>
    public string StepsJson { get; set; } = "[]";
}

/// <summary>An installed plugin: step templates and Python library modules. Templates expand into ordinary, validated steps; no plugin code runs in the server.</summary>
public sealed class Plugin
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string PluginId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public List<PluginStepTemplate> Steps { get; set; } = [];
    public Dictionary<string, string> PythonModules { get; set; } = [];
    public string Sha256 { get; set; } = "";
    public string InstalledBy { get; set; } = "";
    public DateTimeOffset InstalledAt { get; set; } = DateTimeOffset.UtcNow;
}
