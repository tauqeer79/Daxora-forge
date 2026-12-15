using System.Text.Json;
using DataEngineering.Compiler;
using DataEngineering.DataQuality;
using DataEngineering.Application.Governance;
using DataEngineering.Domain;

namespace DataEngineering.Application.Pipelines;

public sealed record GoalSuggestion(string Label, string Goal, string Why);

public sealed record AssistantDraft(PipelineDefinition Design, string Explanation, IReadOnlyList<string> Applied, IReadOnlyList<string> Dropped, TimeSpan Elapsed);

/// <summary>
/// Drafts a pipeline design from a goal in plain words. The LLM sees column names, inferred types and (optionally)
/// up to three sample values per column, and answers with a JSON design limited to the designer's own building blocks:
/// column mappings, steps in the expression language, quality rules and the load policy. It never writes SQL.
/// Every item is checked by the same compiler the designer uses; anything invalid is dropped and reported.
/// Nothing is saved: the draft goes back to the designer for review.
/// </summary>
public sealed class PipelineAssistant(PipelineAppService pipelines, ISettingsStore settings, ISecretProtector secrets, ILlmChat chat, AccessGuard guard, AuditWriter audit, IProfileStore profiles, SensitiveDataService sensitive)
{
    /// <summary>Ready-to-use goals for the chosen source, from its profile when there is one, else from column names and types. No LLM call.</summary>
    public async Task<IReadOnlyList<GoalSuggestion>> SuggestGoalsAsync(PipelineDefinition d, CancellationToken ct = default)
    {
        if (d.Source.ConnectionId == Guid.Empty || d.Columns.Count == 0) return [];
        var profile = d.Source.IsQuery ? null : await profiles.FindAsync(d.Source.ConnectionId, d.Source.ObjectPath, ct);
        return SuggestGoals(d, profile);
    }

