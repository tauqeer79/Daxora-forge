using DataEngineering.Application.Pipelines;
using DataEngineering.Compiler;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.Governance;

/// <summary>A feature set as it stands now: where its table is, when it was last loaded, and what no longer matches the design.</summary>
public sealed record FeatureSetView(FeatureSet Set, string Destination, Guid ConnectionId, string ObjectPath, DateTimeOffset? LastLoadedAt, long? RowsWritten,
    IReadOnlyList<string> Problems, bool CanEdit)
{
    public bool PointInTime => !string.IsNullOrWhiteSpace(Set.TimestampColumn);
}

/// <summary>Which feature set to join, and which label columns hold its entity keys (same order; empty means same names).</summary>
public sealed record TrainingSetJoin(Guid FeatureSetId, IReadOnlyList<string>? LabelKeys = null);

/// <summary>
/// The rows to train on (one per entity and date, with the outcome) and the feature sets to add to them. Column names
/// are as the label source shows them.
/// </summary>
public sealed record TrainingSetRequest(string Name, Guid LabelConnectionId, string LabelObjectPath, string? EventDateColumn,
    IReadOnlyList<TrainingSetJoin> Joins, Guid TargetConnectionId, string TargetSchema, string TargetTable);

public sealed record TrainingSetResult(SaveResult Saved, IReadOnlyList<string> Notes);

