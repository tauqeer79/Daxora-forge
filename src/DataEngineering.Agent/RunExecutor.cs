using System.Diagnostics;
using DataEngineering.Compiler;
using DataEngineering.Connectors;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Files;
using DataEngineering.DataQuality;
using DataEngineering.Domain;
using DataEngineering.Domain.Agents;
using DataEngineering.Domain.Ir;
using DataEngineering.Transformations;
using DataEngineering.Transformations.Expressions;
using DataEngineering.Transformations.Steps;
using Microsoft.Extensions.Options;

namespace DataEngineering.Runtime;

/// <summary>
/// Executes one leased run: verify package, read in bounded batches, transform, bulk write, commit.
/// Rows are physically read from the source and written to the target; nothing is simulated.
/// </summary>
public sealed class RunExecutor(ControlPlaneClient client, IOptions<AgentOptions> options, ILogger<RunExecutor> log)
{
    private readonly ConnectorRegistry _registry = new(BuiltInConnectors.Create());

    private static LedgerCommitInfo Info(LedgerCommit c) => new(c.AttemptId, c.Epoch, c.Watermark, c.Inserted, c.Updated, c.Deleted, c.CommittedAt);

    public async Task ExecuteAsync(RunLease lease, CancellationToken stopping)
    {
        var state = new RunState(lease.RunId);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var workDir = Path.Combine(Path.GetFullPath(options.Value.WorkPath), lease.RunId.ToString("N"));
        var reporter = Task.Run(() => ReportLoopAsync(state, cancel), CancellationToken.None);
        var status = RunStatus.Failed;
        var error = "";
        var retryable = true;
        string? newWatermark = null;
        WriteSummary? summary = null;
        var drift = new List<SchemaChange>();
        DeclaredSchema? publishedSchema = null;
        IReadOnlyList<QualityResult> qualityResults = [];
        IReadOnlyList<ModelScoreStats>? modelScores = null;
        var llmMeter = new LlmMeter();
        ReconcileResult? reconciliation = null;
        RunReportFile? report = null;
        var stoppedByDrift = false;
        CommitFence? fence = null;
        LedgerCommitInfo? recovered = null, alreadyCommitted = null;
        var sw = Stopwatch.StartNew();
        var metrics = new RunMetrics
        {
            ConcurrentRuns = Interlocked.Increment(ref _active) - 1,
            AgentProcessors = Environment.ProcessorCount,
            AgentMemoryMb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1_048_576,
        };
        var mark = sw.Elapsed;
        // Adds a stage that took the time since the previous mark.
        void Stage(string name, string kind, string location, long rowsIn = 0, long rowsOut = 0, long rejected = 0, string note = "", long held = 0)
        {
            var now = sw.Elapsed;
            metrics.Stages.Add(new StageMetric(name, kind, location, rowsIn, rowsOut, rejected, (now - mark).TotalSeconds, held, note));
            mark = now;
            state.SampleMemory();
        }

        try
        {
            var cached = lease.PackageBase64.Length == 0;
            var bytes = cached
                ? PackageCache.Shared.Get(lease.PackageSha256) ?? throw new RunFailedException("The package was not sent because this agent held it, but it is no longer cached; the retry fetches it again.")
                : Convert.FromBase64String(lease.PackageBase64);
            if (PackageSerializer.Sha256(bytes) != lease.PackageSha256)
                throw new RunFailedException("The package received does not match its SHA-256; refusing to run it.");
            if (!cached) PackageCache.Shared.Put(lease.PackageSha256, bytes);
            var package = PackageSerializer.Read(bytes);
            state.Info($"Package {package.Manifest.PipelineName} v{package.Manifest.Version} verified (ETL-IR {package.Manifest.IrVersion}, sha256 {lease.PackageSha256[..12]}…).");

            Directory.CreateDirectory(workDir);
            var source = await ContextForAsync(lease, package.Pipeline.Source.ConnectionId, package, workDir, cancel.Token);
            var target = await ContextForAsync(lease, package.Pipeline.Target.ConnectionId, package, workDir, cancel.Token);

            var sourceConnector = _registry.Get(package.Pipeline.Source.ConnectorKey) as ISourceConnector
                ?? throw new RunFailedException($"Connector {package.Pipeline.Source.ConnectorKey} cannot read.");
            var targetConnector = _registry.Get(package.Pipeline.Target.ConnectorKey) as ITargetConnector
                ?? throw new RunFailedException($"Connector {package.Pipeline.Target.ConnectorKey} cannot write.");

            // Effectively-once: the destination's commit ledger says whether this load (or a newer one) already committed.
            if (lease.FenceEpoch > 0)
            {
                var partKey = lease.PartitionColumn is not null && lease.PartitionFrom is not null && lease.PartitionTo is not null
                    ? $"{lease.PartitionColumn}:{lease.PartitionFrom:O}..{lease.PartitionTo:O}" : null;
                fence = new CommitFence(package.Pipeline.PipelineId, lease.LoadKey ?? lease.RunId, lease.RunId, lease.FenceEpoch, partKey);
                if (targetConnector is IFencedTarget { Fences: true } fenced)
                {
                    var ledger = await fenced.ReadLedgerAsync(target, package.Pipeline.Target.Schema, package.Pipeline.Target.Table, fence, cancel.Token);
                    if (ledger.ThisLoad is { } done) throw new LoadAlreadyCommittedException(done);
                    if (ledger.Latest is { } last && last.AttemptId != lease.RunId)
                    {
                        if (last.Epoch > lease.FenceEpoch) throw new StaleAttemptException(lease.FenceEpoch, last.Epoch);
                        if (last.Epoch > lease.CommitBaseline && partKey is null)
                        {
                            recovered = Info(last);
                            var resumes = package.Pipeline.Load.Mode is "Incremental" or nameof(LoadMode.ChangeTracking);
                            state.Warn($"The destination's commit ledger shows that run {last.AttemptId:N} committed at {last.CommittedAt:yyyy-MM-dd HH:mm:ss} UTC, but its result never reached the control plane; it is now recorded as succeeded."
                                + (resumes ? $" This run continues from what that load committed (watermark {last.Watermark ?? "none"}) instead of {lease.Watermark ?? "the start"}, so its rows are not loaded again." : ""));
                            if (resumes) lease = lease with { Watermark = last.Watermark };
                        }
                    }
                }
                else state.Info($"Connector {package.Pipeline.Target.ConnectorKey} keeps no commit ledger: if a result is lost, a retry may load the same rows again.");
            }

            // Incremental: the watermark is a target column; the filter goes to the source when its column is typed.
            var load = package.Pipeline.Load;
            IrColumn? wmCol = null;
            object? wmAfter = null;
            object? checkpointFloor = null;
            if (load.Mode == "Incremental")
            {
                wmCol = package.Transformations.Columns.FirstOrDefault(c => c.TargetName == load.WatermarkColumn)
                        ?? throw new RunFailedException($"Watermark column {load.WatermarkColumn} is not in the package.");
                if (!string.IsNullOrEmpty(lease.Watermark)) wmAfter = Watermarks.Parse(lease.Watermark, wmCol.TargetType.Type);
                if (load.LookbackMinutes > 0 && wmAfter is DateTime high)
                {
                    checkpointFloor = high;
                    var overlap = TimeSpan.FromMinutes(load.LookbackMinutes);
                    wmAfter = high.Ticks <= overlap.Ticks ? null : high.Subtract(overlap);
                    state.Info($"Replaying {load.LookbackMinutes} minutes by key. Checkpoint floor: {lease.Watermark}.");
                }
            }
            // A text watermark is not pushed to a database (its text comparison can differ from the typed one and skip rows);
            // an API's own "changed since" parameter is used, since the API decides what changed and every row is re-checked here.
            var srcDescriptor = ((IConnector)sourceConnector).Descriptor;
            var pushdown = wmAfter is not null && srcDescriptor.Supports(ConnectorCapabilities.IncrementalRead)
                           && (!string.Equals(wmCol!.SourceType, "text", StringComparison.OrdinalIgnoreCase) || IsApi(srcDescriptor));
            var changeTracking = load.Mode == nameof(LoadMode.ChangeTracking);
            // In-database: the compiled SELECT runs in the destination database; the source is only opened to check its schema.
            var partition = lease.PartitionColumn is not null && lease.PartitionFrom is not null && lease.PartitionTo is not null;
            // Packages compiled before 1.63 could carry an in-database plan next to branches; those run in the engine so the branches get their rows.
            var inDb = package.InDatabase is not null && !changeTracking && !partition && (package.Branches?.Count ?? 0) == 0
                       && package.Pipeline.Source.ConnectionId == package.Pipeline.Target.ConnectionId
                       && package.Pipeline.Source.ConnectorKey == package.Pipeline.Target.ConnectorKey;
            var readOptions = inDb ? ReadOptions.Limit(1) with { Query = package.Pipeline.Source.Query } : changeTracking
                ? new ReadOptions
                {
                    ChangeTracking = true,
                    ChangesSince = long.TryParse(lease.Watermark, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var since) ? since : null,
                    ChangesSinceText = string.IsNullOrEmpty(lease.Watermark) ? null : lease.Watermark,
                    ChangeStream = "dataforge_" + package.Pipeline.PipelineId.ToString("N"),
                    ChangeHistory = load.ChangeHistory,
                }
                : (pushdown ? new ReadOptions(null, wmCol!.SourceName, wmAfter) : new ReadOptions()) with
                {
                    Query = package.Pipeline.Source.Query,
                    Where = PushdownWhere(package, ((IConnector)sourceConnector).Descriptor, state, lease),
                };

            Stage("Verify package and connect", "Prepare", Agent);
            state.Step = "Extract: opening source";
            await using var reader = await sourceConnector.OpenReaderAsync(source, package.Pipeline.Source.ObjectPath, readOptions, cancel.Token);
            Stage(inDb ? "Check the source schema" : "Open the source query", "Prepare", SourceDb);
            metrics.ExecutionLocation = inDb ? DestinationDb : Agent;
            metrics.PushedFilter = inDb ? null : readOptions.Where ?? (reader.FilterPushedDown && wmCol is not null ? $"{wmCol.SourceName} > {Watermarks.Format(wmAfter)}" : null);
            metrics.BatchSize = package.Runtime.BatchSize;
            var changes = reader as IChangeReader;
            if (changeTracking && changes is null) throw new RunFailedException($"Connector {package.Pipeline.Source.ConnectorKey} does not support change tracking.");
            var quality = package.Quality ?? IrQuality.None;
            drift = SchemaDrift.Compare(quality.ExpectedSource,
                reader.Columns.Where(c => c.Name is not (IChangeReader.OperationColumn or ChangeTrackingInfo.SourceTime or ChangeTrackingInfo.SourceSequence)).Select(c => new SchemaDrift.Actual(c.Name, c.NativeType, c.IsTyped ? c.Type.Type : null, c.IsTyped ? c.Nullable : null, c.IsTyped ? c.Type.Length : null)).ToList());
            if (drift.Count > 0)
            {
                state.Warn($"Source schema changed since version {package.Manifest.Version} was compiled: {SchemaDrift.Summary(drift)}.");
                if (SchemaDrift.Stops(quality.DriftPolicy, drift))
                {
                    stoppedByDrift = true;
                    throw new RunFailedException($"Source schema changed ({SchemaDrift.Summary(drift)}). Drift policy {quality.DriftPolicy} stops the run before anything is written. " +
                                                 "Open the pipeline, refresh its columns, save, deploy, and run again.");
                }
            }
            var transformer = new RowTransformer(package.Transformations.Columns, reader.Columns.Select(c => c.Name).ToList());
            state.Info($"Source {package.Pipeline.Source.ConnectionName} · {package.Pipeline.Source.ObjectPath} opened; {reader.Columns.Count} columns, {transformer.Columns.Count} mapped.");
            if (readOptions.Where is not null)
                state.Info($"Filter pushed down to the source: WHERE {readOptions.Where} (every row is still re-checked on the agent).");
            if (wmCol is not null)
                state.Info(wmAfter is null ? $"Incremental: first load, every row is read; watermark {wmCol.TargetName} starts now."
                    : reader.FilterPushedDown ? $"Incremental: source filtered on {wmCol.SourceName} > {lease.Watermark} (pushed down)."
                    : $"Incremental: {wmCol.TargetName} > {Watermarks.Format(wmAfter)} filtered on the agent (this source is read in full).");
            var opIndex = -1;
            int[] deleteKeyIndex = [];
            var deletes = new List<object?[]>();
            int[] historyIndex = [];
            if (changes is not null && load.ChangeHistory)
            {
                // Every change becomes a row: operation, commit time and order are added; nothing is deleted in the destination.
                historyIndex = new[] { ChangeTrackingInfo.SourceOperation, ChangeTrackingInfo.SourceTime, ChangeTrackingInfo.SourceSequence }
                    .Select(n => reader.Columns.ToList().FindIndex(c => c.Name == n)).ToArray();
                if (historyIndex.Any(i => i < 0)) throw new RunFailedException($"Connector {package.Pipeline.Source.ConnectorKey} cannot deliver every change; turn off \"Keep every change\" or use a SQL Server source with CDC.");
                state.Info(changes is IChangeDescription d0 ? d0.Describe : $"Change history: every change since {lease.Watermark}.");
            }
            else if (changes is not null)
            {
                opIndex = reader.Columns.ToList().FindIndex(c => c.Name == IChangeReader.OperationColumn);
                var keys = load.KeyColumns ?? [];
                deleteKeyIndex = keys.Select(k =>
                {
                    var src = package.Transformations.Columns.FirstOrDefault(c => string.Equals(c.TargetName, k, StringComparison.OrdinalIgnoreCase))?.SourceName
                              ?? throw new RunFailedException($"Key column {k} is not mapped from a source column, so deletes cannot be matched.");
                    if (!changes.KeyColumns.Contains(src, StringComparer.OrdinalIgnoreCase))
                        throw new RunFailedException($"Key column {k} comes from {src}, which is not part of the source primary key ({string.Join(", ", changes.KeyColumns)}); deletes would not match.");
                    return reader.Columns.ToList().FindIndex(c => string.Equals(c.Name, src, StringComparison.OrdinalIgnoreCase));
                }).ToArray();
                state.Info(changes is IChangeDescription described ? described.Describe : changes.IsInitialLoad
                    ? $"Change tracking: initial full read; the next run reads changes after version {changes.SyncVersion}."
                    : $"Change tracking: net changes since version {lease.Watermark} up to {changes.SyncVersion} (inserts, updates and deletes).");
            }
            var wmIndex = wmCol is null ? -1 : transformer.Columns.ToList().FindIndex(c => c.TargetName == wmCol.TargetName);
            var partIndex = partition ? transformer.Columns.ToList().FindIndex(c => string.Equals(c.TargetName, lease.PartitionColumn, StringComparison.OrdinalIgnoreCase)) : -1;
            if (partition && partIndex < 0) throw new RunFailedException($"Partition column {lease.PartitionColumn} is not mapped in version {package.Manifest.Version}.");
            long outside = 0;
            if (partition) state.Info($"{(lease.Params?.ContainsKey("open_from") == true ? "Rolling aggregate refresh" : "Backfill partition")}: {lease.PartitionColumn} from {lease.PartitionFrom:yyyy-MM-dd HH:mm} up to (not including) {lease.PartitionTo:yyyy-MM-dd HH:mm}.");
            object? wmMax = checkpointFloor;
            long skipped = 0;
            var samples = 0;

            void Reject(RowRejection r)
            {
                Interlocked.Increment(ref state.RowsRejected);
                if (samples++ < package.Runtime.MaxRejectedSamples)
                    state.Warn(r.RowNumber > 0 ? $"Row {r.RowNumber} rejected: column {r.Column}: {r.Reason}." : $"Row rejected by {r.Column}: {r.Reason}.");
            }

            async IAsyncEnumerable<object?[]> Mapped([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
            {
                long rowNumber = 0;
                await foreach (var row in reader.ReadAsync(token))
                {
                    rowNumber++;
                    Interlocked.Increment(ref state.RowsRead);
                    state.BytesRead += EstimateBytes(row);
                    if (opIndex >= 0 && row[opIndex] is string op && op.Trim() == "D")
                    {
                        deletes.Add(deleteKeyIndex.Select(i => row[i]).ToArray());
                        continue;
                    }
                    var output = transformer.Transform(row, rowNumber, out var rejection);
                    if (output is null) { Reject(rejection!); continue; }
                    if (historyIndex.Length == 3)
                    {
                        var withChange = new object?[output.Length + 3];
                        output.CopyTo(withChange, 0);
                        for (var k = 0; k < 3; k++) withChange[output.Length + k] = row[historyIndex[k]];
                        output = withChange;
                    }
                    if (partIndex >= 0 && !Partitions.Contains(output[partIndex], lease.PartitionFrom!.Value, lease.PartitionTo!.Value)) { outside++; continue; }
                    if (wmIndex >= 0)
                    {
                        var w = output[wmIndex];
                        // Rows at or below the committed watermark (or with no watermark value) were loaded before.
                        if (wmAfter is not null && (w is null || Watermarks.Compare(w, wmAfter) <= 0)) { skipped++; continue; }
                        if (w is not null && (wmMax is null || Watermarks.Compare(w, wmMax) > 0)) wmMax = w;
                    }
                    yield return output;
                }
            }

            var stepDefs = package.Transformations.Steps ?? [];
            var mappedFlow = transformer.Columns.Select(c => new FlowColumn(c.TargetName, c.TargetType, c.Nullable, [], [])).ToList();
            if (historyIndex.Length == 3) mappedFlow.AddRange(ChangeTrackingInfo.HistoryColumns.Select(h => new FlowColumn(h.Name, h.Type, false, [], [])));
            var others = new AgentOtherSources(this, lease, package, workDir, state);
            using var aiHttp = lease.Llm is null ? null : OnPremisesLlmTransport.Create(TimeSpan.FromSeconds(Math.Max(30, lease.Llm.TimeoutSeconds)));
            var ai = lease.Llm is null ? null : new LlmTextEnricher((system, user, token) => LlmChatAsync(aiHttp!, lease.Llm, llmMeter, system, user, token), lease.Llm.Model);
            if (lease.Llm is { RedactPii: true } && stepDefs.Any(s => s.Enabled && s.Kind == StepKind.AiEnrich))
                state.Info("Personal data (e-mail, phone, Emirates ID, IBAN, card numbers) is replaced with placeholders before texts are sent to the model.");
            if (stepDefs.Any(s => s.Enabled && s.Kind == StepKind.AiEnrich))
                state.Info(ai is null ? "AI enrich step present but no LLM is configured; the step will fail." : $"AI enrich uses model {lease.Llm!.Model}; each distinct text is sent once, answers are validated.");
            var python = lease.Python is { } lp ? new PythonProcessRunner(new PythonOptions(options.Value.PythonPath, lp.AllowedModules, lp.TimeoutSeconds, lp.MaxMemoryMb)) : null;
            if (stepDefs.Any(s => s.Enabled && s.Kind == StepKind.Python))
                state.Info(python is null ? "Python step present but Python steps are turned off in Runtime Settings; the step will fail."
                    : $"Python steps run in a separate guarded process ({new PythonOptions(options.Value.PythonPath, [], 0, 0).Exe}), {lease.Python!.TimeoutSeconds} s limit, imports limited to: {string.Join(", ", lease.Python.AllowedModules)}.");
            var evalCtx = new EvalContext { Now = DateTime.UtcNow, Params = lease.Params ?? new Dictionary<string, string>(), Holidays = lease.Holidays ?? new Dictionary<string, string>() };
            // Branches: rows are copied to spool files at each split point (and where a join reads a line's output).
            var branches = package.Branches ?? [];
            if (branches.Count > 0 && partition) throw new RunFailedException("Backfills and rolling aggregates load one date range into one table; they cannot run a pipeline with branches.");
            await using var spools = new BranchSpools(() => new FileSpool(Path.Combine(workDir, "spools")));
            var branchStarts = branches.Select(b => (b.FromBranch, b.SplitAfter)).ToList();
            var joinReads = branches.SelectMany(b => b.Steps.Where(x => x.Other?.BranchId is not null).Select(x => x.Other!.BranchId!.Value)).ToHashSet();
            var branchOthers = new BranchOtherSources(others);
            var engine = new StepChain(mappedFlow, stepDefs, branchOthers, evalCtx, ai, python,
                branches.Count == 0 ? null : spools.TapsOf(BranchSpools.Main, stepDefs.Count(x => x.Enabled), branchStarts, joinReads));
            if (branches.Count > 0)
                state.Info($"{branches.Count} branch(es): {string.Join("; ", branches.Select(b => $"{b.Name} → {b.Target.Schema}.{b.Target.Table} on {b.Target.ConnectionName}"))}. Rows at each split point are kept in a temporary file on this agent.");
            var outputCols = package.Transformations.Output is { Count: > 0 } outs
                ? outs.Select(o => new TargetColumn(o.Name, o.Type, o.Nullable)).ToList()
                : engine.Output.Select(c => new TargetColumn(c.Name, c.Type, c.Nullable)).ToList();
            var inputs = new QualityInputs { PreviousRows = lease.PreviousRowsWritten, References = await ReferenceSetsAsync(lease, package, workDir, quality.Rules, state, cancel.Token) };
            var checker = new QualityEvaluator(quality.Rules, engine.Output, DateTime.UtcNow, inputs);
            if (checker.HasRules) state.Info($"{quality.Rules.Count} quality rule(s) will check every output row before the load commits.");
            if (stepDefs.Count > 0) state.Info($"{stepDefs.Count} transformation step(s): {string.Join(" → ", stepDefs.Select(x => string.IsNullOrWhiteSpace(x.Name) ? x.Kind.ToString() : x.Name))}.");

            var spec = new TargetTableSpec(package.Pipeline.Target.Schema, package.Pipeline.Target.Table, outputCols,
                package.Pipeline.Target.WriteMode, package.Pipeline.Target.CreateIfMissing,
                package.Runtime.BatchSize, package.Runtime.CommandTimeoutSeconds, load.KeyColumns,
                package.Pipeline.Target.Reconcile ? new ReconcileSpec(package.Pipeline.Target.ReconcileColumns ?? [], package.Pipeline.Target.ReconcileFailOnMismatch) : null,
                fence);

            state.Step = "Load: preflight";
            await using var writer = await targetConnector.OpenWriterAsync(target, spec, cancel.Token);
            if (partition && spec.WriteMode is WriteMode.Replace)
            {
                if (writer is not IPartitionWriter pw) throw new RunFailedException($"Connector {package.Pipeline.Target.ConnectorKey} cannot replace one date range; backfill with Append or Upsert, or load into a database.");
                pw.ReplaceRange(lease.PartitionColumn!, lease.PartitionFrom!.Value, lease.PartitionTo!.Value);
            }
            else if (partition && spec.WriteMode is WriteMode.Recreate or WriteMode.History)
                throw new RunFailedException($"Write mode {spec.WriteMode} cannot load one partition; use Replace, Append or Upsert for backfills.");
            mark = sw.Elapsed;
            await LoadFaults.AtAsync(LoadFaults.BeforePrepare);
            foreach (var note in await writer.PrepareAsync(cancel.Token)) state.Info(note);
            Stage("Preflight the destination", "Prepare", DestinationDb, note: package.Pipeline.Target.WriteMode.ToString());
            // A text value longer than its column is a minor change: the destination column is widened and a warning logged, instead of rejecting the row.
            transformer.WidenText = writer is ITextWideningWriter;

            var batch = new List<object?[]>(package.Runtime.BatchSize);
            var reportRows = new List<object?[]>();
            QuarantineFile? quarantine = null;
            long removed = 0;
            if (inDb && writer is not IInDatabaseWriter)
                throw new RunFailedException($"Connector {package.Pipeline.Target.ConnectorKey} cannot run pipelines inside the database; redeploy with in-database off.");
            if (inDb && writer is IInDatabaseWriter idb)
            {
                var plan = package.InDatabase!;
                state.Step = "Transform and load inside the database";
                state.Info($"Runs inside the database ({plan.Dialect}): one INSERT … SELECT in the load transaction; no rows pass through the agent.");
                foreach (var note in plan.Notes) state.Info(note);
                if (plan.RequiredCheck is not null && Convert.ToInt64(await idb.ScalarAsync(plan.RequiredCheck, wmAfter, cancel.Token)) is var missing and > 0)
                {
                    if (plan.FailOnRequired) throw new RunFailedException($"{missing:N0} row(s) have no value in a required column, and that column is set to fail the run.");
                    Interlocked.Add(ref state.RowsRejected, missing);
                    state.Warn($"{missing:N0} row(s) rejected: a required (NOT NULL) column has no value.");
                }
                if (wmCol is null) state.RowsRead = Convert.ToInt64(await idb.ScalarAsync(plan.CountSource, null, cancel.Token));
                if (plan.WatermarkMax is not null) wmMax = await idb.ScalarAsync(plan.WatermarkMax, wmAfter, cancel.Token);
                Stage("Count and check the source rows", "Quality", DestinationDb, rowsIn: wmCol is null ? state.RowsRead : 0, rejected: state.RowsRejected);
                var inserted = await idb.InsertSelectAsync(plan.Select, plan.Columns, wmAfter, cancel.Token);
                Interlocked.Add(ref state.RowsWritten, inserted);
                if (wmCol is not null) state.RowsRead = inserted + state.RowsRejected;
                Stage("Transform and insert with one INSERT … SELECT", "Load", DestinationDb, rowsIn: state.RowsRead, rowsOut: inserted);
                state.Info($"{inserted:N0} row(s) produced by the database query.");
            }
            else state.Step = "Extract → transform → load";
            long qualityTicks = 0, loadTicks = 0, waitTicks = 0, bytesOut = 0;
            var loopStart = sw.Elapsed;
            // Batches are written by one background task while the next batch is read and transformed, so reading and
            // loading overlap. At most two full batches wait; batches are written in order, inside the same transaction.
            using var writeCancel = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            var pending = System.Threading.Channels.Channel.CreateBounded<List<object?[]>>(new System.Threading.Channels.BoundedChannelOptions(2) { SingleReader = true, SingleWriter = true });
            var loader = Task.Run(async () =>
            {
                try
                {
                    await foreach (var rows in pending.Reader.ReadAllAsync(writeCancel.Token))
                    {
                        var t0 = Stopwatch.GetTimestamp();
                        await writer.WriteBatchAsync(rows, writeCancel.Token);
                        loadTicks += Stopwatch.GetTimestamp() - t0;
                        if (writer is ITextWideningWriter ww) foreach (var n in ww.TakeWideningNotes()) state.Warn(n);
                        Interlocked.Add(ref state.RowsWritten, rows.Count);
                        metrics.Batches++;
                        state.SampleMemory();
                    }
                }
                catch (Exception ex)
                {
                    pending.Writer.TryComplete(ex);
                    throw;
                }
            }, CancellationToken.None);
            async Task WriteAsync(List<object?[]> rows)
            {
                var t0 = Stopwatch.GetTimestamp();
                try { await pending.Writer.WriteAsync(rows, cancel.Token); }
                catch (System.Threading.Channels.ChannelClosedException) { await loader; throw; }
                finally { waitTicks += Stopwatch.GetTimestamp() - t0; }
            }
            try
            {
            await foreach (var output in inDb ? EmptyRows() : engine.Run(Mapped(cancel.Token), Reject, cancel.Token))
            {
                var q0 = checker.HasRules ? Stopwatch.GetTimestamp() : 0;
                var observed = checker.Observe(output);
                if (q0 != 0) qualityTicks += Stopwatch.GetTimestamp() - q0;
                if (observed is { } verdict)
                {
                    // A Reject or Quarantine rule removes the row; the rest of the load continues.
                    Interlocked.Increment(ref state.RowsRejected);
                    if (removed++ < package.Runtime.MaxRejectedSamples)
                        state.Warn($"Row {(verdict.Quarantine ? "quarantined" : "rejected")} by quality rule '{verdict.Rule}'.");
                    if (verdict.Quarantine)
                    {
                        quarantine ??= QuarantineFile.Open(options.Value.OutputRoot, package.Manifest.PipelineName, lease.RunId, outputCols.Select(c => c.Name).ToList(),
                            $"{package.Pipeline.Source.ConnectionName} · {package.Pipeline.Source.ObjectPath}");
                        await quarantine.WriteAsync(output, verdict.Rule, cancel.Token);
                    }
                    continue;
                }
                batch.Add(output);
                bytesOut += EstimateBytes(output);
                if (lease.Report is { } rpt && reportRows.Count < Math.Clamp(rpt.MaxRows, 1, RunReportSettings.RowLimit)) reportRows.Add((object?[])output.Clone());
                if (batch.Count >= package.Runtime.BatchSize)
                {
                    await WriteAsync(batch);
                    batch = new List<object?[]>(package.Runtime.BatchSize);
                }
            }
            if (batch.Count > 0) await WriteAsync(batch);
            pending.Writer.Complete();
            var w0 = Stopwatch.GetTimestamp();
            await loader;
            waitTicks += Stopwatch.GetTimestamp() - w0;
            }
            catch
            {
                // Stop the loader before the writer is disposed; the first error is the one reported.
                pending.Writer.TryComplete();
                await writeCancel.CancelAsync();
                try { await loader; } catch { /* reported by the caller's exception */ }
                throw;
            }
            if (deletes.Count > 0)
            {
                if (writer is not IKeyDeleteWriter deleter)
                    throw new RunFailedException($"Connector {package.Pipeline.Target.ConnectorKey} cannot apply deletes; {deletes.Count:N0} source deletes would be lost.");
                var d0 = Stopwatch.GetTimestamp();
                for (var i = 0; i < deletes.Count; i += 10_000)
                    await deleter.StageDeletesAsync(deletes.Skip(i).Take(10_000).ToList(), cancel.Token);
                loadTicks += Stopwatch.GetTimestamp() - d0;
                state.Info($"{deletes.Count:N0} source delete(s) staged; applied by key in the same transaction.");
            }
            if (quarantine is not null)
            {
                await quarantine.DisposeAsync();
                metrics.QuarantinedRows = quarantine.Rows;
                state.Warn($"{quarantine.Rows:N0} row(s) quarantined to {quarantine.Path}.");
            }
            if (package.Pipeline.RequireAccountedRows && state.RowsRejected > metrics.QuarantinedRows)
                throw new InvalidOperationException($"Warehouse publication stopped before commit: {state.RowsRejected - metrics.QuarantinedRows} rejected rows have no quarantine receipt.");
            if (outside > 0) state.Info($"{outside:N0} row(s) outside this partition were skipped.");
            if (!inDb && engine.ModelScores.Count > 0) modelScores = engine.ModelScores;
            foreach (var st in inDb ? [] : engine.Stats)
                state.Info($"Step {st.Step}: {st.In:N0} in, {st.Out:N0} out{(st.Rejected > 0 ? $", {st.Rejected:N0} rejected" : "")}{(st.Note.Length > 0 ? $"; {st.Note}" : "")}.");
            if (!inDb)
            {
                // The streamed stages overlap in wall time: each is the time spent inside it while rows flowed.
                metrics.Stages.Add(new StageMetric("Read from the source and map columns", "Read", SourceDb, state.RowsRead, state.RowsRead - skipped - outside - deletes.Count, 0, engine.ReadSeconds,
                    Note: (readOptions.Where is not null ? "filter pushed down; " : "") + "includes network transfer and column mapping on the agent"));
                foreach (var st in engine.Stats)
                    metrics.Stages.Add(new StageMetric(st.Step, "Step", Agent, st.In, st.Out, st.Rejected, st.Seconds, st.Held, st.Note));
                if (engine.SpoolSeconds > 0) metrics.Stages.Add(new StageMetric("Copy rows for branches", "Step", Agent, 0, 0, 0, engine.SpoolSeconds, Note: "temporary files on the agent"));
                if (checker.HasRules) metrics.Stages.Add(new StageMetric("Row quality rules", "Quality", Agent, 0, 0, removed, Ticks(qualityTicks)));
                metrics.Stages.Add(new StageMetric("Write batches to the destination", "Load", DestinationDb, state.RowsWritten, state.RowsWritten, 0, Ticks(loadTicks),
                    Note: $"{metrics.Batches:N0} batch(es) of up to {package.Runtime.BatchSize:N0} rows, inside the load transaction; written while the next batch is read, so this time overlaps the stages above; reading waited {Ticks(waitTicks):N1} s for the destination"));
                metrics.BytesWrittenEstimate = bytesOut;
                mark = sw.Elapsed;
                var streamed = (mark - loopStart).TotalSeconds;
                var accounted = metrics.Stages.Where(x => x.Kind is "Read" or "Step" or "Quality").Sum(x => x.Seconds) + Ticks(waitTicks);
                if (streamed - accounted > Math.Max(1, streamed * 0.2))
                    metrics.Warnings.Add($"{streamed - accounted:N1} s of the {streamed:N1} s streaming time is not attributed to a stage (engine overhead or waiting).");
            }

            if (branches.Count > 0 && deletes.Count > 0) state.Warn("Source deletes are applied to the main destination only; branch destinations keep their rows.");
            if (checker.HasRules)
            {
                mark = sw.Elapsed;
                state.Step = "Quality checks";
                foreach (var rule in quality.Rules.Where(r => r.Enabled && r.Kind == QualityRuleKind.SqlCheck))
                    inputs.SqlResults[rule.Id] = await SqlCheckAsync(lease, package, workDir, rule, cancel.Token);
                qualityResults = checker.Finish();
                foreach (var q in qualityResults)
                {
                    var line = $"Quality {(q.Passed ? "passed" : q.Severity == QualitySeverity.Fail ? "FAILED" : "warning")}: {q.Name}. {q.Detail}" + (q.Samples.Count > 0 && !q.Passed ? $" Examples: {string.Join("; ", q.Samples)}." : "");
                    if (q.Passed) state.Info(line); else state.Warn(line);
                }
                Stage("Finish quality checks", "Quality", Agent, note: $"{qualityResults.Count} rule(s); {qualityResults.Count(q => !q.Passed)} not passed");
                var blocking = qualityResults.Where(q => !q.Passed && q.Severity == QualitySeverity.Fail).ToList();
                if (blocking.Count > 0)
                    throw new RunFailedException($"Quality rule(s) failed: {string.Join("; ", blocking.Select(b => $"{b.Name} ({b.Detail.TrimEnd('.')})"))}. The load was not committed; the target is unchanged.");
            }

            // Branches run after the main line has streamed (their input rows are in the spools), each into its own destination.
            var rejectionCounts = new Dictionary<Guid,long>();
            var branchWriters = new List<(IrBranch Branch, ITableWriter Writer, long Rows)>();
            try
            {
                if (branches.Count > 0 && spools.OutputOf(BranchSpools.Main) is { } mainOut) branchOthers.Register(BranchSpools.Main, mainOut, engine.Output);
                var allScores = modelScores?.ToList() ?? [];
                foreach (var b in branches)
                {
                    mark = sw.Elapsed;
                    state.Step = $"Branch {b.Name}";
                    var input = spools.Tap(b.FromBranch ?? BranchSpools.Main, b.SplitAfter);
                    var inCols = b.Input.Select(c => new FlowColumn(c.Name, c.Type, c.Nullable, [], [])).ToList();
                    var chain = new StepChain(inCols, b.Steps, branchOthers, evalCtx, ai, python, spools.TapsOf(b.Id, b.Steps.Count(x => x.Enabled), branchStarts, joinReads));
                    var bConnector = _registry.Get(b.Target.ConnectorKey) as ITargetConnector ?? throw new RunFailedException($"Connector {b.Target.ConnectorKey} cannot write (branch {b.Name}).");
                    var bCtx = await ContextForAsync(lease, b.Target.ConnectionId, package, workDir, cancel.Token);
                    var bSpec = new TargetTableSpec(b.Target.Schema, b.Target.Table, b.Output.Select(o => new TargetColumn(o.Name, o.Type, o.Nullable)).ToList(),
                        b.Target.WriteMode, b.Target.CreateIfMissing, package.Runtime.BatchSize, package.Runtime.CommandTimeoutSeconds, b.KeyColumns,
                        b.Target.Reconcile ? new ReconcileSpec(b.Target.ReconcileColumns ?? [], b.Target.ReconcileFailOnMismatch) : null,
                        fence is null ? null : new CommitFence(fence.PipelineId, fence.LoadKey, fence.AttemptId, fence.Epoch, fence.Partition) { Watermark = lease.Watermark });
                    var bWriter = await bConnector.OpenWriterAsync(bCtx, bSpec, cancel.Token);
                    var entry = (b, bWriter, 0L);
                    branchWriters.Add(entry);
                    IReadOnlyList<string> bNotes;
                    try { bNotes = await bWriter.PrepareAsync(cancel.Token); }
                    catch (LoadAlreadyCommittedException done)
                    {
                        // An earlier attempt committed this branch before failing later: it is not loaded again.
                        branchWriters.RemoveAt(branchWriters.Count - 1);
                        await bWriter.DisposeAsync();
                        state.Info($"Branch {b.Name}: {done.Message}");
                        continue;
                    }
                    foreach (var note in bNotes) state.Info($"Branch {b.Name}: {note}");
                    var bBatch = new List<object?[]>(package.Runtime.BatchSize);
                    long bRows = 0;
                    await foreach (var row in chain.Run(input.ReadAsync(cancel.Token), r => { rejectionCounts[b.Id] = rejectionCounts.GetValueOrDefault(b.Id) + 1; Reject(r); }, cancel.Token))
                    {
                        bBatch.Add(row);
                        if (bBatch.Count >= package.Runtime.BatchSize) { await bWriter.WriteBatchAsync(bBatch, cancel.Token); bRows += bBatch.Count; bBatch.Clear(); }
                    }
                    if (bBatch.Count > 0) { await bWriter.WriteBatchAsync(bBatch, cancel.Token); bRows += bBatch.Count; }
                    branchWriters[^1] = (b, bWriter, bRows);
                    foreach (var st in chain.Stats)
                        state.Info($"Branch {b.Name}, step {st.Step}: {st.In:N0} in, {st.Out:N0} out{(st.Rejected > 0 ? $", {st.Rejected:N0} rejected" : "")}{(st.Note.Length > 0 ? $"; {st.Note}" : "")}.");
                    allScores.AddRange(chain.ModelScores);
                    if (spools.OutputOf(b.Id) is { } bOut) branchOthers.Register(b.Id, bOut, chain.Output);
                    state.Info($"Branch {b.Name}: {input.Rows:N0} row(s) in, {bRows:N0} staged for {b.Target.Schema}.{b.Target.Table} on {b.Target.ConnectionName}.");
                    Stage($"Branch {b.Name}", "Branch", Agent, input.Rows, bRows, note: $"read from the agent's temporary file, written to {b.Target.Schema}.{b.Target.Table}");
                    foreach (var st in chain.Stats)
                        metrics.Stages.Add(new StageMetric($"Branch {b.Name} · {st.Step}", "Step", Agent, st.In, st.Out, st.Rejected, st.Seconds, st.Held, st.Note));
                }
                if (allScores.Count > 0) modelScores = allScores;

                // Commit: branch destinations first, the main destination last (its watermark advances only when everything committed).
                mark = sw.Elapsed;
                foreach (var (b, w, rows) in branchWriters)
                {
                    state.Step = $"Branch {b.Name}: committing";
                    try
                    {
                        var bs = await w.CompleteAsync(cancel.Token);
                        metrics.BranchReceipts.Add(new(b.Id,rows,bs.Reconciliation?.Passed==true,rejectionCounts.GetValueOrDefault(b.Id)));
                        state.Info($"Branch {b.Name}: committed {rows:N0} row(s){(b.Target.WriteMode is WriteMode.Upsert or WriteMode.History ? $" ({bs.Inserted:N0} inserted, {bs.Updated:N0} updated)" : "")}.");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        var earlier = branchWriters.TakeWhile(x => x.Branch != b).Select(x => x.Branch.Name).ToList();
                        throw new RunFailedException($"Branch {b.Name} could not commit: {ex.Message}" +
                            (earlier.Count > 0 ? $" Branch(es) {string.Join(", ", earlier)} were already committed; the main destination was not changed." : " No destination was changed."));
                    }
                }
            }
            finally
            {
                foreach (var (_, w, _) in branchWriters) await w.DisposeAsync();
            }

            if (branchWriters.Count > 0) Stage("Commit the branch destinations", "Commit", DestinationDb, rowsOut: branchWriters.Sum(x => x.Rows));
            mark = sw.Elapsed;
            state.Step = "Load: committing";
            if (fence is not null)
                fence.Watermark = changes is not null ? changes.SyncPosition ?? lease.Watermark : wmMax is not null ? Watermarks.Format(wmMax) : lease.Watermark;
            summary = await writer.CompleteAsync(cancel.Token);
            if (package.Pipeline.CaptureWarehouseSchema && targetConnector is IDeclaredSchemaSource catalog)
            {
                try
                {
                    using var catalogTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    var path = ConnectorExtensions.JoinObjectPath(package.Pipeline.Target.Schema, package.Pipeline.Target.Table);
                    publishedSchema = await catalog.ReadDeclaredSchemaAsync(target, path, catalogTimeout.Token);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    state.Warn($"Warehouse data committed. Could not capture its destination catalog: {ex.Message}");
                }
            }
            Stage("Commit the destination", "Commit", DestinationDb, rowsOut: state.RowsWritten, note: package.Pipeline.Target.WriteMode switch
            {
                WriteMode.Upsert => $"MERGE from the staged rows: {summary.Inserted:N0} inserted, {summary.Updated:N0} updated",
                WriteMode.History => $"history versions from the staged rows: {summary.Inserted:N0} new, {summary.Updated:N0} changed",
                _ => "commits the load transaction" + (summary.Reconciliation is not null ? " after reconciling" : ""),
            });
            if (skipped > 0) state.Info($"{skipped:N0} rows were at or below the watermark and were skipped.");
            if (package.Pipeline.Target.WriteMode == WriteMode.Upsert)
                state.Info($"Merged: {summary.Inserted:N0} inserted, {summary.Updated:N0} updated (duplicate keys in the source: last row wins).");
            if (package.Pipeline.Target.WriteMode == WriteMode.History)
                state.Info($"History: {summary.Inserted:N0} new key(s), {summary.Updated:N0} changed row(s) got a new version; unchanged rows were left alone.");
            if (summary.Reconciliation is { } rec)
            {
                reconciliation = rec;
                foreach (var line in rec.Lines) if (line.Contains("MISMATCH")) state.Warn("Reconciliation: " + line); else state.Info("Reconciliation: " + line);
                if (!rec.Passed) state.Warn("Reconciliation found a difference; the load was committed because 'fail on mismatch' is off.");
            }
            else if (package.Pipeline.Target.Reconcile)
                state.Info($"Reconciliation: not available for {package.Pipeline.Target.ConnectorKey} destinations (database destinations only).");
            if (summary.Deleted > 0 || deletes.Count > 0) state.Info($"Deleted {summary.Deleted:N0} target row(s) for {deletes.Count:N0} source delete(s).");
            if (changes is not null) newWatermark = changes.SyncPosition;
            // Resumed from a commit the control plane never recorded: that watermark must be kept even when nothing new arrived.
            if (recovered is not null && changes is null && wmMax is null) newWatermark = lease.Watermark;
            if (wmMax is not null)
            {
                newWatermark = Watermarks.Format(wmMax);
                if (state.RowsRejected > 0)
                    state.Warn($"{state.RowsRejected:N0} rejected rows will not be re-read by later incremental runs unless they change or the watermark is reset.");
            }
            if (samples > package.Runtime.MaxRejectedSamples)
                state.Warn($"{samples - package.Runtime.MaxRejectedSamples} more rejected rows not listed.");
            var seconds = Math.Max(sw.Elapsed.TotalSeconds, 0.001);
            state.Info($"Committed. {state.RowsWritten:N0} rows written in {seconds:N1} s ({state.RowsRead / seconds:N0} rows/s read, ~{state.BytesRead / seconds / 1_048_576:N2} MB/s of source data).");
            status = RunStatus.Succeeded;
            if (lease.Report is { } rep)
            {
                try
                {
                    var title = string.IsNullOrWhiteSpace(rep.Title) ? package.Manifest.PipelineName : rep.Title.Trim();
                    var subtitle = $"{package.Manifest.PipelineName} v{package.Manifest.Version} · {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC · {state.RowsWritten:N0} row(s) loaded into {package.Pipeline.Target.Schema}.{package.Pipeline.Target.Table}";
                    var note = state.RowsWritten > reportRows.Count ? $"Showing the first {reportRows.Count:N0} of {state.RowsWritten:N0} rows." : null;
                    var doc = RunReportFiles.Build(rep.Format, title, subtitle, outputCols.Select(c => new RunReportFiles.Column(c.Name, c.Type.Type)).ToList(), reportRows, note);
                    report = new RunReportFile(doc.FileName, doc.ContentType, Convert.ToBase64String(doc.Content));
                    state.Info($"Report {doc.FileName} built ({reportRows.Count:N0} row(s), {doc.Content.Length / 1024.0:N0} KB); it is emailed by the control plane.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { state.Warn($"The run report could not be built: {ex.Message}"); }
            }
        }
        catch (LoadAlreadyCommittedException done)
        {
            // A retry of a load that had committed: nothing is written, and the run takes over that load's watermark.
            status = RunStatus.Succeeded;
            alreadyCommitted = Info(done.Commit);
            newWatermark = done.Commit.Watermark;
            state.RowsWritten = 0;
            state.Warn(done.Message);
        }
        catch (OperationCanceledException) when (state.CancelRequested && !stopping.IsCancellationRequested)
        {
            status = RunStatus.Cancelled;
            error = "Cancelled on request. The target transaction was rolled back.";
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            status = RunStatus.Failed;
            error = "The agent was stopped during the run. The target transaction was rolled back.";
        }
        catch (Exception ex)
        {
            status = RunStatus.Failed;
            // Design or data problems fail the same way every time; network and server errors may not.
            retryable = ex is not (RunFailedException or ArgumentException or InvalidDataException or UnauthorizedAccessException or StaleAttemptException)
                        && !(ex is InvalidOperationException && ex.Message.Contains("does not match the mapping"));
            error = ex is RunFailedException or InvalidOperationException or ArgumentException or InvalidDataException or StaleAttemptException
                ? ex.Message
                : $"{ex.GetType().Name}: {ex.Message}";
            log.LogError(ex, "Run {RunId} failed", lease.RunId);
        }
        finally
        {
            Interlocked.Decrement(ref _active);
            state.SampleMemory();
            metrics.TotalSeconds = sw.Elapsed.TotalSeconds;
            metrics.BytesReadEstimate = state.BytesRead;
            metrics.AgentPeakMemoryMb = state.PeakWorkingSet / 1_048_576;
            if (status != RunStatus.Succeeded && state.Step is { Length: > 0 } failedAt)
                metrics.Stages.Add(new StageMetric(failedAt, "Failed", "", state.RowsRead, 0, state.RowsRejected, (sw.Elapsed - mark).TotalSeconds, Note: "the stage the run was in when it stopped"));
            state.Finished = true;
            await cancel.CancelAsync();
            try { await reporter; } catch { /* reporter ends on cancel */ }
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, true); } catch (Exception ex) { log.LogWarning(ex, "Could not clean {Dir}", workDir); }
            foreach (var k in _downloaded.Keys.Where(k => k.StartsWith(lease.RunId.ToString("N") + ":")).ToList()) _downloaded.TryRemove(k, out _);
        }

        // Nothing is committed unless the run succeeded: staged rows were rolled back with the transaction or temp file.
        var committed = status == RunStatus.Succeeded ? state.RowsWritten : 0;
        if (status != RunStatus.Succeeded && state.RowsWritten > 0)
            state.Info($"{state.RowsWritten:N0} rows had been staged and were rolled back; the target is unchanged.");
        await client.CompleteAsync(lease.RunId, new RunCompletion(status, error,
            state.RowsRead, committed, state.RowsRejected, state.Drain(),
            status == RunStatus.Succeeded ? newWatermark : null, summary?.Inserted ?? 0, summary?.Updated ?? 0, retryable,
            qualityResults, drift, stoppedByDrift, status == RunStatus.Succeeded ? null : state.Step,
            reconciliation?.Lines, reconciliation?.Passed, modelScores, llmMeter.Calls > 0 ? llmMeter.Usage : null, status == RunStatus.Succeeded ? report : null, metrics,
            alreadyCommitted, recovered, status == RunStatus.Succeeded && (fence?.Applied ?? false), publishedSchema), CancellationToken.None);
        log.LogInformation("Run {RunId} {Status}: read {Read}, written {Written}, rejected {Rejected}{Error}",
            lease.RunId, status, state.RowsRead, committed, state.RowsRejected, string.IsNullOrEmpty(error) ? "" : "; " + error);
    }

    /// <summary>
    /// Leading Filter steps whose columns map 1:1 to typed source columns become a source WHERE clause.
    /// The engine still runs every filter, so the result is exact even where database collation differs.
    /// </summary>
    private static int _active;
    private const string Agent = "Agent", SourceDb = "Source database", DestinationDb = "Destination database";
    private static double Ticks(long ticks) => ticks / (double)Stopwatch.Frequency;

    private static async IAsyncEnumerable<object?[]> EmptyRows()
    {
        await Task.CompletedTask;
        yield break;
    }

    /// <summary>A web API source (REST, OData, business applications), not a database that compares text itself.</summary>
    private static bool IsApi(ConnectorDescriptor d) =>
        !d.Supports(ConnectorCapabilities.Query) && d.Category is not ("Database" or "Warehouse" or "Lakehouse" or "File" or "Streaming");

    private static string? PushdownWhere(IrPackage package, ConnectorDescriptor source, RunStateView state, RunLease lease)
    {
        if (!source.Supports(ConnectorCapabilities.Pushdown) || SourcePushdown.DialectOf(source.Key) is not { } dialect) return null;
        var cols = package.Transformations.Columns.Select(c => new SourcePushdown.Column(c.SourceName, c.SourceCanonical, c.TargetName, c.TargetType, c.Trim)).ToList();
        var partition = lease.PartitionColumn is { } pc && lease.PartitionFrom is { } pf && lease.PartitionTo is { } pt ? (pc, pf, pt) : ((string, DateTime, DateTime)?)null;
        return SourcePushdown.Where(dialect, cols, package.Transformations.Steps ?? [], partition);
    }

    /// <summary>Reads lookup and union objects through their connectors on the agent.</summary>
    /// <summary>Distinct values of each ReferenceExists rule's column, read once before rows flow (capped).</summary>
    private async Task<Dictionary<string, HashSet<string>>> ReferenceSetsAsync(RunLease lease, IrPackage package, string workDir,
        IReadOnlyList<QualityRule> rules, RunState state, CancellationToken ct)
    {
        var sets = new Dictionary<string, HashSet<string>>();
        foreach (var r in rules.Where(r => r.Enabled && r.Kind == QualityRuleKind.ReferenceExists && r.Reference is not null))
        {
            try
            {
                var ctx = await ContextForAsync(lease, r.Reference!.ConnectionId, package, workDir, ct);
                var connector = _registry.Get(r.Reference.ConnectorKey) as ISourceConnector ?? throw new RunFailedException($"Connector {r.Reference.ConnectorKey} cannot read.");
                await using var reader = await connector.OpenReaderAsync(ctx, r.Reference.ObjectPath, new ReadOptions(), ct);
                var indices = r.ReferencedKey().Select(name => reader.Columns.ToList().FindIndex(c =>
                    string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))).ToArray();
                if (indices.Any(i => i < 0)) throw new RunFailedException($"A key column was missing from {r.Reference.ObjectPath}.");
                var set = new HashSet<string>(StringComparer.Ordinal);
                await foreach (var row in reader.ReadAsync(ct))
                {
                    if (indices.Any(i => row[i] is null)) continue;
                    set.Add(QualityEvaluator.ReferenceKey(row, indices,r.PreserveKeyText));
                    if (set.Count > QualityEvaluator.MaxReferenceKeys)
                        throw new RunFailedException($"Reference {r.Reference.ObjectPath} exceeds the {QualityEvaluator.MaxReferenceKeys:N0} distinct key budget.");
                }
                sets[r.Id] = set;
                state.Info($"Reference values for '{r.Describe()}': {set.Count:N0} distinct.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (r.Severity != QualitySeverity.Warn)
                    throw new RunFailedException($"Cannot enforce {r.Describe()} without complete reference values: {ex.Message}");
                state.Warn($"Could not read reference values for '{r.Describe()}': {ex.Message}");
            }
        }
        return sets;
    }

    /// <summary>Runs a person-written, QueryGuard-validated SELECT and returns its first value as a number.</summary>
    private async Task<(decimal? Value, string? Error)> SqlCheckAsync(RunLease lease, IrPackage package, string workDir, QualityRule r, CancellationToken ct)
    {
        try
        {
            var sql = QueryGuard.Validate(r.Query);
            var ctx = await ContextForAsync(lease, r.Reference!.ConnectionId, package, workDir, ct);
            var connector = _registry.Get(r.Reference.ConnectorKey) as ISourceConnector ?? throw new RunFailedException($"Connector {r.Reference.ConnectorKey} cannot read.");
            await using var reader = await connector.OpenReaderAsync(ctx, "(query)", new ReadOptions(1) { Query = sql }, ct);
            await foreach (var row in reader.ReadAsync(ct))
                return row.Length == 0 || row[0] is null ? (null, "it returned NULL")
                    : decimal.TryParse(Convert.ToString(row[0], System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d)
                        ? (d, null) : (null, $"'{row[0]}' is not a number");
            return (null, "it returned no rows");
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return (null, ex.Message); }
    }

    /// <summary>OpenAI-compatible chat call (temperature 0). Accepts a base URL or a full …/chat/completions URL.</summary>
    /// <summary>Counts the run's model calls and tokens (reported in the completion for the AI usage page).</summary>
    private sealed class LlmMeter
    {
        public int Calls, Redactions, Failures;
        public long InputTokens, OutputTokens;
        public LlmRunUsage Usage => new(Calls, InputTokens, OutputTokens, Redactions, Failures);
    }

    private static async Task<string> LlmChatAsync(HttpClient http, LeaseLlm llm, LlmMeter meter, string system, string user, CancellationToken ct)
    {
        var redactor = llm.RedactPii ? new PiiRedactor() : null;
        var sys = redactor?.Redact(system) ?? system;
        var usr = redactor?.Redact(user) ?? user;
        lock (meter) { meter.Calls++; meter.Redactions += redactor?.Count ?? 0; }
        try
        {
            var r = await LlmWire.SendChatAsync(http, llm.Provider, llm.Endpoint, llm.Model, llm.ApiKey, sys, usr, ct);
            lock (meter)
            {
                meter.InputTokens += r.InputTokens ?? (sys.Length + usr.Length + 3) / 4;
                meter.OutputTokens += r.OutputTokens ?? (r.Text.Length + 3) / 4;
            }
            return redactor?.Restore(r.Text) ?? r.Text;
        }
        catch
        {
            lock (meter) meter.Failures++;
            throw;
        }
    }

    private static long EstimateBytes(object?[] row)
    {
        long n = 0;
        foreach (var v in row) n += v switch { null => 0, string s => 2L * s.Length, byte[] b => b.Length, _ => 8 };
        return n;
    }

    private sealed class AgentOtherSources(RunExecutor owner, RunLease lease, IrPackage package, string workDir, RunStateView state) : IOtherSourceReader
    {
        public async IAsyncEnumerable<object?[]> ReadAsync(OtherSource other, IReadOnlyList<ForeignColumn> columns,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            IRowReader? opened = null;
            int[] idx = [];
            try
            {
                var ctx = await owner.ContextForAsync(lease, other.ConnectionId, package, workDir, ct);
                var connector = owner._registry.Get(other.ConnectorKey) as ISourceConnector
                    ?? throw new RunFailedException($"Connector {other.ConnectorKey} cannot read.");
                opened = await connector.OpenReaderAsync(ctx, other.ObjectPath, new ReadOptions(), ct);
                var cols = opened.Columns;
                idx = columns.Select(c => cols.ToList().FindIndex(x => string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase))).ToArray();
                var missing = columns.Where((c, i) => idx[i] < 0).Select(c => c.Name).ToList();
                if (missing.Count > 0) throw new RunFailedException($"{other.ObjectPath} no longer has column(s): {string.Join(", ", missing)}.");
            }
            catch (Exception ex) when (other.Optional && ex is not OperationCanceledException)
            {
                if (opened is not null) await opened.DisposeAsync();
                state.Skipped($"Optional source {other.ObjectPath} on {other.ConnectionName} was skipped: {ex.Message}");
                yield break;
            }
            await using var reader = opened;
            state.Note($"Reading {other.ObjectPath} from {other.ConnectionName}.");
            await foreach (var row in reader.ReadAsync(ct))
            {
                var o = new object?[columns.Count];
                for (var i = 0; i < columns.Count; i++)
                    o[i] = ValueConverter.TryConvert(row[idx[i]], columns[i].Type, null, !columns[i].PreserveText, out var v, out _) ? v : null;
                yield return o;
            }
        }
    }

    /// <summary>Builds the connector context on the agent: secret from the lease, uploaded files downloaded to the work folder.</summary>
    // Several runs execute at once: downloads are cached per run (key "runId:token").
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _downloaded = new();

    private async Task<ConnectorContext> ContextForAsync(RunLease lease, Guid connectionId, IrPackage package, string workDir, CancellationToken ct)
    {
        var c = lease.Connections.FirstOrDefault(x => x.Id == connectionId)
                ?? throw new RunFailedException("The lease did not include a connection the package needs.");
        var settings = new Dictionary<string, string>(c.Settings, StringComparer.OrdinalIgnoreCase);
        if (c.FileToken is { Length: > 0 } token)
        {
            var key = $"{lease.RunId:N}:{token}";
            if (!_downloaded.TryGetValue(key, out var local))
            {
                local = Path.Combine(workDir, token);
                Directory.CreateDirectory(workDir);
                await client.DownloadFileAsync(lease.RunId, token, local, ct);
                _downloaded[key] = local;
            }
            settings[FileSettings.ResolvedPath] = local;
        }
        settings[CsvExportConnector.OutputRootSetting] = Path.GetFullPath(options.Value.OutputRoot);
        return new ConnectorContext(settings, c.Secret, TimeSpan.FromSeconds(package.Runtime.CommandTimeoutSeconds));
    }

    /// <summary>Reports counters and log lines every 3 seconds; also keeps the lease alive during long batches.</summary>
    private async Task ReportLoopAsync(RunState state, CancellationTokenSource cancel)
    {
        while (!state.Finished)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(3), cancel.Token); } catch (OperationCanceledException) { }
            if (state.Finished) break;
            state.SampleMemory();
            try
            {
                var ack = await client.ProgressAsync(state.RunId,
                    new RunProgress(state.Step, state.RowsRead, state.RowsWritten, state.RowsRejected, state.Drain()), CancellationToken.None);
                if (ack.CancelRequested || ack.LeaseLost)
                {
                    state.CancelRequested = true;
                    await cancel.CancelAsync();
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                log.LogWarning("Progress report failed: {Message}", ex.Message);
            }
        }
    }

