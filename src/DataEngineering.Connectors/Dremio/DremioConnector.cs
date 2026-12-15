using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Dremio;

public sealed class DremioConnector : IConnector, ISourceConnector, ITargetConnector, IDeclaredSchemaSource
{
    public const string Key = "dremio";
    private const string Password = "Username and password";
    private const string Pat = "Personal access token";

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "Dremio", "Lakehouse", ConnectionRole.Both,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read
            | ConnectorCapabilities.Query | ConnectorCapabilities.IncrementalRead | ConnectorCapabilities.Write | ConnectorCapabilities.Upsert,
        [
            new("url", "Dremio URL", FieldKind.Url, Required: true, Placeholder: "https://dremio.corp.local:9047"),
            new("auth", "Authentication", FieldKind.Choice, Default: Password, Choices: [Password, Pat]),
            new("username", "Username", FieldKind.Text, Required: true, VisibleWhen: "auth=" + Password),
            new("secret", "Password or token", FieldKind.Secret, Required: true),
            new("schemaFilter", "Spaces or sources to discover", FieldKind.Text, Placeholder: "Lake, Finance",
                Help: "Comma separated top-level names. Blank lists everything you can see."),
        ],
        [],
        "Dremio Software or Cloud through the REST and SQL APIs. Writes go to Iceberg tables in a writable source (S3, ADLS, Nessie, Arctic).");

    public string NativeTypeFor(ColumnType t) => t.Type switch
    {
        CanonicalType.Int32 => "INT",
        CanonicalType.Int64 => "BIGINT",
        CanonicalType.Decimal => $"DECIMAL({Math.Clamp(t.Precision ?? 18, 1, 38)},{Math.Clamp(t.Scale ?? 2, 0, Math.Clamp(t.Precision ?? 18, 1, 38))})",
        CanonicalType.Double => "DOUBLE",
        CanonicalType.Boolean => "BOOLEAN",
        CanonicalType.Date => "DATE",
        CanonicalType.DateTime or CanonicalType.DateTimeOffset => "TIMESTAMP",
        CanonicalType.Binary => "VARBINARY",
        _ => "VARCHAR",
    };

    public Task<ITableWriter> OpenWriterAsync(ConnectorContext context, TargetTableSpec spec, CancellationToken ct) =>
        Task.FromResult<ITableWriter>(new DremioWriter(this, context, spec));

    public async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        using var http = await CreateClientAsync(context, ct);
        using var resp = await http.GetAsync("api/v3/catalog", ct);
        if (!resp.IsSuccessStatusCode)
            return new(false, $"Signed in, but the catalog API returned {(int)resp.StatusCode} {resp.ReasonPhrase}.", null, sw.Elapsed);
        var root = await resp.Content.ReadFromJsonAsync<JsonElement>(ct);
        var count = root.TryGetProperty("data", out var data) ? data.GetArrayLength() : 0;
        return new(true, $"Connected to Dremio; {count} top-level spaces and sources visible.", null, sw.Elapsed);
    }

    public async Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct)
    {
        var filters = context.Get("schemaFilter")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var where = "TABLE_SCHEMA <> 'INFORMATION_SCHEMA' AND TABLE_SCHEMA NOT LIKE 'sys%'";
        if (filters.Count > 0)
        {
            var parts = filters.Select(f =>
            {
                var lit = f.Replace("'", "''");
                return $"(TABLE_SCHEMA = '{lit}' OR TABLE_SCHEMA LIKE '{lit}.%')";
            });
            where += " AND (" + string.Join(" OR ", parts) + ")";
        }
        var sql = $"SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE FROM INFORMATION_SCHEMA.\"TABLES\" WHERE {where} ORDER BY TABLE_SCHEMA, TABLE_NAME LIMIT {ConnectorLimits.MaxDiscoveredObjects + 1}";

        using var http = await CreateClientAsync(context, ct);
        var rows = await RunSqlAsync(http, sql, context.Timeout, ct);
        var list = rows.Select(r =>
        {
            var schema = r.GetProperty("TABLE_SCHEMA").GetString() ?? "";
            var name = r.GetProperty("TABLE_NAME").GetString() ?? "";
            var type = r.GetProperty("TABLE_TYPE").GetString() ?? "";
            var kind = type.Contains("VIEW", StringComparison.OrdinalIgnoreCase) ? "View" : "Table";
            return new CatalogObject(ConnectorExtensions.JoinObjectPath(schema,name), name, kind, schema, null, null);
        }).ToList();
        var truncated = list.Count > ConnectorLimits.MaxDiscoveredObjects;
        if (truncated) list.RemoveAt(list.Count - 1);
        return new(list, truncated, "Dremio does not report row counts in INFORMATION_SCHEMA.");
    }

    public async Task<DeclaredSchema?> ReadDeclaredSchemaAsync(ConnectorContext context,string objectPath,CancellationToken ct)
    {
        // The discovery API exposes a dot-separated path; the prefix includes space and folders.
        var split = objectPath.LastIndexOf('.');
        if (split <= 0 || split == objectPath.Length-1) return null;
        var (schema,table) = DatasetParts(objectPath);
        var sql = $"""
            SELECT COLUMN_NAME, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, NUMERIC_PRECISION, NUMERIC_SCALE, IS_NULLABLE
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = {Literal(schema)} AND TABLE_NAME = {Literal(table)}
            ORDER BY ORDINAL_POSITION
            """;
        using var http = await CreateClientAsync(context,ct);
        var rows = await RunSqlAsync(http,sql,context.Timeout,ct);
        static int Numeric(JsonElement r,string field,int fallback=0) =>
            r.TryGetProperty(field,out var value) && int.TryParse(value.ToString(),out var number) ? number : fallback;
        return rows.Count==0 ? null : new(rows.Select(r=>new DeclaredColumn(r.GetProperty("COLUMN_NAME").GetString()!,
            r.GetProperty("DATA_TYPE").GetString()!,Numeric(r,"CHARACTER_MAXIMUM_LENGTH",-1),Numeric(r,"NUMERIC_PRECISION"),
            Numeric(r,"NUMERIC_SCALE"),r.GetProperty("IS_NULLABLE").GetString()!="NO")).ToList(),[],[]) { ConstraintCoverage=ConstraintCatalogCoverage.Unavailable };
    }
    internal static async Task<HttpClient> CreateClientAsync(ConnectorContext c, CancellationToken ct)
    {
        var url = c.Get("url");
        if (!Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var baseUri) || baseUri.Scheme is not ("http" or "https"))
            throw new ArgumentException("Dremio URL must be an absolute http or https address.");

        var http = new HttpClient { BaseAddress = baseUri, Timeout = c.Timeout };
        try
        {
            if (c.Get("auth", Password) == Pat)
            {
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", c.Secret);
                return http;
            }
            using var login = await http.PostAsJsonAsync("apiv2/login", new { userName = c.Get("username"), password = c.Secret }, ct);
            if (!login.IsSuccessStatusCode)
                throw new InvalidOperationException($"Dremio sign-in failed: {(int)login.StatusCode} {login.ReasonPhrase}.");
            var body = await login.Content.ReadFromJsonAsync<JsonElement>(ct);
            var token = body.GetProperty("token").GetString();
            http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "_dremio" + token);
            return http;
        }
        catch
        {
            http.Dispose();
            throw;
        }
    }

    /// <summary>Submits a SQL job and waits for it to finish; returns the job id and its row count.</summary>
    internal static async Task<(string JobId, long RowCount)> SubmitAndWaitAsync(HttpClient http, string sql, TimeSpan timeout, CancellationToken ct)
    {
        using var submit = await http.PostAsJsonAsync("api/v3/sql", new { sql }, ct);
        if (!submit.IsSuccessStatusCode)
            throw new InvalidOperationException($"Dremio refused the query: {(int)submit.StatusCode} {await submit.Content.ReadAsStringAsync(ct)}");
        var jobId = (await submit.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetString()!;

        var deadline = DateTimeOffset.UtcNow + timeout;
        var delay = TimeSpan.FromMilliseconds(250);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var job = await http.GetFromJsonAsync<JsonElement>($"api/v3/job/{jobId}", ct);
            var state = job.GetProperty("jobState").GetString();
            if (state == "COMPLETED")
                return (jobId, job.TryGetProperty("rowCount", out var rc) ? rc.GetInt64() : -1);
            if (state is "FAILED" or "CANCELED" or "CANCELLED")
            {
                var msg = job.TryGetProperty("errorMessage", out var e) ? e.GetString() : state;
                throw new InvalidOperationException($"Dremio job {jobId} {state}: {msg}");
            }
            if (DateTimeOffset.UtcNow > deadline)
            {
                await http.PostAsync($"api/v3/job/{jobId}/cancel", null, ct);
                throw new TimeoutException($"Dremio job {jobId} did not finish within {timeout.TotalSeconds:0} seconds.");
            }
            await Task.Delay(delay, ct);
            delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 2000));
        }
    }

    internal static async Task<List<JsonElement>> RunSqlAsync(HttpClient http, string sql, TimeSpan timeout, CancellationToken ct)
    {
        var (jobId, _) = await SubmitAndWaitAsync(http, sql, timeout, ct);
        var rows = new List<JsonElement>();
        await foreach (var page in PagesAsync(http, jobId, ct))
            foreach (var row in page.GetProperty("rows").EnumerateArray()) rows.Add(row.Clone());
        return rows;
    }

    /// <summary>Result pages of 500 rows (the REST API maximum). Arrow Flight is the faster path for very large reads.</summary>
    internal static async IAsyncEnumerable<JsonElement> PagesAsync(HttpClient http, string jobId, [EnumeratorCancellation] CancellationToken ct)
    {
        for (var offset = 0L; ; offset += 500)
        {
            var page = await http.GetFromJsonAsync<JsonElement>($"api/v3/job/{jobId}/results?offset={offset}&limit=500", ct);
            yield return page;
            var total = page.GetProperty("rowCount").GetInt64();
            if (offset + 500 >= total || page.GetProperty("rows").GetArrayLength() == 0) yield break;
        }
    }

    public static string QuotePath(string objectPath)
    {
        var dot = objectPath.LastIndexOf('.');
        if (dot <= 0) throw new ArgumentException($"'{objectPath}' is not a Dremio dataset path.");
        var (schema,table) = DatasetParts(objectPath);
        var parts = schema.Split('.').Append(table);
        return string.Join(".", parts.Select(Quote));
    }

    private static (string Schema,string Table) DatasetParts(string path)
    {
        if (path.StartsWith('[')) return ConnectorExtensions.SplitObjectPath(path);
        var dot=path.LastIndexOf('.');
        return (path[..dot],path[(dot+1)..]);
    }
    public static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    public static string Literal(object v) => v switch
    {
        bool b => b ? "TRUE" : "FALSE",
        DateTime d => $"TIMESTAMP '{d:yyyy-MM-dd HH:mm:ss.fff}'",
        DateTimeOffset o => $"TIMESTAMP '{o.UtcDateTime:yyyy-MM-dd HH:mm:ss.fff}'",
        int or long or decimal or double => Convert.ToString(v, CultureInfo.InvariantCulture)!,
        _ => "'" + (v.ToString() ?? "").Replace("'", "''") + "'"
    };

    public async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        var sql = $"SELECT * FROM {(options.Query is not null ? $"({QueryGuard.Validate(options.Query)}) q" : QuotePath(objectPath))}";
        if (options.HasFilter) sql += $" WHERE {Quote(options.FilterColumn!)} > {Literal(options.FilterAfter!)} ORDER BY {Quote(options.FilterColumn!)}";
        if (options.MaxRows is > 0) sql += $" LIMIT {options.MaxRows.Value}";
        var http = await CreateClientAsync(context, ct);
        try
        {
            var (jobId, _) = await SubmitAndWaitAsync(http, sql, context.Timeout < TimeSpan.FromMinutes(5) ? TimeSpan.FromMinutes(5) : context.Timeout, ct);
            var first = await http.GetFromJsonAsync<JsonElement>($"api/v3/job/{jobId}/results?offset=0&limit=1", ct);
            var columns = first.TryGetProperty("schema", out var schema)
                ? schema.EnumerateArray().Select(MapColumn).ToList()
                : [];
            return new DremioRowReader(http, jobId, columns, options.HasFilter);
        }
        catch
        {
            http.Dispose();
            throw;
        }
    }

    private static SourceColumn MapColumn(JsonElement f)
    {
        var name = f.GetProperty("name").GetString() ?? "";
        var t = f.GetProperty("type");
        var type = t.GetProperty("name").GetString()?.ToUpperInvariant() ?? "VARCHAR";
        int? Int(string p) => t.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        var ct = type switch
        {
            "INTEGER" or "INT" or "SMALLINT" or "TINYINT" => new ColumnType(CanonicalType.Int32),
            "BIGINT" => new ColumnType(CanonicalType.Int64),
            "DECIMAL" => new ColumnType(CanonicalType.Decimal, null, Int("precision") ?? 38, Int("scale") ?? 10),
            "DOUBLE" or "FLOAT" => new ColumnType(CanonicalType.Double),
            "BOOLEAN" => new ColumnType(CanonicalType.Boolean),
            "DATE" => new ColumnType(CanonicalType.Date),
            "TIMESTAMP" => new ColumnType(CanonicalType.DateTime),
            "VARBINARY" => new ColumnType(CanonicalType.Binary),
            _ => ColumnType.Text()
        };
        return new SourceColumn(name, ct, true, type, true);
    }
}

