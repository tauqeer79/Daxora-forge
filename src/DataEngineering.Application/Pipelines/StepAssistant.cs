using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DataEngineering.Application.Governance;
using DataEngineering.Domain;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.Pipelines;

public sealed record StepDraft(IReadOnlyList<StepDefinition> Steps, string Explanation, IReadOnlyList<string> Problems, IReadOnlyList<FlowColumn> Input, bool SamplesShared);

/// <summary>
/// No-code steps: describe a step in plain words and the model fills in its settings (one step, or a few for "add a new step").
/// The model sees the columns arriving at that point (names, types and, if allowed, three masked sample values each), never
/// whole data. Its answer is only a draft: every step is deserialised into the ordinary step definition, stripped of anything
/// that could carry code, a model or another source, and kept only if the pipeline's own flow check accepts it at that
/// position. Nothing is applied until the user clicks Apply, and the designer's preview then shows the real result.
/// </summary>
public sealed class StepAssistant(PipelineAppService pipelines, ISettingsStore settings, ISecretProtector secrets, ILlmChat chat, AccessGuard guard, AuditWriter audit, SensitiveDataService sensitive)
{
    public const int MaxInstruction = 1000, MaxSteps = 5;
    /// <summary>A whole result (Quick load's "Describe the result") may need more steps than one designer request.</summary>
    public const int MaxResultSteps = 15;

    /// <summary>Steps AI can fill. SQL and Python would be model-written code; Lookup/Union need another source; Score needs a registered model.</summary>
    public static readonly StepKind[] Supported =
    [
        StepKind.Filter, StepKind.Derive, StepKind.Rule, StepKind.Select, StepKind.Rename, StepKind.Convert, StepKind.Clean, StepKind.NullHandling,
        StepKind.Split, StepKind.Merge, StepKind.Deduplicate, StepKind.Sort, StepKind.Aggregate, StepKind.Window, StepKind.Unpivot, StepKind.Pivot,
        StepKind.AiEnrich, StepKind.Limit,
    ];