    public static IReadOnlyList<GoalSuggestion> SuggestGoals(PipelineDefinition d, ObjectProfile? p)
    {
        var obj = d.Source.ObjectPath.Replace('\\', '/').Split('/').Last();
        var ext = System.IO.Path.GetExtension(obj).ToLowerInvariant();
        var name = ext is ".csv" or ".xlsx" or ".xlsm" or ".json" or ".jsonl" or ".parquet" or ".txt" ? System.IO.Path.GetFileNameWithoutExtension(obj) : obj.Split('.').Last();
        var table = new string(name.Select(ch => char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '_').ToArray()).Trim('_');
        var cols = d.Columns.Select(c => c.SourceName).ToList();
        string? Find(params string[] hints) => cols.FirstOrDefault(c => hints.Any(h => c.Replace(" ", "").Replace("_", "").Contains(h, StringComparison.OrdinalIgnoreCase)));

        // Evidence: key, date, measures, gaps, outliers, free text.
        var key = p?.Columns.FirstOrDefault(c => c.Unique && c.NullPct == 0)?.Name
                  ?? d.Columns.FirstOrDefault(c => c.IsKey)?.SourceName
                  ?? cols.FirstOrDefault(c => c.Equals("id", StringComparison.OrdinalIgnoreCase) || c.EndsWith("_id", StringComparison.OrdinalIgnoreCase) && c.StartsWith(table.TrimEnd('s'), StringComparison.OrdinalIgnoreCase));
        var date = d.Columns.FirstOrDefault(c => c.TargetType.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset)?.SourceName
                   ?? Find("modified", "updated", "date");
        var gaps = p?.Columns.Where(c => c.NullPct > 0).OrderByDescending(c => c.NullPct).Take(3).Select(c => c.Name).ToList() ?? [];
        var outliers = p?.Columns.Where(c => c.Outliers > 0 && c.Mean is not null).OrderByDescending(c => c.Outliers).Take(2).ToList() ?? [];
        var freeText = p is null ? [] : p.Columns.Where(c => c.Type.Type == CanonicalType.String && p.RowsScanned > 0 && c.Distinct >= 0.9 * p.RowsScanned && (c.MaxLength ?? 0) > 60).Select(c => c.Name).ToList();
        var measures = d.Columns.Where(c => c.TargetType.Type is CanonicalType.Decimal or CanonicalType.Double or CanonicalType.Int32 or CanonicalType.Int64 && !c.SourceName.Contains("id", StringComparison.OrdinalIgnoreCase) && !c.SourceName.Contains("year", StringComparison.OrdinalIgnoreCase)).Select(c => c.SourceName).Take(2).ToList();
        var groups = p?.Columns.Where(c => c.Type.Type == CanonicalType.String && c.Distinct is > 1 and <= 50).Select(c => c.Name).Take(2).ToList()
                     ?? d.Columns.Where(c => c.TargetType.Type == CanonicalType.String).Select(c => c.SourceName).Take(1).ToList();

        var keyText = key is not null ? $"The key is {key}." : "There is no single unique column; use a combined key if rows can change.";
        var clean = new List<string> { $"Load {d.Source.ObjectPath} into {table}." , keyText };
        foreach (var g in gaps) clean.Add($"Handle empty {g} values.");
        foreach (var o in outliers) clean.Add($"Reject unrealistic {o.Name} values (seen {o.Min} to {o.Max}).");
        foreach (var f in freeText) clean.Add($"Exclude the free-text column {f}.");
        if (p?.DuplicateRows > 0) clean.Add("Remove duplicate rows.");
        clean.Add("Trim text, use proper number and date types, and add quality rules for required columns.");

        var list = new List<GoalSuggestion>
        {
            new("Clean and validate (recommended)", string.Join(" ", clean),
                p is null ? "Based on column names and types. Profile the table for sharper suggestions." : $"Based on the profile of {p.RowsScanned:N0} rows."),
            new("Straight copy", $"Copy {d.Source.ObjectPath} into {table} as it is, with correct column types. Replace the table on every run.", "Fastest; no cleaning."),
        };
        if (date is not null)
            list.Add(new("Incremental nightly load", $"Load {d.Source.ObjectPath} into {table} incrementally using {date} as the watermark. {(key is not null ? $"Upsert on {key}." : "Append new rows.")} Reject rows without {date}.",
                $"{date} lets each run read only new or changed rows."));
        if (measures.Count > 0 && groups.Count > 0)
            list.Add(new("Summary table", $"Summarise {d.Source.ObjectPath} into {table}_summary: group by {string.Join(" and ", groups)}, with count of rows, total and average {string.Join(" and ", measures)}.",
                "Small, report-ready table."));
        return list;
    }

    private static readonly StepKind[] AllowedSteps =
        [StepKind.Filter, StepKind.Derive, StepKind.Rule, StepKind.Clean, StepKind.NullHandling, StepKind.Deduplicate, StepKind.Sort, StepKind.Aggregate, StepKind.AiEnrich];
    private static readonly QualityRuleKind[] AllowedRules =
        [QualityRuleKind.NotNull, QualityRuleKind.Unique, QualityRuleKind.Range, QualityRuleKind.Pattern, QualityRuleKind.AllowedValues, QualityRuleKind.Expression, QualityRuleKind.RowCount];

