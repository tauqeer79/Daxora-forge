namespace DataEngineering.Domain.Agents;

// Wire contract between the control plane (web) and a Runtime agent. The agent always calls out;
// the control plane never connects to the agent, so agents work behind firewalls.

/// <param name="Capabilities">Extra work the agent takes on, e.g. <see cref="AgentApi.TrainingCapability"/>.</param>
public sealed record AgentHello(string Name, string Version, string Host, string Os, IReadOnlyList<string>? Capabilities = null, int? Slots = null, int? ActiveRuns = null, long? WorkingSetMiB = null, double? CpuPercent = null);

/// <summary>Everything the agent needs to open one connection. Secret is present only inside a run lease.</summary>
/// <summary>LLM endpoint for AI enrich steps; sent only when the package contains one (key travels over the agent's HTTPS lease like connection secrets).</summary>
public sealed record LeaseLlm(string Endpoint, string Model, string? ApiKey, int TimeoutSeconds, string Provider = LlmProviders.OpenAi, bool RedactPii = false);

/// <summary>LLM use during a run, reported by the agent (tokens as the provider counted them).</summary>
public sealed record LlmRunUsage(int Calls, long InputTokens, long OutputTokens, int Redactions, int Failures);

/// <summary>Python step limits for this run (the agent uses its own Python executable).</summary>
public sealed record LeasePython(IReadOnlyList<string> AllowedModules, int TimeoutSeconds, int MaxMemoryMb);

public sealed record LeaseConnection(Guid Id, string Name, string ConnectorKey, Dictionary<string, string> Settings, string? Secret, string? FileToken, string? FileName);

/// <summary>Watermark is the last committed value for incremental pipelines (null on the first run: load everything).</summary>
public sealed record RunLease(Guid RunId, int Version, string PackageBase64, string PackageSha256, IReadOnlyList<LeaseConnection> Connections, int LeaseSeconds,
    string? Watermark = null, int Attempt = 1, long? PreviousRowsWritten = null, LeaseLlm? Llm = null,
    string? PartitionColumn = null, DateTime? PartitionFrom = null, DateTime? PartitionTo = null, LeasePython? Python = null,
    IReadOnlyDictionary<string, string>? Params = null, IReadOnlyDictionary<string, string>? Holidays = null, LeaseReport? Report = null,
    Guid? LoadKey = null, long FenceEpoch = 0, long CommitBaseline = 0);

/// <summary>A load found in the destination's commit ledger (see CommitFence): which attempt committed it, its watermark and counts.</summary>
public sealed record LedgerCommitInfo(Guid AttemptId, long Epoch, string? Watermark, long Inserted, long Updated, long Deleted, DateTime CommittedAt);

/// <summary>Build a report of the rows loaded (main destination) and return it with the completion.</summary>
public sealed record LeaseReport(ReportFormat Format, string Title, int MaxRows);

/// <summary>A report file built by the agent (base64), emailed by the control plane.</summary>
public sealed record RunReportFile(string FileName, string ContentType, string Base64);

public sealed record RunProgress(string Step, long RowsRead, long RowsWritten, long RowsRejected, IReadOnlyList<RunLogEntry> Log);

public sealed record ProgressAck(bool CancelRequested, bool LeaseLost);

/// <summary>Retryable is false for failures a retry cannot fix (invalid mapping, missing columns, preflight mismatch).</summary>
public sealed record RunCompletion(RunStatus Status, string Error, long RowsRead, long RowsWritten, long RowsRejected, IReadOnlyList<RunLogEntry> Log,
    string? NewWatermark = null, long RowsInserted = 0, long RowsUpdated = 0, bool Retryable = true,
    IReadOnlyList<QualityResult>? Quality = null, IReadOnlyList<SchemaChange>? Drift = null, bool StoppedByDrift = false, string? FailedStep = null,
    IReadOnlyList<string>? Reconciliation = null, bool? ReconcilePassed = null, IReadOnlyList<ModelScoreStats>? ModelScores = null, LlmRunUsage? LlmUsage = null,
    RunReportFile? Report = null, RunMetrics? Metrics = null,
    LedgerCommitInfo? AlreadyCommitted = null, LedgerCommitInfo? Recovered = null, bool Fenced = false, DeclaredSchema? PublishedSchema = null);

public static class AgentApi
{
    public const string Heartbeat = "/api/agent/heartbeat";
    public const string Lease = "/api/agent/lease";
    /// <summary>Capability of an agent that trains Data IQ models (its training API is in DataEngineering.MachineLearning).</summary>
    public const string TrainingCapability = "training";
    /// <summary>Lease request header: SHA-256 hashes of packages the agent already holds (comma-separated). A lease for one of them carries an empty PackageBase64.</summary>
    public const string HavePackagesHeader = "X-DataForge-Packages";
    public static string Progress(Guid runId) => $"/api/agent/runs/{runId}/progress";
    public static string Complete(Guid runId) => $"/api/agent/runs/{runId}/complete";
    public static string File(Guid runId, string token) => $"/api/agent/runs/{runId}/files/{token}";
}
