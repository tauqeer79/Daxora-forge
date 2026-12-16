using System.Text.Json;
using System.Text.Json.Serialization;
using DataEngineering.Application;
using DataEngineering.Domain;

namespace DataEngineering.Infrastructure.Storage;

public sealed class JsonPipelineRepository(MetadataOptions options) : IPipelineRepository
{
    private readonly JsonCollection<PipelineDefinition> _store = new(Path.Combine(options.MetadataPath, "pipelines.json"), p => p.Id, options);

    public Task<IReadOnlyList<PipelineDefinition>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task<PipelineDefinition?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(PipelineDefinition pipeline, CancellationToken ct = default) => _store.UpsertAsync(pipeline, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonPipelineVersionRepository(MetadataOptions options) : IPipelineVersionRepository
{
    private readonly JsonCollection<PipelineVersion> _store = new(Path.Combine(options.MetadataPath, "pipeline-versions.json"), v => v.Id, options);

    public async Task<IReadOnlyList<PipelineVersion>> ListAsync(Guid pipelineId, CancellationToken ct = default) =>
        (await _store.ListAsync(v => v.PipelineId == pipelineId, ct)).ToList();

    public Task SaveAsync(PipelineVersion version, CancellationToken ct = default) => _store.UpsertAsync(version, ct);

    public Task DeleteForPipelineAsync(Guid pipelineId, CancellationToken ct = default) =>
        _store.RemoveWhereAsync(v => v.PipelineId == pipelineId, ct);
}

/// <summary>packages/{pipelineId}/v{n}.pipeline. Files are written once and never modified.</summary>
public sealed class FilePackageStore(MetadataOptions options) : IPackageStore
{
    private string PathFor(Guid id, int version) => Path.Combine(options.PackagesPath, id.ToString("N"), $"v{version}.pipeline");

    public async Task SaveAsync(Guid pipelineId, int version, byte[] package, CancellationToken ct = default)
    {
        var path = PathFor(pipelineId, version);
        if (File.Exists(path)) throw new InvalidOperationException($"Version {version} already exists and packages are immutable.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path + ".tmp", package, ct);
        File.Move(path + ".tmp", path);
    }

    public async Task<byte[]?> LoadAsync(Guid pipelineId, int version, CancellationToken ct = default)
    {
        var path = PathFor(pipelineId, version);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, ct) : null;
    }

    public Task DeleteForPipelineAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var dir = Path.Combine(options.PackagesPath, pipelineId.ToString("N"));
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        return Task.CompletedTask;
    }
}

public sealed class JsonRunRepository(MetadataOptions options) : IRunRepository
{
    private readonly JsonCollection<RunRecord> _store = new(Path.Combine(options.MetadataPath, "runs.json"), r => r.Id, options);

    public Task<IReadOnlyList<RunRecord>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task<RunRecord?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(RunRecord run, CancellationToken ct = default) => _store.UpsertAsync(run, ct);

    // ------------------------------------------------------------------ queries (SQL: filtered and paged in the database)

    const string ActiveSql = "status IN (N'Queued', N'Running')";

