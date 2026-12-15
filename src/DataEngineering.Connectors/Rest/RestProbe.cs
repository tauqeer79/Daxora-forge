using System.Text.Json;
using DataEngineering.Connectors.Abstractions;

namespace DataEngineering.Connectors.Rest;

/// <summary>What one call to the API showed, and the settings that would load it.</summary>
public sealed record RestProbeResult(string Endpoint, string Url, string Format, string RecordsPath, int Records, IReadOnlyDictionary<string, string> Suggested,
    IReadOnlyList<SourceColumn> Columns, IReadOnlyList<object?[]> Sample, IReadOnlyList<string> Notes, string Raw);

/// <summary>
/// "Detect settings": calls the first page of an endpoint with the current settings and reads the answer: format, where
/// the records are, how it pages (Link header, next link, cursor, page or offset fields, "has more" and total-pages
/// fields), nested lists worth turning into rows, and the columns. Nothing is saved; the user applies the suggestions.
/// </summary>
public static class RestProbe
{
    private static readonly string[] NextKeys = ["next", "nextlink", "@odata.nextlink", "odata.nextlink", "next_page_url", "nexturl", "next_url", "nextpage", "next_page", "nextpageurl"];
    private static readonly string[] CursorKeys = ["next_cursor", "nextcursor", "cursor", "after", "next_token", "nexttoken", "nextpagetoken", "next_page_token", "continuation", "continuationtoken", "continuation_token", "scroll_id", "starting_after", "endcursor"];
    private static readonly string[] HasMoreKeys = ["has_more", "hasmore", "more", "has_next", "hasnext", "more_results", "hasnextpage", "has_next_page"];
    private static readonly string[] PageKeys = ["page", "current_page", "currentpage", "page_number", "pagenumber", "pageindex", "page_index"];
    private static readonly string[] TotalPagesKeys = ["total_pages", "totalpages", "last_page", "lastpage", "pages", "page_count", "pagecount", "num_pages"];
    private static readonly string[] SizeKeys = ["per_page", "perpage", "page_size", "pagesize", "limit", "size", "count_per_page"];
    private static readonly string[] OffsetKeys = ["offset", "skip", "start", "startindex", "start_index"];

