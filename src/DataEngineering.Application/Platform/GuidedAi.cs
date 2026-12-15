using System.Text.Json;
using System.Text.RegularExpressions;
using DataEngineering.Application.Connections;
using DataEngineering.Domain;

namespace DataEngineering.Application.Platform;

public static class GuidedLanguage
{
    static readonly Regex Arabic = new(@"[؀-ۿݐ-ݿࢠ-ࣿ]");
    /// <summary>True when the request is written in Arabic script (a few Arabic letters among English names count).</summary>
    public static bool IsArabic(string? text) => !string.IsNullOrEmpty(text) && Arabic.Matches(text).Count >= 3;
}

/// <summary>
/// Words people use for figures and attributes, and the column names they usually point to. Used only to find candidates:
/// a candidate is never chosen because its name looks right when another candidate also fits; the person is asked instead,
/// and the answer can be saved as a project business definition.
/// </summary>
public static class GuidedLexicon
{
    static readonly Dictionary<string, string[]> Measures = new(StringComparer.OrdinalIgnoreCase)
    {
        ["revenue"] = ["revenue", "netamount", "net_amount", "grossamount", "gross_amount", "salesamount", "sales_amount", "amount", "sales", "turnover", "total", "value", "net", "gross"],
        ["sales"] = ["salesamount", "sales_amount", "amount", "revenue", "netamount", "net_amount", "grossamount", "gross_amount", "total", "value"],
        ["turnover"] = ["turnover", "revenue", "amount", "sales"],
        ["amount"] = ["amount", "netamount", "grossamount", "value", "total"],
        ["profit"] = ["profit", "margin"],
        ["margin"] = ["margin", "profit"],
        ["quantity"] = ["quantity", "qty", "units"],
        ["qty"] = ["qty", "quantity", "units"],
        ["units"] = ["units", "quantity", "qty"],
        ["cost"] = ["cost", "costamount", "expense"],
        ["price"] = ["price", "unitprice", "unit_price"],
        ["discount"] = ["discount"],
        ["tax"] = ["tax", "vat"],
    };

    static readonly Dictionary<string, string[]> Attributes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["area"] = ["area", "community", "region", "district", "zone", "location", "city"],
        ["location"] = ["area", "community", "region", "location", "city", "district", "zone"],
        ["region"] = ["region", "area", "zone"],
        ["city"] = ["city", "town"],
        ["community"] = ["community", "area"],
        ["product"] = ["productname", "product_name", "product", "item", "sku", "name", "title", "description"],
        ["customer"] = ["customername", "customer_name", "customer", "client", "name"],
        ["segment"] = ["segment", "customersegment", "customer_segment", "tier", "category", "type", "group"],
        ["category"] = ["category", "productcategory", "group", "type"],
        ["country"] = ["country", "nation"],
        ["channel"] = ["channel", "source"],
        ["store"] = ["store", "branch", "shop", "outlet"],
        ["branch"] = ["branch", "store"],
    };

    static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9_]", "");
    static string Stem(string w) { w = w.ToLowerInvariant(); return w.EndsWith("ies") ? w[..^3] + "y" : w.EndsWith('s') && w.Length > 3 ? w[..^1] : w; }

    /// <summary>Numeric columns a figure word may mean, best first. Empty when nothing fits.</summary>
    public static List<string> MeasureCandidates(string word, IEnumerable<string> numericColumns)
    {
        var cols = numericColumns.ToList();
        var hints = Measures.TryGetValue(Stem(word), out var h) ? h : Measures.TryGetValue(word, out var h2) ? h2 : [Norm(word)];
        var found = new List<string>();
        foreach (var hint in hints)
            foreach (var c in cols.Where(c => Norm(c).Contains(Norm(hint)) && !Regex.IsMatch(c, @"(^id$|_id$|[a-z]id$|key$)", RegexOptions.IgnoreCase)))
                if (!found.Contains(c)) found.Add(c);
        return found;
    }

    /// <summary>Columns an attribute word may mean ("area" → Area, Community, Region), best first.</summary>
    public static List<string> AttributeCandidates(string word, IEnumerable<string> columns)
    {
        var cols = columns.ToList();
        var stem = Stem(word);
        var hints = Attributes.TryGetValue(stem, out var h) ? h : [Norm(stem)];
        var found = new List<string>();
        foreach (var hint in hints.Prepend(Norm(stem)))
            foreach (var c in cols.Where(c => Norm(c) == Norm(hint) || Norm(c).Contains(Norm(hint)) && Norm(hint).Length >= 4))
                if (!found.Contains(c)) found.Add(c);
        return found;
    }

    /// <summary>A status-like column (status, state, order_status) whose values mark cancelled, voided or refunded rows.</summary>
    public static readonly Regex CancelValue = new(@"^(cancel+ed|cancel+ation|void(ed)?|refunded|returned|reversed|deleted)$", RegexOptions.IgnoreCase);
    public static readonly Regex StatusColumn = new(@"(status|state|stage)$", RegexOptions.IgnoreCase);
}

