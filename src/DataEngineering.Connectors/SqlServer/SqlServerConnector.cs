using System.Diagnostics;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using DataEngineering.Connectors.Data;
using Microsoft.Data.SqlClient;

namespace DataEngineering.Connectors.SqlServer;

public sealed partial class SqlServerConnector : IDeclaredSchemaSource, IConnector, ISourceConnector, ITargetConnector, ISourceStatistics, IFencedTarget
{
    public const string Key = "sqlserver";
    private const string SqlLogin = "SQL Login";
    private const string Integrated = "Windows Integrated";

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "SQL Server", "Database", ConnectionRole.Both,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read
            | ConnectorCapabilities.Write | ConnectorCapabilities.BulkWrite | ConnectorCapabilities.Transactions
            | ConnectorCapabilities.IncrementalRead | ConnectorCapabilities.Upsert | ConnectorCapabilities.History | ConnectorCapabilities.Query | ConnectorCapabilities.Pushdown
            | ConnectorCapabilities.Cdc | ConnectorCapabilities.ChangeHistory | ConnectorCapabilities.Delete,
        [
            new("host", "Server", FieldKind.Text, Required: true, Placeholder: "sqlprod01 or sqlprod01\\INSTANCE"),
            new("port", "Port", FieldKind.Number, Default: "1433", Help: "Leave blank for a named instance."),
            new("database", "Database", FieldKind.Text, Required: true),
            new("auth", "Authentication", FieldKind.Choice, Default: SqlLogin, Choices: [SqlLogin, Integrated],
                Help: "Windows Integrated uses the account the web app and Runtime agent run as."),
            new("username", "Username", FieldKind.Text, Required: true, VisibleWhen: "auth=" + SqlLogin),
            new("secret", "Password", FieldKind.Secret, Required: true, VisibleWhen: "auth=" + SqlLogin),
            new("encrypt", "Encrypt connection", FieldKind.Boolean, Default: "true"),
            new("trustServerCertificate", "Trust server certificate", FieldKind.Boolean, Default: "false",
                Help: "Only for servers with self-signed certificates."),
        ],
        [],
        "Microsoft SQL Server 2016 or later, including Azure SQL.");

    public static string BuildConnectionString(ConnectorContext c)
    {
        var host = c.Get("host");
        var port = c.GetInt("port");
        var b = new SqlConnectionStringBuilder();
        b["Data Source"] = port is null || host.Contains('\\') ? host : $"{host},{port}";
        b["Initial Catalog"] = c.Get("database");
        if (c.Get("auth", SqlLogin) == Integrated)
        {
            b["Integrated Security"] = true;
        }
        else
        {
            b["User ID"] = c.Get("username");
            b["Password"] = c.Secret ?? "";
        }
        b["Encrypt"] = c.GetBool("encrypt", true);
        b["TrustServerCertificate"] = c.GetBool("trustServerCertificate");
        b["Connect Timeout"] = (int)Math.Clamp(c.Timeout.TotalSeconds, 5, 120);
        b["Application Name"] = "Daxora ETL";
        return b.ConnectionString;
    }

    public static async Task<string[]> AccessibleDatabasesAsync(ConnectorContext context, CancellationToken ct)
    {
        var builder = new SqlConnectionStringBuilder(BuildConnectionString(context)) { InitialCatalog = "master" };
        await using var db = new SqlConnection(builder.ConnectionString);
        await db.OpenAsync(ct);
        await using var command = db.CreateCommand();
        command.CommandTimeout = (int)Math.Clamp(context.Timeout.TotalSeconds, 5, 30);
        command.CommandText = """
            SELECT name FROM sys.databases
            WHERE database_id > 4 AND state = 0 AND HAS_DBACCESS(name) = 1
            ORDER BY name
            """;
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) names.Add(reader.GetString(0));
        return names.ToArray();
    }

    public async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await using var db = new SqlConnection(BuildConnectionString(context));
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(64)), CAST(SERVERPROPERTY('Edition') AS nvarchar(128)), DB_NAME()";
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        var version = $"{r.GetString(1)} {r.GetString(0)}";
        return new(true, $"Connected to database {r.GetString(2)} on {db.DataSource}.", version, sw.Elapsed);
    }

    public async Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP (@max + 1) s.name, o.name, o.type,
                   (SELECT SUM(p.rows) FROM sys.partitions p WHERE p.object_id = o.object_id AND p.index_id IN (0, 1)),
                   (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id = o.object_id)
            FROM sys.objects o
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0
            ORDER BY s.name, o.name
            """;
        await using var db = new SqlConnection(BuildConnectionString(context));
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = (int)Math.Max(30, context.Timeout.TotalSeconds);
        var p = cmd.CreateParameter();
        p.ParameterName = "@max";
        p.Value = ConnectorLimits.MaxDiscoveredObjects;
        cmd.Parameters.Add(p);

        var list = new List<CatalogObject>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var schema = r.GetString(0);
            var name = r.GetString(1);
            var kind = r.GetString(2).Trim() == "V" ? "View" : "Table";
            long? rows = r.IsDBNull(3) ? null : Convert.ToInt64(r.GetValue(3));
            list.Add(new(ConnectorExtensions.JoinObjectPath(schema, name), name, kind, schema, rows, r.GetInt32(4)));
        }
        var truncated = list.Count > ConnectorLimits.MaxDiscoveredObjects;
        if (truncated) list.RemoveAt(list.Count - 1);
        return new(list, truncated, "Row counts come from partition metadata and may lag recent changes.");
    }

    public async Task<SourceStatistics> StatisticsAsync(ConnectorContext context, string objectPath, string? query, string? where, CancellationToken ct)
    {
        await using var db = new SqlConnection(BuildConnectionString(context));
        var (s, n) = query is null ? ConnectorExtensions.SplitObjectPath(objectPath) : (null, null);
        return await Sql.SourceStatisticsReaders.SqlServerAsync(db, s, n, query is null ? null : QueryGuard.Validate(query), where, (int)Math.Max(30, context.Timeout.TotalSeconds), ct);
    }

    public async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (options.ChangeTracking)
        {
            if (options.Query is not null) throw new NotSupportedException("Change tracking reads a table, not a query.");
            var (s, n) = ConnectorExtensions.SplitObjectPath(objectPath);
            var cs = BuildConnectionString(context);
            var table = $"{SqlServerTypes.Quote(s)}.{SqlServerTypes.Quote(n)}";
            var timeout = (int)Math.Max(30, context.Timeout.TotalSeconds);
            // CDC: for "Keep every change", when the stored position is a CDC one, or when the table has CDC but not Change Tracking.
            var useCdc = options.ChangeHistory || options.ChangesSinceText?.StartsWith(SqlServerCdc.Prefix, StringComparison.Ordinal) == true
                         || (!(await SqlServerChangeTracking.InfoAsync(cs, table, ct)).Enabled && await SqlServerCdc.EnabledAsync(cs, table, ct));
            if (useCdc) return await SqlServerCdc.OpenAsync(cs, table, options.ChangesSinceText, options.ChangeHistory, timeout, ct);
            return await SqlServerChangeTracking.OpenAsync(cs, table, options.ChangesSince, timeout, ct);
        }
        string from;
        if (options.Query is not null) from = $"({QueryGuard.Validate(options.Query)}) AS q";
        else
        {
            var (schema, name) = ConnectorExtensions.SplitObjectPath(objectPath);
            from = $"{SqlServerTypes.Quote(schema)}.{SqlServerTypes.Quote(name)}";
        }
        var top = options.MaxRows is > 0 ? $"TOP ({options.MaxRows.Value}) " : "";
        var where = new List<string>();
        (string, object)? prm = null;
        if (options.HasFilter)
        {
            where.Add($"{SqlServerTypes.Quote(options.FilterColumn!)} > @wm");
            prm = ("@wm", options.FilterAfter!);
        }
        if (!string.IsNullOrEmpty(options.Where)) where.Add(options.Where);
        var sql = $"SELECT {top}* FROM {from}" + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")
                  + (options.HasFilter ? $" ORDER BY {SqlServerTypes.Quote(options.FilterColumn!)}" : "");
        var reader = await AdoRowReader.OpenAsync(new SqlConnection(BuildConnectionString(context)), sql, (int)Math.Max(30, context.Timeout.TotalSeconds), ct, prm);
        reader.WherePushedDown = !string.IsNullOrEmpty(options.Where);
        return reader;
    }

    public string NativeTypeFor(ColumnType type) => SqlServerTypes.Ddl(type);

    public bool Fences => true;

    public async Task<LedgerState> ReadLedgerAsync(ConnectorContext context, string schema, string table, CommitFence fence, CancellationToken ct)
    {
        await using var db = new SqlConnection(BuildConnectionString(context));
        await db.OpenAsync(ct);
        return await Sql.CommitLedger.SqlServer(schema).ReadAsync(db, fence.KeyFor(schema, table), fence.LoadKey, (int)Math.Max(30, context.Timeout.TotalSeconds), ct);
    }

    public Task<ITableWriter> OpenWriterAsync(ConnectorContext context, TargetTableSpec spec, CancellationToken ct) =>
        Task.FromResult<ITableWriter>(new SqlServerWriter(BuildConnectionString(context), spec));
}
