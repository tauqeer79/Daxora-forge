using DataEngineering.Domain;

namespace DataEngineering.Application;

public interface IConnectionRepository
{
    Task<IReadOnlyList<Connection>> ListAsync(CancellationToken ct = default);
    Task<Connection?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(Connection connection, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IUserRepository
{
    Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken ct = default);
    Task<AppUser?> GetAsync(Guid id, CancellationToken ct = default);
    Task<AppUser?> FindByUserNameAsync(string userName, CancellationToken ct = default);
    Task SaveAsync(AppUser user, CancellationToken ct = default);
}

public sealed record AuditQuery(
    string? Text = null,
    bool OnlyFailures = false,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    int Skip = 0,
    int Take = 100);

public sealed record AuditPage(IReadOnlyList<AuditEntry> Items, int Total);

public interface IAuditLog
{
    Task WriteAsync(AuditEntry entry, CancellationToken ct = default);
    Task<AuditPage> QueryAsync(AuditQuery query, CancellationToken ct = default);
    Task<int> PurgeOlderThanAsync(DateTimeOffset cutoff, CancellationToken ct = default);
}

public interface ISettingsStore
{
    Task<PlatformSettings> GetAsync(CancellationToken ct = default);
    Task SaveAsync(PlatformSettings settings, CancellationToken ct = default);
}

/// <summary>Encrypts secrets at rest. Plaintext exists only in memory, only on the server, only for the call that needs it.</summary>
public interface ISecretProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedValue);
}

public interface IPasswordHasher
{
    string Hash(AppUser user, string password);
    bool Verify(AppUser user, string hash, string password, out bool needsRehash);
}

public sealed record StoredFile(string Token, string OriginalName, long Size);

/// <summary>Server-side store for uploaded source files. Tokens are opaque; users never supply paths.</summary>
public interface IFileStorage
{
    Task<StoredFile> SaveAsync(Stream content, string originalName, CancellationToken ct = default);
    string? ResolvePath(string token);
    Task DeleteAsync(string token, CancellationToken ct = default);
}

/// <summary>Who is calling. Implemented by the host (cookie principal in the web app, service identity in the agent).</summary>
public interface ICurrentUserAccessor
{
    Task<Guid?> GetUserIdAsync();
    string CorrelationId { get; }
}

public interface IMetadataHealth
{
    Task<(bool Ok, string Message)> ProbeAsync(CancellationToken ct = default);
    /// <summary>True when metadata lives in SQL Server (the production setup); false for the JSON file store.</summary>
    bool IsSqlServer => false;
}

public sealed record HealthResult(bool Success, string Message, TimeSpan Elapsed = default);

public sealed record LlmEndpoint(string Endpoint, string Model, string? ApiKey, TimeSpan Timeout, string Provider = LlmProviders.OpenAi, string Profile = "Default", string EmbeddingModel = "", bool? EnableThinking = null);

public interface ILlmHealthCheck
{
    Task<HealthResult> CheckAsync(LlmEndpoint endpoint, CancellationToken ct = default);
}

public sealed record SmtpEndpoint(string Host, int Port, bool UseTls, string UserName, string? Password, string FromAddress, string FromName);

public interface IEmailSender
{
    Task<HealthResult> ProbeAsync(SmtpEndpoint smtp, CancellationToken ct = default);
    Task SendAsync(SmtpEndpoint smtp, IReadOnlyList<string> to, string subject, string body, CancellationToken ct = default);
    /// <summary>An HTML e-mail with a plain-text alternative and optional attachments.</summary>
    Task SendRichAsync(SmtpEndpoint smtp, IReadOnlyList<string> to, string subject, string text, string html, IReadOnlyList<MailAttachment> attachments, CancellationToken ct = default);
}

/// <summary>A file attached to an e-mail; with a ContentId it is shown inside the HTML body (an img with src="cid:ContentId").</summary>
public sealed record MailAttachment(string FileName, string ContentType, byte[] Content, string? ContentId = null);

// ------------------------------------------------------------------ slice 1 stores

