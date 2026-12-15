using System.Text.Json;
using System.Text.RegularExpressions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Pipelines;

public sealed record AggregateDraft(string Name, string DateColumn, List<string> GroupBy, List<AggMeasure> Measures, List<AggGrain> Grains, string Explanation, List<string> Problems);

/// <summary>
/// Rolling aggregates from a sentence ("monthly sales value and count by area and property type"). The model sees only
/// column names and types and answers with a small JSON object; every name is checked against the real columns and
/// anything unknown is dropped with a note. Nothing is saved until the user clicks Create.
/// </summary>
public sealed class AggregateAssistant(ISettingsStore settings, ISecretProtector secrets, ILlmChat chat, AccessGuard guard, AuditWriter audit)
{
    public const string SystemPrompt = """
        You design summary (aggregate) tables for a no-code data tool. Answer with ONE JSON object only, no prose, no code fences:
        {"name":"short readable name","dateColumn":"date column","groupBy":["columns"],
         "measures":[{"function":"Sum|Count|CountDistinct|Avg|Min|Max","column":"column or null for Count","name":"snake_case_output"}],
         "grains":["Day","Week","Month","Quarter","Year"],"explanation":"1-2 plain sentences"}
        Use only the listed columns, with their exact names. Several measures go in the same table. Measures need number columns except Count and CountDistinct.
        Pick grains from the request (daily → Day, monthly → Month…); if none is named use Day, Week and Month. Always include a Count measure named row_count.
        """;

    public async Task<AggregateDraft> DraftAsync(string request, IReadOnlyList<ColumnMapping> columns, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        request = Text.Clean(request);
        if (request.Length == 0) throw new ValidationException("Describe the summary you want, e.g. \"monthly total value and count by area\".");
        if (request.Length > 1000) throw new ValidationException("Keep the description under 1,000 characters.");
        if (columns.Count == 0) throw new ValidationException("Choose the fact table first, so the assistant can see its columns.");
        var prompt = $"Request: {request}\nColumns (name: type):\n" + string.Join("\n", columns.Select(c => $"- {c.SourceName}: {c.TargetType.Type}"));
        var endpoint = GenAi.LlmEndpoints.For(await settings.GetAsync(ct), null, secrets);
        string raw;
        try { using (GenAi.LlmPurpose.Begin("aggregate draft")) raw = await chat.CompleteAsync(endpoint, SystemPrompt, prompt, ct); }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested) { throw new ValidationException($"The LLM did not answer: {ex.Message}"); }
        var draft = Parse(raw, columns);
        await audit.WriteAsync(user.UserName, "aggregate.ai-draft", draft.Name, $"\"{(request.Length > 120 ? request[..120] + "…" : request)}\" → {draft.Measures.Count} measure(s), {draft.Problems.Count} problem(s)", ct: ct);
        return draft;
    }

    /// <summary>Checks the model's answer against the real columns. Pure, so it is unit-tested.</summary>
    public static AggregateDraft Parse(string raw, IReadOnlyList<ColumnMapping> columns)
    {
        var problems = new List<string>();
        var text = Regex.Replace(raw, "<think>.*?</think>", "", RegexOptions.Singleline);
        int a = text.IndexOf('{'), b = text.LastIndexOf('}');
        if (a < 0 || b <= a) throw new ValidationException("The AI answer was not understood. Try describing it differently.");
        JsonElement r;
        try { r = JsonDocument.Parse(text[a..(b + 1)]).RootElement; } catch (JsonException) { throw new ValidationException("The AI answer was not understood. Try describing it differently."); }
        var byName = columns.ToDictionary(c => c.SourceName, StringComparer.OrdinalIgnoreCase);
        string? Col(string? n) => n is not null && byName.TryGetValue(n, out var c) ? c.SourceName : null;
        static bool IsNum(ColumnMapping c) => c.TargetType.Type is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double;
        static bool IsDate(ColumnMapping c) => c.TargetType.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset;
        string S(string p) => r.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
        IEnumerable<JsonElement> A(string p) => r.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

        var date = Col(S("dateColumn"));
        if (date is null || !IsDate(byName[date])) { date = columns.FirstOrDefault(IsDate)?.SourceName ?? ""; if (S("dateColumn").Length > 0) problems.Add($"Date column '{S("dateColumn")}' is not a date column here; using {date}."); }
        var group = new List<string>();
        foreach (var g in A("groupBy").Select(x => x.GetString()))
            if (Col(g) is { } c && c != date && !group.Contains(c)) group.Add(c); else if (g is not null && Col(g) is null) problems.Add($"Unknown column '{g}' left out of Group by.");
        var measures = new List<AggMeasure>();
        foreach (var m in A("measures"))
        {
            var fn = m.TryGetProperty("function", out var f) && Enum.TryParse<AggregateFunction>(f.GetString(), true, out var ff) ? ff : (AggregateFunction?)null;
            var col = m.TryGetProperty("column", out var cc) && cc.ValueKind == JsonValueKind.String ? Col(cc.GetString()) : null;
            var name = Regex.Replace(m.TryGetProperty("name", out var nn) ? nn.GetString() ?? "" : "", "[^A-Za-z0-9_]", "_").Trim('_');
            if (fn is null) { problems.Add("A measure with an unknown function was left out."); continue; }
            if (fn != AggregateFunction.Count && (col is null || (fn is not AggregateFunction.CountDistinct and not AggregateFunction.Min and not AggregateFunction.Max && !IsNum(byName[col]))))
            { problems.Add($"{fn} of '{(m.TryGetProperty("column", out var x) ? x.ToString() : "")}' was left out (needs a number column that exists)."); continue; }
            if (name.Length == 0) name = fn == AggregateFunction.Count ? "row_count" : $"{fn.ToString()!.ToLowerInvariant()}_{col!.ToLowerInvariant()}";
            if (measures.Any(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
            measures.Add(new AggMeasure { Function = fn.Value, Column = fn == AggregateFunction.Count ? null : col, Name = name });
        }
        if (!measures.Any(x => x.Function == AggregateFunction.Count)) measures.Insert(0, new AggMeasure { Function = AggregateFunction.Count, Name = "row_count" });
        var grains = A("grains").Select(x => Enum.TryParse<AggGrain>(x.GetString(), true, out var g) ? g : (AggGrain?)null).OfType<AggGrain>().Distinct().ToList();
        if (grains.Count == 0) grains = [AggGrain.Day, AggGrain.Week, AggGrain.Month];
        var name0 = S("name"); if (name0.Length > 80) name0 = name0[..80];
        var expl = S("explanation"); if (expl.Length > 400) expl = expl[..400];
        return new(name0, date, group, measures, grains, expl, problems);
    }
}
