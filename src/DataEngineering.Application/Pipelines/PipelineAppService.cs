using DataEngineering.Application.Connections;
using DataEngineering.Compiler;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using DataEngineering.Transformations;
using DataEngineering.Transformations.Expressions;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.Pipelines;

public sealed record PipelineSummary(
    PipelineDefinition Pipeline,
    string SourceName,
    string TargetName,
    RunRecord? LastRun,
    bool CanEdit);

public sealed record ColumnSuggestion(ColumnMapping Mapping, string Evidence);

/// <summary>A saved design computed live from its source, nothing written. Complete: every source row that could matter was read.</summary>
public sealed record LiveRead(IReadOnlyList<FlowColumn> Columns, IReadOnlyList<object?[]> Rows, long SourceRowsRead, bool Complete, string? PushedWhere, long Rejected);

public sealed record SaveResult(PipelineDefinition Pipeline, int Version, bool NewVersion);

public sealed record OutputPreview(IReadOnlyList<FlowColumn> Columns, IReadOnlyList<object?[]> Rows, IReadOnlyList<string> Rejections,
    IReadOnlyList<StepStats> Stats, long SourceRowsRead, IReadOnlyList<QualityResult>? Quality = null);

/// <summary>Two designs run on the same source rows. Rows are compared as a multiset over the output columns (order ignored).</summary>
public sealed record DesignComparison(int SourceRows, long BeforeRows, long AfterRows, long BeforeRejected, long AfterRejected,
    bool SameColumns, IReadOnlyList<string> ColumnChanges, long OnlyBefore, long OnlyAfter)
{
    public bool Identical => SameColumns && OnlyBefore == 0 && OnlyAfter == 0 && BeforeRejected == AfterRejected;

    public static DesignComparison Of(int source, IReadOnlyList<FlowColumn> ca, List<object?[]> a, long ra, IReadOnlyList<FlowColumn> cb, List<object?[]> b, long rb)
    {
        var changes = new List<string>();
        foreach (var x in ca.Where(x => !cb.Any(y => y.Name == x.Name))) changes.Add($"{x.Name} is no longer in the output");
        foreach (var y in cb.Where(y => !ca.Any(x => x.Name == y.Name))) changes.Add($"{y.Name} is new in the output");
        foreach (var x in ca) if (cb.FirstOrDefault(y => y.Name == x.Name) is { } y && y.Type != x.Type) changes.Add($"{x.Name} changes type from {x.Type} to {y.Type}");
        var common = ca.Select(x => x.Name).Where(n => cb.Any(y => y.Name == n)).Order(StringComparer.Ordinal).ToList();
        string Key(object?[] r, IReadOnlyList<FlowColumn> cols) => string.Join("\u001f", common.Select(n => r[cols.ToList().FindIndex(c => c.Name == n)] switch
        {
            null => "\u2205",
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            byte[] bytes => Convert.ToHexString(bytes),
            var v => v.ToString(),
        }));
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var r in a) { var k = Key(r, ca); counts[k] = counts.GetValueOrDefault(k) + 1; }
        foreach (var r in b) { var k = Key(r, cb); counts[k] = counts.GetValueOrDefault(k) - 1; }
        return new(source, a.Count, b.Count, ra, rb, changes.Count == 0 && ca.Select(x => x.Name).SequenceEqual(cb.Select(x => x.Name)), changes,
            counts.Values.Where(v => v > 0).Sum(), -counts.Values.Where(v => v < 0).Sum());
    }
}