/// <summary>One object the AI may plan with: real connection, real path, real columns (names and types only, never values).</summary>
public sealed record GuidedObjectMeta(GuidedSource Source, IReadOnlyList<(string Name, string Type)> Columns, long? Rows);

/// <summary>The AI's plan after validation: every name in it exists; what did not exist is listed in Dropped.</summary>
public sealed class GuidedAiPlan
{
    public string Language { get; set; } = "en";
    public string Objective { get; set; } = "";
    public List<GuidedSource> Sources { get; set; } = [];
    public List<string> Measures { get; set; } = [];
    public List<string> GroupBy { get; set; } = [];
    public string? Period { get; set; }
    public List<string> Relationships { get; set; } = [];
    public bool Clean { get; set; }
    public bool Dedupe { get; set; }
    public string? DedupeObject { get; set; }
    public List<GuidedFilter> Filters { get; set; } = [];
    public ConnectionView? Destination { get; set; }
    public string? DestinationName { get; set; }
    public string? Schema { get; set; }
    public string? WriteMode { get; set; }
    public string? Incremental { get; set; }
    public GuidedRefresh Refresh { get; set; }
    public string? RefreshTime { get; set; }
    public List<(string Object, string Column, string Rule)> Rules { get; set; } = [];
    public bool Warehouse { get; set; }
    public List<string> Questions { get; set; } = [];
    public List<string> Dropped { get; set; } = [];
}

/// <summary>
/// Hybrid planning, AI half. The model sees the request, the project's business definitions and the real metadata (object
/// names, column names and types, row counts; never values) and answers with a typed plan in JSON. It never writes SQL,
/// Python or expressions: filters are (column, operator, values) and are turned into steps by code. Every object, column
/// and connection it names is checked against the metadata; anything unknown is dropped and shown, never used.
/// </summary>
public static class GuidedAiPlanner
{
    public const int MaxObjects = 40;
    public static readonly string[] Operators = ["=", "<>", "in", "not in", ">", ">=", "<", "<=", "is null", "is not null"];

    public const string SystemPrompt = """
        You plan data pipelines for a no-code data engineering tool. The user's request may be in English or Arabic.
        Answer with ONE JSON object only, no prose, no code fences, with exactly these keys:
        {
          "language": "en" or "ar",
          "objective": "one plain English sentence: the business result",
          "sources": [ {"connection": "<connection name>", "object": "<object path exactly as listed>"} ],
          "measures": [ {"object": "<object>", "column": "<numeric column>", "function": "sum|count|avg|min|max"} ],
          "period": "month|week|day|quarter|year" or null,
          "group_by": [ {"object": "<object>", "column": "<column>"} ],
          "relationships": [ {"from_object": "", "from_column": "", "to_object": "", "to_column": ""} ],
          "transformations": [ {"kind": "clean|dedupe|filter", "object": "<object>", "column": "<column or empty>", "operator": "=|<>|in|not in|>|>=|<|<=|is null|is not null", "values": ["literal"], "reason": "plain words"} ],
          "destination": {"connection": "<destination connection name or null>", "schema": "<schema or null>", "write_mode": "upsert|replace|append" or null},
          "incremental": {"object": "", "column": ""} or null,
          "schedule": {"refresh": "none|nightly|weekly|hourly", "time": "HH:mm" or null},
          "quality_rules": [ {"object": "", "column": "", "rule": "not_null|unique"} ],
          "warehouse": true when the result should be several tables (dimensions, a fact and summaries), else false,
          "questions": ["what is genuinely unclear, in plain English; empty when nothing is"]
        }
        Rules: use ONLY the connections, objects and columns listed below, spelled exactly as listed (database names are never
        translated, whatever the language of the request). Never invent a table, column or connection: when the request needs
        something that is not listed, leave it out and say so in "questions". Never write SQL, Python or any expression.
        Prefer a business definition when one is listed for a word. A relationship you list is only a suggestion: it will be
        measured on the data and approved by a person.
        """;

