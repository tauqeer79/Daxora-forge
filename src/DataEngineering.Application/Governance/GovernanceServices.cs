using DataEngineering.Application.Connections;
using DataEngineering.Application.Pipelines;
using DataEngineering.Compiler;
using DataEngineering.DataQuality;
using DataEngineering.Domain;
using DataEngineering.Domain.Ir;

namespace DataEngineering.Application.Governance;

// ------------------------------------------------------------------ data quality

public sealed record QualityRow(PipelineDefinition Pipeline, int Rules, RunRecord? LastChecked, IReadOnlyList<(DateTimeOffset At, double Score, Guid RunId)> Trend,
    int BreachedRuns30d, int CheckedRuns30d);

public sealed class QualityAppService(IPipelineRepository pipelines, IRunRepository runs, AccessGuard guard, Platform.ProjectService projectScope)
{
    public async Task<IReadOnlyList<QualityRow>> OverviewAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var since = DateTimeOffset.UtcNow.AddDays(-30);
        var all = await runs.QueryAsync(new RunQuery { QueuedSince = since.AddDays(-60) }, ct);   // the trend shows the last 20 checked runs
        var scope = await projectScope.ScopeAsync(ct);
        return (await pipelines.ListAsync(ct)).Where(p => scope.Sees(p.ProjectId))
            .Select(p =>
            {
                var checkedRuns = all.Where(r => r.PipelineId == p.Id && r.Quality.Count > 0).OrderByDescending(r => r.QueuedAt).ToList();
                return new QualityRow(p, p.QualityRules.Count(r => r.Enabled), checkedRuns.FirstOrDefault(),
                    checkedRuns.Take(20).Reverse().Select(r => (r.QueuedAt, r.QualityScore ?? 0, r.Id)).ToList(),
                    checkedRuns.Count(r => r.QueuedAt > since && r.Quality.Any(q => !q.Passed)), checkedRuns.Count(r => r.QueuedAt > since));
            })
            .Where(r => r.Rules > 0 || r.LastChecked is not null)
            .OrderBy(r => r.LastChecked?.QualityScore ?? 101).ThenBy(r => r.Pipeline.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<IReadOnlyList<RunRecord>> HistoryAsync(Guid pipelineId, int take = 50, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return (await runs.QueryAsync(new RunQuery { PipelineId = pipelineId, Take = Math.Min(2000, take * 10) }, ct)).Where(r => r.Quality.Count > 0).Take(take).ToList();
    }
}

// ------------------------------------------------------------------ schema drift

public sealed record DriftCheckResult(PipelineDefinition Pipeline, IReadOnlyList<SchemaChange> Changes, bool WouldStop, string? Error)
{
    /// <summary>What is downstream of the pipeline: its target, and pipelines (transitively) that read that target.</summary>
    public IReadOnlyList<string> Impact { get; init; } = [];
}

public sealed class DriftAppService(ISchemaDriftRepository drifts, IPipelineRepository pipelines, IPackageStore packages, IConnectionRepository connections,
    PipelineAppService pipelineService, ConnectionAppService connectionService, AccessGuard guard, AuditWriter audit, Platform.ProjectService projectScope)
{
    /// <summary>Target of the pipeline, then every pipeline that reads that target as a source or lookup, transitively.</summary>
    public static IReadOnlyList<string> Downstream(PipelineDefinition start, IReadOnlyList<PipelineDefinition> all)
    {
        var impact = new List<string>();
        var seen = new HashSet<Guid> { start.Id };
        var queue = new Queue<PipelineDefinition>([start]);
        while (queue.Count > 0 && impact.Count < 50)
        {
            var p = queue.Dequeue();
            var target = string.IsNullOrEmpty(p.Target.Schema) ? p.Target.Table : DataEngineering.Connectors.Abstractions.ConnectorExtensions.JoinObjectPath(p.Target.Schema, p.Target.Table);
            impact.Add($"{p.Name} writes {target}");
            foreach (var q in all.Where(q => !seen.Contains(q.Id) && Reads(q, p.Target.ConnectionId, p.Target.Schema, p.Target.Table)))
            {
                seen.Add(q.Id);
                impact.Add($"{q.Name} reads {target}");
                queue.Enqueue(q);
            }
        }
        return impact;
    }

    private static bool Reads(PipelineDefinition q, Guid connectionId, string schema, string table)
    {
        bool Same(Guid id, string path) => id == connectionId && (string.Equals(path, table, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, $"{schema}.{table}", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/" + table, StringComparison.OrdinalIgnoreCase));
        return Same(q.Source.ConnectionId, q.Source.ObjectPath) || q.Steps.Any(s => s.Enabled && s.Other is not null && Same(s.Other.ConnectionId, s.Other.ObjectPath));
    }

    public async Task<IReadOnlyList<SchemaDriftEvent>> ListAsync(bool includeAcknowledged, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var visible = await projectScope.PipelineFilterAsync(ct);
        return (await drifts.ListAsync(ct)).Where(e => (includeAcknowledged || !e.Acknowledged) && visible(e.PipelineId)).ToList();
    }

    public async Task AcknowledgeAsync(Guid id, string? note, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var e = await drifts.GetAsync(id, ct) ?? throw new NotFoundException("The drift event no longer exists.");
        if (await pipelines.GetAsync(e.PipelineId, ct) is { } owner) await projectScope.RequireEditAsync(owner.ProjectId, ct);
        e.Acknowledged = true; e.AcknowledgedBy = user.UserName; e.AcknowledgedAt = DateTimeOffset.UtcNow; e.Note = Text.Clean(note);
        await drifts.SaveAsync(e, ct);
        await audit.WriteAsync(user.UserName, "drift.acknowledge", e.PipelineName, $"{e.Changes.Count} change(s){(e.Note.Length > 0 ? $": {e.Note}" : "")}", ct: ct);
    }

    /// <summary>The schema the version that runs was compiled against (deployed, else latest); falls back to the design.</summary>
    private async Task<(IReadOnlyList<IrSourceColumn> Expected, DriftPolicy Policy, int Version)> ExpectedAsync(PipelineDefinition p, CancellationToken ct)
    {
        var version = p.DeployedVersion ?? p.CurrentVersion;
        var bytes = version == 0 ? null : await packages.LoadAsync(p.Id, version, ct);
        var q = bytes is null ? null : PackageSerializer.Read(bytes).Quality;
        if (q is { ExpectedSource.Count: > 0 }) return (q.ExpectedSource, q.DriftPolicy, version);
        return (p.Columns.Select(c => new IrSourceColumn(c.SourceName, c.SourceType, c.SourceCanonical, c.Include, c.SourceNullable, c.SourceLength, c.Include && c.IsKey)).ToList(), p.DriftPolicy, version);
    }

    /// <summary>Reads the live source header and compares it, without running the pipeline. New changes are recorded.</summary>
    public async Task<DriftCheckResult> CheckAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunPipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireRunAsync(p.ProjectId, ct);
        var (expected, policy, version) = await ExpectedAsync(p, ct);
        IReadOnlyList<SchemaChange> changes;
        try
        {
            var live = await pipelineService.PreviewAsync(p.Source.ConnectionId, p.Source.ObjectPath, ct, p.Source.IsQuery ? p.Source.Query : null);
            changes = SchemaDrift.Compare(expected, live.Columns.Select(c => new SchemaDrift.Actual(c.Name, c.NativeType, c.IsTyped ? c.Type.Type : null, c.IsTyped ? c.Nullable : null, c.IsTyped ? c.Type.Length : null)).ToList());
        }
        catch (AppException ex) when (ex is not AccessDeniedException)
        {
            // A source that answers discovery but no longer lists the object: the table or view was dropped or renamed.
            var gone = false;
            if (!p.Source.IsQuery)
            {
                try
                {
                    var listed = await connectionService.DiscoverAsync(p.Source.ConnectionId, ct);
                    gone = !listed.Truncated && !listed.Objects.Any(o => string.Equals(o.Path, p.Source.ObjectPath, StringComparison.OrdinalIgnoreCase));
                }
                catch (Exception) when (!ct.IsCancellationRequested) { /* source unreachable: report the original error */ }
            }
            if (!gone) return new(p, [], false, ex.Message);
            changes = [SchemaDrift.ObjectRemoved(p.Source.ObjectPath)];
        }
        if (changes.Count > 0)
        {
            var src = await connections.GetAsync(p.Source.ConnectionId, ct);
            var fresh = new SchemaDriftEvent
            {
                PipelineId = p.Id, PipelineName = p.Name, Version = version, ConnectionName = src?.Name ?? "", ObjectPath = p.Source.ObjectPath,
                DetectedBy = "Check", Changes = changes.ToList(),
            };
            var open = (await drifts.ListAsync(ct)).FirstOrDefault(e => e.PipelineId == p.Id && !e.Acknowledged && e.Signature == fresh.Signature);
            if (open is null) await drifts.SaveAsync(fresh, ct);
            else { open.Occurrences++; open.LastSeenAt = DateTimeOffset.UtcNow; await drifts.SaveAsync(open, ct); }
        }
        await audit.WriteAsync(user.UserName, "drift.check", p.Name, changes.Count == 0 ? "no changes" : SchemaDrift.Summary(changes), ct: ct);
        return new(p, changes, SchemaDrift.Stops(policy, changes), null) { Impact = changes.Count == 0 ? [] : Downstream(p, await pipelines.ListAsync(ct)) };
    }

    public async Task<IReadOnlyList<DriftCheckResult>> CheckAllAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.RunPipelines, ct);
        var results = new List<DriftCheckResult>();
        var scope = await projectScope.ScopeAsync(ct);
        foreach (var p in (await pipelines.ListAsync(ct)).Where(p => !p.IsDisabled && p.CurrentVersion > 0 && scope.Sees(p.ProjectId) && scope.CanRun(p.ProjectId)).OrderBy(p => p.Name))
            results.Add(await CheckAsync(p.Id, ct));
        return results;
    }
}

