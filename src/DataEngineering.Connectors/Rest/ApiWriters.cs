using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Rest;

/// <summary>
/// Loads rows into a business application through its batch API ("reverse ETL"). Applications have no transaction across
/// requests: records the application accepted stay even if a later batch fails. Rejected records are counted; more than
/// the connection allows fails the load and names the first problems.
/// </summary>
public abstract class ApiTableWriter(TargetTableSpec spec, int maxFailures) : ITableWriter
{
    protected TargetTableSpec Spec { get; } = spec;
    protected abstract int BatchSize { get; }
    private readonly List<object?[]> _buffer = [];
    private readonly List<string> _errors = [];
    private long _inserted, _updated, _failed;

    public abstract Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct);

    /// <summary>Sends one batch; returns the records created and updated, and a message per rejected record.</summary>
    protected abstract Task<(long Inserted, long Updated, List<string> Rejected)> SendAsync(IReadOnlyList<object?[]> rows, CancellationToken ct);

    public async Task WriteBatchAsync(IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        _buffer.AddRange(rows);
        while (_buffer.Count >= BatchSize)
        {
            var batch = _buffer.Take(BatchSize).ToList();
            _buffer.RemoveRange(0, BatchSize);
            await FlushAsync(batch, ct);
        }
    }

    private async Task FlushAsync(IReadOnlyList<object?[]> batch, CancellationToken ct)
    {
        if (batch.Count == 0) return;
        var (ins, upd, rejected) = await SendAsync(batch, ct);
        _inserted += ins; _updated += upd; _failed += rejected.Count;
        foreach (var r in rejected.Take(Math.Max(0, 10 - _errors.Count))) _errors.Add(r);
        if (_failed > maxFailures)
            throw new InvalidOperationException($"{_failed} record(s) were rejected (the connection allows {maxFailures}); {_inserted + _updated} were accepted before the load stopped and stay. First problems: " + string.Join(" | ", _errors));
    }

    public async Task<WriteSummary> CompleteAsync(CancellationToken ct)
    {
        await FlushAsync(_buffer.ToList(), ct);
        _buffer.Clear();
        return new WriteSummary(_inserted, _updated);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    protected void RequireMode(string app)
    {
        if (Spec.WriteMode is WriteMode.Replace or WriteMode.Recreate)
            throw new InvalidOperationException($"{app} records cannot be replaced wholesale. Use Upsert (with the matching key) or Append (create new records).");
        if (Spec.WriteMode == WriteMode.Upsert && Spec.KeyColumns is not { Count: 1 })
            throw new InvalidOperationException($"Upsert into {app} needs exactly one key column: the field records are matched on.");
    }

    protected string? Key => Spec.WriteMode == WriteMode.Upsert ? Spec.KeyColumns![0] : null;

    protected static string Iso(object v) => v switch
    {
        DateTimeOffset o => o.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
        DateTime d => DateTime.SpecifyKind(d, d.Kind == DateTimeKind.Local ? DateTimeKind.Local : DateTimeKind.Utc).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>
    /// Sends JSON with the engine's retry rules, honouring Retry-After: 429 (the server did not process it) is always retried;
    /// 5xx only when the request is idempotent. A create (POST) that fails with 5xx may already have been applied, so it is
    /// not sent again: the error is returned and the run fails without an automatic retry, so no record is created twice.
    /// </summary>
    public static async Task<(int Status, JsonElement Body)> SendJsonAsync(HttpClient http, HttpMethod method, string url, JsonNode? body, CancellationToken ct, int maxRetries = 5, bool idempotent = true)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(method, url);
            if (body is not null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var resp = await http.SendAsync(req, ct);
            var status = (int)resp.StatusCode;
            if ((status == 429 || (status >= 500 && idempotent)) && attempt < maxRetries)
            {
                var wait = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(Math.Pow(2, attempt));
                await Task.Delay(wait > TimeSpan.FromMinutes(2) ? TimeSpan.FromMinutes(2) : wait, ct);
                continue;
            }
            var text = await resp.Content.ReadAsStringAsync(ct);
            JsonElement parsed;
            try { parsed = text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone(); }
            catch (JsonException) { parsed = JsonDocument.Parse(JsonSerializer.Serialize(text)).RootElement.Clone(); }
            if (status is 401 or 403) throw new InvalidOperationException($"The application refused the request ({status}): check the credentials and their permissions. {Clip(text)}");
            return (status, parsed);
        }
    }

    protected static string Clip(string t) => t.Length > 300 ? t[..300] + "…" : t;
}