    public static bool CanDraft(StepKind k) => Supported.Contains(k);

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() }, NumberHandling = JsonNumberHandling.AllowReadingFromString };
    private static readonly JsonSerializerOptions Compact = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault, Converters = { new JsonStringEnumConverter() } };

    public const string SystemPrompt = """
        You configure steps of an ETL pipeline for a no-code tool. Answer with ONE JSON object only, no prose, no code fences:
        { "steps": [ <step>, ... ], "explanation": "1-3 plain sentences: what the step does" }
        Never write SQL, Python or any program. Use only the columns listed (exact names, case-sensitive). Steps run in order; a later step may use columns an earlier one created.
        Expression language (Filter, Derive, Rule): [Column] references, + - * / = <> < > <= >= AND OR NOT, 'text' literals, IN (...), IS NULL, IS NOT NULL, LIKE,
        CASE WHEN … THEN … ELSE … END, functions UPPER LOWER TRIM LTRIM RTRIM LEN LEFT RIGHT SUBSTRING REPLACE CONTAINS STARTSWITH ENDSWITH INDEXOF CONCAT COALESCE NULLIF IIF
        ABS ROUND FLOOR CEILING POWER SQRT YEAR MONTH DAY QUARTER WEEKDAY HOUR DATE DATE_TRUNC('day'|'week'|'week_sunday'|'month'|'quarter'|'year', d) DATEADD('day'|'week'|'month'|'quarter'|'year', n, d)
        DATEDIFF('day'|'month'|'year', start, end) TODAY() NOW() TO_TEXT TO_INT TO_DECIMAL TO_DOUBLE TO_BOOL TO_DATE(text [, 'dd/MM/yyyy'])
        REGEX_MATCH(text, 'pattern') REGEX_EXTRACT(text, 'pattern' [, group]) (.NET regex; use them to pull a number or a word out of a label).
        Types ("Type"): String (with "Length"), Int32, Int64, Decimal (with "Precision", "Scale"), Double, Date, DateTime, Boolean.
        Step shapes (property names exactly as shown; omit what a kind does not use):
        Filter:       {"Kind":"Filter","Name":"…","Expression":"[Amount] > 0"}
        Derive:       {"Kind":"Derive","Name":"…","OutputColumn":"NewOrExistingName","Expression":"…","OutputType":{"Type":"Decimal","Precision":18,"Scale":2}}
        Rule:         {"Kind":"Rule","Name":"…","Expression":"condition that must hold","RuleAction":"RejectRow|FailRun"}
        Select:       {"Kind":"Select","Columns":["keep","in","this","order"]}
        Rename:       {"Kind":"Rename","Renames":[{"From":"old","To":"new"}]}
        Convert:      {"Kind":"Convert","Converts":[{"Column":"c","Type":{"Type":"Date"},"Format":"dd/MM/yyyy or null"}]}
        Clean:        {"Kind":"Clean","Columns":["c"],"Trim":true,"Case":"None|Upper|Lower","Find":"text or null","ReplaceWith":"text or null"}
        NullHandling: {"Kind":"NullHandling","Columns":["c"],"NullAction":"Replace|DropRow","NullValue":"replacement for Replace"}
        Split:        {"Kind":"Split","Columns":["one text column"],"Delimiter":",","OutputColumns":["part1","part2"]}
        Merge:        {"Kind":"Merge","Columns":["a","b"],"Delimiter":" ","OutputColumn":"merged"}
        Deduplicate:  {"Kind":"Deduplicate","Columns":["key columns, empty = whole row"],"KeepLast":false}
        Sort:         {"Kind":"Sort","SortKeys":[{"Column":"c","Descending":true}]}
        Aggregate:    {"Kind":"Aggregate","Columns":["group by"],"Aggregates":[{"Output":"Total","Function":"Sum|Count|CountDistinct|Avg|Min|Max","Column":"c or null for Count"}]}
        Window:       {"Kind":"Window","Columns":["partition by"],"SortKeys":[{"Column":"order by","Descending":false}],
                       "Windows":[{"Output":"name","Function":"RowNumber|Rank|DenseRank|RunningSum|RunningCount|Previous|Next|MovingAverage|GroupSum|GroupCount|GroupAvg|GroupMin|GroupMax|PercentOfGroup","Column":"c","Size":3}]}
        Unpivot:      {"Kind":"Unpivot","Columns":["value columns to turn into rows"],"OutputColumns":["Attribute","Value"]}
        Pivot:        {"Kind":"Pivot","Columns":["row keys"],"PivotColumn":"c","ValueColumn":"v","PivotFunction":"Sum","PivotValues":["values that become columns"]}
        AiEnrich:     {"Kind":"AiEnrich","Columns":["one text column"],"AiTask":"Sentiment|Classify|Language|Summarize|Standardize|Extract","AiLabels":["…"],"OutputColumn":"prefix"}
        Limit:        {"Kind":"Limit","Limit":100}
        Prefer the simplest step that does the job. If the request cannot be done with these steps, return "steps": [] and say why in "explanation".
        """;

    public async Task<StepDraft> DraftAsync(PipelineDefinition design, int position, StepDefinition? current, StepKind? kind, string instruction, bool includeSamples, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        instruction = Text.Clean(instruction);
        if (instruction.Length == 0) throw new ValidationException("Describe what the step should do, in your own words.");
        if (instruction.Length > MaxInstruction) throw new ValidationException($"Keep the description under {MaxInstruction:N0} characters.");
        if (kind is { } k && !CanDraft(k)) throw new ValidationException($"{k} steps are not drafted by AI (they would need code, another source or a model). Use the step's own form.");
        if (design.Source.ConnectionId == Guid.Empty || design.Columns.Count == 0) throw new ValidationException("Choose the source first, so the assistant can see the columns.");
        position = Math.Clamp(position, 0, design.Steps.Count);

        // The columns arriving at this position.
        var before = Copy(design);
        before.Steps = design.Steps.Take(position).Select(Clone).ToList();
        var flow = PipelineAppService.AnalyzeFlow(before);
        if (!flow.Ok) throw new ValidationException("Fix the steps before this one first (the flow has errors), then ask again.");
        var input = flow.Final;

        var samples = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var shared = false;
        if (includeSamples && !before.Steps.Any(s => s.Enabled && s.Kind is StepKind.AiEnrich or StepKind.Python))
        {
            try
            {
                var prev = await pipelines.PreviewOutputAsync(before, 50, ct);
                // Sensitive columns never send values to the model, whatever the user may see; their names and types still go.
                var hidden = await sensitive.PipelineColumnsAsync(before, prev.Columns.Select(c => c.Name).ToList(), ct);
                for (var i = 0; i < prev.Columns.Count; i++)
                {
                    if (hidden.Contains(prev.Columns[i].Name) || prev.Columns[i].Sources.Any(hidden.Contains)) continue;
                    samples[prev.Columns[i].Name] = prev.Rows.Select(r => r[i] switch { null => "", DateTime d => d.ToString(d.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm"), var v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" })
                        .Where(v => v.Length > 0).Distinct().Take(3).Select(v => v.Length > 40 ? v[..40] : v).ToList();
                }
                shared = samples.Count > 0;
            }
            catch (AppException) { /* samples are optional */ }
        }

        var cols = string.Join("\n", input.Select(c => $"- {c.Name}: {Type(c.Type)}" + (samples.TryGetValue(c.Name, out var sv) && sv.Count > 0 ? $"  e.g. {string.Join(" | ", sv)}" : "")));
        var prompt = $"""
            Request: {instruction}
            {(kind is { } kk ? $"Use exactly one step of kind {kk}." : "Choose the step kind(s) yourself (at most 5 steps).")}
            {(current is not null ? $"Current settings of this step (change them as requested): {JsonSerializer.Serialize(Strip(Clone(current)), Compact)}" : "")}
            Columns available at this point (name: type):
            {cols}
            """;
        var s = await settings.GetAsync(ct);
        var endpoint = GenAi.LlmEndpoints.For(s, null, secrets);
        string raw;
        try { using (GenAi.LlmPurpose.Begin("step draft")) raw = await chat.CompleteAsync(endpoint, SystemPrompt, prompt, ct); }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested) { throw new ValidationException($"The LLM did not answer: {ex.Message}"); }

        var (steps, explanation, problems) = Validate(design, position, current is not null, kind, raw);
        await audit.WriteAsync(user.UserName, "pipeline.ai-step", design.Name.Length > 0 ? design.Name : "(new pipeline)",
            $"{(current is null ? "new" : "edit")} at {position + 1}: \"{(instruction.Length > 120 ? instruction[..120] + "…" : instruction)}\" → {steps.Count} step(s), {problems.Count} problem(s); samples {(shared ? "shared" : "not shared")}", ct: ct);
        if (steps.Count == 0)
            throw new ValidationException((explanation.Length > 0 ? explanation + " " : "") + (problems.Count > 0 ? "The suggestion did not pass the checks: " + string.Join(" ", problems.Take(3)) : "Try describing it differently."));
        return new(steps, explanation, problems, input, shared);
    }

    /// <summary>
    /// Parses the model's answer and keeps only steps that are supported, of the requested kind, free of code/model/source
    /// settings, and valid in the flow at that position. Pure, so it is unit-tested.
    /// </summary>
    public static (List<StepDefinition> Steps, string Explanation, List<string> Problems) Validate(PipelineDefinition design, int position, bool replacing, StepKind? kind, string raw, int maxSteps = MaxSteps)
    {
        var problems = new List<string>();
        var text = Regex.Replace(raw, "<think>.*?</think>", "", RegexOptions.Singleline);
        var start = text.IndexOf('{'); var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return ([], "", ["The answer was not JSON."]);
        JsonElement root;
        try { root = JsonDocument.Parse(text[start..(end + 1)]).RootElement; }
        catch (JsonException) { return ([], "", ["The answer was not valid JSON."]); }
        var explanation = root.TryGetProperty("explanation", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()!.Trim() : "";
        if (explanation.Length > 600) explanation = explanation[..600];
        if (!root.TryGetProperty("steps", out var arr) || arr.ValueKind != JsonValueKind.Array) return ([], explanation, ["The answer had no steps."]);

        var work = Copy(design);
        work.Steps = design.Steps.Select(Clone).ToList();
        if (replacing && position < work.Steps.Count) work.Steps.RemoveAt(position);
        var kept = new List<StepDefinition>();
        foreach (var item in arr.EnumerateArray().Take(replacing || kind is not null ? 1 : maxSteps))
        {
            StepDefinition? step;
            try { step = JsonSerializer.Deserialize<StepDefinition>(item.GetRawText(), Json); }
            catch (JsonException ex) { problems.Add($"A step could not be read: {ex.Message}"); continue; }
            if (step is null) continue;
            if (!CanDraft(step.Kind)) { problems.Add($"{step.Kind} steps are not drafted by AI."); continue; }
            if (kind is { } want && step.Kind != want) { problems.Add($"Asked for a {want} step but got {step.Kind}."); continue; }
            if (step.Kind == StepKind.AiEnrich && step.AiTask == AiTask.Prompt) { problems.Add("Custom prompts are built in Prompt Studio."); continue; }
            Strip(step);
            step.Id = Guid.NewGuid();
            step.Enabled = true;
            if (string.IsNullOrWhiteSpace(step.Name)) step.Name = step.Kind.ToString();
            if (step.Name.Length > 80) step.Name = step.Name[..80];
            var at = position + kept.Count;
            work.Steps.Insert(at, step);
            var flow = PipelineAppService.AnalyzeFlow(work);
            var errs = flow.Steps.ElementAtOrDefault(at)?.Errors ?? flow.Errors;
            if (errs.Count > 0) { work.Steps.RemoveAt(at); problems.Add($"{step.Kind} '{step.Name}': {string.Join(" ", errs.Take(2))}"); continue; }
            kept.Add(step);
        }
        return (kept, explanation, problems);
    }

    /// <summary>Removes everything a drafted step must not carry: code, library modules, models, other sources, model connections.</summary>
    private static StepDefinition Strip(StepDefinition s)
    {
        s.Code = null; s.Library = []; s.Outputs = []; s.Model = null; s.Other = null; s.Keys = []; s.BringColumns = []; s.AiProfileId = null; s.PromptTemplate = null;
        return s;
    }

    private static string Type(ColumnType t) => t.Type switch
    {
        CanonicalType.String => t.Length is { } l ? $"String({l})" : "String",
        CanonicalType.Decimal => $"Decimal({t.Precision ?? 18},{t.Scale ?? 2})",
        var x => x.ToString(),
    };

    private static PipelineDefinition Copy(PipelineDefinition d) => JsonSerializer.Deserialize<PipelineDefinition>(JsonSerializer.Serialize(d))!;
    private static StepDefinition Clone(StepDefinition s) => JsonSerializer.Deserialize<StepDefinition>(JsonSerializer.Serialize(s))!;
}