    public static async Task<RestProbeResult> AnalyzeAsync(ConnectorContext context, string? endpoint, CancellationToken ct)
    {
        var s = RestConnector.Read(context);
        var first = s.Endpoints.First();
        var name = endpoint is not null && s.Endpoints.ContainsKey(endpoint) ? endpoint : first.Key;
        var path = s.Endpoints[name];
        using var http = await RestConnector.CreateClientAsync(context, s.Base, ct);
        // First page only: paging parameters as configured; nothing beyond one request.
        var url = RestConnector.Url(s, path, 0, null, null);
        var page = await RestConnector.FetchAsync(http, s, url, RestConnector.Body(s, 0, null, null), ct);
        var suggested = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var notes = new List<string>();
        if (s.Format == RestConnector.AutoFormat) suggested["format"] = page.Format;
        if (s.RecordsPath.Length == 0 && page.RecordsPath.Length > 0) suggested["recordsPath"] = page.RecordsPath;
        notes.Add(page.RecordsPath.Length == 0 ? $"The response itself holds {page.RawCount} record(s)." : $"{page.RawCount} record(s) found at '{page.RecordsPath}'.");

        // Paging: Link header first, then fields outside the records list.
        var fields = new List<(string Path, string Key, JsonElement Value)>();
        if (page.Root.ValueKind == JsonValueKind.Object) Collect(page.Root, "", page.RecordsPath, fields, 0);
        (string Path, JsonElement Value)? Find(string[] keys, Func<JsonElement, bool> ok) =>
            fields.Where(f => keys.Contains(f.Key.ToLowerInvariant()) && ok(f.Value)).OrderBy(f => f.Path.Length).Select(f => ((string, JsonElement)?)(f.Path, f.Value)).FirstOrDefault();
        static bool IsLink(JsonElement v) => v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } t && (t.Contains('/') || t.Contains('?'));
        static bool IsToken(JsonElement v) => v.ValueKind is JsonValueKind.String or JsonValueKind.Number && !IsLink(v) && v.ToString().Length > 0;
        var linkHref = fields.FirstOrDefault(f => f.Key.Equals("href", StringComparison.OrdinalIgnoreCase) && f.Path.Contains("next", StringComparison.OrdinalIgnoreCase) && IsLink(f.Value));
        if (page.LinkNext is not null)
        {
            suggested["paging"] = RestConnector.LinkHeader;
            notes.Add("Pages: the API sends a Link header with rel=\"next\".");
        }
        else if ((Find(NextKeys, IsLink)?.Path ?? linkHref.Path) is { } np)
        {
            suggested["paging"] = RestConnector.NextLink; suggested["nextPath"] = np;
            notes.Add($"Pages: follow the link at '{np}'.");
        }
        else if (Find(CursorKeys, IsToken) is { } cur)
        {
            var key = cur.Path.Split('.').Last().ToLowerInvariant();
            var param = key switch
            {
                "nextpagetoken" => "pageToken", "next_page_token" => "page_token", "after" or "endcursor" => "after", "starting_after" => "starting_after",
                "continuation" or "continuationtoken" or "continuation_token" => "continuation", "scroll_id" => "scroll_id", "next_token" or "nexttoken" => "next_token", _ => "cursor",
            };
            suggested["paging"] = RestConnector.Cursor; suggested["nextPath"] = cur.Path; suggested["pageParam"] = param;
            notes.Add($"Pages: cursor at '{cur.Path}', sent back as ?{param}=… (check the API documentation for the parameter name).");
        }
        else if (Find(PageKeys, v => v.ValueKind == JsonValueKind.Number) is { } pg)
        {
            suggested["paging"] = RestConnector.PageNumber; suggested["pageParam"] = pg.Path.Split('.').Last();
            suggested["firstPage"] = pg.Value.GetInt32() == 0 ? "0" : "1";
            if (Find(TotalPagesKeys, v => v.ValueKind == JsonValueKind.Number) is { } tp) suggested["totalPagesPath"] = tp.Path;
            notes.Add($"Pages: page number in '{pg.Path}'" + (suggested.ContainsKey("totalPagesPath") ? $", total pages in '{suggested["totalPagesPath"]}'." : "."));
        }
        else if (Find(OffsetKeys, v => v.ValueKind == JsonValueKind.Number) is { } off)
        {
            suggested["paging"] = RestConnector.OffsetLimit; suggested["pageParam"] = off.Path.Split('.').Last();
            notes.Add($"Pages: offset in '{off.Path}'.");
        }
        else if (s.Paging == RestConnector.NoPaging)
            notes.Add("No paging information in the response: one request returns everything (set Pagination if the API pages).");
        if (suggested.TryGetValue("paging", out var pagingMode) && pagingMode is RestConnector.PageNumber or RestConnector.OffsetLimit or RestConnector.Cursor
            && Find(SizeKeys, v => v.ValueKind == JsonValueKind.Number) is { } size)
        {
            suggested["sizeParam"] = size.Path.Split('.').Last();
            suggested["pageSize"] = Math.Clamp(size.Value.GetInt32(), 1, 10_000).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if (Find(HasMoreKeys, v => v.ValueKind is JsonValueKind.True or JsonValueKind.False) is { } more)
        {
            suggested["hasMorePath"] = more.Path;
            notes.Add($"Stops when '{more.Path}' is false.");
        }

        // Nested lists of objects in the records: candidates for one row per item.
        if (s.ExplodePath.Length == 0)
        {
            var lists = page.Records.Take(50).Where(r => r.ValueKind == JsonValueKind.Object)
                .SelectMany(r => r.EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.Array && x.Value.EnumerateArray().Any(i => i.ValueKind == JsonValueKind.Object)).Select(x => x.Name))
                .GroupBy(n => n).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
            if (lists.Count > 0) notes.Add($"Each record contains a list ({string.Join(", ", lists.Take(3))}). Set 'One row per item of' to {lists[0]} to load one row per item; otherwise it is kept as JSON text.");
        }
        var columns = RestConnector.InferColumns(page.Records.Take(RestConnector.SchemaSampleRecords).ToList(), s.FlattenDepth);
        var dates = columns.Where(c => System.Text.RegularExpressions.Regex.IsMatch(c.Name, "(updated|modified|changed)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Select(c => c.Name).ToList();
        if (dates.Count > 0 && s.SinceParam.Length == 0)
            notes.Add($"'{dates[0]}' looks like a last-changed field: if the API can filter on it (e.g. ?updated_since=), set 'Incremental parameter' for incremental loads.");
        var sample = page.Records.Take(5).Select(r =>
        {
            var flat = new Dictionary<string, JsonElement>();
            if (r.ValueKind == JsonValueKind.Object) RestConnector.Flatten(r, "", flat, 0, s.FlattenDepth); else flat["value"] = r;
            return columns.Select(c => flat.TryGetValue(c.Name, out var v) ? RestConnector.Value(v, c) : null).ToArray();
        }).ToList();
        var raw = JsonSerializer.Serialize(page.Root, new JsonSerializerOptions { WriteIndented = true });
        return new(name, RestConnector.Redact(new Uri(s.Base, url).ToString(), context), page.Format, page.RecordsPath, page.RawCount, suggested, columns, sample, notes,
            raw.Length > 3000 ? raw[..3000] + "\n…" : raw);
    }

    private static void Collect(JsonElement e, string prefix, string recordsPath, List<(string, string, JsonElement)> into, int depth)
    {
        if (depth > 3) return;
        foreach (var p in e.EnumerateObject())
        {
            var path = prefix.Length == 0 ? p.Name : $"{prefix}.{p.Name}";
            if (path == recordsPath) continue;
            into.Add((path, p.Name, p.Value));
            if (p.Value.ValueKind == JsonValueKind.Object) Collect(p.Value, path, recordsPath, into, depth + 1);
        }
    }
}