public sealed partial class SalesforceConnector : ITargetConnector
{
    public string NativeTypeFor(ColumnType type) => type.Type switch
    {
        CanonicalType.Int32 or CanonicalType.Int64 => "Number(18, 0)",
        CanonicalType.Decimal or CanonicalType.Double => "Number / Currency",
        CanonicalType.Boolean => "Checkbox",
        CanonicalType.Date => "Date",
        CanonicalType.DateTime or CanonicalType.DateTimeOffset => "Date/Time",
        _ => "Text",
    };

    public Task<ITableWriter> OpenWriterAsync(ConnectorContext context, TargetTableSpec spec, CancellationToken ct) =>
        Task.FromResult<ITableWriter>(new Writer(this, context, spec));

    /// <summary>sObject Collections: upsert on an external ID field (PATCH …/composite/sobjects/{object}/{field}) or create, 200 records per request, allOrNone off.</summary>
    private sealed class Writer(SalesforceConnector sf, ConnectorContext c, TargetTableSpec spec) : ApiTableWriter(spec, Math.Max(0, c.GetInt("maxFailures") ?? 0))
    {
        protected override int BatchSize => 200;
        private HttpClient? _http;
        private string _v = "", _obj = "";
        private readonly Dictionary<string, string> _apiNames = new(StringComparer.OrdinalIgnoreCase);

        public override async Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct)
        {
            RequireMode("Salesforce");
            _v = Version(c);
            _obj = Spec.Table;
            if (!System.Text.RegularExpressions.Regex.IsMatch(_obj, "^[A-Za-z][A-Za-z0-9_]{0,79}$")) throw new InvalidOperationException($"'{_obj}' is not a Salesforce object API name.");
            var inner = Inner(c, sf.Common(c, _obj, "x"));
            _http = await RestConnector.CreateClientAsync(inner, new Uri(inner.Get("baseUrl")), ct);
            var (status, describe) = await SendJsonAsync(_http, HttpMethod.Get, $"services/data/v{_v}/sobjects/{_obj}/describe", null, ct);
            if (status != 200) throw new InvalidOperationException($"Salesforce could not describe {_obj} ({status}): {Clip(describe.ToString())}");
            var fields = describe.GetProperty("fields").EnumerateArray().ToDictionary(f => f.GetProperty("name").GetString()!, f => f, StringComparer.OrdinalIgnoreCase);
            var problems = new List<string>();
            foreach (var col in Spec.Columns)
            {
                if (!fields.TryGetValue(col.Name, out var f)) { problems.Add($"{col.Name} is not a field of {_obj}"); continue; }
                _apiNames[col.Name] = f.GetProperty("name").GetString()!;
                var isKey = Key?.Equals(col.Name, StringComparison.OrdinalIgnoreCase) == true;
                if (isKey && !(f.GetProperty("externalId").GetBoolean() || f.GetProperty("idLookup").GetBoolean()))
                    problems.Add($"{col.Name} cannot match records: mark it as an External ID in Salesforce, or use Id");
                else if (!isKey && !f.GetProperty("createable").GetBoolean() && !f.GetProperty("updateable").GetBoolean())
                    problems.Add($"{col.Name} is read-only in Salesforce");
            }
            if (problems.Count > 0) throw new InvalidOperationException("The mapping does not fit Salesforce: " + string.Join("; ", problems) + ".");
            return [Key is { } k
                ? $"Salesforce: upserting {_obj} records on {_apiNames[k]} in batches of 200. Salesforce has no transaction across batches: records accepted before a failure stay."
                : $"Salesforce: creating {_obj} records in batches of 200. Salesforce has no transaction across batches: records accepted before a failure stay."];
        }

        /// <summary>A record as Salesforce's JSON expects (dates as ISO text; empty values clear the field).</summary>
        public static JsonObject Record(string obj, IReadOnlyList<TargetColumn> cols, IReadOnlyDictionary<string, string> apiNames, object?[] row)
        {
            var rec = new JsonObject { ["attributes"] = new JsonObject { ["type"] = obj } };
            for (var i = 0; i < cols.Count; i++)
            {
                var v = row[i];
                rec[apiNames.TryGetValue(cols[i].Name, out var n) ? n : cols[i].Name] = v switch
                {
                    null => null,
                    DateTime d when cols[i].Type.Type == CanonicalType.Date => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    DateTime or DateTimeOffset => Iso(v),
                    bool b => b,
                    int or long or short or byte => JsonValue.Create(Convert.ToInt64(v, CultureInfo.InvariantCulture)),
                    decimal m => m,
                    double x => x,
                    float x => x,
                    byte[] bytes => Convert.ToBase64String(bytes),
                    _ => Convert.ToString(v, CultureInfo.InvariantCulture),
                };
            }
            return rec;
        }

