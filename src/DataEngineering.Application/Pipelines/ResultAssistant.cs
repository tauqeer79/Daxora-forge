using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataEngineering.Domain;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.Pipelines;

/// <summary>
/// One reviewed answer for a label column: what a packed label such as "Price index (100=2019) | Villas (weight 0.2601)"
/// means, as columns. Key is the value of the generated Map_Key column (code + "|" + label) the lookup joins on.
/// </summary>
public sealed record BreakdownMapRow(string Key, string Code, string Label, string Measure, string? Category1, string? Category2, string? Category3,
    string? Weight, string RowType, double Confidence);

/// <summary>
/// Quick load's "Describe the result" draft for one fact table: ordinary steps, plus a mapping for the label column whose
/// values need judgement. Nothing is saved; <see cref="AutoLoadService.CreateFromModelAsync"/> applies it as reviewed.
/// </summary>
public sealed record ResultDraft(Guid ModelId, ModelStyle Shape, string FactTable, string? CodeColumn, string? LabelColumn,
    IReadOnlyList<StepDefinition> Steps, IReadOnlyList<BreakdownMapRow> Mapping, string Explanation, IReadOnlyList<string> Problems,
    IReadOnlyList<FlowColumn> Input, bool SamplesShared)
{
    public bool HasMapping => Mapping.Count > 0 && CodeColumn is not null && LabelColumn is not null;
}