    /// <summary>The WHERE clause for a query, on the table's computed columns; values are parameters.</summary>
    public static (string Where, List<(string, object?)> Args) Where(RunQuery q)
    {
        var parts = new List<string> { "1 = 1" };
        var args = new List<(string, object?)>();
        if (q.PipelineId is { } pid) { parts.Add("pipeline_id = @pid"); args.Add(("@pid", pid)); }
        if (!string.IsNullOrEmpty(q.SearchText))
        {
            // CHARINDEX treats user input literally, including SQL LIKE wildcards.
            parts.Add("(CHARINDEX(@search, JSON_VALUE(json,'$.PipelineName') COLLATE Latin1_General_100_CI_AS) > 0 OR CHARINDEX(@search, JSON_VALUE(json,'$.AgentName') COLLATE Latin1_General_100_CI_AS) > 0 OR CHARINDEX(@search, JSON_VALUE(json,'$.RequestedBy') COLLATE Latin1_General_100_CI_AS) > 0)");
            args.Add(("@search", q.SearchText));
        }
        if (q.PipelineIds is { } ids) { parts.Add("pipeline_id IN (SELECT TRY_CONVERT(uniqueidentifier, value) FROM OPENJSON(@pids))"); args.Add(("@pids", JsonSerializer.Serialize(ids))); }
        if (q.BackfillId is { } bid) { parts.Add("JSON_VALUE(json, '$.BackfillId') = @bid"); args.Add(("@bid", bid.ToString())); }
        if (q.RetryOf is { } rid) { parts.Add("JSON_VALUE(json, '$.RetryOfRunId') = @rid"); args.Add(("@rid", rid.ToString())); }
        if (q.ActiveOnly) parts.Add(ActiveSql);
        if (q.FinishedOnly) parts.Add("status IN (N'Succeeded', N'Failed', N'Cancelled')");
        if (q.Statuses is { Count: > 0 } st)
        {
            var names = st.Select((x, i) => ($"@st{i}", (object?)x.ToString())).ToList();
            parts.Add($"status IN ({string.Join(", ", names.Select(n => n.Item1))})");
            args.AddRange(names);
        }
        if (q.QueuedSince is { } since) { parts.Add("queued_at >= @since"); args.Add(("@since", since)); }
        if (q.ExecutionSince is { } executionSince)
        {
            parts.Add("(started_at >= @executionSince OR (started_at IS NULL AND queued_at >= @executionSince))");
            args.Add(("@executionSince", executionSince));
        }
        if (q.Trigger is { } trig) { parts.Add("trigger_text = @trig"); args.Add(("@trig", trig)); }
        return (string.Join(" AND ", parts), args);
    }

    public async Task<IReadOnlyList<RunRecord>> QueryAsync(RunQuery q, CancellationToken ct = default)
    {
        if (_store.Sql is not { } sql) return await _store.PickAsync(q.Apply, ct);   // filtered, sorted and paged before anything is copied
        var (where, args) = Where(q);
        return (await sql.QueryAsync(_store.Collection, where, "queued_at DESC, id", q.Skip, q.Take, ct, [.. args])).Select(JsonCollection<RunRecord>.FromJson).ToList();
    }

    public async Task<int> CountAsync(RunQuery q, CancellationToken ct = default)
    {
        if (_store.Sql is not { } sql) return await _store.CountAsync(q.Matches, ct);
        var (where, args) = Where(q);
        return await sql.CountAsync(_store.Collection, where, ct, [.. args]);
    }

    public async Task<IReadOnlyList<RunRecord>> LatestPerPipelineAsync(RunQuery q, CancellationToken ct = default)
    {
        if (_store.Sql is not { } sql) return await _store.PickAsync(all => all.Where(q.Matches).GroupBy(r => r.PipelineId).Select(g => g.MaxBy(r => r.QueuedAt)!), ct);
        var (where, args) = Where(q);
        return (await sql.LatestPerAsync(_store.Collection, "pipeline_id", "queued_at", where, ct, [.. args])).Select(JsonCollection<RunRecord>.FromJson).ToList();
    }