internal sealed class DremioRowReader(HttpClient http, string jobId, IReadOnlyList<SourceColumn> columns, bool filtered) : IRowReader
{
    public IReadOnlyList<SourceColumn> Columns { get; } = columns;
    public bool FilterPushedDown { get; } = filtered;

    public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var page in DremioConnector.PagesAsync(http, jobId, ct))
        {
            foreach (var row in page.GetProperty("rows").EnumerateArray())
            {
                var values = new object?[Columns.Count];
                for (var i = 0; i < Columns.Count; i++)
                    values[i] = row.TryGetProperty(Columns[i].Name, out var v) ? Convert(v, Columns[i].Type.Type) : null;
                yield return values;
            }
        }
    }

    private static object? Convert(JsonElement v, CanonicalType t)
    {
        if (v.ValueKind == JsonValueKind.Null) return null;
        var inv = CultureInfo.InvariantCulture;
        return t switch
        {
            CanonicalType.Int32 => v.GetInt32(),
            CanonicalType.Int64 => v.GetInt64(),
            CanonicalType.Decimal => v.ValueKind == JsonValueKind.String ? decimal.Parse(v.GetString()!, inv) : v.GetDecimal(),
            CanonicalType.Double => v.GetDouble(),
            CanonicalType.Boolean => v.GetBoolean(),
            CanonicalType.Date or CanonicalType.DateTime => DateTime.Parse(v.GetString()!, inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
            CanonicalType.Binary => System.Convert.FromBase64String(v.GetString()!),
            _ => v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()
        };
    }

    public ValueTask DisposeAsync()
    {
        http.Dispose();
        return ValueTask.CompletedTask;
    }
}