/// <summary>
/// Describe the result in plain words (optionally with a few rows of the wanted output) and the model drafts it at design time:
/// steps for the regular fixes (types, periods, flags) and a reviewed mapping for packed labels. The model sees column names,
/// types and, when allowed, sample values and the distinct labels; never whole data. Steps go through the same checks as
/// <see cref="StepAssistant"/>; the mapping is checked row by row. The nightly load runs the saved steps and a lookup, no LLM.
/// </summary>
public sealed class ResultAssistant(Modeling.ModelAppService models, PipelineAppService pipelines, ISettingsStore settings, ISecretProtector secrets,
    ILlmChat chat, AccessGuard guard, AuditWriter audit)
{
    public const int MaxInstruction = 3000, MaxLabels = 600, MapBatch = 60, MaxExampleRows = 20, PreviewRows = 5000;
    public const string MapKey = "Map_Key", Measure = "Measure", Category1 = "Category_1", Category2 = "Category_2", Category3 = "Category_3",
        WeightText = "Weight_Text", Weight = "Weight", RowType = "Row_Type";
    public static readonly string[] RowTypes = ["Total", "Subtotal", "Detail"];
    public static readonly string[] MapColumns = [MapKey, Measure, Category1, Category2, Category3, WeightText, RowType];

    /// <summary>Stands in for the mapping file while drafting; the build replaces it with the uploaded mapping's connection.</summary>
    public static readonly Guid MapPlaceholder = new("00000000-0000-0000-0000-0000000b4ea0");
    public const string MapObject = "breakdown-map.csv";

    public const string StepsPrompt = """
        You plan how one table becomes the result a user describes. Answer with ONE JSON object only, no prose, no code fences:
        { "codeColumn": "column that identifies the indicator/item, or null", "labelColumn": "text column whose values pack several facts
          (levels joined by ' | ', a measure name, '(weight x)', notes), or null", "nameColumn": "column with the indicator's readable name, or null",
          "steps": [ <step>, ... ], "explanation": "1-3 plain sentences" }
        When labelColumn is set, these columns are ADDED before your steps run, from a reviewed mapping of each label (all text):
        Measure, Category_1, Category_2, Category_3, Weight (Decimal), Row_Type (Total|Subtotal|Detail). Do not rebuild them; use them.
        Your steps handle everything regular: renames, filters, type conversions, periods (year, quarter, academic year, period start date),
        flags pulled out of text with REGEX_MATCH / REGEX_EXTRACT, trimming. Use only listed columns or ones an earlier step created.
        Step shapes and the expression language are the same as for single steps:
        """;

    public const string MapPrompt = """
        You read packed labels of a statistics table and say what each one means. Answer with ONE JSON object only, no prose, no code fences:
        { "rows": [ {"i": <number from the list>, "Measure": "Value unless the label names one, e.g. Price index, Quarterly change, Number",
          "Category1": "top level or Total", "Category2": "or null", "Category3": "or null", "Weight": "number from '(weight x)' or null",
          "RowType": "Total|Subtotal|Detail", "Confidence": 0.0-1.0 } ] }
        Rules: an empty label or TOTAL means the indicator's Total (Category1 = Total, RowType = Total). Drop prefixes that only repeat the
        indicator ("Total | Import" -> Import). Remove notes such as "Partial quarter: 2 of 3 months available" from categories. A row that adds
        up other rows of the same indicator is Subtotal (or Total at the top). Keep the label's own words; do not translate or invent.
        Answer every i you were given, once. Lower Confidence when unsure.
        """;

    /// <summary>The fact table the shape builds, as it will be generated (unsaved), with its columns as they arrive after the merges.</summary>
    public async Task<PipelineDefinition> FactDesignAsync(Guid modelId, ModelStyle shape, CancellationToken ct = default)
    {
        if (shape == AutoLoadService.AsIs) throw new ValidationException("Choose a shape that models the tables (star, snowflake or one wide table) to describe the result.");
        var designs = await models.ComposePipelinesAsync(modelId, Guid.Empty, "dbo", false, shape, ct);
        var facts = designs.Where(g => !g.Aggregate && g.Entity.Role == EntityRole.Fact).ToList();
        if (facts.Count == 0) throw new ValidationException("This model has no fact table, so there is no single result table to describe. Mark the table with the values as a fact in the model first.");
        // The widest fact (most merges) is the result table.
        return facts.OrderByDescending(f => f.Design.Steps.Count).First().Design;
    }

    public async Task<ResultDraft> DraftAsync(Guid modelId, ModelStyle shape, string instruction, IReadOnlyList<IReadOnlyList<string>>? example,
        bool includeSamples, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        instruction = Text.Clean(instruction);
        if (instruction.Length == 0 && (example is null || example.Count == 0)) throw new ValidationException("Describe the result in your own words, or add a few rows of the result you want.");
        if (instruction.Length > MaxInstruction) throw new ValidationException($"Keep the description under {MaxInstruction:N0} characters.");
        var design = await FactDesignAsync(modelId, shape, ct);
        var flow = PipelineAppService.AnalyzeFlow(design);
        if (!flow.Ok) throw new ValidationException("The generated table has errors; open the model and fix it first.");
        var input = flow.Final;

        OutputPreview? preview = null;
        if (includeSamples)
        {
            try { preview = await pipelines.PreviewOutputAsync(design, PreviewRows, ct); }
            catch (AppException) { /* samples are optional */ }
        }
        var samples = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (preview is not null)
            for (var i = 0; i < preview.Columns.Count; i++)
                samples[preview.Columns[i].Name] = preview.Rows.Select(r => Show(r[i])).Where(v => v.Length > 0).Distinct().Take(4).Select(v => v.Length > 60 ? v[..60] : v).ToList();

        var cols = string.Join("\n", input.Select(c => $"- {c.Name}: {c.Type.Type}" + (samples.TryGetValue(c.Name, out var sv) && sv.Count > 0 ? $"  e.g. {string.Join(" | ", sv)}" : "")));
        var exampleText = ExampleText(example);
        var prompt = $"""
            Request: {(instruction.Length > 0 ? instruction : "Make the table look like the example below.")}
            {exampleText}
            Columns of the table (name: type):
            {cols}
            Use at most {StepAssistant.MaxResultSteps} steps.
            """;
        var s = await settings.GetAsync(ct);
        var endpoint = GenAi.LlmEndpoints.For(s, null, secrets);
        string raw;
        try { using (GenAi.LlmPurpose.Begin("result draft")) raw = await chat.CompleteAsync(endpoint, StepsPrompt + StepAssistant.SystemPrompt, prompt, ct); }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested) { throw new ValidationException($"The LLM did not answer: {ex.Message}"); }

        var plan = ParsePlan(raw, input);
        var problems = new List<string>(plan.Problems);
        var mapping = new List<BreakdownMapRow>();
        if (plan.LabelColumn is not null && plan.CodeColumn is not null)
        {
            if (preview is null) problems.Add($"The labels in {plan.LabelColumn} need sample values to be mapped; allow sample values and draft again.");
            else
            {
                // Keys come from the engine itself (the same Map_Key step the build adds), so they match at run time exactly.
                var keyed = Copy(design);
                keyed.Steps.Add(KeyStep(plan.CodeColumn, plan.LabelColumn));
                var kp = await pipelines.PreviewOutputAsync(keyed, PreviewRows, ct);
                int Ix(string n) => kp.Columns.ToList().FindIndex(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase));
                int ik = Ix(MapKey), ic = Ix(plan.CodeColumn), il = Ix(plan.LabelColumn), iname = plan.NameColumn is null ? -1 : Ix(plan.NameColumn);
                var labels = kp.Rows.GroupBy(r => Show(r[ik])).Select(g => (Key: g.Key, Code: Show(g.First()[ic]), Label: Show(g.First()[il]), Name: iname >= 0 ? Show(g.First()[iname]) : ""))
                    .Take(MaxLabels).ToList();
                if (kp.Rows.Select(r => Show(r[ik])).Distinct().Count() > MaxLabels) problems.Add($"Only the first {MaxLabels} labels were mapped; the rest will be flagged when they load.");
                for (var b = 0; b < labels.Count; b += MapBatch)
                {
                    var batch = labels.Skip(b).Take(MapBatch).ToList();
                    var list = string.Join("\n", batch.Select((l, j) => $"{j + 1}. code {l.Code}{(l.Name.Length > 0 ? $" ({l.Name})" : "")}: {(l.Label.Length > 0 ? l.Label : "(empty)")}"));
                    string mraw;
                    try { using (GenAi.LlmPurpose.Begin("result mapping")) mraw = await chat.CompleteAsync(endpoint, MapPrompt, $"{exampleText}\nLabels:\n{list}", ct); }
                    catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested) { throw new ValidationException($"The LLM did not answer: {ex.Message}"); }
                    mapping.AddRange(ParseMapping(mraw, batch.Select(l => (l.Key, l.Code, l.Label)).ToList(), problems));
                }
            }
        }

        // Steps are checked where they will run: after the merges and the mapping lookup.
        var work = Copy(design);
        if (plan.LabelColumn is not null && plan.CodeColumn is not null) work.Steps.AddRange(MapSteps(plan.CodeColumn, plan.LabelColumn, work, MapPlaceholder, MapObject, "Breakdown map"));
        var position = work.Steps.Count;
        var stepJson = JsonSerializer.Serialize(new { steps = plan.Steps, explanation = plan.Explanation });
        var (steps, explanation, stepProblems) = StepAssistant.Validate(work, position, false, null, stepJson, StepAssistant.MaxResultSteps);
        problems.AddRange(stepProblems);

        await audit.WriteAsync(user.UserName, "pipeline.ai-result", design.Target.Table,
            $"\"{(instruction.Length > 120 ? instruction[..120] + "…" : instruction)}\" → {steps.Count} step(s), {mapping.Count} mapped label(s), {problems.Count} problem(s); samples {(preview is null ? "not shared" : "shared")}" +
            (example is { Count: > 0 } ? "; example given" : ""), ct: ct);
        if (steps.Count == 0 && mapping.Count == 0)
            throw new ValidationException((explanation.Length > 0 ? explanation + " " : "") + (problems.Count > 0 ? "The suggestion did not pass the checks: " + string.Join(" ", problems.Take(3)) : "Try describing it differently."));
        return new(modelId, shape, design.Target.Table, plan.CodeColumn, plan.LabelColumn, steps, mapping, explanation, problems, input, preview is not null);
    }

    public sealed record Plan(string? CodeColumn, string? LabelColumn, string? NameColumn, List<JsonElement> Steps, string Explanation, List<string> Problems);

    /// <summary>Reads the planning answer: which columns key the mapping (checked against the real columns) and the raw steps. Pure.</summary>
    public static Plan ParsePlan(string raw, IReadOnlyList<FlowColumn> input)
    {
        var problems = new List<string>();
        if (Root(raw) is not { } root) return new(null, null, null, [], "", ["The answer was not JSON."]);
        string? Col(string prop, bool text)
        {
            if (!root.TryGetProperty(prop, out var v) || v.ValueKind != JsonValueKind.String) return null;
            var c = input.FirstOrDefault(x => string.Equals(x.Name, v.GetString()?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (c is null) { problems.Add($"'{v.GetString()}' is not a column of the table."); return null; }
            if (text && c.Type.Type != CanonicalType.String) { problems.Add($"{c.Name} is not text, so it is not mapped."); return null; }
            return c.Name;
        }
        var code = Col("codeColumn", false); var label = Col("labelColumn", true); var name = Col("nameColumn", false);
        if ((code is null) != (label is null)) { if (label is not null) problems.Add("The labels need a code column to be mapped per indicator."); code = label = null; }
        var steps = root.TryGetProperty("steps", out var arr) && arr.ValueKind == JsonValueKind.Array ? arr.EnumerateArray().Select(e => e.Clone()).ToList() : [];
        var explanation = root.TryGetProperty("explanation", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()!.Trim() : "";
        return new(code, label, name, steps, explanation.Length > 600 ? explanation[..600] : explanation, problems);
    }

    /// <summary>
    /// Reads one mapping answer for the labels it was given (numbered from 1). Every label gets a row: one the model skipped or
    /// answered badly keeps its words as Category 1 with confidence 0, so the review shows it. Pure, so it is unit-tested.
    /// </summary>
    public static List<BreakdownMapRow> ParseMapping(string raw, IReadOnlyList<(string Key, string Code, string Label)> labels, List<string> problems)
    {
        var answers = new Dictionary<int, JsonElement>();
        if (Root(raw) is { } root && root.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in rows.EnumerateArray())
                if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty("i", out var i) && i.TryGetInt32(out var n) && n >= 1 && n <= labels.Count) answers.TryAdd(n, r);
        }
        else problems.Add("A mapping answer was not readable; those labels are left for review.");
        var result = new List<BreakdownMapRow>();
        for (var n = 1; n <= labels.Count; n++)
        {
            var (key, code, label) = labels[n - 1];
            if (!answers.TryGetValue(n, out var a)) { result.Add(new(key, code, label, "Value", Fallback(label), null, null, null, "Detail", 0)); continue; }
            string? S(string p) => a.TryGetProperty(p, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number
                ? Clip(v.ValueKind == JsonValueKind.Number ? v.GetRawText() : v.GetString()) : null;
            var conf = a.TryGetProperty("Confidence", out var c) && c.TryGetDouble(out var d) ? Math.Clamp(d, 0, 1) : 0.5;
            var rowType = RowTypes.FirstOrDefault(t => string.Equals(t, S("RowType"), StringComparison.OrdinalIgnoreCase));
            if (rowType is null) { rowType = "Detail"; conf = Math.Min(conf, 0.3); }
            var weight = S("Weight");
            if (weight is not null && !decimal.TryParse(weight, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) { weight = null; conf = Math.Min(conf, 0.3); }
            var c1 = S("Category1");
            if (c1 is null) { c1 = Fallback(label); conf = Math.Min(conf, 0.3); }
            result.Add(new(key, code, label, S("Measure") ?? "Value", c1, S("Category2"), S("Category3"), weight, rowType, conf));
        }
        return result;
    }

    /// <summary>Map_Key = code + "|" + label, computed by the engine so the mapping file and the run agree.</summary>
    public static StepDefinition KeyStep(string codeColumn, string labelColumn) => new()
    {
        Kind = StepKind.Derive, Name = "Breakdown map key", OutputColumn = MapKey, OutputType = ColumnType.Text(1000),
        Expression = $"CONCAT(TO_TEXT([{codeColumn}]), '|', COALESCE(TO_TEXT([{labelColumn}]), ''))",
    };

    /// <summary>The steps that bring the reviewed mapping in: the key, the lookup (all mapping columns as text) and Weight as a number.</summary>
    public static List<StepDefinition> MapSteps(string codeColumn, string labelColumn, PipelineDefinition design, Guid connectionId, string objectPath, string connectionName)
    {
        var text = ColumnType.Text(400);
        var other = new OtherSource
        {
            ConnectionId = connectionId, ConnectionName = connectionName, ConnectorKey = "csv", ObjectPath = objectPath,
            Columns = MapColumns.Select(c => new ForeignColumn(c, c == MapKey ? ColumnType.Text(1000) : text)).ToList(),
        };
        return
        [
            KeyStep(codeColumn, labelColumn),
            new()
            {
                Kind = StepKind.Lookup, Name = "Add breakdown map", JoinType = JoinType.Left, Other = other,
                Keys = [new KeyPair(MapKey, MapKey)], BringColumns = MapColumns.Skip(1).Select(c => new ForeignColumn(c, text)).ToList(),
            },
            new()
            {
                Kind = StepKind.Derive, Name = "Weight as a number", OutputColumn = Weight, OutputType = new(CanonicalType.Decimal, null, 18, 6),
                Expression = $"TO_DECIMAL(NULLIF(TRIM([{WeightText}]), ''))",
            },
        ];
    }

    /// <summary>The reviewed mapping as the CSV file the lookup reads.</summary>
    public static string MappingCsv(IEnumerable<BreakdownMapRow> rows)
    {
        static string Q(string? v) => v is null ? "" : v.IndexOfAny([',', '"', '\n', '\r']) >= 0 || v != v.Trim() ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        var sb = new StringBuilder(string.Join(",", MapColumns)).Append('\n');
        foreach (var r in rows)
            sb.Append(string.Join(",", new[] { r.Key, r.Measure, r.Category1, r.Category2, r.Category3, r.Weight, r.RowType }.Select(Q))).Append('\n');
        return sb.ToString();
    }

    private static string ExampleText(IReadOnlyList<IReadOnlyList<string>>? example)
    {
        if (example is not { Count: > 0 }) return "";
        var rows = example.Take(MaxExampleRows + 1).Select(r => string.Join(" | ", r.Take(40).Select(v => v.Length > 60 ? v[..60] : v)));
        return "Example of the wanted result (first line = column names):\n" + string.Join("\n", rows);
    }

    private static JsonElement? Root(string raw)
    {
        var text = Regex.Replace(raw, "<think>.*?</think>", "", RegexOptions.Singleline);
        var start = text.IndexOf('{'); var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try { return JsonDocument.Parse(text[start..(end + 1)]).RootElement.Clone(); }
        catch (JsonException) { return null; }
    }

    private static string Fallback(string label) => string.IsNullOrWhiteSpace(label) || label.Trim().Equals("total", StringComparison.OrdinalIgnoreCase) ? "Total" : Clip(label)!;
    private static string? Clip(string? v) { v = v?.Trim(); return string.IsNullOrEmpty(v) || v == "null" ? null : v.Length > 200 ? v[..200] : v; }
    private static string Show(object? v) => v switch
    {
        null => "",
        DateTime d => d.ToString(d.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };
    private static PipelineDefinition Copy(PipelineDefinition d) => JsonSerializer.Deserialize<PipelineDefinition>(JsonSerializer.Serialize(d))!;
}