    /// <summary>Claims the oldest eligible queued run. With SQL only queued and running rows are read and locked, never the whole history.</summary>
    public Task<RunRecord?> ClaimNextAsync(Guid agentId, string agentName, TimeSpan lease, CancellationToken ct = default, string pool = "", int maxRunning = 0) =>
        _store.MutateAsync(all =>
        {
            var now = DateTimeOffset.UtcNow;
            var running = all.Where(r => r.Status == RunStatus.Running).ToList();
            // Platform-wide cap (Runtime Settings › Max concurrency), so many agents cannot overload the sources together.
            if (maxRunning > 0 && running.Count >= maxRunning) return null;
            // A pipeline never runs twice at once (two loads of the same table would collide); backfill partitions are the exception.
            var busyPipelines = running.Where(r => r.BackfillId is null).Select(r => r.PipelineId).ToHashSet();
            // Backfill partitions run at most MaxParallel at a time per backfill.
            var busy = all.Where(r => r.Status == RunStatus.Running && r.BackfillId is not null).GroupBy(r => r.BackfillId!.Value).ToDictionary(g => g.Key, g => g.Count());
            var next = all.Where(r => r.Status == RunStatus.Queued && (r.NotBefore is null || r.NotBefore <= now)
                                       && (string.IsNullOrEmpty(r.Pool) || string.Equals(r.Pool, pool, StringComparison.OrdinalIgnoreCase))
                                       && (r.BackfillId is not { } b || busy.GetValueOrDefault(b) < Math.Max(1, r.MaxParallel))
                                       && (r.BackfillId is not null || !busyPipelines.Contains(r.PipelineId)))
                .OrderBy(r => r.QueuedAt).FirstOrDefault();
            if (next is null) return null;
            next.Status = RunStatus.Running;
            next.AgentId = agentId;
            next.AgentName = agentName;
            next.StartedAt = DateTimeOffset.UtcNow;
            next.LeaseExpiresAt = DateTimeOffset.UtcNow + lease;
            next.CurrentStep = "Starting";
            // Fencing epoch: later attempts of a pipeline always get a higher one (see CommitFence).
            next.FenceEpoch = Math.Max(DateTimeOffset.UtcNow.UtcTicks,
                all.Where(r => r.PipelineId == next.PipelineId).Select(r => r.FenceEpoch).DefaultIfEmpty(0).Max() + 1);
            return next;
        }, ActiveSql, r => !r.IsFinished, ct);

    public Task<int> RemoveFinishedAsync(Func<RunRecord, bool> predicate, CancellationToken ct = default) =>
        _store.RemoveWhereAsync(r => r.IsFinished && predicate(r), ct);

    public Task<int> PurgeFinishedBeforeAsync(DateTimeOffset cutoff, CancellationToken ct = default) =>
        _store.RemoveWhereAsync(r => r.IsFinished && (r.EndedAt ?? r.QueuedAt) < cutoff, ct);
}

/// <summary>runs/{runId}.jsonl, append-only.</summary>
public sealed class FileRunLogStore(MetadataOptions options) : IRunLogStore
{
    private static readonly JsonSerializerOptions Compact = new() { Converters = { new JsonStringEnumConverter() } };
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string PathFor(Guid id) => Path.Combine(options.RunLogsPath, id.ToString("N") + ".jsonl");