// ------------------------------------------------------------------ catalog

public enum CatalogUsage { Source, Destination, Lookup }

public sealed record CatalogUse(PipelineDefinition Pipeline, CatalogUsage Usage);

/// <summary>Operational evidence about an object, from runs and pipeline designs (never guessed).</summary>
public sealed record CatalogHealth(DateTimeOffset? LastLoadedAt, string? LoadedBy, long? RowsLastLoad, double? QualityScore, long? RowCount,
    IReadOnlyList<CatalogRelationship> Relationships);

/// <summary>A link between two objects that a pipeline relies on: a lookup join or a reference (FK) quality rule.</summary>
public sealed record CatalogRelationship(string Columns, string OtherObject, string Via);

public sealed record CatalogItem(Guid ConnectionId, string ConnectionName, string ConnectorKey, string ObjectPath, CatalogEntry? Entry, ObjectProfile? Profile,
    IReadOnlyList<CatalogUse> UsedBy)
{
    public CatalogHealth Health { get; init; } = new(null, null, null, null, null, []);
    public string Freshness => Health.LastLoadedAt is not { } t ? "never loaded here" : (DateTimeOffset.UtcNow - t) switch
    {
        var a when a.TotalHours < 1 => $"{Math.Max(1, (int)a.TotalMinutes)} min ago",
        var a when a.TotalDays < 2 => $"{(int)a.TotalHours} h ago",
        var a => $"{(int)a.TotalDays} days ago",
    };
    public string Name => Entry?.DisplayName is { Length: > 0 } n ? n : ObjectPath;
    public int SensitiveColumns => Columns.Count(c => c.Sensitive);
    public IReadOnlyList<CatalogColumnView> Columns => CatalogAppService.ColumnsOf(this);
    public string Key => $"{ConnectionId:N}|{ObjectPath}";
}