public interface IPipelineRepository
{
    Task<IReadOnlyList<PipelineDefinition>> ListAsync(CancellationToken ct = default);
    Task<PipelineDefinition?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(PipelineDefinition pipeline, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IPipelineVersionRepository
{
    Task<IReadOnlyList<PipelineVersion>> ListAsync(Guid pipelineId, CancellationToken ct = default);
    Task SaveAsync(PipelineVersion version, CancellationToken ct = default);
    Task DeleteForPipelineAsync(Guid pipelineId, CancellationToken ct = default);
}

/// <summary>Immutable package bytes per pipeline version.</summary>
public interface IPackageStore
{
    Task SaveAsync(Guid pipelineId, int version, byte[] package, CancellationToken ct = default);
    Task<byte[]?> LoadAsync(Guid pipelineId, int version, CancellationToken ct = default);
    Task DeleteForPipelineAsync(Guid pipelineId, CancellationToken ct = default);
}

public interface IRunRepository
{
    Task<IReadOnlyList<RunRecord>> ListAsync(CancellationToken ct = default);
    Task<RunRecord?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(RunRecord run, CancellationToken ct = default);

    /// <summary>Atomically moves the oldest queued run to Running for an agent; null when nothing is queued.</summary>
    /// <param name="maxRunning">Platform-wide cap on runs in progress (0 = no cap).</param>
    Task<RunRecord?> ClaimNextAsync(Guid agentId, string agentName, TimeSpan lease, CancellationToken ct = default, string pool = "", int maxRunning = 0);

    /// <summary>Removes finished runs matching the predicate (streaming keeps history short).</summary>
    Task<int> RemoveFinishedAsync(Func<RunRecord, bool> predicate, CancellationToken ct = default) => Task.FromResult(0);

    /// <summary>Runs matching a filter, newest first; the SQL store filters and pages in the database.</summary>
    async Task<IReadOnlyList<RunRecord>> QueryAsync(RunQuery q, CancellationToken ct = default) => q.Apply(await ListAsync(ct));
    async Task<int> CountAsync(RunQuery q, CancellationToken ct = default) => (await ListAsync(ct)).Count(q.Matches);
    /// <summary>The newest matching run of each pipeline.</summary>
    async Task<IReadOnlyList<RunRecord>> LatestPerPipelineAsync(RunQuery q, CancellationToken ct = default) =>
        (await ListAsync(ct)).Where(q.Matches).GroupBy(r => r.PipelineId).Select(g => g.MaxBy(r => r.QueuedAt)!).ToList();
}

/// <summary>A filter over run history. Only the fields set are applied.</summary>
public sealed record RunQuery
{
    public Guid? PipelineId { get; init; }
    public IReadOnlyCollection<Guid>? PipelineIds { get; init; }
    public Guid? BackfillId { get; init; }
    public Guid? RetryOf { get; init; }
    /// <summary>Queued or running.</summary>
    public bool ActiveOnly { get; init; }
    public bool FinishedOnly { get; init; }
    public IReadOnlyCollection<RunStatus>? Statuses { get; init; }
    public DateTimeOffset? QueuedSince { get; init; }
    /// <summary>Start of work, or queue time if the run was cancelled before it started.</summary>
    public DateTimeOffset? ExecutionSince { get; init; }
    public string? Trigger { get; init; }
    public string? SearchText { get; init; }
    public int Skip { get; init; }
    public int? Take { get; init; }

    public static RunQuery Active => new() { ActiveOnly = true };

    public bool Matches(RunRecord r) =>
        (PipelineId is null || r.PipelineId == PipelineId) && (PipelineIds is null || PipelineIds.Contains(r.PipelineId))
        && (BackfillId is null || r.BackfillId == BackfillId) && (RetryOf is null || r.RetryOfRunId == RetryOf)
        && (!ActiveOnly || !r.IsFinished) && (!FinishedOnly || r.IsFinished)
        && (Statuses is null || Statuses.Contains(r.Status)) && (QueuedSince is null || r.QueuedAt >= QueuedSince)
        && (ExecutionSince is null || (r.StartedAt ?? r.QueuedAt) >= ExecutionSince)
        && (Trigger is null || r.Trigger == Trigger)
        && (string.IsNullOrEmpty(SearchText) || r.PipelineName.Contains(SearchText, StringComparison.OrdinalIgnoreCase) || r.AgentName.Contains(SearchText, StringComparison.OrdinalIgnoreCase) || r.RequestedBy.Contains(SearchText, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<RunRecord> Apply(IEnumerable<RunRecord> all)
    {
        var q = all.Where(Matches).OrderByDescending(r => r.QueuedAt).Skip(Skip);
        return (Take is { } t ? q.Take(t) : q).ToList();
    }
}

public interface IRunLogStore
{
    Task AppendAsync(Guid runId, IEnumerable<RunLogEntry> entries, CancellationToken ct = default);
    Task<IReadOnlyList<RunLogEntry>> ReadAsync(Guid runId, CancellationToken ct = default);
    /// <summary>Removes a run's log (runs that are not kept, such as quiet stream cycles).</summary>
    Task DeleteAsync(Guid runId, CancellationToken ct = default) => Task.CompletedTask;
}

public interface IAgentRepository
{
    Task<IReadOnlyList<RuntimeAgent>> ListAsync(CancellationToken ct = default);
    Task<RuntimeAgent?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(RuntimeAgent agent, CancellationToken ct = default);
    Task<RuntimeAgent?> UpdateAsync(Guid id, Action<RuntimeAgent> patch, CancellationToken ct = default);
}

public interface IWatermarkRepository
{
    Task<PipelineWatermark?> GetAsync(Guid pipelineId, CancellationToken ct = default);
    Task SaveAsync(PipelineWatermark watermark, CancellationToken ct = default);
    Task DeleteAsync(Guid pipelineId, CancellationToken ct = default);
}

public sealed record KnownObject(string Name, IReadOnlyList<string> Columns);

/// <summary>Runs the LLM over a Data Intelligence Package and returns only output that passed validation.</summary>
public interface ILlmAnalyzer
{
    Task<DataEngineering.Domain.Ai.AiAnalysis> AnalyzeAsync(LlmEndpoint endpoint, DataEngineering.Domain.Ai.DataIntelligencePackage package,
        IReadOnlyList<KnownObject> catalog, CancellationToken ct = default);
}

public interface IProfileStore
{
    Task<IReadOnlyList<ObjectProfile>> ListAsync(CancellationToken ct = default);
    Task<ObjectProfile?> GetAsync(Guid id, CancellationToken ct = default);
    Task<ObjectProfile?> FindAsync(Guid connectionId, string objectPath, CancellationToken ct = default);

    /// <summary>Replaces the latest profile of the same object, with its value sets.</summary>
    Task SaveAsync(ObjectProfile profile, IReadOnlyDictionary<string, ulong[]> valueSets, CancellationToken ct = default);
    Task<ulong[]?> LoadValueSetAsync(Guid profileId, string column, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IModelRepository
{
    Task<IReadOnlyList<DataModel>> ListAsync(CancellationToken ct = default);
    Task<DataModel?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(DataModel model, CancellationToken ct = default);
    Task<bool> TrySaveRevisionAsync(DataModel model, DateTimeOffset expected, CancellationToken ct);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

// ------------------------------------------------------------------ slice 5 stores

public interface IScheduleRepository
{
    Task<IReadOnlyList<PipelineSchedule>> ListAsync(CancellationToken ct = default);
    Task<PipelineSchedule?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(PipelineSchedule schedule, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<int> DeleteForPipelineAsync(Guid pipelineId, CancellationToken ct = default);
}

public interface IScenarioRepository
{
    Task<IReadOnlyList<Scenario>> ListAsync(CancellationToken ct = default);
    Task<Scenario?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(Scenario scenario, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IApprovedQueryRepository
{
    Task<IReadOnlyList<ApprovedQuery>> ListAsync(CancellationToken ct = default);
    Task<ApprovedQuery?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(ApprovedQuery query, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IGitLinkRepository
{
    Task<IReadOnlyList<GitLink>> ListAsync(CancellationToken ct = default);
    Task SaveAsync(GitLink link, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface ICommentRepository
{
    Task<IReadOnlyList<Comment>> ListForAsync(string objectType, string objectId, CancellationToken ct = default);
    Task<IReadOnlyList<Comment>> ListAsync(CancellationToken ct = default);
    Task<Comment?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(Comment c, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IInboxRepository
{
    Task<IReadOnlyList<InboxItem>> ListForAsync(string userName, CancellationToken ct = default);
    Task SaveAsync(InboxItem item, CancellationToken ct = default);
}

public interface IPluginRepository
{
    Task<IReadOnlyList<Plugin>> ListAsync(CancellationToken ct = default);
    Task SaveAsync(Plugin plugin, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IAggregateRepository
{
    Task<IReadOnlyList<AggregateDefinition>> ListAsync(CancellationToken ct = default);
    Task<AggregateDefinition?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(AggregateDefinition a, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface ILlmUsageRepository
{
    Task<IReadOnlyList<LlmUsage>> ListAsync(DateTimeOffset since, CancellationToken ct = default);
    Task AddAsync(LlmUsage usage, CancellationToken ct = default);
    /// <summary>Tokens used by a model connection since the start of the current UTC month.</summary>
    Task<long> MonthTokensAsync(string profile, CancellationToken ct = default);
}

public interface IPromptRepository
{
    Task<IReadOnlyList<PromptTemplate>> ListAsync(CancellationToken ct = default);
    Task<PromptTemplate?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(PromptTemplate p, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IKnowledgeRepository
{
    Task<IReadOnlyList<KnowledgeBank>> ListAsync(CancellationToken ct = default);
    Task<KnowledgeBank?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(KnowledgeBank bank, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<KnowledgeChunk>> ChunksAsync(Guid bankId, CancellationToken ct = default);
    Task ReplaceChunksAsync(Guid bankId, Guid? documentId, IReadOnlyList<KnowledgeChunk> chunks, CancellationToken ct = default);
}

public interface ICodeLibraryRepository
{
    Task<IReadOnlyList<CodeSnippet>> ListAsync(CancellationToken ct = default);
    Task<CodeSnippet?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(CodeSnippet snippet, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IStepGroupRepository
{
    Task<IReadOnlyList<StepGroup>> ListAsync(CancellationToken ct = default);
    Task<StepGroup?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(StepGroup group, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface INotebookRepository
{
    Task<IReadOnlyList<Notebook>> ListAsync(CancellationToken ct = default);
    Task<Notebook?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(Notebook notebook, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IBackfillRepository
{
    Task<IReadOnlyList<Backfill>> ListAsync(CancellationToken ct = default);
    Task<Backfill?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(Backfill backfill, CancellationToken ct = default);
}

public interface IProjectRepository
{
    Task<IReadOnlyList<Project>> ListAsync(CancellationToken ct = default);
    Task<Project?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(Project project, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IChartRepository
{
    Task<IReadOnlyList<ChartDefinition>> ListAsync(CancellationToken ct = default);
    Task<ChartDefinition?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(ChartDefinition chart, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IDashboardRepository
{
    Task<IReadOnlyList<Dashboard>> ListAsync(CancellationToken ct = default);
    Task<Dashboard?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(Dashboard dashboard, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IDeploymentRepository
{
    Task<IReadOnlyList<Deployment>> ListAsync(Guid? pipelineId = null, CancellationToken ct = default);
    Task AddAsync(Deployment deployment, CancellationToken ct = default);
}

public interface INotificationLog
{
    public const int RetainedLimit = 2000;
    Task<IReadOnlyList<NotificationRecord>> ListAsync(int take = 500, CancellationToken ct = default);
    Task AddAsync(NotificationRecord record, CancellationToken ct = default);
}

// ------------------------------------------------------------------ slice 6 stores

public interface ISchemaDriftRepository
{
    Task<IReadOnlyList<SchemaDriftEvent>> ListAsync(CancellationToken ct = default);
    Task<SchemaDriftEvent?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(SchemaDriftEvent e, CancellationToken ct = default);
}

public interface IDataContractRepository
{
    Task<IReadOnlyList<DataContract>> ListAsync(CancellationToken ct = default);
    Task<DataContract?> ForPipelineAsync(Guid pipelineId, CancellationToken ct = default);
    Task SaveAsync(DataContract contract, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IDataProductRepository
{
    Task<IReadOnlyList<DataProduct>> ListAsync(CancellationToken ct = default);
    Task<DataProduct?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(DataProduct product, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IFeatureSetRepository
{
    Task<IReadOnlyList<FeatureSet>> ListAsync(CancellationToken ct = default);
    Task<FeatureSet?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(FeatureSet set, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface ICatalogRepository
{
    Task<IReadOnlyList<CatalogEntry>> ListAsync(CancellationToken ct = default);
    Task<CatalogEntry?> FindAsync(Guid connectionId, string objectPath, CancellationToken ct = default);
    Task SaveAsync(CatalogEntry entry, CancellationToken ct = default);
}

/// <summary>Plain chat completion against the configured OpenAI-compatible endpoint (used to explain computed results).</summary>
public interface ILlmChat
{
    Task<string> CompleteAsync(LlmEndpoint endpoint, string system, string user, CancellationToken ct = default);
}

public sealed record LlmReply(string Text, int? InputTokens, int? OutputTokens);

/// <summary>The raw provider client (HTTP). Everything in the app calls ILlmChat / ILlmEmbeddings, i.e. the governed gateway, which calls this.</summary>
public interface ILlmClient
{
    Task<LlmReply> ChatAsync(LlmEndpoint endpoint, string system, string user, CancellationToken ct = default);
    Task<IReadOnlyList<float[]>> EmbedAsync(LlmEndpoint endpoint, IReadOnlyList<string> texts, CancellationToken ct = default);
}

public interface ILlmEmbeddings
{
    Task<IReadOnlyList<float[]>> EmbedAsync(LlmEndpoint endpoint, IReadOnlyList<string> texts, CancellationToken ct = default);
}

/// <summary>Decides which web instance runs singleton background work (the scheduler).</summary>
public interface ILeaderLock
{
    Task<bool> IsLeaderAsync(CancellationToken ct);
}

/// <summary>Project Intelligence: findings, improvement plans and the analyses that produced them.</summary>
public interface IIntelligenceRepository
{
    Task<IReadOnlyList<Finding>> FindingsAsync(Guid projectId, CancellationToken ct = default);
    Task<Finding?> FindingAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(Finding finding, CancellationToken ct = default);
    Task<IReadOnlyList<ImprovementPlan>> PlansAsync(Guid? projectId, CancellationToken ct = default);
    Task<ImprovementPlan?> PlanAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(ImprovementPlan plan, CancellationToken ct = default);
    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<Investigation>> InvestigationsAsync(Guid projectId, int take, CancellationToken ct = default);
    Task SaveAsync(Investigation investigation, CancellationToken ct = default);
    /// <summary>Keeps the newest analyses of a project and drops the rest.</summary>
    Task<int> TrimInvestigationsAsync(Guid projectId, int keep, CancellationToken ct = default);
}

public interface ITriggerTokenRepository
{
    Task<IReadOnlyList<TriggerToken>> ListAsync(CancellationToken ct = default);
    Task SaveAsync(TriggerToken token, CancellationToken ct = default);
}

/// <summary>
/// The tenant the current request or background job works for. On-premises single-company installs always use
/// "default". Set per request by the web host (from the host name) and per job by background services.
/// </summary>
public static class TenantContext
{
    public const string Default = "default";
    private static readonly AsyncLocal<string?> _current = new();
    public static string Current => _current.Value ?? Default;
    public static IDisposable Use(string tenantId)
    {
        var previous = _current.Value;
        _current.Value = string.IsNullOrWhiteSpace(tenantId) ? Default : tenantId.Trim().ToLowerInvariant();
        return new Restore(previous);
    }
    private sealed class Restore(string? previous) : IDisposable { public void Dispose() => _current.Value = previous; }
}

public sealed record Tenant(string Id, string Name, string Host, bool IsActive);

/// <summary>Registered tenants (SQL Server metadata only; file metadata is always the single "default" tenant).</summary>
public interface ITenantDirectory
{
    Task<IReadOnlyList<Tenant>> ListAsync(CancellationToken ct = default);
    Task<string?> ResolveHostAsync(string host, CancellationToken ct = default);
    Task SaveAsync(Tenant tenant, CancellationToken ct = default);
}

/// <summary>
/// Small state every web server must see the same way (several servers behind a load balancer): download tickets,
/// server heartbeats, the latest background checks. SQL metadata: a table; file metadata: a JSON file (one server).
/// </summary>
public interface ISharedState
{
    Task<string?> GetAsync(string key, CancellationToken ct = default);
    Task SetAsync(string key, string json, TimeSpan? lifetime = null, CancellationToken ct = default);
    /// <summary>Removes and returns an entry in one step, so only one caller (on any server) gets it.</summary>
    Task<string?> TakeAsync(string key, CancellationToken ct = default);
    Task<IReadOnlyList<SharedStateEntry>> ListAsync(string prefix, CancellationToken ct = default);
}

public sealed record SharedStateEntry(string Key, string Json, DateTimeOffset UpdatedAt);