    private interface RunStateView { void Note(string message); void Skipped(string message); }

    private sealed class RunState(Guid runId) : RunStateView
    {
        public void Note(string message) => Info(message);
        public void Skipped(string message) => Warn(message);
        private readonly List<RunLogEntry> _pending = [];
        public Guid RunId { get; } = runId;
        public long RowsRead;
        /// <summary>Approximate in-memory size of the values read (UTF-16 text, 8 bytes per scalar); a throughput indicator, not wire bytes.</summary>
        public long BytesRead;
        public long RowsWritten;
        public long RowsRejected;
        public long PeakWorkingSet;
        public void SampleMemory() { var ws = Environment.WorkingSet; if (ws > Interlocked.Read(ref PeakWorkingSet)) Interlocked.Exchange(ref PeakWorkingSet, ws); }
        public volatile string Step = "Starting";
        public volatile bool Finished;
        public volatile bool CancelRequested;

        public void Info(string m) { lock (_pending) _pending.Add(new(DateTimeOffset.UtcNow, RunLogLevel.Info, m)); }
        public void Warn(string m) { lock (_pending) _pending.Add(new(DateTimeOffset.UtcNow, RunLogLevel.Warning, m)); }

        public List<RunLogEntry> Drain()
        {
            lock (_pending)
            {
                var copy = _pending.ToList();
                _pending.Clear();
                return copy;
            }
        }
    }
}


