using System.Text.RegularExpressions;
using DataEngineering.Application.Connections;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Application.Security;
using DataEngineering.Compiler;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Platform;

public interface IGuidedDraftRepository
{
    Task<IReadOnlyList<GuidedDraft>> ListAsync(CancellationToken ct = default);
    Task<GuidedDraft?> GetAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(GuidedDraft draft, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

/// <summary>Business definitions approved per project ("revenue" = sales.NetAmount).</summary>
public interface IGuidedTermRepository
{
    Task<IReadOnlyList<GuidedTerm>> ListAsync(CancellationToken ct = default);
    Task SaveAsync(GuidedTerm term, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

/// <summary>Another person saved this draft after you read it; reload and decide again.</summary>
public sealed class ConcurrencyException(string message) : AppException(message);

/// <summary>
/// Reads a request in plain words ("connect my sales file, combine it with customers, remove duplicates, calculate monthly
/// revenue, save it in SQL Server and refresh every night") into an intent. Rules only, no LLM, so it is unit-tested and
/// behaves the same everywhere; the words it does not understand are left for a question in the workspace.
/// </summary>
public static class GuidedInterpreter
{
    static readonly Regex CleanRx = new(@"\b(clean(?:se|ing)?|trim|tidy|standardi[sz]e|normali[sz]e|fix(?:ing)? (?:the )?(?:names|text|values|formatting))\b", RegexOptions.IgnoreCase);
    static readonly Regex DedupeRx = new(@"\b(de-?dup\w*|duplicates?|remove (?:the )?(?:duplicate|repeated)|unique customers?)\b", RegexOptions.IgnoreCase);
    static readonly Regex JoinRx = new(@"\b(join|combine|merge|match(?:ed)?|link|enrich|look ?up|together with|along with|with (?:the |my |our )?\w+ (?:table|data|information|details))\b|\bcombine\b|\bwith\b", RegexOptions.IgnoreCase);
    static readonly Regex AggRx = new(@"\b(calculate|compute|total(?:s)?|sum|aggregate|average|avg|count|summari[sz]e|group(?:ed)? by|per (?:month|week|day|quarter|year|customer|region|product)|monthly|weekly|daily|quarterly|yearly|annual)\b", RegexOptions.IgnoreCase);
    static readonly Regex PeriodRx = new(@"\b(monthly|per month|by month|each month|every month|weekly|per week|by week|daily totals?|per day|by day|quarterly|per quarter|by quarter|yearly|annual(?:ly)?|per year|by year)\b", RegexOptions.IgnoreCase);
    static readonly Regex MeasureRx = new(@"\b(revenue|sales amount|sales total|turnover|amount|totals?|price|quantity|qty|units|cost|profit|margin|income|spend|discount|tax|balance|fees?)\b", RegexOptions.IgnoreCase);
    static readonly Regex DestRx = new(@"\b(?:save|store|write|load|put|publish|export)\b(?: (?:the|it|them|results?|the results?|the output|this))*\s*(?:in|into|to|on)\s+(?:the\s+|my\s+|our\s+)?([A-Za-z][\w .-]*?)(?=\s*(?:,|;|\band\b|\bthen\b|\bevery\b|\brefresh|\bnightly|\bdaily|\bweekly|\bhourly|\btable\b|$))", RegexOptions.IgnoreCase);
    static readonly Regex IntoRx = new(@"\binto\s+(?:the\s+|my\s+|our\s+)?([A-Za-z][\w .-]*?)(?=\s*(?:,|;|\band\b|\bthen\b|\bevery\b|\brefresh|\bnightly|\bdaily|\bweekly|\bhourly|\btable\b|\bonly\b|$))", RegexOptions.IgnoreCase);
    static readonly Regex NightlyRx = new(@"\b(nightly|every night|each night|overnight|daily refresh|refresh (?:it )?(?:every|each) day|every day|daily)\b", RegexOptions.IgnoreCase);
    static readonly Regex WeeklyRx = new(@"\b(weekly refresh|refresh (?:it )?(?:every|each) week|every week|once a week)\b", RegexOptions.IgnoreCase);
    static readonly Regex HourlyRx = new(@"\b(hourly|every hour|each hour)\b", RegexOptions.IgnoreCase);
    static readonly Regex IncRx = new(@"\b(incremental(?:ly)?|only (?:the )?(?:new|changed)|new or changed|delta|since (?:the )?last)\b", RegexOptions.IgnoreCase);
    static readonly Regex ValidateRx = new(@"\b(validat\w*|verify|check(?:s|ing)?|quality|reconcile|row counts?)\b", RegexOptions.IgnoreCase);
    static readonly Regex PredictRx = new(@"\b(predict\w*|forecast\w*|churn|train (?:a )?model|machine learning)\b", RegexOptions.IgnoreCase);
    static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","a","an","my","our","your","and","or","then","with","it","them","this","that","into","in","to","on","of","from","for","by","per","every","each","night","nightly","day","daily","week","weekly","month","monthly",
        "connect","take","load","import","upload","bring","combine","join","merge","clean","remove","duplicates","duplicate","calculate","compute","total","totals","sum","save","store","write","results","result","refresh","data","information","details","records","rows",
        "table","tables","file","files","please","want","need","like","would","should","get","make","build","create","put","also","then","after","before","using","use",
        "warehouse","mart","schema","dimension","dimensions","fact","facts","star","snowflake","oracle","sql","server","postgres","postgresql","mysql","database","night","every","calculate","revenue",
        "pipeline","update","include","change","modify","add","new","changed","only","records","process","remove","area","segment"
    };

    public static GuidedIntent Interpret(string text)
    {
        var t = (text ?? "").Trim();
        var i = new GuidedIntent
        {
            Clean = CleanRx.IsMatch(t), Dedupe = DedupeRx.IsMatch(t), Aggregate = AggRx.IsMatch(t), Predict = PredictRx.IsMatch(t),
            Incremental = IncRx.IsMatch(t), Validate = ValidateRx.IsMatch(t),
        };
        if (PeriodRx.Match(t) is { Success: true } pm)
        {
            var w = pm.Value.ToLowerInvariant();
            i.Period = w.Contains("month") ? "month" : w.Contains("week") ? "week" : w.Contains("quarter") ? "quarter" : w.Contains("year") || w.Contains("annual") ? "year" : "day";
            i.Aggregate = true;
        }
        if (DestRx.Match(t) is { Success: true } dm) i.DestinationWord = dm.Groups[1].Value.Trim().TrimEnd('.');
        else if (IntoRx.Match(t) is { Success: true } im) i.DestinationWord = im.Groups[1].Value.Trim().TrimEnd('.');
        i.Refresh = HourlyRx.IsMatch(t) ? GuidedRefresh.Hourly : WeeklyRx.IsMatch(t) ? GuidedRefresh.Weekly : NightlyRx.IsMatch(t) ? GuidedRefresh.Nightly : GuidedRefresh.None;
        foreach (Match m in MeasureRx.Matches(t)) { var w = m.Value.ToLowerInvariant(); if (!i.MeasureWords.Contains(w)) i.MeasureWords.Add(w); }
        // Table words: nouns that are not verbs of the request, not the destination, not a period or measure.
        var dest = i.DestinationWord?.ToLowerInvariant() ?? "";
        foreach (var raw in Regex.Split(t, @"[^A-Za-z0-9_]+"))
        {
            var w = raw.Trim().ToLowerInvariant();
            if (w.Length < 3 || Stop.Contains(w) || i.MeasureWords.Contains(w) || dest.Split(' ').Contains(w)) continue;
            if (!i.TableWords.Contains(w)) i.TableWords.Add(w);
        }
        i.Join = JoinRx.IsMatch(t) && i.TableWords.Count >= 2 || Regex.IsMatch(t, @"\b(join|combine|merge|enrich)\b", RegexOptions.IgnoreCase);
        i.Language = GuidedLanguage.IsArabic(t) ? "ar" : "en";
        i.Warehouse = WarehouseRx.IsMatch(t);
        foreach (Match m in ByRx.Matches(t))
            foreach (var w in Regex.Split(m.Groups[1].Value, @"\s*(?:,|\band\b|&|/)\s*", RegexOptions.IgnoreCase).Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 1))
            {
                var word = w.Split(' ').Last();
                if (word is "month" or "week" or "day" or "quarter" or "year") continue;
                if (!i.ByWords.Contains(word)) i.ByWords.Add(word);
            }
        if (DedupeOfRx.Match(t) is { Success: true } dd) i.DedupeWord = (dd.Groups[1].Success ? dd.Groups[1] : dd.Groups[2]).Value.ToLowerInvariant();
        if (AtTimeRx.Match(t) is { Success: true } at)
        {
            var h = int.Parse(at.Groups[1].Value); var mi = at.Groups[2].Success ? int.Parse(at.Groups[2].Value) : 0;
            if (at.Groups[3].Value.Equals("pm", StringComparison.OrdinalIgnoreCase) && h < 12) h += 12;
            if (at.Groups[3].Value.Equals("am", StringComparison.OrdinalIgnoreCase) && h == 12) h = 0;
            if (h is >= 0 and < 24 && mi is >= 0 and < 60) i.RefreshTime = $"{h:00}:{mi:00}";
        }
        if (UpsertRx.IsMatch(t)) i.WriteMode = "Upsert"; else if (ReplaceRx.IsMatch(t)) i.WriteMode = "Replace"; else if (AppendRx.IsMatch(t)) i.WriteMode = "Append";
        if (MaintainRx.Match(t) is { Success: true } mm)
        {
            i.Maintenance = true;
            i.PipelineWords = mm.Groups[1].Value.Trim();
            var add = IncludeRx.Match(t);
            if (add.Success) i.AddWords = Regex.Split(add.Groups[1].Value, @"\s*(?:,|\band\b|&)\s*", RegexOptions.IgnoreCase).Select(x => x.Trim().TrimEnd('.').ToLowerInvariant()).Where(x => x.Length > 1).ToList();
        }
        return i;
    }

    static readonly Regex WarehouseRx = new(@"\b(?:(?:build|create|design|make|set ?up)\s+(?:an?\s+|the\s+|my\s+)?(?:[\w-]+\s+){0,3}(?:warehouse|data ?mart)|star schema|snowflake schema|dimension tables?|fact tables?|facts? and dimensions?)\b", RegexOptions.IgnoreCase);
    static readonly Regex ByRx = new(@"\b(?:per|by|for each|split by|broken down by)\s+((?:\w+)(?:\s*(?:,|\band\b|&|/)\s*\w+)*)", RegexOptions.IgnoreCase);
    static readonly Regex DedupeOfRx = new(@"\b(?:remove|drop|delete|clean)\s+(?:the\s+)?duplicates?\s+(?:of\s+|from\s+|in\s+)?(?:the\s+)?(\w+)|\bduplicate\s+(\w+)", RegexOptions.IgnoreCase);
    static readonly Regex AtTimeRx = new(@"\bat\s+(\d{1,2})(?::(\d{2}))?\s*(am|pm)?\b", RegexOptions.IgnoreCase);
    static readonly Regex UpsertRx = new(@"\b(upsert|update (?:existing|the existing)|rather than (?:create )?duplicates|without duplicates in the destination|merge into)\b", RegexOptions.IgnoreCase);
    static readonly Regex ReplaceRx = new(@"\b(replace (?:the|it|the table)|overwrite|full reload|reload everything)\b", RegexOptions.IgnoreCase);
    static readonly Regex AppendRx = new(@"\b(append|add (?:the )?new rows)\b", RegexOptions.IgnoreCase);
    static readonly Regex MaintainRx = new(@"\b(?:update|change|modify|edit|extend|adjust|fix)\s+(?:my|the|our)\s+([\w\s-]+?)\s+pipeline\b", RegexOptions.IgnoreCase);
    static readonly Regex IncludeRx = new(@"\b(?:to include|include|to add|add|with)\s+(?:the\s+)?([\w\s,&-]+?)\s*(?:column|field)?s?\s*(?:\.|$)", RegexOptions.IgnoreCase);
    static bool WordIsTableNamed(string t, string w) => Regex.IsMatch(t, $@"\b(?:the|my|our)\s+{Regex.Escape(w)}s?\b", RegexOptions.IgnoreCase);

    /// <summary>Which discovered objects the words name: "sales" matches sales.csv, Fact_Sales and SALES_2024; plural and singular both count.</summary>
    public static List<(string Word, GuidedSource Source)> MatchSources(GuidedIntent intent, IReadOnlyList<GuidedSource> available)
    {
        var hits = new List<(string, GuidedSource)>();
        foreach (var w in intent.TableWords)
        {
            var stem = w.EndsWith("ies") ? w[..^3] + "y" : w.EndsWith('s') && w.Length > 4 ? w[..^1] : w;
            foreach (var s in available)
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(s.Name).ToLowerInvariant();
                if (name.Contains(stem) || stem.Contains(name) && name.Length >= 4) { if (!hits.Any(h => h.Item2.ConnectionId == s.ConnectionId && h.Item2.ObjectPath == s.ObjectPath)) hits.Add((w, s)); }
            }
        }
        return hits;
    }

    public static string? MatchDestination(GuidedIntent intent, IReadOnlyList<ConnectionView> destinations, out ConnectionView? match)
    {
        match = null;
        var word = intent.DestinationWord?.ToLowerInvariant();
        if (string.IsNullOrEmpty(word)) { if (destinations.Count == 1) match = destinations[0]; return null; }
        var compact = word.Replace(" ", "");
        match = destinations.FirstOrDefault(d => d.Name.Replace(" ", "").Contains(compact, StringComparison.OrdinalIgnoreCase))
            ?? destinations.FirstOrDefault(d => d.ConnectorName.Replace(" ", "").Contains(compact, StringComparison.OrdinalIgnoreCase) || d.ConnectorKey.Contains(compact, StringComparison.OrdinalIgnoreCase))
            ?? destinations.FirstOrDefault(d => compact.Contains(d.ConnectorKey, StringComparison.OrdinalIgnoreCase));
        return match is null && destinations.Count > 0 ? $"No destination connection matches \"{intent.DestinationWord}\"." : null;
    }
}