/// <summary>
/// Writes to a Dremio Iceberg table. Rows are first inserted into a staging table; only when every row is staged does
/// CompleteAsync change the target (INSERT, TRUNCATE + INSERT, CTAS or MERGE), then drops the stage. Dremio has no
/// multi-statement transactions, so the target is changed in one statement per write mode, never row by row.
/// </summary>
internal sealed class DremioWriter(DremioConnector owner, ConnectorContext context, TargetTableSpec spec) : ITableWriter
{
    private HttpClient? _http;
    private string _target = "", _stage = "";
    private bool _exists, _completed;
    private long _written, _seq;
    private const int RowsPerInsert = 500;
    private TimeSpan Timeout => TimeSpan.FromSeconds(Math.Max(300, spec.CommandTimeoutSeconds));

    private static string Path(string schema, string table) =>
        string.Join(".", schema.Split('.', StringSplitOptions.RemoveEmptyEntries).Append(table).Select(DremioConnector.Quote));

    private async Task RunAsync(string sql, CancellationToken ct) => await DremioConnector.SubmitAndWaitAsync(_http!, sql, Timeout, ct);

    public async Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(spec.Schema)) throw new ArgumentException("Set the schema to the Dremio space or source folder, e.g. lake.curated.");
        _http = await DremioConnector.CreateClientAsync(context, ct);
        _target = Path(spec.Schema, spec.Table);
        _stage = Path(spec.Schema, $"{spec.Table}__de_stage_{Guid.NewGuid():N}"[..Math.Min(spec.Table.Length + 22, 120)]);
        var sch = spec.Schema.Replace("'", "''"); var tbl = spec.Table.Replace("'", "''");
        var rows = await DremioConnector.RunSqlAsync(_http, $"SELECT COUNT(*) AS N FROM INFORMATION_SCHEMA.\"TABLES\" WHERE TABLE_SCHEMA = '{sch}' AND TABLE_NAME = '{tbl}'", Timeout, ct);
        _exists = rows.Count > 0 && rows[0].GetProperty("N").GetInt64() > 0;
        if (!_exists && !spec.CreateIfMissing && spec.WriteMode is not WriteMode.Recreate)
            throw new InvalidOperationException($"{_target} does not exist and 'create if missing' is off.");
        if (spec.WriteMode == WriteMode.Upsert && spec.KeyColumns is not { Count: > 0 }) throw new InvalidOperationException("Upsert needs key columns.");
        var cols = string.Join(", ", spec.Columns.Select(c => $"{DremioConnector.Quote(c.Name)} {owner.NativeTypeFor(c.Type)}").Append("\"__de_seq\" BIGINT"));
        await RunAsync($"CREATE TABLE {_stage} ({cols})", ct);
        return [$"Staging rows in {_stage}; {_target} {(_exists ? "exists" : "will be created")} and changes only after every row is staged ({spec.WriteMode})."];
    }

    public async Task WriteBatchAsync(IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        var cols = string.Join(", ", spec.Columns.Select(c => DremioConnector.Quote(c.Name)).Append("\"__de_seq\""));
        for (var i = 0; i < rows.Count; i += RowsPerInsert)
        {
            var values = rows.Skip(i).Take(RowsPerInsert).Select(r => "(" + string.Join(", ", r.Select((v, k) => Lit(v, spec.Columns[k].Type)).Append((++_seq).ToString())) + ")");
            await RunAsync($"INSERT INTO {_stage} ({cols}) VALUES {string.Join(", ", values)}", ct);
        }
        _written += rows.Count;
    }

    private string Lit(object? v, ColumnType t) => v is null ? $"CAST(NULL AS {owner.NativeTypeFor(t)})" : v switch
    {
        DateTime d when t.Type == CanonicalType.Date => $"DATE '{d:yyyy-MM-dd}'",
        Guid g => DremioConnector.Literal(g.ToString()),
        byte[] => throw new NotSupportedException("Binary columns cannot be written to Dremio through the SQL API."),
        _ => DremioConnector.Literal(v),
    };

    public async Task<WriteSummary> CompleteAsync(CancellationToken ct)
    {
        var cols = string.Join(", ", spec.Columns.Select(c => DremioConnector.Quote(c.Name)));
        var summary = new WriteSummary(_written, 0);
        if (!_exists || spec.WriteMode == WriteMode.Recreate)
        {
            if (_exists) await RunAsync($"DROP TABLE {_target}", ct);
            await RunAsync($"CREATE TABLE {_target} AS SELECT {cols} FROM {_stage}", ct);
        }
        else switch (spec.WriteMode)
        {
            case WriteMode.Replace:
                await RunAsync($"TRUNCATE TABLE {_target}", ct);
                await RunAsync($"INSERT INTO {_target} ({cols}) SELECT {cols} FROM {_stage}", ct);
                break;
            case WriteMode.Upsert:
            {
                var keys = spec.KeyColumns!;
                var k = string.Join(", ", keys.Select(DremioConnector.Quote));
                var on = string.Join(" AND ", keys.Select(x => $"t.{DremioConnector.Quote(x)} = s.{DremioConnector.Quote(x)}"));
                var set = spec.Columns.Where(c => !keys.Contains(c.Name, StringComparer.OrdinalIgnoreCase)).Select(c => $"{DremioConnector.Quote(c.Name)} = s.{DremioConnector.Quote(c.Name)}").ToList();
                var src = $"(SELECT {cols} FROM (SELECT *, ROW_NUMBER() OVER (PARTITION BY {k} ORDER BY \"__de_seq\" DESC) AS \"__de_rn\" FROM {_stage}) x WHERE \"__de_rn\" = 1)";
                await RunAsync($"MERGE INTO {_target} AS t USING {src} AS s ON ({on})"
                    + (set.Count > 0 ? $" WHEN MATCHED THEN UPDATE SET {string.Join(", ", set)}" : "")
                    + $" WHEN NOT MATCHED THEN INSERT ({cols}) VALUES ({string.Join(", ", spec.Columns.Select(c => "s." + DremioConnector.Quote(c.Name)))})", ct);
                break;
            }
            default:
                await RunAsync($"INSERT INTO {_target} ({cols}) SELECT {cols} FROM {_stage}", ct);
                break;
        }
        _completed = true;
        await DropStageAsync(ct);
        return summary;
    }

    private async Task DropStageAsync(CancellationToken ct)
    {
        try { if (_http is not null && _stage.Length > 0) await RunAsync($"DROP TABLE IF EXISTS {_stage}", ct); } catch { /* left for the administrator; named __de_stage_ */ }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_completed) await DropStageAsync(CancellationToken.None);
        _http?.Dispose();
    }
}