        protected override async Task<(long Inserted, long Updated, List<string> Rejected)> SendAsync(IReadOnlyList<object?[]> rows, CancellationToken ct)
        {
            var body = new JsonObject { ["allOrNone"] = false, ["records"] = new JsonArray(rows.Select(r => (JsonNode)Record(_obj, Spec.Columns, _apiNames, r)).ToArray()) };
            var (status, res) = Key is { } k
                ? await SendJsonAsync(_http!, HttpMethod.Patch, $"services/data/v{_v}/composite/sobjects/{_obj}/{_apiNames[k]}", body, ct)
                : await SendJsonAsync(_http!, HttpMethod.Post, $"services/data/v{_v}/composite/sobjects", body, ct, idempotent: false);
            if (status is < 200 or >= 300 || res.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException($"Salesforce refused the batch ({status}): {Clip(res.ToString())}");
            long ins = 0, upd = 0;
            var rejected = new List<string>();
            var i = 0;
            foreach (var r in res.EnumerateArray())
            {
                if (r.GetProperty("success").GetBoolean()) { if (Key is null || r.TryGetProperty("created", out var cr) && cr.GetBoolean()) ins++; else upd++; }
                else
                {
                    var errs = r.TryGetProperty("errors", out var e) ? string.Join("; ", e.EnumerateArray().Select(x => x.TryGetProperty("message", out var m) ? m.GetString() : x.ToString())) : "rejected";
                    var keyText = Key is { } kk ? $"{kk}={Convert.ToString(rows[i][Spec.Columns.ToList().FindIndex(cc => cc.Name.Equals(kk, StringComparison.OrdinalIgnoreCase))], CultureInfo.InvariantCulture)}" : $"row {i + 1} of the batch";
                    rejected.Add($"{keyText}: {errs}");
                }
                i++;
            }
            return (ins, upd, rejected);
        }
    }
}

public sealed partial class HubSpotConnector : ITargetConnector
{
    public string NativeTypeFor(ColumnType type) => type.Type switch
    {
        CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double => "number",
        CanonicalType.Boolean => "bool",
        CanonicalType.Date => "date",
        CanonicalType.DateTime or CanonicalType.DateTimeOffset => "datetime",
        _ => "string",
    };

    public Task<ITableWriter> OpenWriterAsync(ConnectorContext context, TargetTableSpec spec, CancellationToken ct) =>
        Task.FromResult<ITableWriter>(new Writer(context, spec));

    /// <summary>
    /// Batch upsert on a unique property (POST …/batch/upsert; contacts can use email) or batch create, 100 per request.
    /// HubSpot rejects a whole batch for one bad record, so a refused batch is retried record by record to keep the good ones.
    /// </summary>
    private sealed class Writer(ConnectorContext c, TargetTableSpec spec) : ApiTableWriter(spec, Math.Max(0, c.GetInt("maxFailures") ?? 0))
    {
        protected override int BatchSize => 100;
        private HttpClient? _http;
        private string _obj = "";