/// <summary>Rows removed by Quarantine rules, with the rule that removed them, as CSV under OutputRoot/_quarantine.</summary>
internal sealed class QuarantineFile : IAsyncDisposable
{
    private readonly StreamWriter _w;
    public string Path { get; }
    public long Rows { get; private set; }

    private readonly string[] _context;

    private QuarantineFile(string path, IReadOnlyList<string> columns, string[] context)
    {
        Path = path;
        _context = context;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        _w = new StreamWriter(path, false, new System.Text.UTF8Encoding(false));
        _w.WriteLine(string.Join(",", columns.Append("_quality_rule").Append("_quarantined_at").Append("_pipeline").Append("_run_id").Append("_source").Select(Esc)));
    }

    public static QuarantineFile Open(string outputRoot, string pipeline, Guid runId, IReadOnlyList<string> columns, string source = "")
    {
        var root = string.IsNullOrWhiteSpace(outputRoot) ? "output" : outputRoot;
        var safe = new string(pipeline.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_').ToArray());
        return new QuarantineFile(System.IO.Path.Combine(System.IO.Path.GetFullPath(root), "_quarantine", safe, $"{DateTime.UtcNow:yyyyMMdd_HHmmss}_{runId:N}.csv"), columns,
            [pipeline, runId.ToString("N"), source]);
    }

    public async Task WriteAsync(object?[] row, string rule, CancellationToken ct)
    {
        Rows++;
        var cells = row.Select(v => v switch
        {
            null => "",
            DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => v.ToString() ?? "",
        }).Append(rule).Append(DateTime.UtcNow.ToString("O")).Concat(_context);
        await _w.WriteLineAsync(string.Join(",", cells.Select(Esc)).AsMemory(), ct);
    }

    private static string Esc(string s) => s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    public ValueTask DisposeAsync() => _w.DisposeAsync();
}
