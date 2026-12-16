using DataEngineering.Application.Modeling;
using System.Text.RegularExpressions;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Operations;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Pipelines;

public enum AutoSchedule { None, Nightly, Hourly }

public sealed record AutoLoadRequest(Guid SourceConnectionId, IReadOnlyList<string> Objects, Guid TargetConnectionId, string Schema, string TablePrefix,
    AutoSchedule Schedule, string NightlyTime = "02:00");

/// <summary>What the planner decided for one source object, with the evidence, before anything is saved.</summary>
public sealed record AutoLoadPlan(string Object, string PipelineName, string TargetTable, string? Key, string? Watermark, LoadMode LoadMode, WriteMode WriteMode,
    int Columns, IReadOnlyList<string> Rules, IReadOnlyList<string> Evidence, string? Problem, PipelineDefinition? Definition);

public sealed record AutoLoadResult(string Object, string Outcome, Guid? PipelineId, bool Ok);

/// <summary>One way to shape the warehouse for the chosen tables, with what it would create.</summary>
public sealed record ShapeOption(ModelStyle Style, string Title, bool Recommended, string Why, IReadOnlyList<string> Tables);

public sealed record ShapeAnalysis(Guid ModelId, string ModelName, IReadOnlyList<string> Roles, IReadOnlyList<string> Relationships, IReadOnlyList<ShapeOption> Options)
{
    public ShapeOption Recommended => Options.FirstOrDefault(o => o.Recommended) ?? Options[0];
}