public sealed class PipelineAppService(
    IPipelineRepository pipelines,
    IPipelineVersionRepository versions,
    IPackageStore packages,
    IRunRepository runs,
    IConnectionRepository connectionStore,
    ConnectionAppService connections,
    IConnectorRegistry registry,
    ISettingsStore settings,
    IWatermarkRepository watermarks,
    IScheduleRepository schedules,
    AccessGuard guard,
    AuditWriter audit,
    ILlmChat llmChat,
    ISecretProtector secretProtector,
    Platform.ProjectService projectService,
    Code.CodeLibraryService codeLibrary,
    IDataContractRepository contracts)
{
    public const int PreviewRows = 100;
    /// <summary>Preview rows when an AI enrich step is present (each distinct text is one model call in a batch of 20).</summary>
    public const int AiPreviewRows = 40;
    public const int SampleRows = 2000;

    public async Task<IReadOnlyList<PipelineSummary>> ListAsync(CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projectService.ScopeAsync(ct);
        var all = (await pipelines.ListAsync(ct)).Where(p => scope.Sees(p.ProjectId)).ToList();
        var conns = (await connectionStore.ListAsync(ct)).ToDictionary(c => c.Id, c => c.Name);
        var lastRuns = (await runs.LatestPerPipelineAsync(new RunQuery(), ct)).ToDictionary(r => r.PipelineId, r => (RunRecord?)r);
        return all.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(p => new PipelineSummary(p,
            conns.GetValueOrDefault(p.Source.ConnectionId, "(missing connection)"),
            conns.GetValueOrDefault(p.Target.ConnectionId, "(missing connection)"),
            lastRuns.GetValueOrDefault(p.Id), CanEdit(p, user, scope))).ToList();
    }

    public async Task<PipelineDefinition> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var p = await pipelines.GetAsync(id, ct);
        if (p is null || !(await projectService.ScopeAsync(ct)).CanOpen(p.ProjectId)) throw new NotFoundException("The pipeline no longer exists or is in a project you are not a member of.");
        return p;
    }

    /// <summary>Whether the design can run inside its database, with the SQL or the reasons it cannot.</summary>
    public async Task<DataEngineering.Transformations.Steps.InDatabaseAnswer> InDatabaseAsync(PipelineDefinition d, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var src = await connectionStore.GetAsync(d.Source.ConnectionId, ct);
        var dst = await connectionStore.GetAsync(d.Target.ConnectionId, ct);
        if (src is null || dst is null) return new(null, ["Choose the source and the destination first."]);
        return PipelineCompiler.InDatabase(d, src.ConnectorKey, dst.ConnectorKey);
    }

    /// <summary>Whether the current user may change this pipeline (owner, project editor or administrator).</summary>
    public async Task<bool> CanEditAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.CurrentAsync(ct);
        var p = await pipelines.GetAsync(id, ct);
        return user is not null && p is not null && CanEdit(p, user, await projectService.ScopeAsync(ct));
    }

    public async Task<IReadOnlyList<PipelineVersion>> VersionsAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return (await versions.ListAsync(id, ct)).OrderByDescending(v => v.Version).ToList();
    }

    public async Task<byte[]> DownloadPackageAsync(Guid id, int version, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var bytes = await packages.LoadAsync(id, version, ct) ?? throw new NotFoundException($"Version {version} has no stored package.");
        await audit.WriteAsync(user.UserName, "pipeline.download", $"{id}/v{version}", ct: ct);
        return bytes;
    }

    /// <summary>First rows of a source object, read through the connector (never through the LLM).</summary>
    public async Task<PreviewResult> PreviewAsync(Guid connectionId, string objectPath, CancellationToken ct = default, string? query = null)
    {
        await guard.RequireAsync(Permission.TestConnections, ct);
        var (c, source) = await OpenSourceAsync(connectionId, ct, query is not null);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(90));
            var ctx = connections.BuildContext(c, TimeSpan.FromSeconds(90));
            await using var reader = await source.OpenReaderAsync(ctx, objectPath, ReadOptions.Limit(PreviewRows) with { Query = query }, cts.Token);
            var rows = new List<object?[]>();
            await foreach (var r in reader.ReadAsync(cts.Token)) { rows.Add(r); if (rows.Count >= PreviewRows) break; }
            return new PreviewResult(reader.Columns, rows);
        }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested)
        {
            throw new ValidationException($"Preview failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Rows of an approved query or object for "Ask your data". The caller checks the query was reviewed and approved;
    /// the SQL is validated read-only here again. Rows are capped.
    /// </summary>
    /// <param name="forInsight">A chart or dashboard read: a dashboard-only project member may read the table it charts.</param>
    public async Task<PreviewResult> ReadApprovedAsync(Guid connectionId, string objectPath, string? query, int maxRows, CancellationToken ct = default, bool forInsight = false)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        if (query is not null) QueryGuard.Validate(query);
        var (c, source) = await OpenSourceAsync(connectionId, ct, query is not null, forInsight);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(2));
            await using var reader = await source.OpenReaderAsync(connections.BuildContext(c, TimeSpan.FromMinutes(2)), query is null ? objectPath : "(query)", ReadOptions.Limit(maxRows) with { Query = query }, cts.Token);
            var rows = new List<object?[]>();
            await foreach (var r in reader.ReadAsync(cts.Token)) { rows.Add(r); if (rows.Count >= maxRows) break; }
            return new PreviewResult(reader.Columns, rows);
        }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested)
        {
            throw new ValidationException($"Reading the approved query failed: {ex.Message}");
        }
    }

    internal async Task<IReadOnlyList<string>> DeclaredPrimaryKeyAsync(Guid connectionId, string objectPath, CancellationToken ct)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        var (connection, source) = await OpenSourceAsync(connectionId, ct);
        if (source is not IDeclaredSchemaSource catalog) return [];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var context = connections.BuildContext(connection, TimeSpan.FromMinutes(2));
        return (await catalog.ReadDeclaredSchemaAsync(context, objectPath, timeout.Token))?.PrimaryColumns() ?? [];
    }

    /// <summary>Column list with suggested names and types: native types for databases, inferred from a sample for files.</summary>
    public async Task<IReadOnlyList<ColumnSuggestion>> SuggestColumnsAsync(Guid connectionId, string objectPath, CancellationToken ct = default, string? query = null)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        var (c, source) = await OpenSourceAsync(connectionId, ct, query is not null);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(2));
            var ctx = connections.BuildContext(c, TimeSpan.FromMinutes(2));
            await using var reader = await source.OpenReaderAsync(ctx, objectPath, ReadOptions.Limit(SampleRows) with { Query = query }, cts.Token);
            var cols = reader.Columns;
            var samples = cols.Select(_ => new List<object?>(SampleRows)).ToList();
            await foreach (var row in reader.ReadAsync(cts.Token))
                for (var i = 0; i < cols.Count && i < row.Length; i++) samples[i].Add(row[i]);

            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return cols.Select((col, i) =>
            {
                var inferred = col.IsTyped ? TypeInference.FromTyped(col.Name, col.Type, col.Nullable) : TypeInference.FromSamples(col.Name, samples[i]);
                var evidence = col.IsTyped ? $"source type {col.NativeType}" : $"{inferred.Evidence} ({inferred.NonEmpty} of {inferred.Sampled} sampled rows non-empty)";
                return new ColumnSuggestion(new ColumnMapping
                {
                    SourceName = col.Name,
                    SourceType = col.IsTyped ? col.NativeType : "text",
                    TargetName = TypeInference.SuggestTargetName(col.Name, used),
                    TargetType = inferred.Type,
                    Nullable = col.IsTyped ? col.Nullable : true,
                    Format = inferred.Format,
                    SourceCanonical = col.IsTyped ? col.Type.Type : null,
                    SourceNullable = col.IsTyped ? col.Nullable : null,
                    SourceLength = col.IsTyped && col.Type.Type == CanonicalType.String ? col.Type.Length : null,
                }, evidence);
            }).ToList();
        }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested)
        {
            throw new ValidationException($"Could not read the source columns: {ex.Message}");
        }
    }

    public string NativeTargetType(Guid targetConnectionId, string? connectorKey, ColumnType type) =>
        connectorKey is not null && registry.TryGet(connectorKey, out var c) && c is ITargetConnector t ? t.NativeTypeFor(type) : type.ToString();

    private static readonly SemaphoreSlim[] SaveGates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1)).ToArray();

    public async Task<SaveResult> SaveAsync(PipelineDefinition input, CancellationToken ct = default, DateTimeOffset? expectedRevision = null)
    {
        var gate = SaveGates[(int)((uint)input.Id.GetHashCode() % (uint)SaveGates.Length)];
        await gate.WaitAsync(ct);
        try { return await SaveCoreAsync(input, expectedRevision, ct); }
        finally { gate.Release(); }
    }

    private async Task<SaveResult> SaveCoreAsync(PipelineDefinition input, DateTimeOffset? expectedRevision, CancellationToken ct)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        input.Inputs = input.Inputs.Where(i => !string.IsNullOrWhiteSpace(i.Name)).ToList();
        foreach (var i in input.Inputs) { i.Name = i.Name.Trim(); i.Choices = i.Choices.Select(c => c.Trim()).Where(c => c.Length > 0).Distinct().ToList(); }
        if (RunInput.Check(input.Inputs) is { Count: > 0 } inputErrors) throw new ValidationException(string.Join(" ", inputErrors));
        if (input.Report is { Enabled: true } rpt)
        {
            var to = Text.SplitList(rpt.Recipients);
            if (to.Count == 0) throw new ValidationException("The run report needs at least one email recipient.");
            if (to.FirstOrDefault(a => !System.Text.RegularExpressions.Regex.IsMatch(a, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) is { } badMail) throw new ValidationException($"'{badMail}' is not an email address.");
            if (rpt.MaxRows is < 1 or > RunReportSettings.RowLimit) throw new ValidationException($"The report can include 1 to {RunReportSettings.RowLimit:N0} rows.");
        }
        var existing = await pipelines.GetAsync(input.Id, ct);
        if (expectedRevision.HasValue && existing?.UpdatedAt != expectedRevision)
            throw new ValidationException("The pipeline changed. Reload before saving your edits.");
        var scope = await projectService.ScopeAsync(ct);
        if (existing is null && input.ProjectId is null) input.ProjectId = scope.Focus;   // new work lands in the project being worked on
        if (existing is not null && !scope.CanOpen(existing.ProjectId)) throw new NotFoundException("The pipeline no longer exists or is in a project you are not a member of.");
        if (existing is not null && !CanEdit(existing, user, scope))
            throw new AccessDeniedException($"Only the owner ({existing.OwnerName}), an editor of its project or an administrator can change '{existing.Name}'.");
        if (existing is null) await projectService.RequireEditAsync(input.ProjectId, ct);
        else if (existing.ProjectId != input.ProjectId) await projectService.RequireSaveAsync(existing.ProjectId, input.ProjectId, ct);

        var all = await pipelines.ListAsync(ct);
        if (all.Any(p => p.Id != input.Id && string.Equals(p.Name.Trim(), input.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"Another pipeline is already named '{input.Name.Trim()}'.");

        // A saved definition can reference several projects through auxiliary inputs and branch destinations.
        var allSteps = input.Steps.Concat(input.Branches.SelectMany(b => b.Steps)).ToList();
        var usedConnections = allSteps.Where(s => s.Other is { BranchId: null }).Select(s => s.Other!.ConnectionId)
            .Concat(input.QualityRules.Where(r => r.Reference is not null).Select(r => r.Reference!.ConnectionId))
            .Concat(input.Branches.Select(b => b.Target.ConnectionId))
            .Append(input.Source.ConnectionId).Append(input.Target.ConnectionId).Where(id => id != Guid.Empty).Distinct().ToHashSet();
        if ((await connectionStore.ListAsync(ct)).Any(c => usedConnections.Contains(c.Id) && !scope.CanOpen(c.ProjectId)))
            throw new NotFoundException("A pipeline connection is outside your projects.");

        var source = await connectionStore.GetAsync(input.Source.ConnectionId, ct);
        var target = await connectionStore.GetAsync(input.Target.ConnectionId, ct);
        if (input.BatchSize is <= 0) input.BatchSize = null; // blank field: use the Runtime Settings default
        var errors = PipelineCompiler.Validate(input).ToList();
        if (source is null) { if (input.Source.ConnectionId != Guid.Empty) errors.Add("The source connection no longer exists."); }
        else
        {
            // A destination database (the warehouse) can also be read: its loaded tables feed charts, aggregates and later pipelines.
            if (!registry.TryGet(source.ConnectorKey, out var sc) || sc is not ISourceConnector || !sc.Descriptor.Supports(ConnectorCapabilities.Read))
                errors.Add($"The {source.ConnectorKey} connector cannot read data yet.");
        }
        if (target is null) { if (input.Target.ConnectionId != Guid.Empty) errors.Add("The destination connection no longer exists."); }
        else
        {
            if (!target.CanWrite) errors.Add($"'{target.Name}' is not a destination connection.");
            if (!registry.TryGet(target.ConnectorKey, out var tc) || tc is not ITargetConnector || !tc.Descriptor.Supports(ConnectorCapabilities.Write))
                errors.Add($"The {target?.ConnectorKey} connector cannot write data yet.");
            else if (input.Target.WriteMode == WriteMode.Upsert && !tc.Descriptor.Supports(ConnectorCapabilities.Upsert))
                errors.Add($"{tc.Descriptor.DisplayName} destinations do not support Upsert. Use Append or Replace.");
            else if (input.Target.WriteMode == WriteMode.History && !tc.Descriptor.Supports(ConnectorCapabilities.History))
                errors.Add($"{tc.Descriptor.DisplayName} destinations do not support History (SCD type 2) yet; it is available for SQL Server and PostgreSQL.");
        }
        if (input.LoadMode == LoadMode.ChangeTracking)
        {
            if (source is not null && (!registry.TryGet(source.ConnectorKey, out var cs) || !cs.Descriptor.Supports(ConnectorCapabilities.Cdc)))
                errors.Add("Change tracking needs a source that supports native change capture: a SQL Server, PostgreSQL, Oracle or MySQL table, or a Kafka / Event Hubs topic.");
            if (input.KeepChangeHistory && source is not null && (!registry.TryGet(source.ConnectorKey, out var hs) || !hs.Descriptor.Supports(ConnectorCapabilities.ChangeHistory)))
                errors.Add("Keeping every change needs a source that delivers every change: a SQL Server table with Change Data Capture (CDC) enabled, or a Kafka / Event Hubs topic.");
            if (!input.KeepChangeHistory && source is not null && registry.TryGet(source.ConnectorKey, out var es) && es.Descriptor.Category == "Streaming")
                errors.Add("A topic is an event log, not a table with keys: turn on \"Keep every change\" so each message is appended as a row.");
            if (!input.KeepChangeHistory && target is not null && (!registry.TryGet(target.ConnectorKey, out var ctc) || !ctc.Descriptor.Supports(ConnectorCapabilities.Delete)))
                errors.Add("Change tracking needs a destination that can apply deletes (SQL Server, PostgreSQL, MySQL, Oracle, Snowflake or Fabric).");
        }
        if (input.Source.IsQuery && source is not null && registry.TryGet(source.ConnectorKey, out var qc) && !qc.Descriptor.Supports(ConnectorCapabilities.Query))
            errors.Add($"{qc.Descriptor.DisplayName} sources do not accept SQL queries.");
        foreach (var st in allSteps.Where(x => x.Enabled && x.Other is { BranchId: null }))
        {
            var oc = await connectionStore.GetAsync(st.Other!.ConnectionId, ct);
            if (oc is null) errors.Add($"Step '{StepLabel(st)}': its connection no longer exists.");
            else if (!oc.CanRead || oc.IsDisabled) errors.Add($"Step '{StepLabel(st)}': '{oc.Name}' is disabled or not a source.");
            else { st.Other.ConnectionName = oc.Name; st.Other.ConnectorKey = oc.ConnectorKey; }
        }
        foreach (var rule in input.QualityRules.Where(r => r.Enabled && r.Reference is not null && r.Reference.ConnectionId != Guid.Empty))
        {
            var label = rule.Name.Length > 0 ? rule.Name : rule.Describe();
            var rc = await connectionStore.GetAsync(rule.Reference!.ConnectionId, ct);
            if (rc is null) { errors.Add($"Quality rule '{label}': its connection no longer exists."); continue; }
            if (!rc.CanRead || rc.IsDisabled) { errors.Add($"Quality rule '{label}': '{rc.Name}' is disabled or not a source."); continue; }
            rule.Reference.ConnectionName = rc.Name;
            rule.Reference.ConnectorKey = rc.ConnectorKey;
            if (rule.Kind == QualityRuleKind.SqlCheck && (!registry.TryGet(rc.ConnectorKey, out var rq) || !rq.Descriptor.Supports(ConnectorCapabilities.Query)))
                errors.Add($"Quality rule '{label}': {rc.Name} does not accept SQL queries.");
        }
        foreach (var addr in Text.SplitList(input.AlertRecipients).Where(a => !System.Net.Mail.MailAddress.TryCreate(a, out _)))
            errors.Add($"'{addr}' is not a valid alert recipient address.");
        if (input.Source.IsQuery) input.Source.ObjectPath = "(query)";
        var aiProfiles = allSteps.Where(s => s.Kind == StepKind.AiEnrich && s.Enabled).Select(s => s.AiProfileId).Distinct().ToList();
        if (aiProfiles.Count > 1) errors.Add("All AI steps in one pipeline must use the same model connection (a run talks to one model).");
        else if (aiProfiles is [{ } chosenProfile] && !(await settings.GetAsync(ct)).LlmProfiles.Any(p => p.Id == chosenProfile))
            errors.Add("An AI step uses a model connection that no longer exists; choose another one.");
        var pythonSteps = allSteps.Where(s => s.Kind == StepKind.Python && s.Enabled).ToList();
        if (pythonSteps.Count > 0)
        {
            var py = (await settings.GetAsync(ct)).Python;
            if (!py.Enabled) errors.Add("Python steps are turned off. An administrator can turn them on in Runtime Settings.");
            else if (!Code.PythonPolicy.MayAuthor(py, user) && !Code.PythonPolicy.Unchanged(pythonSteps, existing is null ? null : existing.Steps.Concat(existing.Branches.SelectMany(b => b.Steps)).ToList())) errors.Add(Code.PythonPolicy.Refusal);
            else
                foreach (var step in pythonSteps)
                {
                    // The library modules the step imports are copied into it, so every saved version is self-contained.
                    try { step.Library = await codeLibrary.ResolveAsync(step.Code ?? "", input.ProjectId, ct); }
                    catch (ValidationException ex) { errors.AddRange(ex.Errors.Select(e => $"Step '{step.Name}': {e}")); continue; }
                    errors.AddRange((await Code.CodeLibraryService.TryCheckAsync(py, step.Code ?? "", step.Library, ct)).Select(e => $"Step '{step.Name}': {e}"));
                }
        }
        // An active data contract: a design whose output would break it is refused until a new contract version is published.
        if (errors.Count == 0 && existing is not null && await contracts.ForPipelineAsync(input.Id, ct) is { Status: ContractStatus.Active } contract)
        {
            var output = PipelineCompiler.Flow(input, "source", o => o.ObjectPath);
            if (output.Ok && Governance.ContractCheck.Refusal(contract, output.Final) is { } refusal) errors.Add(refusal);
        }
        if (errors.Count > 0) throw new ValidationException(errors.Distinct().ToList());

        if (input.LoadMode == LoadMode.ChangeTracking) input.WatermarkColumn = ChangeTrackingInfo.VersionColumn;
        var runtime = (await settings.GetAsync(ct)).Runtime;
        if (existing is null && input.Target.Reconcile && input.Target.ReconcileColumns.Count == 0)
        {
            // Smart default: totals of money-like columns are reconciled on every load.
            var money = new System.Text.RegularExpressions.Regex("(amount|price|revenue|total|cost|value|sales|net|gross|qty|quantity)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var flow = PipelineCompiler.Flow(input, "src", o => o.ObjectPath);
            if (flow.Ok)
                input.Target.ReconcileColumns = flow.Final.Where(c => c.Type.Type is CanonicalType.Decimal or CanonicalType.Double or CanonicalType.Int32 or CanonicalType.Int64 && money.IsMatch(c.Name)
                                                                      && !c.Name.EndsWith("id", StringComparison.OrdinalIgnoreCase)).Select(c => c.Name).Take(3).ToList();
        }
        var hash = PipelineCompiler.DesignHash(input, runtime);
        var history = await versions.ListAsync(input.Id, ct);
        var latest = history.MaxBy(v => v.Version);

        var p = existing ?? new PipelineDefinition { Id = input.Id, OwnerId = user.Id, OwnerName = user.UserName, CreatedAt = DateTimeOffset.UtcNow };
        var watermarkChanged = p.LoadMode != input.LoadMode || p.KeepChangeHistory != input.KeepChangeHistory || !string.Equals(p.WatermarkColumn, input.WatermarkColumn, StringComparison.OrdinalIgnoreCase)
                               || p.Target.ConnectionId != input.Target.ConnectionId || p.Source.ObjectPath != input.Source.ObjectPath || p.Source.ConnectionId != input.Source.ConnectionId;
        var targetChanged = p.Target.ConnectionId != input.Target.ConnectionId || p.Target.Schema != input.Target.Schema || p.Target.Table != input.Target.Table;
        watermarkChanged |= targetChanged;
        p.Name = input.Name.Trim();
        p.Description = Text.Clean(input.Description);
        p.WarehouseSemantics = input.WarehouseSemantics;
        p.Source = input.Source;
        p.Columns = input.Columns;
        p.Steps = input.Steps;
        p.Inputs = input.Inputs;
        p.Report = input.Report ?? new();
        p.Branches = input.Branches;
        p.AlertRecipients = string.Join(", ", Text.SplitList(input.AlertRecipients));
        p.AgentPool = Text.Clean(input.AgentPool).ToLowerInvariant();
        p.FreshnessHours = input.FreshnessHours;
        p.QualityRules = input.QualityRules;
        p.DriftPolicy = input.DriftPolicy;
        p.Target = input.Target;
        p.BatchSize = input.BatchSize;
        p.ProjectId = input.ProjectId;
        p.RunInDatabase = input.RunInDatabase;
        p.PartitionColumn = string.IsNullOrWhiteSpace(input.PartitionColumn) ? null : input.PartitionColumn.Trim();
        p.LoadMode = input.LoadMode;
        p.LookbackMinutes = input.LookbackMinutes;
        p.KeepChangeHistory = input.LoadMode == LoadMode.ChangeTracking && input.KeepChangeHistory;
        p.WatermarkColumn = input.LoadMode == LoadMode.Incremental ? input.WatermarkColumn?.Trim()
            : input.LoadMode == LoadMode.ChangeTracking ? ChangeTrackingInfo.VersionColumn : null;
        p.UpdatedAt = DateTimeOffset.UtcNow;

        var newVersion = latest is null || latest.DesignHash != hash;
        var version = newVersion ? (latest?.Version ?? 0) + 1 : latest!.Version;
        if (newVersion)
        {
            byte[] bytes;
            try
            {
                Dictionary<Guid, (string, string)>? branchConns = null;
                if (p.Branches.Any(b => b.Enabled))
                {
                    branchConns = [];
                    foreach (var id in p.Branches.Where(b => b.Enabled).Select(b => b.Target.ConnectionId).Distinct())
                        if (await connectionStore.GetAsync(id, ct) is { } bc) branchConns[id] = (bc.ConnectorKey, bc.Name);
                }
                var ir = PipelineCompiler.Compile(new CompileInput(p, version, user.UserName,
                    source!.ConnectorKey, source.Name, target!.ConnectorKey, target.Name, runtime, branchConns));
                bytes = PackageSerializer.Write(ir);
            }
            catch (CompileException ex) { throw new ValidationException(ex.Errors); }
            await packages.SaveAsync(p.Id, version, bytes, ct);
            await versions.SaveAsync(new PipelineVersion
            {
                PipelineId = p.Id, Version = version, Sha256 = PackageSerializer.Sha256(bytes), DesignHash = hash,
                SizeBytes = bytes.Length, CreatedBy = user.UserName,
                DesignJson = System.Text.Json.JsonSerializer.Serialize(p, Operations.DesignJson.Options)
            }, ct);
        }
        p.CurrentVersion = version;
        await pipelines.SaveAsync(p, ct);
        if (existing is not null && watermarkChanged)
        {
            // Older commits in the destination ledger must not be used to resume after this reset.
            p.WatermarkResetEpoch = DateTimeOffset.UtcNow.UtcTicks;
            await pipelines.SaveAsync(p, ct);
        }
        if (existing is not null && watermarkChanged && await watermarks.GetAsync(p.Id, ct) is not null)
        {
            await watermarks.DeleteAsync(p.Id, ct);
            await audit.WriteAsync(user.UserName, "pipeline.watermark-reset", p.Name, "source, target or watermark column changed; next run loads everything", ct: ct);
        }
        await audit.WriteAsync(user.UserName, existing is null ? "pipeline.create" : "pipeline.update", p.Name,
            newVersion ? $"compiled version {version}" : $"no design change; still version {version}", ct: ct);
        return new(p, version, newVersion);
    }

    public async Task<PipelineWatermark?> GetWatermarkAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return await watermarks.GetAsync(id, ct);
    }

    /// <summary>Forgets the watermark so the next run reloads every source row (with Upsert this is safe to repeat).</summary>
    public async Task ResetWatermarkAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var p = await pipelines.GetAsync(id, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        if (!CanEdit(p, user)) throw new AccessDeniedException($"Only the owner ({p.OwnerName}) or an administrator can reset '{p.Name}'.");
        var old = await watermarks.GetAsync(id, ct);
        p.WatermarkResetEpoch = DateTimeOffset.UtcNow.UtcTicks;
        await pipelines.SaveAsync(p, ct);
        await watermarks.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "pipeline.watermark-reset", p.Name, $"was {old?.Value ?? "none"}", ct: ct);
    }

    public async Task SetDisabledAsync(Guid id, bool disabled, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var p = await pipelines.GetAsync(id, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        if (!CanEdit(p, user)) throw new AccessDeniedException($"Only the owner ({p.OwnerName}) or an administrator can change '{p.Name}'.");
        p.IsDisabled = disabled;
        p.UpdatedAt = DateTimeOffset.UtcNow;
        await pipelines.SaveAsync(p, ct);
        await audit.WriteAsync(user.UserName, disabled ? "pipeline.disable" : "pipeline.enable", p.Name, ct: ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var p = await pipelines.GetAsync(id, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        var scope = await projectService.ScopeAsync(ct);
        if (!scope.CanOpen(p.ProjectId)) throw new NotFoundException("The pipeline no longer exists.");
        if (!CanEdit(p, user, scope)) throw new AccessDeniedException($"Only the owner ({p.OwnerName}), an editor of its project or an administrator can delete '{p.Name}'.");
        if ((await runs.QueryAsync(new RunQuery { PipelineId = id, ActiveOnly = true, Take = 1 }, ct)).Count > 0)
            throw new ValidationException("The pipeline has a queued or running run. Cancel it first.");
        var contract = await contracts.ForPipelineAsync(id, ct);
        if (contract is { Status: ContractStatus.Active })
            throw new ValidationException($"'{p.Name}' has an active data contract{(contract.Consumers.Count > 0 ? $" read by {string.Join(", ", contract.Consumers)}" : "")}. Retire the contract first, so its consumers can see why.");
        await pipelines.DeleteAsync(id, ct);
        if (contract is not null) await contracts.DeleteAsync(contract.Id, ct);
        await versions.DeleteForPipelineAsync(id, ct);
        await packages.DeleteForPipelineAsync(id, ct);
        await watermarks.DeleteAsync(id, ct);
        var removed = await schedules.DeleteForPipelineAsync(id, ct);
        await audit.WriteAsync(user.UserName, "pipeline.delete", p.Name, "definition, versions and packages removed; run history kept" + (removed > 0 ? $"; {removed} schedule(s) removed" : ""), ct: ct);
    }

    private async Task<(Connection Connection, ISourceConnector Source)> OpenSourceAsync(Guid connectionId, CancellationToken ct, bool query = false, bool forInsight = false)
    {
        var c = await connectionStore.GetAsync(connectionId, ct) ?? throw new NotFoundException("The connection no longer exists.");
        var scope = await projectService.ScopeAsync(ct);
        if (!(scope.CanOpen(c.ProjectId) || (forInsight && scope.CanView(c.ProjectId)))) throw new NotFoundException("The connection is in a project you are not a member of.");
        if (c.IsDisabled) throw new ValidationException($"'{c.Name}' is disabled.");
        if (!registry.TryGet(c.ConnectorKey, out var connector) || connector is not ISourceConnector source
            || !connector.Descriptor.Supports(ConnectorCapabilities.Read))
            throw new ValidationException($"The {c.ConnectorKey} connector cannot read data yet (planned for a later slice).");
        if (query && !connector.Descriptor.Supports(ConnectorCapabilities.Query))
            throw new ValidationException($"{connector.Descriptor.DisplayName} sources do not accept SQL queries; choose a table, sheet or file.");
        return (c, source);
    }

    public sealed record LineageRow(PipelineDefinition Pipeline, int Version, DataEngineering.Domain.Ir.IrLineageEdge Edge);

    /// <summary>Column lineage of every pipeline's current version, read from its package (what actually runs).</summary>
    public async Task<IReadOnlyList<LineageRow>> LineageAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var rows = new List<LineageRow>();
        var scope = await projectService.ScopeAsync(ct);
        foreach (var p in (await pipelines.ListAsync(ct)).Where(p => scope.Sees(p.ProjectId)))
        {
            if (p.CurrentVersion == 0) continue;
            var bytes = await packages.LoadAsync(p.Id, p.CurrentVersion, ct);
            if (bytes is null) continue;
            foreach (var e in PackageSerializer.Read(bytes).Lineage.Edges) rows.Add(new(p, p.CurrentVersion, e));
        }
        return rows;
    }

    private static string StepLabel(StepDefinition s) => string.IsNullOrWhiteSpace(s.Name) ? s.Kind.ToString() : s.Name;

    /// <summary>Columns and types of another object, for lookup and union steps. Types come from the same inference as the source.</summary>
    public async Task<OtherSource> DescribeOtherAsync(Guid connectionId, string objectPath, CancellationToken ct = default)
    {
        var c = await connectionStore.GetAsync(connectionId, ct) ?? throw new NotFoundException("The connection no longer exists.");
        var cols = await SuggestColumnsAsync(connectionId, objectPath, ct);
        return new OtherSource
        {
            ConnectionId = c.Id, ConnectionName = c.Name, ConnectorKey = c.ConnectorKey, ObjectPath = objectPath,
            Columns = cols.Select(x => new ForeignColumn(x.Mapping.SourceName, x.Mapping.TargetType)).ToList(),
        };
    }

    /// <summary>Schema after every step plus all validation errors. Pure computation: nothing is read.</summary>
    public static FlowResult AnalyzeFlow(PipelineDefinition d) =>
        PipelineCompiler.Flow(d, "source", o => $"{o.ConnectionName}.{o.ObjectPath}");

    /// <summary>
    /// Runs the mapping and every step on the first rows of the source, in the web process, so the designer
    /// can show real output. Lookup and union objects are read in full (bounded by the engine's limits).
    /// </summary>
    /// <param name="branchId">Preview a branch's output instead of the main line's (the main line and the branches it needs run first, in memory).</param>
    /// <param name="branchSteps">With a branch: run only its first N steps (null = all).</param>
    public async Task<OutputPreview> PreviewOutputAsync(PipelineDefinition d, int rows = 200, CancellationToken ct = default, Guid? branchId = null, int? branchSteps = null,
        PreviewProbe? probe = null)
    {
        if (d.Steps.Any(s => s.Enabled && s.Kind == StepKind.AiEnrich)) rows = Math.Min(rows, AiPreviewRows);
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        var flow = AnalyzeFlow(d);
        if (!flow.Ok) throw new ValidationException(flow.Errors);
        var included = d.Columns.Where(c => c.Include).ToList();
        if (included.Count == 0) throw new ValidationException("Include at least one column.");
        var (c, source) = await OpenSourceAsync(d.Source.ConnectionId, ct, d.Source.IsQuery);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            var ctx = connections.BuildContext(c, TimeSpan.FromMinutes(3));
            await using var reader = await source.OpenReaderAsync(ctx, d.Source.IsQuery ? "(query)" : d.Source.ObjectPath,
                ReadOptions.Limit(rows) with { Query = d.Source.IsQuery ? d.Source.Query : null }, cts.Token);
            var irCols = included.Select((m, i) => new Domain.Ir.IrColumn(i, m.SourceName, m.SourceType, m.TargetName.Trim(), m.TargetType, m.Nullable, m.Format, m.Trim, m.OnError)).ToList();
            var transformer = new RowTransformer(irCols, reader.Columns.Select(x => x.Name).ToList());
            var rejections = new List<string>();
            long read = 0;
            async IAsyncEnumerable<object?[]> Mapped()
            {
                await foreach (var r in reader.ReadAsync(cts.Token))
                {
                    read++;
                    var o = transformer.Transform(r, read, out var rej);
                    if (o is null) { if (rejections.Count < 50) rejections.Add($"Row {rej!.RowNumber}: {rej.Column}: {rej.Reason}"); continue; }
                    yield return o;
                }
            }
            var mapped = irCols.Select(x => new FlowColumn(x.TargetName, x.TargetType, x.Nullable, [x.SourceName], [])).ToList();
            IAiEnricher? ai = null;
            if (d.Steps.FirstOrDefault(s => s.Enabled && s.Kind == StepKind.AiEnrich) is { } aiStep)
            {
                var all = await settings.GetAsync(ct);
                LlmEndpoint? endpoint = null;
                try { endpoint = GenAi.LlmEndpoints.For(all, aiStep.AiProfileId, secretProtector); } catch (ValidationException) { /* the engine reports the missing model */ }
                if (endpoint is not null)
                    ai = new LlmTextEnricher(async (system, user, token) => { using (GenAi.LlmPurpose.Begin($"preview: {d.Name}")) return await llmChat.CompleteAsync(endpoint, system, user, token); }, endpoint.Model);
            }
            var py = (await settings.GetAsync(ct)).Python;
            // Previews run unsaved designs: someone who may not write Python can only preview the code as saved.
            var savedDesign = await pipelines.GetAsync(d.Id, ct);
            if (py.Enabled && d.Steps.Any(s => s.Enabled && s.Kind == StepKind.Python) && !Code.PythonPolicy.MayAuthor(py, await guard.CurrentAsync(ct))
                && !Code.PythonPolicy.Unchanged(d.Steps, savedDesign?.Steps))
                throw new ValidationException(Code.PythonPolicy.Refusal);
            foreach (var b in d.Branches.Where(b => b.Enabled && b.Steps.Any(s => s.Enabled && s.Kind == StepKind.Python)))
                if (py.Enabled && !Code.PythonPolicy.MayAuthor(py, await guard.CurrentAsync(ct)) && !Code.PythonPolicy.Unchanged(b.Steps, savedDesign?.Branches.FirstOrDefault(x => x.Id == b.Id)?.Steps))
                    throw new ValidationException(Code.PythonPolicy.Refusal);
            if (py.Enabled)
                foreach (var s in d.Steps.Concat(d.Branches.SelectMany(b => b.Steps)).Where(s => s.Enabled && s.Kind == StepKind.Python))
                    s.Library = await codeLibrary.ResolveAsync(s.Code ?? "", d.ProjectId, ct);
            var python = py.Enabled ?new PythonProcessRunner(new PythonOptions(py.Executable, py.AllowedModules, py.TimeoutSeconds, py.MaxMemoryMb)) : null;
            var evalCtx = new EvalContext { Holidays = (await settings.GetAsync(ct)).Organization.HolidayMap() };
            if (branchId is { } previewBranch)
                return await PreviewBranchAsync(d, previewBranch, branchSteps, mapped, Mapped(), new WebOtherSources((id, token) => OpenSourceAsync(id, token), connections), evalCtx, ai, python, rejections, () => read, cts.Token);
            var engine = new StepEngine(mapped, d.Steps, new WebOtherSources((id, token) => OpenSourceAsync(id, token), connections), evalCtx, ai, python) { TraceFailures = probe is not null };
            if (probe is not null) { probe.Engine = engine; probe.SourceRowsRead = () => read; probe.Rejections = rejections; }
            var output = new List<object?[]>();
            await foreach (var r in engine.Run(Mapped(), rj => { if (rejections.Count < 50) rejections.Add($"{rj.Column}: {rj.Reason}"); }, cts.Token))
                output.Add(r);
            IReadOnlyList<QualityResult>? quality = null;
            if (d.QualityRules.Any(r => r.Enabled))
            {
                var errs = DataQuality.QualityEvaluator.Validate(d.QualityRules, engine.Output);
                if (errs.Count > 0) throw new ValidationException(errs);
                var q = new DataQuality.QualityEvaluator(d.QualityRules, engine.Output, DateTime.UtcNow);
                foreach (var r in output) q.Observe(r);
                quality = q.Finish();
            }
            return new(engine.Output, output, rejections, engine.Stats.ToList(), read, quality);
        }
        catch (Exception ex) when (probe is not null && probe.Record(ex)) { throw; }   // never caught: the filter only records
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested)
        {
            throw new ValidationException($"Preview failed: {ex.Message}");
        }
    }

    /// <summary>Steps whose output depends on every input row: a live read must reach the end of the source for them.</summary>
    public static bool NeedsAllRows(StepDefinition s) =>
        s.Kind is StepKind.Aggregate or StepKind.Pivot or StepKind.Sort or StepKind.Window or StepKind.Sql || s.Kind == StepKind.Deduplicate && s.KeepLast;

    /// <summary>
    /// Read-only, live: streams the source through the design's mapping and steps, nothing is written. Leading filters go to
    /// a database source as in a run. Stops at <paramref name="maxRows"/> output rows when every step streams; a design with
    /// a whole-input step (aggregate, sort, window…) must read the whole source within <paramref name="sourceCap"/> rows,
    /// otherwise it is refused rather than returning a partial answer. AI and Python steps are refused.
    /// </summary>
    public async Task<LiveRead> LiveReadAsync(PipelineDefinition d, int maxRows, long sourceCap, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var steps = d.Steps.Where(s => s.Enabled).ToList();
        if (steps.Any(s => s.Kind is StepKind.AiEnrich or StepKind.Python))
            throw new ValidationException("A live view does not run AI or Python steps: they send data to a model or run code on every row. Load the output with the pipeline instead.");
        if (d.LoadMode == LoadMode.ChangeTracking) throw new ValidationException("A change-tracking pipeline reads changes, not a table; a live view of it has no meaning.");
        var flow = AnalyzeFlow(d);
        if (!flow.Ok) throw new ValidationException(flow.Errors);
        var included = d.Columns.Where(c => c.Include).ToList();
        var (c, source) = await OpenSourceAsync(d.Source.ConnectionId, ct, d.Source.IsQuery);
        string? where = null;
        if (!d.Source.IsQuery && registry.TryGet(c.ConnectorKey, out var sc) && sc.Descriptor.Supports(ConnectorCapabilities.Pushdown) && SourcePushdown.DialectOf(c.ConnectorKey) is { } dialect)
            where = SourcePushdown.Where(dialect, included.Select(m => new SourcePushdown.Column(m.SourceName, m.SourceCanonical, m.TargetName.Trim(), m.TargetType, m.Trim)).ToList(), steps);
        var whole = steps.Any(NeedsAllRows);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await using var reader = await source.OpenReaderAsync(connections.BuildContext(c, TimeSpan.FromMinutes(2)), d.Source.IsQuery ? "(query)" : d.Source.ObjectPath,
                new ReadOptions(sourceCap + 1) { Query = d.Source.IsQuery ? d.Source.Query : null, Where = where }, cts.Token);
            var irCols = included.Select((m, i) => new Domain.Ir.IrColumn(i, m.SourceName, m.SourceType, m.TargetName.Trim(), m.TargetType, m.Nullable, m.Format, m.Trim, m.OnError)).ToList();
            var transformer = new RowTransformer(irCols, reader.Columns.Select(x => x.Name).ToList());
            long read = 0, rejected = 0;
            var capped = false;
            async IAsyncEnumerable<object?[]> Mapped()
            {
                await foreach (var r in reader.ReadAsync(cts.Token))
                {
                    if (read == sourceCap) { capped = true; yield break; }
                    read++;
                    if (transformer.Transform(r, read, out _) is { } o) yield return o; else rejected++;
                }
            }
            var evalCtx = new EvalContext { Holidays = (await settings.GetAsync(ct)).Organization.HolidayMap() };
            var engine = new StepEngine(irCols.Select(x => new FlowColumn(x.TargetName, x.TargetType, x.Nullable, [], [])).ToList(), d.Steps,
                new WebOtherSources((id, token) => OpenSourceAsync(id, token), connections), evalCtx);
            var output = new List<object?[]>();
            var stoppedEarly = false;
            await foreach (var r in engine.Run(Mapped(), _ => rejected++, cts.Token))
            {
                if (output.Count == maxRows) { stoppedEarly = true; break; }
                output.Add(r);
            }
            if (whole && capped)
                throw new ValidationException($"The source has more than {sourceCap:N0} rows{(where is null ? "" : " after the pushed filter")}, and this design has a step that needs every row (aggregate, sort, window or SQL). A live view would be partial, so none is shown; load it with the pipeline instead.");
            return new(engine.Output, output, read, !capped && !stoppedEarly, where, rejected);
        }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested)
        {
            throw new ValidationException($"Live view failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Runs two designs of the same pipeline on the same source rows (read once) and compares their outputs as sets of rows,
    /// so a proposed change can be checked before it is saved. AI and Python steps are not run here.
    /// </summary>
    public async Task<DesignComparison> CompareAsync(PipelineDefinition before, PipelineDefinition after, int rows = 1000, CancellationToken ct = default)
        => (await CompareSamplesAsync(before,after,rows,ct)).Comparison;

    public async Task<(DesignComparison Comparison, OutputPreview Before, OutputPreview After)> CompareSamplesAsync(
        PipelineDefinition before, PipelineDefinition after, int rows, CancellationToken ct)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (before.Source.ConnectionId != after.Source.ConnectionId || before.Source.ObjectPath != after.Source.ObjectPath || before.Source.Query != after.Source.Query)
            throw new ValidationException("Both designs must read the same source.");
        if (new[] { before, after }.SelectMany(x => x.Steps).Any(x => x.Enabled && x.Kind is StepKind.AiEnrich or StepKind.Python))
            throw new ValidationException("Designs with AI or Python steps are not compared here: those steps call a model or run code on every row.");
        foreach (var d in new[] { before, after }) { var f = AnalyzeFlow(d); if (!f.Ok) throw new ValidationException(f.Errors); }
        var (c, source) = await OpenSourceAsync(before.Source.ConnectionId, ct, before.Source.IsQuery);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(3));
        var raw = new List<object?[]>();
        IReadOnlyList<string> names;
        await using (var reader = await source.OpenReaderAsync(connections.BuildContext(c, TimeSpan.FromMinutes(3)), before.Source.IsQuery ? "(query)" : before.Source.ObjectPath,
            ReadOptions.Limit(rows) with { Query = before.Source.IsQuery ? before.Source.Query : null }, cts.Token))
        {
            names = reader.Columns.Select(x => x.Name).ToList();
            await foreach (var r in reader.ReadAsync(cts.Token))
            {
                raw.Add(r.ToArray());
                if(raw.Count>=rows) break;
            }
        }
        var evalCtx = new EvalContext { Holidays = (await settings.GetAsync(ct)).Organization.HolidayMap() };
        async Task<(IReadOnlyList<FlowColumn> Cols, List<object?[]> Rows, long Rejected)> RunOn(PipelineDefinition d)
        {
            var included = d.Columns.Where(x => x.Include).ToList();
            var irCols = included.Select((m, i) => new Domain.Ir.IrColumn(i, m.SourceName, m.SourceType, m.TargetName.Trim(), m.TargetType, m.Nullable, m.Format, m.Trim, m.OnError)).ToList();
            var transformer = new RowTransformer(irCols, names);
            long rejected = 0, n = 0;
            async IAsyncEnumerable<object?[]> Mapped()
            {
                foreach (var r in raw) { if (transformer.Transform(r, ++n, out _) is { } o) yield return o; else rejected++; }
                await Task.CompletedTask;
            }
            var engine = new StepEngine(irCols.Select(x => new FlowColumn(x.TargetName, x.TargetType, x.Nullable, [], [])).ToList(), d.Steps,
                new WebOtherSources((id, token) => OpenSourceAsync(id, token), connections), evalCtx);
            var output = new List<object?[]>();
            await foreach (var r in engine.Run(Mapped(), _ => rejected++, cts.Token)) output.Add(r);
            return (engine.Output, output, rejected);
        }
        try
        {
            var a = await RunOn(before);
            var b = await RunOn(after);
            return (DesignComparison.Of(raw.Count, a.Cols, a.Rows, a.Rejected, b.Cols, b.Rows, b.Rejected),
                new OutputPreview(a.Cols,a.Rows,[],[],raw.Count),new OutputPreview(b.Cols,b.Rows,[],[],raw.Count));
        }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested)
        {
            throw new ValidationException($"Comparison failed: {ex.Message}");
        }
    }

    /// <summary>Runs the main line and the needed branches in memory (spools are lists) and returns one branch's output.</summary>
    private static async Task<OutputPreview> PreviewBranchAsync(PipelineDefinition d, Guid branchId, int? upTo, List<FlowColumn> mapped, IAsyncEnumerable<object?[]> source,
        IOtherSourceReader inner, EvalContext ctx, IAiEnricher? ai, IPythonRunner? python, List<string> rejections, Func<long> read, CancellationToken ct)
    {
        var main = PipelineCompiler.Flow(d, "source", o => o.ObjectPath);
        if (!main.Ok) throw new ValidationException(main.Errors);
        var analysis = PipelineCompiler.Branches(d, main, o => o.ObjectPath);
        var target = analysis.Ordered.FirstOrDefault(b => b.Branch.Id == branchId) ?? throw new ValidationException("That branch is turned off or has errors; fix it first.");
        if (target.Errors.Count > 0) throw new ValidationException(analysis.Errors);
        // Only what the branch needs: its ancestors and the branches its joins read (transitively).
        var byId = analysis.Ordered.ToDictionary(b => b.Branch.Id);
        var need = new HashSet<Guid>();
        void Need(Guid id)
        {
            if (!need.Add(id) || !byId.TryGetValue(id, out var bs)) return;
            if (bs.Branch.FromBranch is { } f) Need(f);
            foreach (var st in bs.Steps.Where(x => x.Enabled && x.Other?.BranchId is { } r && r != PipelineBranch.MainId)) Need(st.Other!.BranchId!.Value);
        }
        Need(branchId);
        var run = analysis.Ordered.Where(b => need.Contains(b.Branch.Id)).ToList();
        var starts = run.Select(b => (b.Branch.FromBranch, b.SplitAfter)).ToList();
        var joins = run.SelectMany(b => b.Steps.Where(x => x.Enabled && x.Other?.BranchId is not null).Select(x => x.Other!.BranchId!.Value)).ToHashSet();
        await using var spools = new BranchSpools(() => new MemorySpool());
        var others = new BranchOtherSources(inner);
        void Reject(RowRejection rj) { if (rejections.Count < 50) rejections.Add($"{rj.Column}: {rj.Reason}"); }
        var mainChain = new StepChain(mapped, d.Steps, others, ctx, ai, python, spools.TapsOf(BranchSpools.Main, d.Steps.Count(x => x.Enabled), starts, joins));
        await foreach (var _ in mainChain.Run(source, Reject, ct)) { }
        if (spools.OutputOf(BranchSpools.Main) is { } mo) others.Register(BranchSpools.Main, mo, mainChain.Output);
        var stats = mainChain.Stats.ToList();
        foreach (var bs in run)
        {
            var steps = bs.Branch.Id == branchId && upTo is { } n ? bs.Steps.Where(x => x.Enabled).Take(n).ToList() : bs.Steps;
            var chain = new StepChain(bs.Input, steps, others, ctx, ai, python, spools.TapsOf(bs.Branch.Id, steps.Count(x => x.Enabled), starts, joins));
            var output = new List<object?[]>();
            await foreach (var r in chain.Run(spools.Tap(bs.Branch.FromBranch ?? BranchSpools.Main, bs.SplitAfter).ReadAsync(ct), Reject, ct)) output.Add(r);
            if (spools.OutputOf(bs.Branch.Id) is { } bo) others.Register(bs.Branch.Id, bo, chain.Output);
            stats.AddRange(chain.Stats.Select(x => new StepStats { Step = $"{bs.Branch.Name} › {x.Step}", In = x.In, Out = x.Out, Rejected = x.Rejected, Note = x.Note }));
            if (bs.Branch.Id == branchId) return new(chain.Output, output, rejections, stats, read(), null);
        }
        throw new ValidationException("The branch could not be previewed.");
    }

    private sealed class WebOtherSources(Func<Guid, CancellationToken, Task<(Connection, ISourceConnector)>> open, ConnectionAppService connections) : IOtherSourceReader
    {
        public async IAsyncEnumerable<object?[]> ReadAsync(OtherSource other, IReadOnlyList<ForeignColumn> columns,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            var (c, src) = await open(other.ConnectionId, ct);

            await using var reader = await src.OpenReaderAsync(connections.BuildContext(c, TimeSpan.FromMinutes(3)), other.ObjectPath, new ReadOptions(), ct);
            var idx = columns.Select(col => reader.Columns.ToList().FindIndex(x => string.Equals(x.Name, col.Name, StringComparison.OrdinalIgnoreCase))).ToArray();
            if (idx.Any(i => i < 0)) throw new ValidationException($"{other.ObjectPath} is missing a column the step uses.");
            await foreach (var r in reader.ReadAsync(ct))
            {
                var o = new object?[columns.Count];
                for (var i = 0; i < columns.Count; i++) o[i] = ValueConverter.TryConvert(r[idx[i]], columns[i].Type, null, !columns[i].PreserveText, out var v, out _) ? v : null;
                yield return o;
            }
        }
    }

    public static bool CanEdit(PipelineDefinition p, AppUser user) =>
        RolePermissions.Has(user.Role, Permission.ManageAllConnections) // administrators
        || (RolePermissions.Has(user.Role, Permission.ManagePipelines) && p.OwnerId == user.Id);

    /// <summary>Owner or administrator as before; in a project, its Editors and Owners may change it too. A project Viewer never may.</summary>
    public static bool CanEdit(PipelineDefinition p, AppUser user, Platform.ProjectScope scope) =>
        RolePermissions.Has(user.Role, Permission.ManageAllConnections)
        || (RolePermissions.Has(user.Role, Permission.ManagePipelines) && scope.CanEdit(p.ProjectId) && (p.OwnerId == user.Id || p.ProjectId is not null));
}