    public async Task<AssistantDraft> DraftAsync(PipelineDefinition current, string goal, bool includeSamples, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (string.IsNullOrWhiteSpace(goal)) throw new ValidationException("Describe what the pipeline should do.");
        if (current.Source.ConnectionId == Guid.Empty || current.Columns.Count == 0)
            throw new ValidationException("Choose the source table or file first, so the assistant can see its columns.");
        var s = await settings.GetAsync(ct);
        if (!s.Llm.IsConfigured) throw new ValidationException("Configure the LLM in Admin › LLM Settings first.");
        var endpoint = new LlmEndpoint(s.Llm.Endpoint, s.Llm.Model, s.Llm.ProtectedApiKey is null ? null : secrets.Unprotect(s.Llm.ProtectedApiKey), TimeSpan.FromSeconds(s.Llm.TimeoutSeconds));

        Dictionary<string, List<string>> samples = [];
        if (includeSamples && !current.Source.IsQuery)
        {
            try
            {
                var preview = await pipelines.PreviewAsync(current.Source.ConnectionId, current.Source.ObjectPath, ct);
                // Sensitive columns never send values to the model, whatever the user may see; their names and types still go.
                var hidden = await sensitive.ColumnsAsync(current.Source.ConnectionId, current.Source.ObjectPath, preview.Columns.Select(c => c.Name), ct);
                for (var i = 0; i < preview.Columns.Count; i++)
                    if (!hidden.Contains(preview.Columns[i].Name, StringComparer.OrdinalIgnoreCase))
                    samples[preview.Columns[i].Name] = preview.Rows.Select(r => r[i]?.ToString() ?? "").Where(v => v.Length > 0).Distinct().Take(3)
                        .Select(v => v.Length > 40 ? v[..40] : v).ToList();
            }
            catch (AppException) { /* samples are optional */ }
        }

        var columns = string.Join("\n", current.Columns.Select(c => $"- {c.SourceName}: {c.TargetType}{(c.Nullable ? "" : " not null")}" +
            (samples.TryGetValue(c.SourceName, out var sv) && sv.Count > 0 ? $"  e.g. {string.Join(" | ", sv)}" : "")));
        var prompt = $"""
            Goal: {goal.Trim()}
            Source: {current.Source.ObjectPath}
            Source columns (name: inferred type):
            {columns}
            """;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string raw;
        try { using (GenAi.LlmPurpose.Begin("pipeline draft")) raw = await chat.CompleteAsync(endpoint, SystemPrompt, prompt, ct); }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested) { throw new ValidationException($"The LLM did not answer: {ex.Message}"); }
        var draft = Apply(current, raw, out var applied, out var dropped, out var explanation);
        await audit.WriteAsync(user.UserName, "pipeline.ai-draft", draft.Name, $"{applied.Count} applied, {dropped.Count} dropped; samples {(includeSamples ? "shared" : "not shared")}", ct: ct);
        return new(draft, explanation, applied, dropped, sw.Elapsed);
    }

    public const string SystemPrompt = """
        You design ETL pipelines for a tool with fixed building blocks. Answer with ONE JSON object only, no prose, no code fences.
        Never write SQL. Expressions use this language: column references in square brackets [Col], operators + - * / = <> < > <= >= AND OR NOT,
        string literals in single quotes, functions UPPER LOWER TRIM LEN LEFT RIGHT SUBSTRING REPLACE CONCAT COALESCE ISNULL ROUND ABS
        YEAR MONTH DAY DATEADD DATEDIFF TODAY NOW IIF CASE WHEN … THEN … ELSE … END, IN (...), IS NULL, IS NOT NULL, LIKE.
        Schema:
        {
          "name": "short pipeline name",
          "description": "one sentence",
          "targetTable": "table_name_snake_case",
          "columns": [ { "source": "exact source column", "target": "TargetName", "type": "String|Int32|Int64|Decimal|Double|Date|DateTime|Boolean",
                         "length": 50, "precision": 18, "scale": 2, "include": true, "key": false, "nullable": true } ],
          "steps": [ { "kind": "Filter|Derive|Rule|Clean|NullHandling|Deduplicate|Sort|Aggregate|AiEnrich", "name": "label",
                       "aiTask": "Sentiment|Classify|Language|Summarize|Standardize|Extract (AiEnrich: an LLM reads one text column)", "labels": ["categories for Classify, standard values for Standardize, field names for Extract"],
                       "expression": "for Filter/Derive/Rule", "output": "new column for Derive", "outputType": "type for Derive",
                       "columns": ["for Clean/NullHandling/Deduplicate/Aggregate group-by"], "upper": false, "nullValue": "for NullHandling",
                       "dropRows": false, "keepLast": false, "sort": [ { "column": "c", "descending": false } ],
                       "aggregates": [ { "output": "Total", "function": "Sum|Count|CountDistinct|Avg|Min|Max", "column": "c" } ] } ],
          "quality": [ { "kind": "NotNull|Unique|Range|Pattern|AllowedValues|Expression|RowCount", "columns": ["c"], "min": "0", "max": null,
                         "pattern": null, "values": [], "expression": null, "severity": "Warn|Reject|Fail" } ],
          "writeMode": "Replace|Append|Upsert",
          "loadMode": "Full|Incremental",
          "watermark": "target column for Incremental, else null",
          "explanation": "2-4 sentences: what the pipeline does and why"
        }
        Use AiEnrich only when the goal asks for sentiment, categories, language or summaries of free text; put the text column in "columns" and a short prefix in "output".
        Rules: steps run after column mapping and refer to TARGET names. Use only source columns that exist. Choose a key for Upsert.
        Keep it minimal: only steps the goal needs. Prefer Reject severity for row checks, Fail only for whole-load problems.
        """;

    /// <summary>Validates the LLM's JSON item by item against the designer's rules; pure, so it is unit-tested.</summary>
    public static PipelineDefinition Apply(PipelineDefinition current, string raw, out List<string> applied, out List<string> dropped, out string explanation)
    {
        applied = []; dropped = [];
        var text = System.Text.RegularExpressions.Regex.Replace(raw, "<think>.*?</think>", "", System.Text.RegularExpressions.RegexOptions.Singleline);
        var start = text.IndexOf('{'); var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) throw new ValidationException("The LLM answer was not JSON. Try again or rephrase the goal.");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text[start..(end + 1)]); }
        catch (JsonException ex) { throw new ValidationException($"The LLM answer was not valid JSON: {ex.Message}"); }
        using var parsed = doc;
        var r = doc.RootElement;
        string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
        bool B(JsonElement e, string n, bool d) => e.TryGetProperty(n, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : d;
        int? I(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var x) ? x : null;
        List<string> L(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind is JsonValueKind.String or JsonValueKind.Number).Select(x => x.ToString().Trim()).Where(x => x.Length > 0).ToList() : [];
        IEnumerable<JsonElement> A(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToList() : [];

        // Work on a copy so a bad answer never damages the designer's state.
        var d = JsonSerializer.Deserialize<PipelineDefinition>(JsonSerializer.Serialize(current))!;
        explanation = S(r, "explanation");
        if (S(r, "name") is { Length: > 0 } name && (d.Name.Trim().Length == 0)) { d.Name = name.Length > 120 ? name[..120] : name; applied.Add($"Name: {d.Name}"); }
        if (S(r, "description") is { Length: > 0 } desc && d.Description.Trim().Length == 0) d.Description = desc.Length > 300 ? desc[..300] : desc;
        if (S(r, "targetTable") is { Length: > 0 } tt && d.Target.Table.Trim().Length == 0)
        {
            var clean = new string(tt.Where(ch => char.IsLetterOrDigit(ch) || ch == '_').ToArray());
            if (clean.Length > 0) { d.Target.Table = clean; applied.Add($"Destination table: {clean}"); }
        }

        // Columns: only existing source columns; types parsed; names cleaned.
        var bySource = d.Columns.ToDictionary(c => c.SourceName, StringComparer.OrdinalIgnoreCase);
        var columnsSeen = false;
        foreach (var c in A("columns"))
        {
            var src = S(c, "source");
            if (!bySource.TryGetValue(src, out var m)) { dropped.Add($"Column '{src}': not in the source."); continue; }
            columnsSeen = true;
            m.Include = B(c, "include", true);
            if (S(c, "target") is { Length: > 0 } tgt) m.TargetName = new string(tgt.Where(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == ' ').ToArray()).Trim().Replace(' ', '_');
            if (S(c, "type") is { Length: > 0 } ty)
            {
                if (Enum.TryParse<CanonicalType>(ty, true, out var ct) && ct is not (CanonicalType.Binary))
                    m.TargetType = ct switch
                    {
                        CanonicalType.String => new ColumnType(ct, Math.Clamp(I(c, "length") ?? m.TargetType.Length ?? 255, 1, 4000)),
                        CanonicalType.Decimal => new ColumnType(ct, null, Math.Clamp(I(c, "precision") ?? 18, 1, 38), Math.Clamp(I(c, "scale") ?? 2, 0, 18)),
                        _ => new ColumnType(ct),
                    };
                else dropped.Add($"Column '{src}': unknown type '{ty}', kept {m.TargetType}.");
            }
            m.IsKey = B(c, "key", m.IsKey);
            m.Nullable = m.IsKey ? false : B(c, "nullable", m.Nullable);
        }
        if (columnsSeen) applied.Add($"Columns: {d.Columns.Count(c => c.Include)} included, keys {string.Join(", ", d.Columns.Where(c => c.Include && c.IsKey).Select(c => c.TargetName).DefaultIfEmpty("none"))}");

        // Steps: one at a time, kept only if the flow stays valid with it.
        var stepsBefore = d.Steps.Count;
        foreach (var st in A("steps"))
        {
            var kindText = S(st, "kind");
            if (!Enum.TryParse<StepKind>(kindText, true, out var kind) || !AllowedSteps.Contains(kind)) { dropped.Add($"Step '{kindText}': not a supported step."); continue; }
            var step = new StepDefinition { Kind = kind, Name = S(st, "name") is { Length: > 0 } sn ? sn : kind.ToString() };
            switch (kind)
            {
                case StepKind.Filter or StepKind.Rule:
                    step.Expression = S(st, "expression");
                    if (kind == StepKind.Rule) step.RuleAction = OnConversionError.RejectRow;
                    break;
                case StepKind.Derive:
                    step.Expression = S(st, "expression");
                    step.OutputColumn = S(st, "output");
                    if (Enum.TryParse<CanonicalType>(S(st, "outputType"), true, out var ot))
                        step.OutputType = ot == CanonicalType.String ? ColumnType.Text(255) : ot == CanonicalType.Decimal ? new ColumnType(ot, null, 18, 2) : new ColumnType(ot);
                    break;
                case StepKind.Clean:
                    step.Columns = L(st, "columns"); step.Trim = true; step.Case = B(st, "upper", false) ? TextCase.Upper : TextCase.None;
                    break;
                case StepKind.NullHandling:
                    step.Columns = L(st, "columns"); step.NullAction = B(st, "dropRows", false) ? NullAction.DropRow : NullAction.Replace; step.NullValue = S(st, "nullValue");
                    break;
                case StepKind.Deduplicate:
                    step.Columns = L(st, "columns"); step.KeepLast = B(st, "keepLast", false);
                    break;
                case StepKind.Sort:
                    if (st.TryGetProperty("sort", out var sk) && sk.ValueKind == JsonValueKind.Array)
                        step.SortKeys = sk.EnumerateArray().Select(k => new SortKey(S(k, "column"), B(k, "descending", false))).Where(k => k.Column.Length > 0).ToList();
                    break;
                case StepKind.AiEnrich:
                    step.Columns = L(st, "columns").Take(1).ToList();
                    step.AiTask = Enum.TryParse<AiTask>(S(st, "aiTask"), true, out var at) ? at : AiTask.Sentiment;
                    step.AiLabels = L(st, "labels");
                    step.OutputColumn = S(st, "output") is { Length: > 0 } op ? op : step.AiTask.ToString().ToLowerInvariant();
                    break;
                case StepKind.Aggregate:
                    step.Columns = L(st, "columns");
                    if (st.TryGetProperty("aggregates", out var ag) && ag.ValueKind == JsonValueKind.Array)
                        foreach (var a in ag.EnumerateArray())
                            if (Enum.TryParse<AggregateFunction>(S(a, "function"), true, out var fn) && S(a, "output") is { Length: > 0 } outName)
                                step.Aggregates.Add(new AggregateSpec(outName, fn, S(a, "column") is { Length: > 0 } col ? col : null));
                    break;
            }
            d.Steps.Add(step);
            var flow = PipelineAppService.AnalyzeFlow(d);
            var errs = flow.Steps.ElementAtOrDefault(d.Steps.Count - 1)?.Errors ?? flow.Errors;
            if (errs.Count > 0) { d.Steps.RemoveAt(d.Steps.Count - 1); dropped.Add($"Step '{step.Name}': {string.Join(" ", errs.Take(2))}"); }
            else applied.Add($"Step: {step.Describe()}");
        }

        // Quality rules: checked against the final output.
        var final = PipelineAppService.AnalyzeFlow(d).Final;
        foreach (var q in A("quality"))
        {
            var kindText = S(q, "kind");
            if (!Enum.TryParse<QualityRuleKind>(kindText, true, out var qk) || !AllowedRules.Contains(qk)) { dropped.Add($"Quality '{kindText}': not supported here."); continue; }
            var rule = new QualityRule
            {
                Kind = qk, Columns = L(q, "columns"), Min = S(q, "min") is { Length: > 0 } mn ? mn : null, Max = S(q, "max") is { Length: > 0 } mx ? mx : null,
                Pattern = S(q, "pattern") is { Length: > 0 } pt ? pt : null, Values = L(q, "values"), Expression = S(q, "expression") is { Length: > 0 } ex ? ex : null,
                Severity = Enum.TryParse<QualitySeverity>(S(q, "severity"), true, out var sev) ? sev : QualitySeverity.Warn,
            };
            if (rule.Kind == QualityRuleKind.RowCount && rule.Severity is QualitySeverity.Reject or QualitySeverity.Quarantine) rule.Severity = QualitySeverity.Warn;
            if (q.TryGetProperty("min", out var mnum) && mnum.ValueKind == JsonValueKind.Number) rule.Min = mnum.ToString();
            if (q.TryGetProperty("max", out var mxnum) && mxnum.ValueKind == JsonValueKind.Number) rule.Max = mxnum.ToString();
            var errs = QualityEvaluator.Validate([rule], final);
            if (errs.Count > 0) { dropped.Add($"Quality '{rule.Describe()}': {errs[0]}"); continue; }
            d.QualityRules.Add(rule);
            applied.Add($"Quality: {rule.Describe()} ({rule.Severity})");
        }

        // Load policy.
        if (Enum.TryParse<WriteMode>(S(r, "writeMode"), true, out var wm))
        {
            if (wm == WriteMode.Upsert && !d.Columns.Any(c => c.Include && c.IsKey)) dropped.Add("Write mode Upsert: no key column was chosen; kept " + d.Target.WriteMode + ".");
            else { d.Target.WriteMode = wm; applied.Add($"Write mode: {wm}"); }
        }
        if (string.Equals(S(r, "loadMode"), "Incremental", StringComparison.OrdinalIgnoreCase))
        {
            var col = final.FirstOrDefault(c => string.Equals(c.Name, S(r, "watermark"), StringComparison.OrdinalIgnoreCase));
            if (col is not null && Transformations.Watermarks.IsSupported(col.Type.Type) && d.Target.WriteMode is WriteMode.Append or WriteMode.Upsert)
            { d.LoadMode = LoadMode.Incremental; d.WatermarkColumn = col.Name; applied.Add($"Incremental on {col.Name}"); }
            else dropped.Add($"Incremental load: watermark '{S(r, "watermark")}' is not a date or number column in the output, or the write mode is not Append/Upsert.");
        }
        if (stepsBefore == d.Steps.Count && !columnsSeen && applied.Count == 0) throw new ValidationException("The LLM answer had nothing usable for this source. Rephrase the goal.");
        return d;
    }
}