/// <summary>
/// "Load these tables into the warehouse" in one action: for each object a pipeline with clean names and types,
/// a business key (name + sampled uniqueness), incremental loading when there is a modified-date column, Upsert or Replace,
/// not-null/unique rules on the key; then save, deploy (or request approval), schedule and set a freshness target.
/// Deterministic: no LLM involved.
/// </summary>
public sealed class AutoLoadService(PipelineAppService pipelines, IPipelineRepository repo, ConnectionAppService connections,
    DeploymentAppService deployments, ScheduleAppService schedules, ISettingsStore settings, AccessGuard guard, AuditWriter audit,
    Modeling.ModelAppService models, IProfileStore profiles, ScenarioAppService scenarios, Governance.AskService ask)
{
    /// <summary>"Copy tables as they are" is offered as this style.</summary>
    public const ModelStyle AsIs = ModelStyle.Normalized;

    /// <summary>
    /// Compares the shapes for this model and recommends one. Star by default (one join per dimension; what BI tools expect);
    /// one wide table for a single small fact with few dimensions; snowflake when a parent dimension is large or shared widely;
    /// copy as-is when there is no fact to model.
    /// </summary>
    public static List<ShapeOption> Advise(DataModel m, IReadOnlyDictionary<Guid, long> rows)
    {
        var rels = m.Relationships.Where(r => r.Status == RelationshipStatus.Accepted).ToList();
        var facts = m.Entities.Where(e => e.Role == EntityRole.Fact).ToList();
        var dims = m.Entities.Where(e => e.Role != EntityRole.Fact).ToList();
        var dimIds = dims.Select(d => d.Id).ToHashSet();
        var dimToDim = rels.Where(r => dimIds.Contains(r.FromEntityId) && dimIds.Contains(r.ToEntityId)).ToList();
        string Name(ModelEntity e, ModelStyle shape, IReadOnlyDictionary<Guid, List<ModelRelationship>> merges)
        {
            var friendly = string.Concat(e.FriendlyName.Split(' ', '-', '_', '.').Where(w => w.Length > 0).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
            var prefix = shape == ModelStyle.Denormalized && e.Role == EntityRole.Fact && merges.ContainsKey(e.Id) ? "Wide_"
                : shape == AsIs ? "Stg_" : e.Role switch { EntityRole.Fact => "Fact_", EntityRole.Bridge => "Bridge_", EntityRole.Reference => "Ref_", _ => "Dim_" };
            var merged = merges.GetValueOrDefault(e.Id)?.Select(r => m.Entities.First(x => x.Id == (r.ToEntityId == e.Id ? r.FromEntityId : r.ToEntityId)).FriendlyName).ToList() ?? [];
            return prefix + friendly + (merged.Count > 0 ? $" (+ {string.Join(", ", merged)})" : "");
        }
        List<string> Tables(ModelStyle shape)
        {
            var (absorbed, merges) = shape == AsIs ? ([], new()) : Modeling.ModelAppService.ShapePlan(m, shape);
            var list = m.Entities.Where(e => !absorbed.Contains(e.Id)).Select(e => Name(e, shape, merges)).ToList();
            if (shape != AsIs) list.AddRange(facts.Where(f => !absorbed.Contains(f.Id)).Select(f => "Agg_" + string.Concat(f.FriendlyName.Split(' ', '-', '_', '.').Where(w => w.Length > 0).Select(w => char.ToUpperInvariant(w[0]) + w[1..])) + "Monthly"));
            return list;
        }
        var factRows = facts.Sum(f => rows.GetValueOrDefault(f.Id));
        var dimCols = dims.Sum(d => d.Columns.Count(c => c.Include));
        var bigParent = dimToDim.Select(r => r.ToEntityId).Distinct().Any(id => rows.GetValueOrDefault(id) > 100_000 || dimToDim.Count(r => r.ToEntityId == id) >= 3);
        // Star is the warehouse default; snowflake only when flattening would repeat a large or widely shared parent.
        // One wide table stays an option (Excel, machine learning) but is not the default for a warehouse.
        ModelStyle pick = facts.Count == 0 ? AsIs : bigParent ? ModelStyle.Snowflake : ModelStyle.Star;
        var wideFits = facts.Count == 1 && dims.Count is > 0 and <= 3 && dimCols <= 30 && factRows <= 2_000_000;
        string why(ModelStyle st) => st switch
        {
            ModelStyle.Star => facts.Count == 0 ? "Needs at least one fact table (measures plus keys); none was found."
                : $"{facts.Count} fact table(s) with {dims.Count} dimension(s); each dimension is one table" + (dimToDim.Count > 0 ? $" ({dimToDim.Count} parent table(s) merged in)" : "") +
                  ", so every report needs one join per dimension. The usual choice for Power BI, Tableau and SQL reporting.",
            ModelStyle.Snowflake => dimToDim.Count == 0 ? "Same as star here: no dimension refers to another dimension."
                : $"Keeps {dimToDim.Count} dimension hierarchy link(s) as separate tables: less repeated data, more joins. Best when a parent dimension is large or shared by many dimensions" + (bigParent ? " (true here)." : "."),
            ModelStyle.Denormalized => facts.Count == 0 ? "Needs a fact table to widen; none was found."
                : $"One table per fact with every dimension column ({dimCols} extra columns): no joins, simplest for Excel and machine learning; repeats dimension values and reloads fully when a dimension changes" +
                  (wideFits ? $". A good extra for analysts here: one fact of {factRows:N0} profiled row(s) and {dims.Count} small dimension(s)." : "."),
            _ => facts.Count == 0 ? "No fact table found (no table combines measures with references), so the tables are copied as they are into staging; model later when there are facts."
                : "Each source table copied unchanged into a staging table (Stg_); no modelling.",
        };
        return [.. new[] { ModelStyle.Star, ModelStyle.Snowflake, ModelStyle.Denormalized, AsIs }.Select(st => new ShapeOption(st, st switch
        {
            ModelStyle.Star => "Star schema", ModelStyle.Snowflake => "Snowflake schema", ModelStyle.Denormalized => "One wide table", _ => "Copy tables as they are",
        }, st == pick, why(st), Tables(st)))];
    }

    /// <summary>Profiles the chosen tables, finds relationships (only Strong, unambiguous ones accepted automatically), suggests roles and compares shapes.</summary>
    public Task<ShapeAnalysis> AnalyzeShapeAsync(Guid sourceConnectionId, IReadOnlyList<string> objects, CancellationToken ct = default) =>
        AnalyzeShapeAsync(objects.Select(o => (sourceConnectionId, o)).ToList(), ct);

    /// <summary>Tables may come from several source connections (e.g. one connection per file).</summary>
    public async Task<ShapeAnalysis> AnalyzeShapeAsync(IReadOnlyList<(Guid Connection, string Path)> objects, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (objects.Count is 0 or > 30) throw new ValidationException("Choose 1 to 30 tables to model.");
        var refs = new List<Modeling.ObjectRef>();
        foreach (var g in objects.GroupBy(o => o.Connection))
        {
            var c = await connections.GetAsync(g.Key, ct);
            refs.AddRange(g.Select(o => new Modeling.ObjectRef(c.Id, c.Name, o.Path)));
        }
        var taken = (await models.ListAsync(ct)).Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var modelName = "Warehouse";
        for (var n = 2; taken.Contains(modelName); n++) modelName = $"Warehouse {n}";
        var model = await models.CreateAsync(modelName, $"Created by Quick load from {string.Join(", ", refs.Select(r => r.Path))}.", refs, 100_000, false, ct);
        // Only measured, unambiguous evidence is accepted without a person; a confidence score alone never is (RelationshipSafety).
        foreach (var r in model.Relationships.Where(r => r.Status == RelationshipStatus.Proposed && RelationshipSafety.MayAutoAccept(r, model.Relationships)).ToList())
            await models.DecideAsync(model.Id, r.Id, true, null, ct);
        model = await models.RecomputeStyleAsync(model.Id, ct);
        var rows = new Dictionary<Guid, long>();
        foreach (var e in model.Entities) rows[e.Id] = (await profiles.GetAsync(e.ProfileId, ct))?.RowsScanned ?? 0;
        var names = model.Entities.ToDictionary(e => e.Id, e => e.FriendlyName);
        return new(model.Id, model.Name,
            model.Entities.Select(e => $"{e.FriendlyName}: {e.Role} ({e.RoleReason})").ToList(),
            model.Relationships.Where(r => r.Status == RelationshipStatus.Accepted).Select(r => $"{names[r.FromEntityId]}.{r.FromColumn} → {names[r.ToEntityId]}.{r.ToColumn}").ToList(),
            Advise(model, rows));
    }

    /// <summary>
    /// Builds the chosen shape: generates the pipelines (with merges), adds key rules, deploys (or requests approval),
    /// sets freshness and puts them all into one scenario in dependency order on the chosen schedule.
    /// </summary>
    public async Task<(IReadOnlyList<AutoLoadResult> Results, Scenario? Scenario, IReadOnlyList<string> Notes)> CreateFromModelAsync(Guid modelId, ModelStyle shape,
        Guid targetConnectionId, string schema, AutoSchedule schedule, string nightlyTime, ResultDraft? result = null, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var model = await models.GetAsync(modelId, ct);
        if (result is not null && (result.ModelId != modelId || result.Shape != shape))
            throw new ValidationException("The described result was drafted for another model or shape; describe it again.");
        var results = new List<AutoLoadResult>();
        if (shape == AsIs)
        {
            foreach (var g in model.Entities.GroupBy(e => e.ConnectionId))
                results.AddRange(await CreateAsync(new AutoLoadRequest(g.Key, g.Select(e => e.ObjectPath).ToList(), targetConnectionId, schema, "Stg_", AutoSchedule.None, nightlyTime), ct));
        }
        else
        {
            var saved = await models.GeneratePipelinesAsync(modelId, targetConnectionId, schema, true, ct, shape);
            foreach (var s in saved)
            {
                var steps = new List<string> { $"saved v{s.Version}" };
                try
                {
                    var d = (await repo.GetAsync(s.Pipeline.Id, ct))!;
                    var keys = d.Columns.Where(c => c.Include && c.IsKey).Select(c => c.TargetName).ToList();
                    var version = s.Version;
                    var described = result is not null && d.Target.Table == result.FactTable;
                    if (described)
                    {
                        await ApplyResultAsync(d, result!, model.Name, ct);
                        steps.Add(result!.HasMapping ? $"result applied ({result.Steps.Count} step(s), {result.Mapping.Count} mapped label(s))" : $"result applied ({result.Steps.Count} step(s))");
                    }
                    if (keys.Count > 0 || schedule != AutoSchedule.None || described)
                    {
                        foreach (var k in keys) d.QualityRules.Add(new QualityRule { Name = $"{k} is required", Kind = QualityRuleKind.NotNull, Columns = [k], Severity = QualitySeverity.Reject });
                        if (keys.Count > 0) d.QualityRules.Add(new QualityRule { Name = $"{string.Join(" + ", keys)} is unique", Kind = QualityRuleKind.Unique, Columns = keys, Severity = QualitySeverity.Warn });
                        d.FreshnessHours = schedule switch { AutoSchedule.Nightly => 26, AutoSchedule.Hourly => 2, _ => null };
                        version = (await pipelines.SaveAsync(d, ct)).Version;
                        if (keys.Count > 0) steps.Add("key rules added");
                    }
                    var (dep, _) = await deployments.RequestDeployAsync(d.Id, version, "Quick load", ct);
                    steps.Add(dep is not null ? "deployed" : "deploy waiting for approval");
                    results.Add(new(d.Target.Table, string.Join(", ", steps), d.Id, true));
                }
                catch (AppException ex) { results.Add(new(s.Pipeline.Target.Table, string.Join(", ", steps) + $"; {ex.Message}", s.Pipeline.Id, false)); }
            }
        }
        Scenario? sc = null;
        var notes = new List<string>();
        if (shape != AsIs)
        {
            var built = new List<PipelineDefinition>();
            foreach (var r in results.Where(r => r.PipelineId is not null)) if (await repo.GetAsync(r.PipelineId!.Value, ct) is { } d && System.Text.RegularExpressions.Regex.IsMatch(d.Target.Table, "^(Fact_|Agg_|Wide_)")) built.Add(d);
            var drafts = await ask.DraftForPipelinesAsync(built, ct);
            notes.Add(drafts > 0 ? $"{drafts} draft question(s) added under Ask your data; approve them to let people ask in plain English."
                                 : "No draft questions: the destination cannot be read back by this installation (for example a CSV export folder).");
        }
        var ids = results.Where(r => r.PipelineId is not null).Select(r => r.PipelineId!.Value).ToList();
        if (ids.Count > 0)
        {
            var at = TimeOnly.TryParse(nightlyTime, out var t) ? t : new TimeOnly(2, 0);
            var cron = schedule switch { AutoSchedule.Nightly => $"{at.Minute} {at.Hour} * * *", AutoSchedule.Hourly => "5 * * * *", _ => "" };
            var zone = (await settings.GetAsync(ct)).Application.TimeZone;
            var (scenario, n) = await scenarios.BuildFromDependenciesAsync($"{model.Name}: load", ids, cron, zone, true, ct);
            sc = scenario; notes.AddRange(n);
        }
        await audit.WriteAsync(user.UserName, "pipeline.quick-model", model.Name, $"{shape}: {string.Join("; ", results.Select(r => $"{r.Object}: {r.Outcome}"))}", ct: ct);
        return (results, sc, notes);
    }

    /// <summary>
    /// Adds a reviewed <see cref="ResultDraft"/> to the generated result table: the mapping is uploaded as a CSV source and joined
    /// after the merges, then the drafted steps, then a warning rule for labels the mapping does not know yet (new next month).
    /// </summary>
    private async Task ApplyResultAsync(PipelineDefinition d, ResultDraft result, string modelName, CancellationToken ct)
    {
        if (result.HasMapping)
        {
            var file = $"{TableName(modelName, "")} {d.Target.Table} breakdown map.csv".Trim();
            var stored = await connections.UploadAsync("csv", new MemoryStream(System.Text.Encoding.UTF8.GetBytes(ResultAssistant.MappingCsv(result.Mapping))), file, ct);
            var input = new ConnectionInput { Name = $"{modelName}: {d.Target.Table} breakdown map", ConnectorKey = "csv", Role = ConnectionRole.Source,
                Description = "Reviewed meaning of each breakdown label, written by Quick load. Edit the file and upload it again to change the mapping." };
            input.Settings["file"] = stored.Token; input.Settings["originalName"] = file;
            var map = await connections.SaveAsync(input, ct);
            d.Steps.AddRange(ResultAssistant.MapSteps(result.CodeColumn!, result.LabelColumn!, d, map.Id, file, map.Name));
            d.QualityRules.Add(new QualityRule { Name = "Breakdown label is in the mapping", Kind = QualityRuleKind.NotNull, Columns = [ResultAssistant.RowType], Severity = QualitySeverity.Warn });
        }
        d.Steps.AddRange(result.Steps.Select(st => { var c = System.Text.Json.JsonSerializer.Deserialize<StepDefinition>(System.Text.Json.JsonSerializer.Serialize(st))!; c.Id = Guid.NewGuid(); return c; }));
        var flow = PipelineAppService.AnalyzeFlow(d);
        if (!flow.Ok) throw new ValidationException("The described result no longer fits this table: " + string.Join(" ", flow.Errors.Take(3)));
    }

    public const int MaxObjects = 100;
    private static readonly Regex Modified = new("(modif|updat|chang|lastedit|last_edit|timestamp|rowversion|etl_?date|load_?date)", RegexOptions.IgnoreCase);

    public static string TableName(string objectPath, string prefix)
    {
        var obj = objectPath.Replace('\\', '/').Split('/').Last();
        var ext = Path.GetExtension(obj).ToLowerInvariant();
        var name = ext is ".csv" or ".xlsx" or ".xlsm" or ".json" or ".jsonl" or ".parquet" or ".txt" ? Path.GetFileNameWithoutExtension(obj) : obj.Split('.').Last();
        var clean = Regex.Replace(name.Trim(), "[^A-Za-z0-9_]+", "_").Trim('_');
        if (clean.Length == 0) clean = "table";
        if (char.IsDigit(clean[0])) clean = "t_" + clean;
        return (prefix.Trim() + clean).Length > 120 ? (prefix.Trim() + clean)[..120] : prefix.Trim() + clean;
    }

    /// <summary>Key: a well-named column that is unique and never empty in the sample; otherwise none.</summary>
    public static string? DetectKey(string table, IReadOnlyList<ColumnMapping> cols, IReadOnlyList<object?[]> sample, IReadOnlyList<string> sampleNames, List<string> evidence)
    {
        var singular = Regex.Replace(table.ToLowerInvariant(), "^(stg_|dim_|fact_)", "").TrimEnd('s');
        int Score(string n)
        {
            var l = n.ToLowerInvariant().Replace(" ", "");
            if (l == "id") return 100;
            if (l == $"{singular}id" || l == $"{singular}_id") return 95;
            if (l.EndsWith("_id") || l.EndsWith("id") && n.Length > 2 && char.IsUpper(n[^2])) return l.StartsWith(singular[..Math.Min(3, singular.Length)]) ? 80 : 40;
            if (l is "code" or "key" || l == $"{singular}code" || l == $"{singular}_code" || l.EndsWith("_key")) return 60;
            return 0;
        }
        foreach (var c in cols.Where(c => c.Include).OrderByDescending(c => Score(c.SourceName)).Where(c => Score(c.SourceName) > 0))
        {
            var ix = sampleNames.ToList().FindIndex(n => string.Equals(n, c.SourceName, StringComparison.OrdinalIgnoreCase));
            if (ix < 0) continue;
            var values = sample.Select(r => r[ix]).ToList();
            if (values.Count == 0) { evidence.Add($"{c.SourceName} looks like the key by name (no sample to confirm)."); return c.TargetName; }
            if (values.Any(v => v is null || v is string s && s.Length == 0)) continue;
            if (values.Select(v => v!.ToString()).Distinct().Count() != values.Count) continue;
            evidence.Add($"{c.SourceName} is the key: key-like name, unique and never empty in {values.Count:N0} sampled rows.");
            return c.TargetName;
        }
        evidence.Add("No single unique key column found; loads replace the table.");
        return null;
    }

    public async Task<IReadOnlyList<AutoLoadPlan>> PlanAsync(AutoLoadRequest r, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (r.Objects.Count is 0 or > MaxObjects) throw new ValidationException($"Choose 1 to {MaxObjects} tables or files.");
        var target = await connections.GetAsync(r.TargetConnectionId, ct);
        var upsert = target.Capabilities.HasFlag(ConnectorCapabilities.Upsert);
        var existing = (await repo.ListAsync(ct)).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var plans = new List<AutoLoadPlan>();
        foreach (var obj in r.Objects.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var table = TableName(obj, r.TablePrefix);
            var name = $"Load {table}";
            var evidence = new List<string>();
            try
            {
                if (existing.Contains(name)) { plans.Add(new(obj, name, table, null, null, LoadMode.Full, WriteMode.Replace, 0, [], [], "A pipeline with this name already exists.", null)); continue; }
                var cols = (await pipelines.SuggestColumnsAsync(r.SourceConnectionId, obj, ct)).Select(s => s.Mapping).ToList();
                var declared = await pipelines.DeclaredPrimaryKeyAsync(r.SourceConnectionId, obj, ct);
                var keys = new List<string>();
                if (declared.Count > 0)
                {
                    foreach (var member in declared)
                    {
                        var mapping = cols.SingleOrDefault(c => c.Include && c.SourceName == member)
                            ?? throw new ValidationException("A declared key column is missing from the source projection.");
                        keys.Add(mapping.TargetName);
                    }
                    evidence.Add("Declared primary key in catalog order: " + string.Join(", ", keys));
                }
                else
                {
                    var sample = await pipelines.PreviewAsync(r.SourceConnectionId, obj, ct);
                    var candidate = DetectKey(table, cols, sample.Rows, sample.Columns.Select(c => c.Name).ToList(), evidence);
                    if (upsert && candidate is not null && sample.Rows.Count == 0)
                        throw new ValidationException("No rows were available to verify the proposed key. Review the key before loading.");
                    if (candidate is not null && sample.Rows.Count > 0) keys.Add(candidate);
                }
                var key = keys.Count > 0 ? string.Join(" + ", keys) : null;
                foreach (var c in cols.Where(c => keys.Contains(c.TargetName)))
                {
                    c.IsKey = true;
                    c.Trim = false;
                    if (!upsert) continue;
                    c.Nullable = false;
                    c.OnError = OnConversionError.FailRun;
                }
                var wm = key is null || !upsert ? null
                    : cols.FirstOrDefault(c => c.Include && c.TargetType.Type is CanonicalType.DateTime or CanonicalType.DateTimeOffset or CanonicalType.Date && Modified.IsMatch(c.SourceName))?.TargetName;
                var load = wm is null ? LoadMode.Full : LoadMode.Incremental;
                var write = key is not null && upsert ? WriteMode.Upsert : WriteMode.Replace;
                if (wm is not null) evidence.Add($"{wm} looks like a last-modified date: each run reads only rows changed since the last load and upserts them on {key}.");
                else evidence.Add(write == WriteMode.Upsert ? $"Full read each run, upserted on {key} (no last-modified column found)." : "Full read each run; the table is replaced.");
                var rules = new List<QualityRule>();
                if (key is not null)
                {
                    foreach (var member in keys)
                        rules.Add(new QualityRule { Name = $"{member} is required", Kind = QualityRuleKind.NotNull, Columns = [member], Severity = upsert ? QualitySeverity.Fail : QualitySeverity.Warn });
                    rules.Add(new QualityRule { Name = $"{key} is unique", Kind = QualityRuleKind.Unique, Columns = keys, Severity = upsert ? QualitySeverity.Fail : QualitySeverity.Warn });
                }
                var d = new PipelineDefinition
                {
                    Name = name, Description = $"Created by Quick load from {obj}.",
                    Source = new() { ConnectionId = r.SourceConnectionId, ObjectPath = obj }, Columns = cols,
                    Target = new() { ConnectionId = r.TargetConnectionId, Schema = string.IsNullOrWhiteSpace(r.Schema) ? "dbo" : r.Schema.Trim(), Table = table, WriteMode = write, CreateIfMissing = true, KeyColumns = keys.Count > 1 && upsert ? keys : [] },
                    LoadMode = load, WatermarkColumn = wm, QualityRules = rules,
                    FreshnessHours = r.Schedule switch { AutoSchedule.Nightly => 26, AutoSchedule.Hourly => 2, _ => null },
                };
                plans.Add(new(obj, name, table, key, wm, load, write, cols.Count(c => c.Include), rules.Select(x => x.Name).ToList(), evidence, null, d));
            }
            catch (AppException ex) { plans.Add(new(obj, name, table, null, null, LoadMode.Full, WriteMode.Replace, 0, [], evidence, ex.Message, null)); }
        }
        return plans;
    }

    /// <summary>Saves, deploys (or requests approval), schedules (staggered) and sets freshness, per planned object.</summary>
    public async Task<IReadOnlyList<AutoLoadResult>> CreateAsync(AutoLoadRequest r, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var plans = await PlanAsync(r, ct);
        var results = new List<AutoLoadResult>();
        var zone = (await settings.GetAsync(ct)).Application.TimeZone;
        var at = TimeOnly.TryParse(r.NightlyTime, out var t) ? t : new TimeOnly(2, 0);
        var i = 0;
        foreach (var plan in plans)
        {
            if (plan.Definition is null) { results.Add(new(plan.Object, "Skipped: " + plan.Problem, null, false)); continue; }
            var steps = new List<string>();
            try
            {
                var saved = await pipelines.SaveAsync(plan.Definition, ct);
                steps.Add($"saved v{saved.Version}");
                var deployedOrPending = false;
                try
                {
                    var (dep, pending) = await deployments.RequestDeployAsync(saved.Pipeline.Id, saved.Version, "Quick load", ct);
                    steps.Add(dep is not null ? "deployed" : "deploy waiting for approval");
                    deployedOrPending = true;
                }
                catch (AppException ex) { steps.Add($"not deployed ({ex.Message})"); }
                if (r.Schedule != AutoSchedule.None && deployedOrPending)
                {
                    // Staggered by 3 minutes so the tables do not all start at once.
                    var m = at.Hour * 60 + at.Minute + 3 * (i % 20);
                    var cron = r.Schedule == AutoSchedule.Hourly ? $"{(3 * i) % 60} * * * *" : $"{m % 60} {(m / 60) % 24} * * *";
                    await schedules.SaveAsync(new ScheduleInput(null, saved.Pipeline.Id, cron, zone, true, "Quick load"), ct);
                    steps.Add(r.Schedule == AutoSchedule.Hourly ? $"scheduled hourly at :{(3 * i) % 60:00}" : $"scheduled daily at {(m / 60) % 24:00}:{m % 60:00}");
                    i++;
                }
                results.Add(new(plan.Object, string.Join(", ", steps), saved.Pipeline.Id, true));
            }
            catch (AppException ex) { results.Add(new(plan.Object, $"Failed: {ex.Message}", null, false)); }
        }
        await audit.WriteAsync(user.UserName, "pipeline.quick-load", $"{results.Count(x => x.Ok)} of {results.Count} object(s)", string.Join("; ", results.Select(x => $"{x.Object}: {x.Outcome}")), ct: ct);
        return results;
    }
}