    public static string BuildPrompt(string request, IReadOnlyList<GuidedObjectMeta> objects, IReadOnlyList<ConnectionView> destinations, IReadOnlyList<GuidedTerm> terms)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Request: " + request.Trim());
        sb.AppendLine();
        sb.AppendLine("Readable objects (connection | object | rows | columns name:type):");
        foreach (var o in objects.Take(MaxObjects))
            sb.AppendLine($"- {o.Source.ConnectionName} | {o.Source.ObjectPath} | {(o.Rows is { } r ? r.ToString() : "?")} | {string.Join(", ", o.Columns.Take(60).Select(c => $"{c.Name}:{c.Type}"))}");
        sb.AppendLine();
        sb.AppendLine("Destination connections (name | kind | can update rows): " + (destinations.Count == 0 ? "none" : ""));
        foreach (var d in destinations) sb.AppendLine($"- {d.Name} | {d.ConnectorName} | {(d.Capabilities.HasFlag(DataEngineering.Connectors.Abstractions.ConnectorCapabilities.Upsert) ? "yes" : "no")}");
        if (terms.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Business definitions approved in this project:");
            foreach (var t in terms) sb.AppendLine($"- \"{t.Term}\" = {t.Kind} {t.Object}.{t.Column}{(t.Kind == "Rule" ? $" {t.Operator} {t.Value}" : "")}{(t.Description.Length > 0 ? $" ({t.Description})" : "")}");
        }
        return sb.ToString();
    }

    static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static IEnumerable<JsonElement> Arr(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    /// <summary>Parses and validates the model's answer. Pure, so the validation is unit-tested without a model.</summary>
    public static GuidedAiPlan Validate(string raw, IReadOnlyList<GuidedObjectMeta> objects, IReadOnlyList<ConnectionView> destinations)
    {
        var plan = new GuidedAiPlan();
        var text = Regex.Replace(raw ?? "", "<think>.*?</think>", "", RegexOptions.Singleline);
        var start = text.IndexOf('{'); var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) throw new ValidationException("The AI answer was not a plan (no JSON).");
        JsonElement root;
        try { root = JsonDocument.Parse(text[start..(end + 1)]).RootElement; }
        catch (JsonException ex) { throw new ValidationException($"The AI answer was not valid JSON: {ex.Message}"); }

        GuidedObjectMeta? Obj(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var n = name.Trim();
            return objects.FirstOrDefault(o => o.Source.ObjectPath.Equals(n, StringComparison.OrdinalIgnoreCase))
                ?? objects.FirstOrDefault(o => o.Source.Name.Equals(n, StringComparison.OrdinalIgnoreCase))
                ?? objects.FirstOrDefault(o => GuidedPlanner.Stem(o.Source.Name).Equals(GuidedPlanner.Stem(n), StringComparison.OrdinalIgnoreCase));
        }
        string? Col(GuidedObjectMeta o, string name) => o.Columns.FirstOrDefault(c => c.Name.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase)).Name;
        string? Ref(JsonElement e, string objKey = "object", string colKey = "column", string what = "column")
        {
            var on = Str(e, objKey); var cn = Str(e, colKey);
            var o = Obj(on);
            if (o is null) { if (on.Length > 0) plan.Dropped.Add($"The AI named a table that is not in the project: \"{on}\"."); return null; }
            var c = Col(o, cn);
            if (c is null) { plan.Dropped.Add($"The AI named a {what} that {o.Source.Name} does not have: \"{cn}\"."); return null; }
            Use(o);
            return $"{o.Source.ObjectPath}.{c}";
        }
        void Use(GuidedObjectMeta o) { if (!plan.Sources.Any(s => s.ConnectionId == o.Source.ConnectionId && s.ObjectPath == o.Source.ObjectPath)) plan.Sources.Add(o.Source); }

        plan.Language = Str(root, "language") == "ar" ? "ar" : "en";
        plan.Objective = Text.Clean(Str(root, "objective"));
        if (plan.Objective.Length > 300) plan.Objective = plan.Objective[..300];
        foreach (var s in Arr(root, "sources"))
        {
            var o = Obj(Str(s, "object"));
            if (o is null) { plan.Dropped.Add($"The AI named a table that is not in the project: \"{Str(s, "object")}\"."); continue; }
            Use(o);
        }
        foreach (var m in Arr(root, "measures"))
        {
            var r = Ref(m, what: "figure column");
            if (r is null) continue;
            var o = Obj(Str(m, "object"))!;
            var type = o.Columns.First(c => c.Name.Equals(r[(o.Source.ObjectPath.Length + 1)..], StringComparison.OrdinalIgnoreCase)).Type;
            if (!Regex.IsMatch(type, "Int|Decimal|Double", RegexOptions.IgnoreCase)) { plan.Dropped.Add($"\"{r}\" is not a number, so it cannot be totalled."); continue; }
            if (!plan.Measures.Contains(r)) plan.Measures.Add(r);
        }
        var period = Str(root, "period").ToLowerInvariant();
        plan.Period = period is "month" or "week" or "day" or "quarter" or "year" ? period : null;
        foreach (var g in Arr(root, "group_by")) if (Ref(g) is { } r && !plan.GroupBy.Contains(r)) plan.GroupBy.Add(r);
        foreach (var rel in Arr(root, "relationships"))
        {
            var a = Ref(rel, "from_object", "from_column"); var b = Ref(rel, "to_object", "to_column");
            if (a is not null && b is not null) plan.Relationships.Add($"{a}>{b}");
        }
        foreach (var t in Arr(root, "transformations"))
        {
            var kind = Str(t, "kind").ToLowerInvariant();
            var o = Obj(Str(t, "object"));
            if (o is null && Str(t, "object").Length > 0) { plan.Dropped.Add($"The AI named a table that is not in the project: \"{Str(t, "object")}\"."); continue; }
            switch (kind)
            {
                case "clean": plan.Clean = true; break;
                case "dedupe": plan.Dedupe = true; if (o is not null) plan.DedupeObject = o.Source.ObjectPath; break;
                case "filter":
                    if (o is null) { plan.Dropped.Add("A filter without a table was ignored."); break; }
                    var c = Col(o, Str(t, "column"));
                    var op = Str(t, "operator").Trim().ToLowerInvariant();
                    var values = Arr(t, "values").Select(v => v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString()).Where(v => v.Length <= 100).Take(20).ToList();
                    if (c is null) { plan.Dropped.Add($"A filter on \"{Str(t, "column")}\" was ignored: {o.Source.Name} has no such column."); break; }
                    if (!Operators.Contains(op)) { plan.Dropped.Add($"A filter with operator \"{op}\" was ignored (allowed: {string.Join(", ", Operators)})."); break; }
                    if (op is not ("is null" or "is not null") && values.Count == 0) { plan.Dropped.Add($"A filter on {c} without a value was ignored."); break; }
                    Use(o);
                    plan.Filters.Add(new GuidedFilter { Object = o.Source.ObjectPath, Column = c, Operator = op, Values = values, Reason = Text.Clean(Str(t, "reason")) });
                    break;
                default: if (kind.Length > 0) plan.Dropped.Add($"A \"{kind}\" step was ignored: only clean, dedupe and filter can be planned here."); break;
            }
        }
        if (root.TryGetProperty("destination", out var dest) && dest.ValueKind == JsonValueKind.Object)
        {
            var dn = Str(dest, "connection");
            if (dn.Length > 0)
            {
                plan.DestinationName = dn;
                plan.Destination = destinations.FirstOrDefault(d => d.Name.Equals(dn, StringComparison.OrdinalIgnoreCase));
                if (plan.Destination is null) plan.Dropped.Add($"No destination connection is named \"{dn}\".");
            }
            var schema = Str(dest, "schema");
            if (Regex.IsMatch(schema, @"^[A-Za-z_][A-Za-z0-9_]{0,63}$")) plan.Schema = schema;
            plan.WriteMode = Str(dest, "write_mode").ToLowerInvariant() switch { "upsert" => "Upsert", "replace" => "Replace", "append" => "Append", _ => null };
        }
        if (root.TryGetProperty("incremental", out var inc) && inc.ValueKind == JsonValueKind.Object) plan.Incremental = Ref(inc, what: "date column");
        if (root.TryGetProperty("schedule", out var sch) && sch.ValueKind == JsonValueKind.Object)
        {
            plan.Refresh = Str(sch, "refresh").ToLowerInvariant() switch { "nightly" or "daily" => GuidedRefresh.Nightly, "weekly" => GuidedRefresh.Weekly, "hourly" => GuidedRefresh.Hourly, _ => GuidedRefresh.None };
            var time = Str(sch, "time");
            if (Regex.IsMatch(time, @"^([01]?\d|2[0-3]):[0-5]\d$")) plan.RefreshTime = time.PadLeft(5, '0');
        }
        foreach (var q in Arr(root, "quality_rules"))
        {
            var r = Ref(q);
            var rule = Str(q, "rule").ToLowerInvariant();
            if (r is null) continue;
            if (rule is not ("not_null" or "unique")) { plan.Dropped.Add($"A \"{rule}\" quality rule was ignored (allowed: not_null, unique)."); continue; }
            var dot = r.LastIndexOf('.');
            plan.Rules.Add((r[..dot], r[(dot + 1)..], rule));
        }
        plan.Warehouse = root.TryGetProperty("warehouse", out var wh) && wh.ValueKind == JsonValueKind.True;
        plan.Questions = Arr(root, "questions").Where(q => q.ValueKind == JsonValueKind.String).Select(q => Text.Clean(q.GetString())).Where(q => q.Length is > 3 and < 300).Take(5).ToList();
        plan.Dropped = plan.Dropped.Distinct().ToList();
        return plan;
    }

    /// <summary>Puts a validated AI plan into the draft's intent, so the same planner, preview and approvals follow.</summary>
    public static void Apply(GuidedAiPlan plan, GuidedDraft d)
    {
        var i = d.Intent;
        i.Planner = "ai";
        i.Language = plan.Language;
        i.Objective = plan.Objective;
        if (plan.Measures.Count > 0) { i.MeasureColumns = plan.Measures; i.Aggregate = true; foreach (var m in plan.Measures) { var w = m[(m.LastIndexOf('.') + 1)..].ToLowerInvariant(); if (!i.MeasureWords.Contains(w)) i.MeasureWords.Add(w); } }
        if (plan.Period is not null) { i.Period = plan.Period; i.Aggregate = true; }
        if (plan.GroupBy.Count > 0) { i.GroupColumns = plan.GroupBy; i.Aggregate = true; }
        i.RelationshipHints = plan.Relationships;
        i.Join |= plan.Relationships.Count > 0 || plan.Sources.Count > 1;
        i.Clean |= plan.Clean;
        i.Dedupe |= plan.Dedupe;
        if (plan.DedupeObject is not null) i.DedupeWord = GuidedPlanner.Stem(plan.DedupeObject.Split('.').Last()).ToLowerInvariant();
        i.Filters = plan.Filters;
        if (plan.WriteMode is not null) i.WriteMode = plan.WriteMode;
        if (plan.Incremental is not null) { i.IncrementalColumn = plan.Incremental; i.Incremental = true; }
        if (plan.Refresh != GuidedRefresh.None) i.Refresh = plan.Refresh;
        if (plan.RefreshTime is not null) i.RefreshTime = plan.RefreshTime;
        i.Warehouse |= plan.Warehouse;
        if (plan.DestinationName is not null) i.DestinationWord = plan.DestinationName;
        i.Validate |= plan.Rules.Count > 0;
        foreach (var s in plan.Sources) if (!d.Sources.Any(x => x.ConnectionId == s.ConnectionId && x.ObjectPath == s.ObjectPath)) d.Sources.Add(s);
        d.Dropped = plan.Dropped;
        foreach (var q in plan.Questions) d.Questions.Add(q);
    }
}

