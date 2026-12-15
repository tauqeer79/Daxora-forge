using System.Diagnostics;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using DataEngineering.Connectors.Data;
using Oracle.ManagedDataAccess.Client;

namespace DataEngineering.Connectors.Oracle;

public sealed partial class OracleConnector : IConnector, ISourceConnector, ITargetConnector, ISourceStatistics, IFencedTarget
{
    public const string Key = "oracle";

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "Oracle", "Database", ConnectionRole.Both,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.IncrementalRead
            | ConnectorCapabilities.Query | ConnectorCapabilities.Pushdown
            | ConnectorCapabilities.Write | ConnectorCapabilities.BulkWrite | ConnectorCapabilities.Upsert | ConnectorCapabilities.Transactions | ConnectorCapabilities.Delete | ConnectorCapabilities.Cdc,
        [
            new("host", "Host", FieldKind.Text, Required: true, Placeholder: "oradb01.corp.local"),
            new("port", "Port", FieldKind.Number, Default: "1521"),
            new("database", "Service name", FieldKind.Text, Required: true, Placeholder: "ORCLPDB1"),
            new("username", "Username", FieldKind.Text, Required: true),
            new("secret", "Password", FieldKind.Secret, Required: true),
            new("schemaFilter", "Schemas to discover", FieldKind.Text,
                Placeholder: "SALES, FINANCE", Help: "Comma separated. Blank lists every non-Oracle-maintained schema you can see."),
        ],
        [],
        "Oracle Database 12c or later through the managed ODP.NET driver (no Oracle client install). Writes use array binding; upsert uses MERGE.");

    public string NativeTypeFor(ColumnType type) => Sql.OracleDialect.Instance.Ddl(type);

    /// <summary>Destination: the schema field is the owning schema (user); tables are created with quoted names as designed.</summary>
    public bool Fences => true;

    public async Task<LedgerState> ReadLedgerAsync(ConnectorContext context, string schema, string table, CommitFence fence, CancellationToken ct)
    {
        await using var db = new OracleConnection(BuildConnectionString(context));
        await db.OpenAsync(ct);
        return await Sql.CommitLedger.For(Sql.OracleDialect.Instance, schema).ReadAsync(db, fence.KeyFor(schema, table), fence.LoadKey, (int)Math.Max(30, context.Timeout.TotalSeconds), ct);
    }

    public Task<ITableWriter> OpenWriterAsync(ConnectorContext context, TargetTableSpec spec, CancellationToken ct) =>
        Task.FromResult<ITableWriter>(new Sql.AdoTableWriter(Sql.SqlDialect.LoadFactory("Oracle.ManagedDataAccess.Client.OracleClientFactory, Oracle.ManagedDataAccess"),
            BuildConnectionString(context), Sql.OracleDialect.Instance, spec));

    public static string BuildConnectionString(ConnectorContext c)
    {
        var b = new OracleConnectionStringBuilder();
        b["User Id"] = c.Get("username");
        b["Password"] = c.Secret ?? "";
        b["Data Source"] = $"{c.Get("host")}:{c.GetInt("port") ?? 1521}/{c.Get("database")}";
        b["Connection Timeout"] = (int)Math.Clamp(c.Timeout.TotalSeconds, 5, 120);
        return b.ConnectionString;
    }

    public async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await using var db = new OracleConnection(BuildConnectionString(context));
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT SYS_CONTEXT('USERENV','DB_NAME'), SYS_CONTEXT('USERENV','SESSION_USER') FROM DUAL";
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new(true, $"Connected to {r.GetString(0)} as {r.GetString(1)}.", db.ServerVersion, sw.Elapsed);
    }

    public async Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct)
    {
        var schemas = context.Get("schemaFilter")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.ToUpperInvariant())
            .ToList();

        await using var db = new OracleConnection(BuildConnectionString(context));
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();

        string ownerFilter;
        if (schemas.Count > 0)
        {
            // ODP.NET binds by position by default and the filter appears twice, so schema names are
            // validated against Oracle identifier rules and inlined as literals instead of bound.
            var bad = schemas.FirstOrDefault(s => !System.Text.RegularExpressions.Regex.IsMatch(s, "^[A-Z][A-Z0-9_$#]{0,127}$"));
            if (bad is not null)
                throw new ArgumentException($"'{bad}' is not a valid Oracle schema name.");
            ownerFilter = $"owner IN ({string.Join(",", schemas.Select(s => "'" + s + "'"))})";
        }
        else
        {
            ownerFilter = "owner IN (SELECT username FROM all_users WHERE oracle_maintained = 'N')";
        }

        cmd.CommandText = $"""
            SELECT owner, object_name, object_type, num_rows, cols FROM (
              SELECT t.owner, t.table_name AS object_name, 'Table' AS object_type, t.num_rows,
                     (SELECT COUNT(*) FROM all_tab_columns c WHERE c.owner = t.owner AND c.table_name = t.table_name) AS cols
              FROM all_tables t WHERE t.{ownerFilter} AND t.nested = 'NO' AND t.secondary = 'N'
              UNION ALL
              SELECT v.owner, v.view_name, 'View', NULL,
                     (SELECT COUNT(*) FROM all_tab_columns c WHERE c.owner = v.owner AND c.table_name = v.view_name)
              FROM all_views v WHERE v.{ownerFilter}
            ) ORDER BY owner, object_name
            FETCH FIRST {ConnectorLimits.MaxDiscoveredObjects + 1} ROWS ONLY
            """;
        cmd.CommandTimeout = (int)Math.Max(30, context.Timeout.TotalSeconds);

        var list = new List<CatalogObject>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var owner = r.GetString(0);
            var name = r.GetString(1);
            long? rows = r.IsDBNull(3) ? null : Convert.ToInt64(r.GetValue(3));
            list.Add(new($"{owner}.{name}", name, r.GetString(2), owner, rows, Convert.ToInt32(r.GetValue(4))));
        }
        var truncated = list.Count > ConnectorLimits.MaxDiscoveredObjects;
        if (truncated) list.RemoveAt(list.Count - 1);
        return new(list, truncated, "Row counts come from optimizer statistics (NUM_ROWS) and are blank for tables never analysed.");
    }

    public static string Quote(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier) || identifier.Length > 128 || identifier.Contains('"'))
            throw new ArgumentException($"'{identifier}' is not a valid Oracle identifier.");
        return "\"" + identifier + "\"";
    }

    public async Task<SourceStatistics> StatisticsAsync(ConnectorContext context, string objectPath, string? query, string? where, CancellationToken ct)
    {
        await using var db = new OracleConnection(BuildConnectionString(context));
        var (s, n) = query is null ? ConnectorExtensions.SplitObjectPath(objectPath) : (null, null);
        return await Sql.SourceStatisticsReaders.OracleAsync(db, s, n, query is null ? null : QueryGuard.Validate(query), where, (int)Math.Max(30, context.Timeout.TotalSeconds), ct);
    }

    public async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (options.ChangeTracking)
        {
            if (options.Query is not null) throw new NotSupportedException("Change capture reads a table, not a query.");
            var (owner, table) = ConnectorExtensions.SplitObjectPath(objectPath);
            return await OracleChangeCapture.OpenAsync(() => new OracleConnection(BuildConnectionString(context)), owner, table, options.ChangesSince,
                (int)Math.Max(30, context.Timeout.TotalSeconds), ct);
        }
        string from;
        if (options.Query is not null) from = $"({QueryGuard.Validate(options.Query)}) q";
        else
        {
            var (schema, name) = ConnectorExtensions.SplitObjectPath(objectPath);
            from = $"{Quote(schema)}.{Quote(name)}";
        }
        var where = new List<string>();
        (string, object)? prm = null;
        if (options.HasFilter)
        {
            where.Add($"{Quote(options.FilterColumn!)} > :wm");
            prm = ("wm", options.FilterAfter!);
        }
        if (!string.IsNullOrEmpty(options.Where)) where.Add(options.Where);
        var sql = $"SELECT * FROM {from}" + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")
                  + (options.HasFilter ? $" ORDER BY {Quote(options.FilterColumn!)}" : "");
        if (options.MaxRows is > 0) sql += $" FETCH FIRST {options.MaxRows.Value} ROWS ONLY";
        var reader = await AdoRowReader.OpenAsync(new OracleConnection(BuildConnectionString(context)), sql, (int)Math.Max(30, context.Timeout.TotalSeconds), ct, prm);
        reader.WherePushedDown = !string.IsNullOrEmpty(options.Where);
        return reader;
    }
}