    public Task DeleteAsync(Guid runId, CancellationToken ct = default)
    {
        try { File.Delete(PathFor(runId)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return Task.CompletedTask;
    }

    public async Task AppendAsync(Guid runId, IEnumerable<RunLogEntry> entries, CancellationToken ct = default)
    {
        var text = string.Concat(entries.Select(e => JsonSerializer.Serialize(e, Compact) + "\n"));
        if (text.Length == 0) return;
        await _gate.WaitAsync(CancellationToken.None);
        try
        {
            Directory.CreateDirectory(options.RunLogsPath);
            await File.AppendAllTextAsync(PathFor(runId), text, CancellationToken.None);
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<RunLogEntry>> ReadAsync(Guid runId, CancellationToken ct = default)
    {
        var path = PathFor(runId);
        if (!File.Exists(path)) return [];
        string[] lines;
        await _gate.WaitAsync(ct);
        try { lines = await File.ReadAllLinesAsync(path, ct); }
        finally { _gate.Release(); }
        var list = new List<RunLogEntry>();
        foreach (var l in lines)
        {
            if (string.IsNullOrWhiteSpace(l)) continue;
            try { if (JsonSerializer.Deserialize<RunLogEntry>(l, Compact) is { } e) list.Add(e); } catch (JsonException) { }
        }
        return list;
    }

    public void Delete(Guid runId)
    {
        var path = PathFor(runId);
        if (File.Exists(path)) File.Delete(path);
    }
}

public sealed class JsonAgentRepository(MetadataOptions options) : IAgentRepository
{
    private readonly JsonCollection<RuntimeAgent> _store = new(Path.Combine(options.MetadataPath, "agents.json"), a => a.Id, options);

    public Task<IReadOnlyList<RuntimeAgent>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task<RuntimeAgent?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(RuntimeAgent agent, CancellationToken ct = default) => _store.UpsertAsync(agent, ct);
    public Task<RuntimeAgent?> UpdateAsync(Guid id, Action<RuntimeAgent> patch, CancellationToken ct = default) =>
        _store.MutateAsync(items =>
        {
            var current = items.FirstOrDefault(a => a.Id == id);
            if (current != null) patch(current);
            return current;
        }, ct);
}

public sealed class JsonWatermarkRepository(MetadataOptions options) : IWatermarkRepository
{
    private readonly JsonCollection<PipelineWatermark> _store = new(Path.Combine(options.MetadataPath, "watermarks.json"), w => w.PipelineId, options);

    public Task<PipelineWatermark?> GetAsync(Guid pipelineId, CancellationToken ct = default) => _store.GetAsync(pipelineId, ct);
    public Task SaveAsync(PipelineWatermark watermark, CancellationToken ct = default) => _store.UpsertAsync(watermark, ct);
    public Task DeleteAsync(Guid pipelineId, CancellationToken ct = default) => _store.DeleteAsync(pipelineId, ct);
}

public sealed class JsonScheduleRepository(MetadataOptions options) : IScheduleRepository
{
    private readonly JsonCollection<PipelineSchedule> _store = new(Path.Combine(options.MetadataPath, "schedules.json"), s => s.Id, options);
    public Task<IReadOnlyList<PipelineSchedule>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task<PipelineSchedule?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(PipelineSchedule schedule, CancellationToken ct = default) => _store.UpsertAsync(schedule, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
    public Task<int> DeleteForPipelineAsync(Guid pipelineId, CancellationToken ct = default) => _store.RemoveWhereAsync(s => s.PipelineId == pipelineId, ct);
}

public sealed class JsonScenarioRepository(MetadataOptions options) : IScenarioRepository
{
    private readonly JsonCollection<Scenario> _store = new(Path.Combine(options.MetadataPath, "scenarios.json"), s => s.Id, options);
    public async Task<IReadOnlyList<Scenario>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(s => s.Name).ToList();
    public Task<Scenario?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(Scenario scenario, CancellationToken ct = default) => _store.UpsertAsync(scenario, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonApprovedQueryRepository(MetadataOptions options) : IApprovedQueryRepository
{
    private readonly JsonCollection<ApprovedQuery> _store = new(Path.Combine(options.MetadataPath, "approved-queries.json"), q => q.Id, options);
    public async Task<IReadOnlyList<ApprovedQuery>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(q => q.Name).ToList();
    public Task<ApprovedQuery?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(ApprovedQuery query, CancellationToken ct = default) => _store.UpsertAsync(query, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonCodeLibraryRepository(MetadataOptions options) : ICodeLibraryRepository
{
    private readonly JsonCollection<CodeSnippet> _store = new(Path.Combine(options.MetadataPath, "code-library.json"), c => c.Id, options);
    public async Task<IReadOnlyList<CodeSnippet>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
    public Task<CodeSnippet?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(CodeSnippet c, CancellationToken ct = default) => _store.UpsertAsync(c, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonStepGroupRepository(MetadataOptions options) : IStepGroupRepository
{
    private readonly JsonCollection<StepGroup> _store = new(Path.Combine(options.MetadataPath, "step-groups.json"), g => g.Id, options);
    public async Task<IReadOnlyList<StepGroup>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    public Task<StepGroup?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(StepGroup g, CancellationToken ct = default) => _store.UpsertAsync(g, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonNotebookRepository(MetadataOptions options) : INotebookRepository
{
    private readonly JsonCollection<Notebook> _store = new(Path.Combine(options.MetadataPath, "notebooks.json"), n => n.Id, options);
    public async Task<IReadOnlyList<Notebook>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
    public Task<Notebook?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(Notebook n, CancellationToken ct = default) => _store.UpsertAsync(n, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonBackfillRepository(MetadataOptions options) : IBackfillRepository
{
    private readonly JsonCollection<Backfill> _store = new(Path.Combine(options.MetadataPath, "backfills.json"), b => b.Id, options);
    public async Task<IReadOnlyList<Backfill>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderByDescending(b => b.CreatedAt).ToList();
    public Task<Backfill?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(Backfill b, CancellationToken ct = default) => _store.UpsertAsync(b, ct);
}

public sealed class JsonProjectRepository(MetadataOptions options) : IProjectRepository
{
    private readonly JsonCollection<Project> _store = new(Path.Combine(options.MetadataPath, "projects.json"), p => p.Id, options);
    public async Task<IReadOnlyList<Project>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    public Task<Project?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(Project project, CancellationToken ct = default) => _store.UpsertAsync(project, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonChartRepository(MetadataOptions options) : IChartRepository
{
    private readonly JsonCollection<ChartDefinition> _store = new(Path.Combine(options.MetadataPath, "charts.json"), c => c.Id, options);
    public async Task<IReadOnlyList<ChartDefinition>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(c => c.Name).ToList();
    public Task<ChartDefinition?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(ChartDefinition chart, CancellationToken ct = default) => _store.UpsertAsync(chart, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonDashboardRepository(MetadataOptions options) : IDashboardRepository
{
    private readonly JsonCollection<Dashboard> _store = new(Path.Combine(options.MetadataPath, "dashboards.json"), d => d.Id, options);
    public async Task<IReadOnlyList<Dashboard>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(d => d.Name).ToList();
    public Task<Dashboard?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(Dashboard dashboard, CancellationToken ct = default) => _store.UpsertAsync(dashboard, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonDeploymentRepository(MetadataOptions options) : IDeploymentRepository
{
    private readonly JsonCollection<Deployment> _store = new(Path.Combine(options.MetadataPath, "deployments.json"), d => d.Id, options);
    public async Task<IReadOnlyList<Deployment>> ListAsync(Guid? pipelineId = null, CancellationToken ct = default) =>
        (await _store.ListAsync(d => pipelineId is null || d.PipelineId == pipelineId, ct)).OrderByDescending(d => d.At).ToList();
    public Task AddAsync(Deployment deployment, CancellationToken ct = default) => _store.UpsertAsync(deployment, ct);
}

/// <summary>Alert history, newest first, capped at 2,000 entries.</summary>
public sealed class JsonNotificationLog(MetadataOptions options) : INotificationLog
{
    private const int Cap = INotificationLog.RetainedLimit;
    private readonly JsonCollection<NotificationRecord> _store = new(Path.Combine(options.MetadataPath, "notifications.json"), n => n.Id, options);
    public async Task<IReadOnlyList<NotificationRecord>> ListAsync(int take = 500, CancellationToken ct = default) =>
        (await _store.ListAsync(ct)).OrderByDescending(n => n.At).Take(take).ToList();
    public async Task AddAsync(NotificationRecord record, CancellationToken ct = default)
    {
        await _store.UpsertAsync(record, ct);
        var all = await _store.ListAsync(ct);
        if (all.Count > Cap)
        {
            var cutoff = all.OrderByDescending(n => n.At).ElementAt(Cap - 1).At;
            await _store.RemoveWhereAsync(n => n.At < cutoff, ct);
        }
    }
}

public sealed class JsonSchemaDriftRepository(MetadataOptions options) : ISchemaDriftRepository
{
    private readonly JsonCollection<SchemaDriftEvent> _store = new(Path.Combine(options.MetadataPath, "schema-drift.json"), e => e.Id, options);
    public async Task<IReadOnlyList<SchemaDriftEvent>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderByDescending(e => e.DetectedAt).ToList();
    public Task<SchemaDriftEvent?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(SchemaDriftEvent e, CancellationToken ct = default) => _store.UpsertAsync(e, ct);
}

public sealed class JsonCatalogRepository(MetadataOptions options) : ICatalogRepository
{
    private readonly JsonCollection<CatalogEntry> _store = new(Path.Combine(options.MetadataPath, "catalog.json"), e => e.Id, options);
    public Task<IReadOnlyList<CatalogEntry>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public async Task<CatalogEntry?> FindAsync(Guid connectionId, string objectPath, CancellationToken ct = default) =>
        (await _store.ListAsync(e => e.ConnectionId == connectionId && string.Equals(e.ObjectPath, objectPath, StringComparison.OrdinalIgnoreCase), ct)).FirstOrDefault();
    public Task SaveAsync(CatalogEntry entry, CancellationToken ct = default) => _store.UpsertAsync(entry, ct);
}

public sealed class JsonDataContractRepository(MetadataOptions options) : IDataContractRepository
{
    private readonly JsonCollection<DataContract> _store = new(Path.Combine(options.MetadataPath, "data-contracts.json"), c => c.Id, options);
    public Task<IReadOnlyList<DataContract>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public async Task<DataContract?> ForPipelineAsync(Guid pipelineId, CancellationToken ct = default) =>
        (await _store.ListAsync(c => c.PipelineId == pipelineId, ct)).FirstOrDefault();
    public Task SaveAsync(DataContract contract, CancellationToken ct = default) => _store.UpsertAsync(contract, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonDataProductRepository(MetadataOptions options) : IDataProductRepository
{
    private readonly JsonCollection<DataProduct> _store = new(Path.Combine(options.MetadataPath, "data-products.json"), p => p.Id, options);
    public async Task<IReadOnlyList<DataProduct>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(p => p.Name).ToList();
    public Task<DataProduct?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(DataProduct product, CancellationToken ct = default) => _store.UpsertAsync(product, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonFeatureSetRepository(MetadataOptions options) : IFeatureSetRepository
{
    private readonly JsonCollection<FeatureSet> _store = new(Path.Combine(options.MetadataPath, "feature-sets.json"), s => s.Id, options);
    public async Task<IReadOnlyList<FeatureSet>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(s => s.Name).ToList();
    public Task<FeatureSet?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(FeatureSet set, CancellationToken ct = default) => _store.UpsertAsync(set, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonTriggerTokenRepository(MetadataOptions options) : ITriggerTokenRepository
{
    private readonly JsonCollection<TriggerToken> _store = new(Path.Combine(options.MetadataPath, "trigger-tokens.json"), t => t.Id, options);
    public Task<IReadOnlyList<TriggerToken>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task SaveAsync(TriggerToken token, CancellationToken ct = default) => _store.UpsertAsync(token, ct);
}

public sealed class JsonLlmUsageRepository(MetadataOptions options) : ILlmUsageRepository
{
    /// <summary>Kept for 13 months; older entries are dropped as new ones arrive.</summary>
    private readonly JsonCollection<LlmUsage> _store = new(Path.Combine(options.MetadataPath, "llm-usage.json"), u => u.Id, options);
    private int _writes;
    public async Task<IReadOnlyList<LlmUsage>> ListAsync(DateTimeOffset since, CancellationToken ct = default) =>
        (await _store.ListAsync(u => u.At >= since, ct)).OrderByDescending(u => u.At).ToList();
    public async Task AddAsync(LlmUsage usage, CancellationToken ct = default)
    {
        await _store.UpsertAsync(usage, ct);
        if (Interlocked.Increment(ref _writes) % 200 == 0)
        {
            var cutoff = DateTimeOffset.UtcNow.AddMonths(-13);
            foreach (var old in (await _store.ListAsync(u => u.At < cutoff, ct)).ToList()) await _store.DeleteAsync(old.Id, ct);
        }
    }
    public async Task<long> MonthTokensAsync(string profile, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var start = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        return (await _store.ListAsync(u => u.At >= start && string.Equals(u.Profile, profile, StringComparison.OrdinalIgnoreCase), ct)).Sum(u => u.InputTokens + u.OutputTokens);
    }
}

public sealed class JsonPromptRepository(MetadataOptions options) : IPromptRepository
{
    private readonly JsonCollection<PromptTemplate> _store = new(Path.Combine(options.MetadataPath, "prompts.json"), p => p.Id, options);
    public async Task<IReadOnlyList<PromptTemplate>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    public Task<PromptTemplate?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(PromptTemplate p, CancellationToken ct = default) => _store.UpsertAsync(p, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonKnowledgeRepository(MetadataOptions options) : IKnowledgeRepository
{
    private readonly JsonCollection<KnowledgeBank> _banks = new(Path.Combine(options.MetadataPath, "knowledge-banks.json"), b => b.Id, options);
    private readonly JsonCollection<KnowledgeChunk> _chunks = new(Path.Combine(options.MetadataPath, "knowledge-chunks.json"), c => c.Id, options);
    public async Task<IReadOnlyList<KnowledgeBank>> ListAsync(CancellationToken ct = default) => (await _banks.ListAsync(ct)).OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
    public Task<KnowledgeBank?> GetAsync(Guid id, CancellationToken ct = default) => _banks.GetAsync(id, ct);
    public Task SaveAsync(KnowledgeBank bank, CancellationToken ct = default) => _banks.UpsertAsync(bank, ct);
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await ReplaceChunksAsync(id, null, [], ct);
        await _banks.DeleteAsync(id, ct);
    }
    public async Task<IReadOnlyList<KnowledgeChunk>> ChunksAsync(Guid bankId, CancellationToken ct = default) =>
        (await _chunks.ListAsync(c => c.BankId == bankId, ct)).OrderBy(c => c.Document).ThenBy(c => c.Index).ToList();
    /// <summary>Replaces the chunks of one document (or of the whole bank when documentId is null).</summary>
    public async Task ReplaceChunksAsync(Guid bankId, Guid? documentId, IReadOnlyList<KnowledgeChunk> chunks, CancellationToken ct = default)
    {
        foreach (var old in (await _chunks.ListAsync(c => c.BankId == bankId && (documentId is null || c.DocumentId == documentId), ct)).ToList())
            await _chunks.DeleteAsync(old.Id, ct);
        foreach (var c in chunks) await _chunks.UpsertAsync(c, ct);
    }
}

public sealed class JsonAggregateRepository(MetadataOptions options) : IAggregateRepository
{
    private readonly JsonCollection<AggregateDefinition> _store = new(Path.Combine(options.MetadataPath, "aggregates.json"), a => a.Id, options);
    public async Task<IReadOnlyList<AggregateDefinition>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    public Task<AggregateDefinition?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(AggregateDefinition a, CancellationToken ct = default) => _store.UpsertAsync(a, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonGitLinkRepository(MetadataOptions options) : IGitLinkRepository
{
    private readonly JsonCollection<GitLink> _store = new(Path.Combine(options.MetadataPath, "git-links.json"), l => l.Id, options);
    public Task<IReadOnlyList<GitLink>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task SaveAsync(GitLink link, CancellationToken ct = default) => _store.UpsertAsync(link, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonCommentRepository(MetadataOptions options) : ICommentRepository
{
    private readonly JsonCollection<Comment> _store = new(Path.Combine(options.MetadataPath, "comments.json"), c => c.Id, options);
    public async Task<IReadOnlyList<Comment>> ListForAsync(string objectType, string objectId, CancellationToken ct = default) =>
        (await _store.ListAsync(c => c.ObjectType == objectType && c.ObjectId == objectId, ct)).ToList();
    public Task<IReadOnlyList<Comment>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task<Comment?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(Comment c, CancellationToken ct = default) => _store.UpsertAsync(c, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonInboxRepository(MetadataOptions options) : IInboxRepository
{
    private readonly JsonCollection<InboxItem> _store = new(Path.Combine(options.MetadataPath, "inbox.json"), i => i.Id, options);
    public async Task<IReadOnlyList<InboxItem>> ListForAsync(string userName, CancellationToken ct = default) =>
        (await _store.ListAsync(i => string.Equals(i.UserName, userName, StringComparison.OrdinalIgnoreCase), ct)).ToList();
    /// <summary>Read items older than 180 days are dropped, and each person keeps at most 500 items (oldest go first).</summary>
    public async Task SaveAsync(InboxItem item, CancellationToken ct = default)
    {
        await _store.UpsertAsync(item, ct);
        if (Interlocked.Increment(ref _writes) % 50 != 0) return;
        var readCutoff = DateTimeOffset.UtcNow.AddDays(-180);
        await _store.RemoveWhereAsync(i => i.ReadAt is not null && i.CreatedAt < readCutoff, ct);
        var mine = (await _store.ListAsync(i => string.Equals(i.UserName, item.UserName, StringComparison.OrdinalIgnoreCase), ct)).OrderByDescending(i => i.CreatedAt).ToList();
        if (mine.Count > MaxPerUser)
        {
            var drop = mine.Skip(MaxPerUser).Select(i => i.Id).ToHashSet();
            await _store.RemoveWhereAsync(i => drop.Contains(i.Id), ct);
        }
    }

    public const int MaxPerUser = 500;
    private int _writes;
}

public sealed class JsonPluginRepository(MetadataOptions options) : IPluginRepository
{
    private readonly JsonCollection<Plugin> _store = new(Path.Combine(options.MetadataPath, "plugins.json"), p => p.Id, options);
    public async Task<IReadOnlyList<Plugin>> ListAsync(CancellationToken ct = default) => (await _store.ListAsync(ct)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    public Task SaveAsync(Plugin plugin, CancellationToken ct = default) => _store.UpsertAsync(plugin, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonIntelligenceRepository(MetadataOptions options) : IIntelligenceRepository
{
    private readonly JsonCollection<Finding> _findings = new(Path.Combine(options.MetadataPath, "intel-findings.json"), f => f.Id, options);
    private readonly JsonCollection<ImprovementPlan> _plans = new(Path.Combine(options.MetadataPath, "intel-plans.json"), p => p.Id, options);
    private readonly JsonCollection<Investigation> _runs = new(Path.Combine(options.MetadataPath, "intel-investigations.json"), i => i.Id, options);

    public Task<IReadOnlyList<Finding>> FindingsAsync(Guid projectId, CancellationToken ct = default) => _findings.ListAsync(f => f.ProjectId == projectId, ct);
    public Task<Finding?> FindingAsync(Guid id, CancellationToken ct = default) => _findings.GetAsync(id, ct);
    public Task SaveAsync(Finding finding, CancellationToken ct = default) => _findings.UpsertAsync(finding, ct);
    public Task<IReadOnlyList<ImprovementPlan>> PlansAsync(Guid? projectId, CancellationToken ct = default) => _plans.ListAsync(p => projectId is null || p.ProjectId == projectId, ct);
    public Task<ImprovementPlan?> PlanAsync(Guid id, CancellationToken ct = default) => _plans.GetAsync(id, ct);
    public Task SaveAsync(ImprovementPlan plan, CancellationToken ct = default) => _plans.UpsertAsync(plan, ct);
    public Task<IReadOnlyList<Investigation>> InvestigationsAsync(Guid projectId, int take, CancellationToken ct = default) =>
        _runs.PickAsync(all => all.Where(i => i.ProjectId == projectId).OrderByDescending(i => i.At).Take(take), ct);
    public Task SaveAsync(Investigation investigation, CancellationToken ct = default) => _runs.UpsertAsync(investigation, ct);

    public async Task<int> TrimInvestigationsAsync(Guid projectId, int keep, CancellationToken ct = default)
    {
        var old = (await _runs.PickAsync(all => all.Where(i => i.ProjectId == projectId).OrderByDescending(i => i.At).Skip(keep), ct)).Select(i => i.Id).ToHashSet();
        return old.Count == 0 ? 0 : await _runs.RemoveWhereAsync(i => old.Contains(i.Id), ct);
    }
}