/// <summary>
/// Questions the data forces: which amount when several columns fit the figure, whether to drop cancelled rows when a status
/// column holds such values, which identifier when two column pairs could join the same tables. Each option is a real column,
/// value or relationship. Pure: computed from profiles, metadata and the draft's answers.
/// </summary>
public static class GuidedQuestions
{
    public static List<GuidedQuestion> Compute(GuidedDraft d, IReadOnlyList<GuidedPlanner.SourceInfo> sources, IReadOnlyList<GuidedTerm> terms)
    {
        var list = new List<GuidedQuestion>();
        var i = d.Intent;
        var fact = sources.Count == 0 ? null : GuidedPlanner.PickFact(d, sources);
        // Which figure: only when the request named one, no exact column was chosen yet and more than one column fits it.
        if (fact is not null && i.Aggregate && i.MeasureColumns.Count == 0)
        {
            var numeric = fact.Columns.Where(c => c.Include && c.TargetType.Type is CanonicalType.Decimal or CanonicalType.Double or CanonicalType.Int32 or CanonicalType.Int64).Select(c => c.SourceName).ToList();
            foreach (var w in i.MeasureWords.Take(2))
            {
                if (terms.Any(t => t.Kind == "Measure" && t.Term.Equals(w, StringComparison.OrdinalIgnoreCase))) continue;
                var cands = GuidedLexicon.MeasureCandidates(w, numeric);
                if (cands.Count > 1)
                    list.Add(new GuidedQuestion
                    {
                        Id = $"measure:{w}", Kind = "measure", Subject = fact.Source.ObjectPath, Column = w, CanRemember = true,
                        Text = $"Which {w} should be used: {string.Join(" or ", cands.Take(4))}?", Options = cands.Take(4).ToList(),
                    });
            }
        }
        // Cancelled rows: only when the profile actually saw such values in a status column.
        foreach (var s in sources)
        {
            var prof = s.Profile;
            if (prof is null) continue;
            foreach (var c in prof.Columns.Where(c => GuidedLexicon.StatusColumn.IsMatch(c.Name) && !c.Is(ColumnFlags.Sensitive)))
            {
                var hits = c.TopValues.Where(v => GuidedLexicon.CancelValue.IsMatch(v.Value.Trim())).ToList();
                if (hits.Count == 0) continue;
                // The request (or a business rule) already decided about this column: nothing to ask.
                if (i.Filters.Any(f => f.Column.Equals(c.Name, StringComparison.OrdinalIgnoreCase) && GuidedPlanner.Same(f.Object, s.Source))) break;
                var label = string.Join(", ", hits.Select(h => $"\"{h.Value}\" ({h.Count:N0} rows)"));
                list.Add(new GuidedQuestion
                {
                    Id = $"exclude:{s.Source.ObjectPath}.{c.Name}", Kind = "exclude", Subject = s.Source.ObjectPath, Column = c.Name,
                    Text = $"Should {string.Join(" / ", hits.Select(h => h.Value))} rows of {s.Source.Name} be excluded? The profile found {label}.",
                    Options = ["Exclude them", "Keep them"], CanRemember = true, Values = hits.Select(h => h.Value).ToList(),
                });
                break;
            }
        }
        // Which identifier: two or more undecided column pairs between the same two tables.
        foreach (var g in d.Relationships.Where(r => r.Status != "Rejected").GroupBy(r => string.Join("|", new[] { r.FromObject, r.ToObject }.Order(StringComparer.OrdinalIgnoreCase))).Where(g => g.Count() > 1))
        {
            if (g.Count(r => r.Status == "Accepted") == 1 && g.All(r => r.Status != "Proposed")) continue;
            var first = g.First();
            list.Add(new GuidedQuestion
            {
                Id = $"key:{g.Key}", Kind = "key", Subject = g.Key,
                Text = $"Which identifier should connect {GuidedPlanner.Stem(first.FromObject)} and {GuidedPlanner.Stem(first.ToObject)}?",
                Options = g.Select(r => $"{GuidedPlanner.Stem(r.FromObject)}.{r.FromColumn} → {GuidedPlanner.Stem(r.ToObject)}.{r.ToColumn}").ToList(),
            });
        }
        // Keep earlier answers.
        foreach (var q in list)
            if (d.Clarifications.FirstOrDefault(x => x.Id == q.Id) is { Answer: { } a } old && q.Options.Contains(a)) { q.Answer = a; q.Remember = old.Remember; }
        // A question the person answered stays (with its answer) even if the data no longer raises it, so the plan can explain itself.
        foreach (var old in d.Clarifications.Where(x => x.Answer is not null && list.All(q => q.Id != x.Id) && x.Kind is "write")) list.Add(old);
        return list;
    }
}