/// <summary>
/// Offline feature store over the existing platform: a feature set is a registered pipeline output read by entity key,
/// and a training set is an ordinary pipeline generated with one Lookup step per feature set. Dated feature sets are
/// joined point-in-time (the value known at each label row's date), so a model never trains on values from its future.
/// Nothing runs on its own: the generated pipeline is saved as a design to review, run and deploy like any other.
/// </summary>
public sealed class FeatureStoreService(IFeatureSetRepository sets, PipelineAppService pipelines, IRunRepository runs, IConnectionRepository connections,
    IConnectorRegistry registry, AccessGuard guard, AuditWriter audit, Platform.ProjectService projects)
{
    public async Task<IReadOnlyList<FeatureSetView>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        var list = new List<FeatureSetView>();
        // Only sets of projects this user can see: a set whose pipeline is out of reach must not show even its name.
        foreach (var s in (await sets.ListAsync(ct)).Where(s => scope.Sees(s.ProjectId)))
        {
            PipelineDefinition p;
            try { p = await pipelines.GetAsync(s.PipelineId, ct); }
            catch (NotFoundException) { list.Add(new(s, "?", Guid.Empty, "", null, null, ["The pipeline that loads this feature set no longer exists."], await CanEditAsync(null, ct))); continue; }
            catch (AppException) { continue; }   // another project's pipeline: not visible to this user
            list.Add(await ViewAsync(s, p, ct));
        }
        return list;
    }

    public async Task<FeatureSetView> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var s = await sets.GetAsync(id, ct) ?? throw new NotFoundException("The feature set no longer exists.");
        return await ViewAsync(s, await pipelines.GetAsync(s.PipelineId, ct), ct);
    }

    /// <summary>The output columns of a pipeline's saved design, to pick keys, the timestamp and features from.</summary>
    public async Task<IReadOnlyList<FlowColumn>> OutputColumnsAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var p = await pipelines.GetAsync(pipelineId, ct);
        var flow = PipelineCompiler.Flow(p, "source", o => o.ObjectPath);
        if (!flow.Ok) throw new ValidationException(flow.Errors);
        return flow.Final;
    }

    public async Task<FeatureSet> SaveAsync(FeatureSet input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var p = await pipelines.GetAsync(input.PipelineId, ct);
        if (!await pipelines.CanEditAsync(p.Id, ct)) throw new AccessDeniedException("You cannot change this project's pipelines.");
        var errors = new List<string>();
        var name = input.Name.Trim();
        if (name.Length == 0) errors.Add("Name the feature set.");
        var all = await sets.ListAsync(ct);
        if (all.Any(x => x.Id != input.Id && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))) errors.Add($"A feature set named '{name}' already exists.");
        var flow = PipelineCompiler.Flow(p, "source", o => o.ObjectPath);
        if (!flow.Ok) errors.Add("The pipeline's design has errors: " + string.Join(" ", flow.Errors));
        var cols = flow.Final.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var keys = Clean(input.EntityKeys);
        var features = Clean(input.Features);
        var ts = string.IsNullOrWhiteSpace(input.TimestampColumn) ? null : input.TimestampColumn.Trim();
        if (keys.Count == 0) errors.Add("Choose the column(s) that identify the entity, for example customer_id.");
        if (features.Count == 0) errors.Add("Choose at least one feature column.");
        if (flow.Ok)
        {
            foreach (var c in keys.Concat(features).Concat(ts is null ? [] : [ts]).Where(c => !cols.ContainsKey(c))) errors.Add($"'{c}' is not an output column of {p.Name}.");
            if (ts is not null && cols.TryGetValue(ts, out var tc) && tc.Type.Type is not (CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset
                    or CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double))
                errors.Add($"The timestamp column must be a date or a number; {ts} is {tc.Type}.");
            var overlap = features.Where(f => keys.Contains(f, StringComparer.OrdinalIgnoreCase) || string.Equals(f, ts, StringComparison.OrdinalIgnoreCase)).ToList();
            if (overlap.Count > 0) errors.Add($"{string.Join(", ", overlap)} is a key or the timestamp, not a feature.");
        }
        var target = await connections.GetAsync(p.Target.ConnectionId, ct);
        if (target is null) errors.Add("The pipeline has no destination yet.");
        else if (!registry.TryGet(target.ConnectorKey, out var tc2) || tc2 is not ISourceConnector || !tc2.Descriptor.Supports(ConnectorCapabilities.Read))
            errors.Add($"Training sets read the feature table back, and '{target.Name}' ({target.ConnectorKey}) cannot be read. Load the features into a database.");
        if (errors.Count > 0) throw new ValidationException(errors);

        var existing = all.FirstOrDefault(x => x.Id == input.Id);
        var s = existing ?? new FeatureSet { Id = input.Id == Guid.Empty ? Guid.NewGuid() : input.Id, CreatedAt = DateTimeOffset.UtcNow, Owner = user.UserName };
        s.Name = name; s.Description = input.Description.Trim(); s.PipelineId = p.Id; s.PipelineName = p.Name; s.ProjectId = p.ProjectId;
        s.EntityKeys = keys; s.TimestampColumn = ts; s.Features = features; s.Tags = Clean(input.Tags);
        if (!string.IsNullOrWhiteSpace(input.Owner)) s.Owner = input.Owner.Trim();
        s.UpdatedBy = user.UserName; s.UpdatedAt = DateTimeOffset.UtcNow;
        await sets.SaveAsync(s, ct);
        await audit.WriteAsync(user.UserName, existing is null ? "feature-set.create" : "feature-set.update", s.Name,
            $"{p.Name}: keys {string.Join(", ", keys)}; {(ts is null ? "current values only" : $"dated by {ts}")}; {features.Count} feature(s)", ct: ct);
        return s;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var s = await sets.GetAsync(id, ct) ?? throw new NotFoundException("The feature set no longer exists.");
        if (!await CanEditAsync(s.PipelineId, ct)) throw new AccessDeniedException("You cannot change this project's pipelines.");
        await sets.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "feature-set.delete", s.Name, ct: ct);
    }

    /// <summary>
    /// Generates (and saves, not runs or deploys) a pipeline that reads the label rows and adds each feature set with a
    /// Lookup step: point-in-time for dated sets, latest values otherwise (noted, since that can leak the future).
    /// </summary>
    public async Task<TrainingSetResult> BuildTrainingSetAsync(TrainingSetRequest r, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var errors = new List<string>();
        var notes = new List<string>();
        if (string.IsNullOrWhiteSpace(r.Name)) errors.Add("Name the training set pipeline.");
        if (string.IsNullOrWhiteSpace(r.TargetTable)) errors.Add("Name the table the training set is written to.");
        if (r.Joins.Count == 0) errors.Add("Choose at least one feature set.");
        if (errors.Count > 0) throw new ValidationException(errors);

        var labelCols = (await pipelines.SuggestColumnsAsync(r.LabelConnectionId, r.LabelObjectPath, ct)).Select(x => x.Mapping).ToList();
        // Steps see each label column by its output name; requests name the source column.
        string? Out(string? source) => source is null ? null
            : labelCols.FirstOrDefault(c => string.Equals(c.SourceName, source, StringComparison.OrdinalIgnoreCase) || string.Equals(c.TargetName, source, StringComparison.OrdinalIgnoreCase))?.TargetName;
        var used = new HashSet<string>(labelCols.Select(c => c.TargetName), StringComparer.OrdinalIgnoreCase);
        var date = Out(r.EventDateColumn);
        if (!string.IsNullOrWhiteSpace(r.EventDateColumn) && date is null) errors.Add($"'{r.EventDateColumn}' is not a column of {r.LabelObjectPath}.");

        var steps = new List<StepDefinition>();
        foreach (var j in r.Joins)
        {
            var s = await sets.GetAsync(j.FeatureSetId, ct) ?? throw new NotFoundException("A chosen feature set no longer exists.");
            var p = await pipelines.GetAsync(s.PipelineId, ct);
            var conn = await connections.GetAsync(p.Target.ConnectionId, ct);
            var path = CatalogAppService.TargetPath(p, conn);
            IReadOnlyList<ColumnSuggestion> table;
            try { table = await pipelines.SuggestColumnsAsync(p.Target.ConnectionId, path, ct); }
            catch (AppException ex) { errors.Add($"The table of '{s.Name}' ({path}) could not be read; run '{p.Name}' first. {ex.Message}"); continue; }
            var foreign = table.Select(x => new ForeignColumn(x.Mapping.SourceName, x.Mapping.TargetType)).ToList();
            string? Col(string name) => foreign.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))?.Name;
            var missing = s.EntityKeys.Concat(s.Features).Concat(s.TimestampColumn is null ? [] : [s.TimestampColumn]).Where(c => Col(c) is null).ToList();
            if (missing.Count > 0) { errors.Add($"The table of '{s.Name}' has no column {string.Join(", ", missing)}; run '{p.Name}' again."); continue; }

            var labelKeys = j.LabelKeys is { Count: > 0 } lk ? lk : s.EntityKeys;
            if (labelKeys.Count != s.EntityKeys.Count) { errors.Add($"'{s.Name}' is keyed by {string.Join(", ", s.EntityKeys)}: give one label column for each."); continue; }
            var pairs = new List<KeyPair>();
            for (var i = 0; i < labelKeys.Count; i++)
            {
                if (Out(labelKeys[i]) is { } left) pairs.Add(new KeyPair(left, Col(s.EntityKeys[i])!));
                else errors.Add($"'{labelKeys[i]}' is not a column of {r.LabelObjectPath} (needed to join '{s.Name}' on {s.EntityKeys[i]}).");
            }
            var bring = s.Features.Select(f =>
            {
                var name = Col(f)!;
                var alias = used.Add(name) ? null : Unique($"{Slug(s.Name)}_{name}", used);
                return new ForeignColumn(name, foreign.First(x => x.Name == name).Type, alias);
            }).ToList();
            var step = new StepDefinition
            {
                Kind = StepKind.Lookup, Name = $"Add {s.Name}", JoinType = JoinType.Left, Keys = pairs, BringColumns = bring,
                Other = new OtherSource { ConnectionId = p.Target.ConnectionId, ConnectionName = conn?.Name ?? "", ConnectorKey = conn?.ConnectorKey ?? "", ObjectPath = path, Columns = foreign },
            };
            if (s.TimestampColumn is { } ts)
            {
                if (date is null) errors.Add($"'{s.Name}' is dated, so the label rows need a date column: the date each outcome is predicted from.");
                else { step.AsOfLeft = date; step.AsOfRight = Col(ts); }
            }
            else notes.Add($"'{s.Name}' holds current values only, so every row gets today's values, including rows from the past. Prefer a dated feature set for training.");
            steps.Add(step);
        }
        if (errors.Count > 0) throw new ValidationException(errors);

        var def = new PipelineDefinition
        {
            Name = r.Name.Trim(),
            Description = $"Training set generated from feature set(s) {string.Join(", ", steps.Select(s => s.Name[4..]))}"
                          + (date is null ? "." : $", joined as of {date}."),
            Source = new() { ConnectionId = r.LabelConnectionId, ObjectPath = r.LabelObjectPath },
            Columns = labelCols,
            Steps = steps,
            Target = new() { ConnectionId = r.TargetConnectionId, Schema = r.TargetSchema, Table = r.TargetTable.Trim(), WriteMode = WriteMode.Replace },
        };
        var saved = await pipelines.SaveAsync(def, ct);
        await audit.WriteAsync(user.UserName, "feature-set.training-set", saved.Pipeline.Name, def.Description, ct: ct);
        return new(saved, notes);
    }

    private async Task<FeatureSetView> ViewAsync(FeatureSet s, PipelineDefinition p, CancellationToken ct)
    {
        var problems = new List<string>();
        var flow = PipelineCompiler.Flow(p, "source", o => o.ObjectPath);
        if (!flow.Ok) problems.Add("The pipeline's design has errors.");
        else
        {
            var missing = s.EntityKeys.Concat(s.Features).Concat(s.TimestampColumn is null ? [] : [s.TimestampColumn])
                .Where(c => !flow.Final.Any(f => string.Equals(f.Name, c, StringComparison.OrdinalIgnoreCase))).ToList();
            if (missing.Count > 0) problems.Add($"The pipeline no longer outputs {string.Join(", ", missing)}.");
        }
        var conn = await connections.GetAsync(p.Target.ConnectionId, ct);
        var path = CatalogAppService.TargetPath(p, conn);
        var last = (await runs.QueryAsync(new RunQuery { PipelineId = p.Id, Statuses = [RunStatus.Succeeded], Take = 1 }, ct)).FirstOrDefault();
        if (last is null) problems.Add("Never loaded: run the pipeline before building training sets.");
        return new(s, $"{conn?.Name ?? "?"} · {path}", p.Target.ConnectionId, path, last?.EndedAt, last?.RowsWritten, problems, await CanEditAsync(p.Id, ct));
    }

    private async Task<bool> CanEditAsync(Guid? pipelineId, CancellationToken ct) =>
        (await guard.CurrentAsync(ct)) is { } u && RolePermissions.Has(u.Role, Permission.ManagePipelines) && (pipelineId is not { } id || await pipelines.CanEditAsync(id, ct));

    private static List<string> Clean(IEnumerable<string> xs) => xs.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string Slug(string s)
    {
        var chars = s.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        var slug = string.Join("_", new string(chars).Split('_', StringSplitOptions.RemoveEmptyEntries));
        return slug.Length == 0 ? "features" : slug;
    }

    private static string Unique(string name, HashSet<string> used)
    {
        var n = name;
        for (var i = 2; !used.Add(n); i++) n = $"{name}_{i}";
        return n;
    }
}