public sealed record CatalogColumnView(string Name, string Type, double? NullPct, long? Distinct, bool Sensitive, bool SensitiveFromProfile, string Description, IReadOnlyList<string> Tags);

public sealed record CatalogEdit(string DisplayName, string Description, string Owner, IReadOnlyList<string> Tags, DataClassification Classification, bool Certified,
    IReadOnlyList<CatalogColumn> Columns);

public sealed class CatalogAppService(ICatalogRepository catalog, IConnectionRepository connections, IProfileStore profiles, IPipelineRepository pipelines,
    ConnectionAppService connectionService, PipelineAppService pipelineService, AccessGuard guard, AuditWriter audit,
    IRunRepository runs, ISettingsStore settings, ISecretProtector secrets, ILlmChat chat, Platform.ProjectService projectScope)
{
    private static CatalogHealth HealthOf(Guid conn, string path, Connection c, IReadOnlyList<PipelineDefinition> pipes, IReadOnlyList<RunRecord> allRuns, CatalogEntry? entry)
    {
        var writers = pipes.Where(p => p.Target.ConnectionId == conn && Same(TargetPath(p, c), path)).Select(p => p.Id).ToHashSet();
        var last = allRuns.Where(r => writers.Contains(r.PipelineId) && r.Status == RunStatus.Succeeded).MaxBy(r => r.EndedAt);
        var rels = new List<CatalogRelationship>();
        foreach (var p in pipes)
        {
            var isSource = p.Source.ConnectionId == conn && Same(p.Source.ObjectPath, path);
            foreach (var st in p.Steps.Where(st => st.Enabled && st.Kind == StepKind.Lookup && st.Other is not null))
            {
                var keys = string.Join(", ", st.Keys.Select(k => $"{k.Left} = {k.Right}"));
                if (isSource) rels.Add(new(keys, st.Other!.ObjectPath, $"lookup in {p.Name}"));
                else if (st.Other!.ConnectionId == conn && Same(st.Other.ObjectPath, path)) rels.Add(new(keys, p.Source.ObjectPath, $"lookup in {p.Name}"));
            }
            if (isSource || writers.Contains(p.Id))
                foreach (var r in p.QualityRules.Where(r => r.Enabled && r.Kind == QualityRuleKind.ReferenceExists && r.Reference is not null))
                    rels.Add(new($"{string.Join(", ", r.Columns)} → {r.ReferenceColumn}", r.Reference!.ObjectPath, $"reference rule in {p.Name}"));
        }
        return new(last?.EndedAt, last?.PipelineName, last?.RowsWritten, last?.QualityScore, entry?.ScannedRows, rels.DistinctBy(x => (x.Columns, x.OtherObject)).ToList());
    }

    /// <summary>
    /// Asks the configured LLM to draft descriptions from metadata only (names, types, null and distinct rates; no row values).
    /// The draft waits for a catalog manager to approve it; nothing is published automatically.
    /// </summary>
    /// <summary>Catalog changes follow the connection's project: Editor or Owner there (shared connections follow the platform role).</summary>
    private async Task RequireEditConnectionAsync(Guid connectionId, CancellationToken ct)
    {
        var c = await connections.GetAsync(connectionId, ct) ?? throw new NotFoundException("The connection no longer exists.");
        await projectScope.RequireEditAsync(c.ProjectId, ct);
    }

    public async Task<CatalogEntry> DraftDescriptionsAsync(Guid connectionId, string objectPath, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageCatalog, ct);
        await RequireEditConnectionAsync(connectionId, ct);
        var item = await GetAsync(connectionId, objectPath, ct) ?? throw new NotFoundException("The object is not in the catalog.");
        if (item.Columns.Count == 0) throw new ValidationException("Refresh the columns or profile the object first; there is nothing to describe yet.");
        var s = await settings.GetAsync(ct);
        if (!s.Llm.IsConfigured) throw new ValidationException("Configure the local LLM in Admin › LLM Settings first.");
        var endpoint = new LlmEndpoint(s.Llm.Endpoint, s.Llm.Model, s.Llm.ProtectedApiKey is null ? null : secrets.Unprotect(s.Llm.ProtectedApiKey), TimeSpan.FromSeconds(s.Llm.TimeoutSeconds));
        var meta = string.Join("\n", item.Columns.Take(200).Select(c => $"- {c.Name}: {c.Type}" + (c.NullPct is { } n ? $", {n:0.#}% empty" : "") + (c.Distinct is { } d ? $", {d:N0} distinct" : "")));
        const string system = "You write short business descriptions for a data catalog. Use only the metadata given; do not invent facts. " +
                              "Answer with JSON only: {\"description\": \"one or two sentences\", \"columns\": {\"<column>\": \"short description\"}}";
        var prompt = $"Object: {objectPath} (connection type {item.ConnectorKey})\nColumns:\n{meta}";
        string raw;
        try { using (GenAi.LlmPurpose.Begin("catalog descriptions")) raw = await chat.CompleteAsync(endpoint, system, prompt, ct); }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested) { throw new ValidationException($"The LLM did not answer: {ex.Message}"); }
        var (desc, cols) = ParseDraft(raw, item.Columns.Select(c => c.Name).ToList());
        var e = await catalog.FindAsync(connectionId, objectPath, ct) ?? new CatalogEntry { ConnectionId = connectionId, ObjectPath = objectPath };
        e.DraftDescription = desc;
        e.DraftColumns = cols;
        e.DraftBy = $"AI ({s.Llm.Model}) for {user.UserName}";
        e.DraftAt = DateTimeOffset.UtcNow;
        await catalog.SaveAsync(e, ct);
        await audit.WriteAsync(user.UserName, "catalog.ai-draft", objectPath, $"{cols.Count} column description(s) drafted", ct: ct);
        return e;
    }

    /// <summary>Validates the LLM's JSON: only known columns, plain text, bounded length.</summary>
    public static (string Description, List<CatalogColumn> Columns) ParseDraft(string raw, IReadOnlyList<string> known)
    {
        var start = raw.IndexOf('{'); var end = raw.LastIndexOf('}');
        if (start < 0 || end <= start) throw new ValidationException("The LLM answer was not JSON.");
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(raw[start..(end + 1)]);
            static string Clip(string? t, int max) { var c = Text.Clean(t); return c.Length > max ? c[..max] : c; }
            var desc = doc.RootElement.TryGetProperty("description", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.String ? Clip(d.GetString(), 600) : "";
            var cols = new List<CatalogColumn>();
            if (doc.RootElement.TryGetProperty("columns", out var cs) && cs.ValueKind == System.Text.Json.JsonValueKind.Object)
                foreach (var p in cs.EnumerateObject())
                {
                    var name = known.FirstOrDefault(k => string.Equals(k, p.Name, StringComparison.OrdinalIgnoreCase));
                    if (name is null || p.Value.ValueKind != System.Text.Json.JsonValueKind.String) continue;
                    var text = Clip(p.Value.GetString(), 300);
                    if (text.Length > 0) cols.Add(new CatalogColumn { Name = name, Description = text });
                }
            if (desc.Length == 0 && cols.Count == 0) throw new ValidationException("The LLM answer had no usable descriptions.");
            return (desc, cols);
        }
        catch (System.Text.Json.JsonException ex) { throw new ValidationException($"The LLM answer was not valid JSON: {ex.Message}"); }
    }

    /// <summary>Approve copies the draft into the published description (only empty column descriptions are filled); reject discards it.</summary>
    public async Task ResolveDraftAsync(Guid connectionId, string objectPath, bool approve, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageCatalog, ct);
        await RequireEditConnectionAsync(connectionId, ct);
        var e = await catalog.FindAsync(connectionId, objectPath, ct);
        if (e?.DraftAt is null) throw new ValidationException("There is no draft to review.");
        if (approve)
        {
            if (!string.IsNullOrEmpty(e.DraftDescription)) e.Description = e.DraftDescription;
            foreach (var d in e.DraftColumns)
            {
                var c = e.Columns.FirstOrDefault(x => string.Equals(x.Name, d.Name, StringComparison.OrdinalIgnoreCase));
                if (c is null) e.Columns.Add(new CatalogColumn { Name = d.Name, Description = d.Description });
                else if (c.Description.Length == 0) c.Description = d.Description;
            }
            e.UpdatedBy = user.UserName;
            e.UpdatedAt = DateTimeOffset.UtcNow;
        }
        var count = e.DraftColumns.Count;
        e.DraftDescription = null; e.DraftColumns = []; e.DraftBy = ""; e.DraftAt = null;
        await catalog.SaveAsync(e, ct);
        await audit.WriteAsync(user.UserName, approve ? "catalog.ai-approve" : "catalog.ai-reject", objectPath, $"{count} column description(s)", ct: ct);
    }

    /// <summary>Everything known about each object: catalog entries, profiles, and pipeline sources, targets and lookups.</summary>
    public async Task<IReadOnlyList<CatalogItem>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewConnections, ct);
        var scope = await projectScope.ScopeAsync(ct);
        var conns = (await connections.ListAsync(ct)).Where(c => scope.CanOpen(c.ProjectId)).ToDictionary(c => c.Id);
        var entries = await catalog.ListAsync(ct);
        var profs = await profiles.ListAsync(ct);
        var pipes = (await pipelines.ListAsync(ct)).Where(p => scope.CanOpen(p.ProjectId)).ToList();
        var allRuns = await runs.LatestPerPipelineAsync(new RunQuery { Statuses = [RunStatus.Succeeded] }, ct);
        var keys = new Dictionary<string, (Guid Conn, string Path)>(StringComparer.OrdinalIgnoreCase);
        void Add(Guid c, string path) { if (c != Guid.Empty && path.Length > 0 && path != "(query)") keys.TryAdd($"{c:N}|{path}", (c, path)); }
        foreach (var e in entries) Add(e.ConnectionId, e.ObjectPath);
        foreach (var pr in profs) Add(pr.ConnectionId, pr.ObjectPath);
        foreach (var p in pipes)
        {
            Add(p.Source.ConnectionId, p.Source.ObjectPath);
            Add(p.Target.ConnectionId, TargetPath(p, conns.GetValueOrDefault(p.Target.ConnectionId)));
            foreach (var s in p.Steps.Where(s => s.Other is not null)) Add(s.Other!.ConnectionId, s.Other.ObjectPath);
        }
        return keys.Values.Where(k => conns.ContainsKey(k.Conn)).Select(k =>
        {
            var c = conns[k.Conn];
            var uses = new List<CatalogUse>();
            foreach (var p in pipes)
            {
                if (p.Source.ConnectionId == k.Conn && Same(p.Source.ObjectPath, k.Path)) uses.Add(new(p, CatalogUsage.Source));
                if (p.Target.ConnectionId == k.Conn && Same(TargetPath(p, c), k.Path)) uses.Add(new(p, CatalogUsage.Destination));
                if (p.Steps.Any(s => s.Other is { } o && o.ConnectionId == k.Conn && Same(o.ObjectPath, k.Path))) uses.Add(new(p, CatalogUsage.Lookup));
            }
            var entry = entries.FirstOrDefault(e => e.ConnectionId == k.Conn && Same(e.ObjectPath, k.Path));
            return new CatalogItem(k.Conn, c.Name, c.ConnectorKey, k.Path, entry,
                profs.Where(p => p.ConnectionId == k.Conn && Same(p.ObjectPath, k.Path)).MaxBy(p => p.ProfiledAt), uses)
            { Health = HealthOf(k.Conn, k.Path, c, pipes, allRuns, entry) };
        }).OrderBy(i => i.ConnectionName, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.ObjectPath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<CatalogItem?> GetAsync(Guid connectionId, string objectPath, CancellationToken ct = default) =>
        (await ListAsync(ct)).FirstOrDefault(i => i.ConnectionId == connectionId && Same(i.ObjectPath, objectPath));

    /// <summary>Search over names, descriptions, tags, owner and column names. Every word must match.</summary>
    public static IEnumerable<CatalogItem> Search(IEnumerable<CatalogItem> items, string? query)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return items;
        return items.Where(i =>
        {
            var hay = string.Join(" ", new[] { i.Name, i.ObjectPath, i.ConnectionName, i.ConnectorKey, i.Entry?.Description, i.Entry?.Owner, i.Entry?.Classification.ToString() }
                .Concat(i.Entry?.Tags ?? []).Concat(i.Columns.Select(c => c.Name)).Concat(i.Columns.SelectMany(c => c.Tags)).Concat(i.Columns.Select(c => c.Description)));
            return words.All(w => hay.Contains(w, StringComparison.OrdinalIgnoreCase));
        });
    }

    public async Task<CatalogEntry> SaveAsync(Guid connectionId, string objectPath, CatalogEdit edit, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageCatalog, ct);
        await RequireEditConnectionAsync(connectionId, ct);
        _ = await connections.GetAsync(connectionId, ct) ?? throw new NotFoundException("The connection no longer exists.");
        var e = await catalog.FindAsync(connectionId, objectPath, ct) ?? new CatalogEntry { ConnectionId = connectionId, ObjectPath = objectPath };
        var wasCertified = e.Certified;
        e.DisplayName = Text.Clean(edit.DisplayName);
        e.Description = Text.Clean(edit.Description);
        e.Owner = Text.Clean(edit.Owner);
        e.Tags = NormaliseTags(edit.Tags);
        e.Classification = edit.Classification;
        e.Certified = edit.Certified;
        if (edit.Certified && !wasCertified) e.CertifiedBy = user.UserName;
        if (!edit.Certified) e.CertifiedBy = "";
        e.Columns = edit.Columns.Where(c => c.Description.Trim().Length > 0 || c.Tags.Count > 0 || c.Sensitive is not null)
            .Select(c => new CatalogColumn { Name = c.Name, Description = c.Description.Trim(), Tags = NormaliseTags(c.Tags), Sensitive = c.Sensitive }).ToList();
        e.UpdatedBy = user.UserName;
        e.UpdatedAt = DateTimeOffset.UtcNow;
        await catalog.SaveAsync(e, ct);
        await audit.WriteAsync(user.UserName, "catalog.update", objectPath, $"{e.Classification}{(e.Certified ? ", certified" : "")}, {e.Tags.Count} tag(s)", ct: ct);
        return e;
    }

    public const int MaxColumnReads = 200;

    /// <summary>Registers every object a connection exposes, so it can be found and described before anyone profiles or loads it.</summary>
    public async Task<int> ScanAsync(Guid connectionId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageCatalog, ct);
        await RequireEditConnectionAsync(connectionId, ct);
        var result = await connectionService.DiscoverAsync(connectionId, ct);
        var added = 0; var read = 0;
        foreach (var o in result.Objects)
        {
            var e = await catalog.FindAsync(connectionId, o.Path, ct);
            if (e is null) { e = new CatalogEntry { ConnectionId = connectionId, ObjectPath = o.Path, UpdatedBy = user.UserName }; added++; }
            e.LastScannedAt = DateTimeOffset.UtcNow;
            e.ScannedRows = o.RowCount;
            // Read the column list too (header only), so the catalog shows columns right after a scan. Capped to keep scans quick.
            if (read < MaxColumnReads)
            {
                try
                {
                    var preview = await pipelineService.PreviewAsync(connectionId, o.Path, ct);
                    e.ScannedColumns = preview.Columns.Select(c => $"{c.Name}\t{(c.IsTyped ? c.Type.ToString() : "text")}").ToList();
                    read++;
                }
                catch (Exception ex) when (ex is AppException or InvalidOperationException or NotSupportedException or IOException) { /* keep the object; columns come later */ }
            }
            await catalog.SaveAsync(e, ct);
        }
        await audit.WriteAsync(user.UserName, "catalog.scan", connectionId.ToString(), $"{result.Objects.Count} object(s), {added} new, columns read for {read}", ct: ct);
        return added;
    }

    /// <summary>Reads the object's header through its connector so columns are known without a full profile.</summary>
    public async Task RefreshColumnsAsync(Guid connectionId, string objectPath, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageCatalog, ct);
        await RequireEditConnectionAsync(connectionId, ct);
        var preview = await pipelineService.PreviewAsync(connectionId, objectPath, ct);
        var e = await catalog.FindAsync(connectionId, objectPath, ct) ?? new CatalogEntry { ConnectionId = connectionId, ObjectPath = objectPath };
        e.ScannedColumns = preview.Columns.Select(c => $"{c.Name}\t{(c.IsTyped ? c.Type.ToString() : "text")}").ToList();
        e.LastScannedAt = DateTimeOffset.UtcNow;
        e.UpdatedBy = user.UserName;
        await catalog.SaveAsync(e, ct);
    }

    internal static IReadOnlyList<CatalogColumnView> ColumnsOf(CatalogItem i)
    {
        var notes = (i.Entry?.Columns ?? []).ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var list = new List<CatalogColumnView>();
        if (i.Profile is { } p)
        {
            foreach (var c in p.Columns.OrderBy(c => c.Ordinal))
            {
                var n = notes.GetValueOrDefault(c.Name);
                var fromProfile = c.Flags.HasFlag(ColumnFlags.Sensitive);
                list.Add(new(c.Name, c.Type.ToString(), c.NullPct, c.Distinct, n?.Sensitive ?? fromProfile, fromProfile, n?.Description ?? "", n?.Tags ?? []));
            }
            // Columns read from the source after the profile was taken (the schema grew since).
            if (i.Entry is { LastScannedAt: { } scannedAt } en && scannedAt > p.ProfiledAt)
                foreach (var a in en.ScannedColumns.Select(x => x.Split('\t')).Where(a => !list.Any(l => string.Equals(l.Name, a[0], StringComparison.OrdinalIgnoreCase))))
                {
                    var n = notes.GetValueOrDefault(a[0]);
                    list.Add(new(a[0], a.Length > 1 ? a[1] : "", null, null, n?.Sensitive ?? false, false, n?.Description ?? "", n?.Tags ?? []));
                }
            return list;
        }
        var scanned = (i.Entry?.ScannedColumns ?? []).Select(s => s.Split('\t')).Select(a => (Name: a[0], Type: a.Length > 1 ? a[1] : "")).ToList();
        if (scanned.Count == 0)
        {
            // Fall back to what pipelines know about the object.
            var src = i.UsedBy.FirstOrDefault(u => u.Usage == CatalogUsage.Source)?.Pipeline;
            if (src is not null) scanned = src.Columns.Select(c => (c.SourceName, string.IsNullOrEmpty(c.SourceType) ? "text" : c.SourceType)).ToList();
            else if (i.UsedBy.FirstOrDefault(u => u.Usage == CatalogUsage.Destination)?.Pipeline is { } dst)
                scanned = PipelineAppService.AnalyzeFlow(dst).Final.Select(c => (c.Name, c.Type.ToString())).ToList();
        }
        foreach (var (name, type) in scanned)
        {
            var n = notes.GetValueOrDefault(name);
            list.Add(new(name, type, null, null, n?.Sensitive ?? false, false, n?.Description ?? "", n?.Tags ?? []));
        }
        return list;
    }

    private static List<string> NormaliseTags(IEnumerable<string> tags) =>
        tags.Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length is > 0 and <= 40).Distinct().Order().Take(20).ToList();

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public static string TargetPath(PipelineDefinition p, Connection? target) =>
        target?.ConnectorKey == "csvexport" ? p.Target.Table + ".csv" : DataEngineering.Connectors.Abstractions.ConnectorExtensions.JoinObjectPath(p.Target.Schema, p.Target.Table);
}