        public override async Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct)
        {
            RequireMode("HubSpot");
            _obj = Spec.Table;
            if (!System.Text.RegularExpressions.Regex.IsMatch(_obj, "^[A-Za-z][A-Za-z0-9_]{0,79}$")) throw new InvalidOperationException($"'{_obj}' is not a HubSpot object name.");
            var inner = Inner(c, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["baseUrl"] = ApiBase(c, "https://api.hubapi.com/"), ["auth"] = RestConnector.Bearer });
            _http = await RestConnector.CreateClientAsync(inner, new Uri(inner.Get("baseUrl")), ct);
            var (status, props) = await SendJsonAsync(_http, HttpMethod.Get, $"crm/v3/properties/{_obj}", null, ct);
            if (status != 200) throw new InvalidOperationException($"HubSpot could not list the properties of {_obj} ({status}): {Clip(props.ToString())}");
            var all = props.GetProperty("results").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!, p => p, StringComparer.Ordinal);
            var problems = new List<string>();
            foreach (var col in Spec.Columns)
            {
                if (!all.TryGetValue(col.Name, out var p)) { problems.Add($"{col.Name} is not a property of {_obj} (names are case-sensitive)"); continue; }
                var readOnly = p.TryGetProperty("modificationMetadata", out var mm) && mm.TryGetProperty("readOnlyValue", out var ro) && ro.GetBoolean();
                var unique = p.TryGetProperty("hasUniqueValue", out var u) && u.GetBoolean() || _obj == "contacts" && col.Name == "email";
                if (Key == col.Name && !unique) problems.Add($"{col.Name} cannot match records: upsert needs a unique-value property (contacts: email)");
                else if (Key != col.Name && readOnly) problems.Add($"{col.Name} is read-only in HubSpot");
            }
            if (problems.Count > 0) throw new InvalidOperationException("The mapping does not fit HubSpot: " + string.Join("; ", problems) + ".");
            return [Key is { } k
                ? $"HubSpot: upserting {_obj} on {k} in batches of 100. HubSpot has no transaction across batches: records accepted before a failure stay."
                : $"HubSpot: creating {_obj} in batches of 100. HubSpot has no transaction across batches: records accepted before a failure stay."];
        }

        /// <summary>HubSpot properties are text: dates as ISO dates, date-times in UTC, booleans as true/false, empty clears.</summary>
        public static JsonObject Properties(IReadOnlyList<TargetColumn> cols, object?[] row, string? skip = null)
        {
            var o = new JsonObject();
            for (var i = 0; i < cols.Count; i++)
            {
                if (cols[i].Name == skip) continue;
                var v = row[i];
                o[cols[i].Name] = v switch
                {
                    null => "",
                    DateTime d when cols[i].Type.Type == CanonicalType.Date => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    DateTime or DateTimeOffset => Iso(v),
                    bool b => b ? "true" : "false",
                    _ => Convert.ToString(v, CultureInfo.InvariantCulture),
                };
            }
            return o;
        }

        protected override async Task<(long Inserted, long Updated, List<string> Rejected)> SendAsync(IReadOnlyList<object?[]> rows, CancellationToken ct)
        {
            var (status, res) = await PostAsync(rows, ct);
            if (status is 400 or 409 or 422 && rows.Count > 1)
            {
                // One bad record refuses the batch: send them one at a time to keep the good ones and name the bad.
                long ins = 0, upd = 0; var rejected = new List<string>();
                foreach (var row in rows)
                {
                    var (i, u, r) = await SendAsync([row], ct);
                    ins += i; upd += u; rejected.AddRange(r);
                }
                return (ins, upd, rejected);
            }
            if (status is 400 or 409 or 422)
                return (0, 0, [$"{Describe(rows[0])}: {(res.ValueKind == JsonValueKind.Object && res.TryGetProperty("message", out var m) ? m.GetString() : Clip(res.ToString()))}"]);
            if (status is < 200 or >= 300) throw new InvalidOperationException($"HubSpot refused the batch ({status}): {Clip(res.ToString())}");
            long created = 0, updated = 0;
            foreach (var r in res.GetProperty("results").EnumerateArray())
                if (Key is null || r.TryGetProperty("new", out var n) && n.GetBoolean()) created++; else updated++;
            var errors = res.TryGetProperty("errors", out var errs) ? errs.EnumerateArray().Select(e => e.TryGetProperty("message", out var em) ? em.GetString()! : e.ToString()).ToList() : [];
            return (created, updated, errors);
        }

        private string Describe(object?[] row) =>
            Key is { } k ? $"{k}={Convert.ToString(row[Spec.Columns.ToList().FindIndex(cc => cc.Name == k)], CultureInfo.InvariantCulture)}" : "a record";

        private Task<(int, JsonElement)> PostAsync(IReadOnlyList<object?[]> rows, CancellationToken ct)
        {
            var key = Key;
            var keyIdx = key is null ? -1 : Spec.Columns.ToList().FindIndex(cc => cc.Name == key);
            var inputs = new JsonArray(rows.Select(r => (JsonNode)(key is null
                ? new JsonObject { ["properties"] = Properties(Spec.Columns, r) }
                : new JsonObject { ["idProperty"] = key, ["id"] = Convert.ToString(r[keyIdx], CultureInfo.InvariantCulture), ["properties"] = Properties(Spec.Columns, r, key) })).ToArray());
            return SendJsonAsync(_http!, HttpMethod.Post, $"crm/v3/objects/{_obj}/batch/{(key is null ? "create" : "upsert")}", new JsonObject { ["inputs"] = inputs }, ct, idempotent: key is not null);
        }
    }
}
