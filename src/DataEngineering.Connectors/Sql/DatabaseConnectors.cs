using System.Data.Common;
using System.Diagnostics;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Data;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

/// <summary>
/// A relational engine reached through an ADO.NET provider loaded by name. Subclasses give the descriptor,
/// the connection string and discovery; reading, filtering, paging and writing are shared.
/// </summary>
public abstract class AdoDatabaseConnector : IConnector, ISourceConnector
{
    public abstract ConnectorDescriptor Descriptor { get; }
    protected internal abstract string FactoryType { get; }
    /// <summary>The driver; loaded by name unless the connector binds to a package it references directly.</summary>
    protected internal virtual DbProviderFactory Factory => SqlDialect.LoadFactory(FactoryType);
    public abstract SqlDialect Dialect { get; }
    protected internal abstract string ConnectionString(ConnectorContext c);
    protected abstract string DiscoverySql { get; } // returns schema, name, kind ('Table'/'View')
    protected virtual string Database(ConnectorContext c) => c.Get("database");

    protected DbConnection Open(ConnectorContext c)
    {
        var cs = ConnectionString(c); // validates settings before touching the driver
        var con = Factory.CreateConnection() ?? throw new InvalidOperationException("The driver returned no connection.");
        con.ConnectionString = cs;
        return con;
    }

    public virtual async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await using var con = Open(context);
        await con.OpenAsync(ct);
        return new(true, $"Connected to {Dialect.Name} {con.ServerVersion} ({con.Database}).", null, sw.Elapsed);
    }

    public virtual async Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct)
    {
        await using var con = Open(context);
        await con.OpenAsync(ct);
        await using var cmd = con.CreateCommand();
        cmd.CommandText = DiscoverySql;
        cmd.CommandTimeout = (int)Math.Max(30, context.Timeout.TotalSeconds);
        var filters = context.Get("schemaFilter").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<CatalogObject>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var schema = r.GetString(0); var name = r.GetString(1);
            if (filters.Count > 0 && !filters.Contains(schema)) continue;
            list.Add(new CatalogObject(ConnectorExtensions.JoinObjectPath(schema, name), name, r.GetString(2), schema, null, null));
            if (list.Count > ConnectorLimits.MaxDiscoveredObjects) break;
        }
        var truncated = list.Count > ConnectorLimits.MaxDiscoveredObjects;
        if (truncated) list.RemoveAt(list.Count - 1);
        return new(list, truncated);
    }

    public virtual async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        string from;
        if (options.Query is not null) from = $"({QueryGuard.Validate(options.Query)}) q";
        else { var (schema, name) = ConnectorExtensions.SplitObjectPath(objectPath); from = Dialect.Table(schema, name); }
        var where = new List<string>();
        (string, object)? prm = null;
        if (options.HasFilter) { where.Add($"{Dialect.Quote(options.FilterColumn!)} > {Dialect.Param(0)}"); prm = ("p0", options.FilterAfter!); }
        if (!string.IsNullOrEmpty(options.Where)) where.Add(options.Where);
        var sql = $"SELECT * FROM {from}" + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")
                  + (options.HasFilter ? $" ORDER BY {Dialect.Quote(options.FilterColumn!)}" : "");
        if (options.MaxRows is > 0) sql = Dialect.Limit(sql, options.MaxRows.Value);
        var reader = await AdoRowReader.OpenAsync(Open(context), sql, (int)Math.Max(30, context.Timeout.TotalSeconds), ct, prm);
        reader.WherePushedDown = !string.IsNullOrEmpty(options.Where);
        return options.MaxRows is > 0 ? new LimitedReader(reader, options.MaxRows.Value) : reader;
    }


    protected static string Csb(DbConnectionStringBuilder b, params (string Key, object? Value)[] values)
    {
        foreach (var (k, v) in values) if (v is not null && v.ToString() != "") b[k] = v;
        return b.ConnectionString;
    }

    protected const ConnectorCapabilities ReadWrite = ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read
        | ConnectorCapabilities.Write | ConnectorCapabilities.Query | ConnectorCapabilities.IncrementalRead | ConnectorCapabilities.Upsert
        | ConnectorCapabilities.Transactions | ConnectorCapabilities.BulkWrite | ConnectorCapabilities.Delete;
}

/// <summary>An engine the platform can also load into.</summary>
public abstract class AdoWritableConnector : AdoDatabaseConnector, ITargetConnector, IFencedTarget
{
    public string NativeTypeFor(ColumnType type) => Dialect.Ddl(type);

    public bool Fences => CommitLedger.Supports(Dialect);

    public async Task<LedgerState> ReadLedgerAsync(ConnectorContext context, string schema, string table, CommitFence fence, CancellationToken ct)
    {
        if (!Fences) return new(null, null);
        await using var db = Factory.CreateConnection()!;
        db.ConnectionString = ConnectionString(context);
        await db.OpenAsync(ct);
        return await CommitLedger.For(Dialect, schema).ReadAsync(db, fence.KeyFor(schema, table), fence.LoadKey, (int)Math.Max(30, context.Timeout.TotalSeconds), ct);
    }

    public virtual Task<ITableWriter> OpenWriterAsync(ConnectorContext context, TargetTableSpec spec, CancellationToken ct) =>
        Task.FromResult<ITableWriter>(new AdoTableWriter(Factory, ConnectionString(context), Dialect, spec));

    public const string BulkAuto = "Large loads (over 50,000 rows)", BulkAlways = "Always", BulkNever = "Never";
    protected static ConnectorField BulkField(string help) => new("bulkLoad", "Bulk load through files", FieldKind.Choice, Default: BulkAuto, Choices: [BulkAuto, BulkAlways, BulkNever], Help: help);
    protected static BulkMode Mode(ConnectorContext c) => c.Get("bulkLoad", BulkAuto) switch { BulkAlways => BulkMode.Always, BulkNever => BulkMode.Never, _ => BulkMode.Auto };
}

/// <summary>Stops after MaxRows for engines whose SQL has no portable LIMIT (ODBC).</summary>
internal sealed class LimitedReader(IRowReader inner, long max) : IRowReader
{
    public IReadOnlyList<SourceColumn> Columns => inner.Columns;
    public bool FilterPushedDown => inner.FilterPushedDown;
    public async IAsyncEnumerable<object?[]> ReadAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        long n = 0;
        await foreach (var r in inner.ReadAsync(ct)) { if (n++ >= max) yield break; yield return r; }
    }
    public ValueTask DisposeAsync() => inner.DisposeAsync();
}

public sealed partial class PostgresConnector : AdoWritableConnector, IDeclaredSchemaSource, IChangeStreamAdmin, ISourceStatistics
{
    public const string Key = "postgresql";
    protected internal override string FactoryType => "Npgsql.NpgsqlFactory, Npgsql";
    public override SqlDialect Dialect => PostgresDialect.Instance;
    public override ConnectorDescriptor Descriptor { get; } = new(
        Key, "PostgreSQL", "Database", ConnectionRole.Both, ReadWrite | ConnectorCapabilities.Cdc | ConnectorCapabilities.Pushdown | ConnectorCapabilities.History,
        [
            new("host", "Host", FieldKind.Text, Required: true, Placeholder: "pg01.corp.local"),
            new("port", "Port", FieldKind.Number, Default: "5432"),
            new("database", "Database", FieldKind.Text, Required: true),
            new("username", "Username", FieldKind.Text, Required: true),
            new("secret", "Password", FieldKind.Secret, Required: true),
            new("ssl", "SSL mode", FieldKind.Choice, Default: "Prefer", Choices: ["Disable", "Prefer", "Require", "VerifyFull"]),
            new("warehouseSnapshotStorage", "Warehouse snapshot storage", FieldKind.Choice, Default: "Independent copies",
                Choices: ["Independent copies", "Reuse verified snapshots"]),
            new("schemaFilter", "Schemas to discover", FieldKind.Text, Placeholder: "public, sales"),
        ], [], "PostgreSQL 11+ through Npgsql. Reads, writes, incremental and upsert. Change capture through a logical replication slot (wal_level = logical, a login with REPLICATION).");
    public async Task<SourceStatistics> StatisticsAsync(ConnectorContext context, string objectPath, string? query, string? where, CancellationToken ct)
    {
        await using var db = Open(context);
        var (s, n) = query is null ? ConnectorExtensions.SplitObjectPath(objectPath) : (null, null);
        return await SourceStatisticsReaders.PostgresAsync(db, string.IsNullOrEmpty(s) ? "public" : s, n, query is null ? null : QueryGuard.Validate(query), where, (int)Math.Max(30, context.Timeout.TotalSeconds), ct);
    }
    public override async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (!options.ChangeTracking) return await base.OpenReaderAsync(context, objectPath, options, ct);
        if (options.Query is not null) throw new NotSupportedException("Change capture reads a table, not a query.");
        if (string.IsNullOrEmpty(options.ChangeStream)) throw new NotSupportedException("Change capture needs the pipeline's stream name.");
        var (schema, name) = ConnectorExtensions.SplitObjectPath(objectPath);
        return await PostgresChangeCapture.OpenAsync(() => Open(context), schema, name, options.ChangeStream, options.ChangesSince, (int)Math.Max(30, context.Timeout.TotalSeconds), ct);
    }
    public Task<IReadOnlyList<ChangeStreamInfo>> ListStreamsAsync(ConnectorContext context, CancellationToken ct) =>
        PostgresChangeCapture.ListAsync(() => Open(context), (int)Math.Max(15, context.Timeout.TotalSeconds), ct);
    public Task DropStreamAsync(ConnectorContext context, string name, CancellationToken ct) =>
        PostgresChangeCapture.DropAsync(() => Open(context), name, (int)Math.Max(15, context.Timeout.TotalSeconds), ct);
    protected internal override string ConnectionString(ConnectorContext c) => Csb(SqlDialect.LoadFactory(FactoryType).CreateConnectionStringBuilder()!,
        ("Host", c.Get("host")), ("Port", c.GetInt("port") ?? 5432), ("Database", c.Get("database")), ("Username", c.Get("username")),
        ("Password", c.Secret), ("SSL Mode", c.Get("ssl", "Prefer")), ("Timeout", (int)Math.Clamp(c.Timeout.TotalSeconds, 5, 120)));
    protected override string DiscoverySql => """
        SELECT table_schema, table_name, CASE table_type WHEN 'VIEW' THEN 'View' ELSE 'Table' END
        FROM information_schema.tables WHERE table_schema NOT IN ('pg_catalog', 'information_schema') ORDER BY 1, 2
        """;
}

public sealed partial class MySqlConnector : AdoWritableConnector
{
    public const string Key = "mysql";
    protected internal override string FactoryType => "MySqlConnector.MySqlConnectorFactory, MySqlConnector";
    public override SqlDialect Dialect => MySqlDialect.Instance;
    public override ConnectorDescriptor Descriptor { get; } = new(
        Key, "MySQL / MariaDB", "Database", ConnectionRole.Both, ReadWrite | ConnectorCapabilities.Cdc,
        [
            new("host", "Host", FieldKind.Text, Required: true),
            new("port", "Port", FieldKind.Number, Default: "3306"),
            new("database", "Database", FieldKind.Text, Required: true),
            new("username", "Username", FieldKind.Text, Required: true),
            new("secret", "Password", FieldKind.Secret, Required: true),
            new("ssl", "SSL mode", FieldKind.Choice, Default: "Preferred", Choices: ["None", "Preferred", "Required", "VerifyFull"]),
        ], [], "MySQL 8+ and MariaDB 10.5+ through MySqlConnector. Reads, writes, incremental and upsert. Change capture (MySQL 8, MariaDB 10.5+) from the binary log: binlog_format = ROW, a primary key, and a login with REPLICATION SLAVE and REPLICATION CLIENT (MariaDB: BINLOG MONITOR).");

    public override async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (!options.ChangeTracking) return await base.OpenReaderAsync(context, objectPath, options, ct);
        if (options.Query is not null) throw new NotSupportedException("Change capture reads a table, not a query.");
        if (options.ChangeHistory) throw new NotSupportedException("MySQL change capture keeps the latest state of each row; the full change history option is for SQL Server.");
        var (schema, name) = ConnectorExtensions.SplitObjectPath(objectPath);
        var db = schema.Length > 0 ? schema : context.Get("database");
        var since = options.ChangesSinceText is { } t && t.StartsWith(MySqlChangeCapture.Prefix, StringComparison.Ordinal) ? t : null;
        if (options.ChangesSinceText is { Length: > 0 } other && since is null)
            throw new InvalidOperationException($"The pipeline's watermark ({other}) is not a MySQL binlog position; reset the watermark to start change capture with a full load.");
        var ep = new MySqlChangeCapture.Endpoint(c(context, "host"), context.GetInt("port") ?? 3306, context.Get("username"), context.Secret,
            context.Get("ssl", "Preferred"), TimeSpan.FromSeconds(Math.Clamp(context.Timeout.TotalSeconds, 5, 120)));
        return await MySqlChangeCapture.OpenAsync(ep, () => Open(context), db, name, options.ChangeStream ?? "dataforge", since, (int)Math.Max(30, context.Timeout.TotalSeconds), ct);
        static string c(ConnectorContext x, string k) => x.Get(k);
    }
    protected internal override string ConnectionString(ConnectorContext c) => Csb(SqlDialect.LoadFactory(FactoryType).CreateConnectionStringBuilder()!,
        ("Server", c.Get("host")), ("Port", c.GetInt("port") ?? 3306), ("Database", c.Get("database")), ("User ID", c.Get("username")),
        ("Password", c.Secret), ("SslMode", c.Get("ssl", "Preferred")), ("Connection Timeout", (int)Math.Clamp(c.Timeout.TotalSeconds, 5, 120)),
        ("AllowLoadLocalInfile", false), ("UseAffectedRows", false));
    protected override string DiscoverySql => """
        SELECT table_schema, table_name, CASE table_type WHEN 'VIEW' THEN 'View' ELSE 'Table' END
        FROM information_schema.tables WHERE table_schema = DATABASE() ORDER BY 1, 2
        """;
}

/// <summary>
/// Snowflake through the Snowflake ODBC driver (installed on the agent and web server). Source: tables, views and
/// read-only queries, incremental by watermark. Target: create, append, replace and upsert (staged, then UPDATE + INSERT)
/// inside one transaction. Password or key-pair sign-in.
/// </summary>
public sealed partial class SnowflakeConnector : AdoWritableConnector
{
    public const string Key = "snowflake";
    public const string Password = "Password", KeyPair = "Key pair (private key file)";
    protected internal override string FactoryType => "System.Data.Odbc.OdbcFactory, System.Data.Odbc";
    public override SqlDialect Dialect => SnowflakeDialect.Instance;
    public override ConnectorDescriptor Descriptor { get; } = new(
        Key, "Snowflake", "Warehouse", ConnectionRole.Both,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.Query | ConnectorCapabilities.IncrementalRead
        | ConnectorCapabilities.Write | ConnectorCapabilities.Upsert | ConnectorCapabilities.Transactions | ConnectorCapabilities.Delete,
        [
            new("account", "Account identifier", FieldKind.Text, Required: true, Placeholder: "myorg-myaccount", Help: "The part before .snowflakecomputing.com."),
            new("warehouse", "Warehouse", FieldKind.Text, Required: true, Placeholder: "COMPUTE_WH"),
            new("database", "Database", FieldKind.Text, Required: true),
            new("schema", "Schema", FieldKind.Text, Placeholder: "PUBLIC"),
            new("role", "Role", FieldKind.Text),
            new("username", "User", FieldKind.Text, Required: true),
            new("authenticator", "Sign-in", FieldKind.Choice, Default: Password, Choices: [Password, KeyPair],
                Help: "Snowflake is phasing out password-only sign-in for service users; key pairs are the lasting choice."),
            new("privateKeyFile", "Private key file (.p8) on the agent", FieldKind.Text, VisibleWhen: "authenticator=" + KeyPair, Placeholder: @"C:\keys\etl_user.p8"),
            new("secret", "Password, or the private key's passphrase", FieldKind.Secret),
            new("driver", "ODBC driver name", FieldKind.Text, Default: "SnowflakeDSIIDriver", Help: "As installed on the servers (Windows: SnowflakeDSIIDriver)."),
            BulkField("Large loads go to a compressed file in your Snowflake user stage (PUT) and are read with one COPY INTO inside the load transaction."),
            new("schemaFilter", "Schemas to discover", FieldKind.Text),
        ], [], "Snowflake through its ODBC driver: reads, incremental loads, and loads into tables (append, replace, upsert) in one transaction; large loads through staged files and COPY INTO.");

    public override Task<ITableWriter> OpenWriterAsync(ConnectorContext context, TargetTableSpec spec, CancellationToken ct) =>
        Task.FromResult<ITableWriter>(new AdoTableWriter(Factory, ConnectionString(context), Dialect, spec,
            new SnowflakeStageTransport(() => Open(context), (int)Math.Max(60, context.Timeout.TotalSeconds)), Mode(context)));

    protected internal override string ConnectionString(ConnectorContext c)
    {
        static string V(string s, string what)
        {
            if (s.IndexOfAny([';', '{', '}', '=']) >= 0) throw new ArgumentException($"{what} cannot contain ; = {{ or }}.");
            return s;
        }
        var account = V(c.Get("account"), "The account");
        if (account.Length == 0) throw new ArgumentException("Enter the account identifier.");
        var parts = new List<string>
        {
            $"Driver={{{V(c.Get("driver", "SnowflakeDSIIDriver"), "The driver name")}}}", $"Server={account}.snowflakecomputing.com",
            $"Warehouse={V(c.Get("warehouse"), "The warehouse")}", $"Database={V(c.Get("database"), "The database")}", $"UID={V(c.Get("username"), "The user")}",
        };
        if (c.Get("schema") is { Length: > 0 } s) parts.Add($"Schema={V(s, "The schema")}");
        if (c.Get("role") is { Length: > 0 } r) parts.Add($"Role={V(r, "The role")}");
        if (c.Get("authenticator", Password) == KeyPair)
        {
            var file = V(c.Get("privateKeyFile"), "The key file path");
            if (file.Length == 0) throw new ArgumentException("Enter the private key file's path on the agent.");
            parts.Add("AUTHENTICATOR=SNOWFLAKE_JWT");
            parts.Add($"PRIV_KEY_FILE={file}");
            if (!string.IsNullOrEmpty(c.Secret)) parts.Add("PRIV_KEY_FILE_PWD={" + c.Secret.Replace("}", "}}") + "}");
        }
        else if (!string.IsNullOrEmpty(c.Secret)) parts.Add("PWD={" + c.Secret.Replace("}", "}}") + "}");
        return string.Join(";", parts);
    }

    protected override string DiscoverySql => """
        SELECT table_schema, table_name, CASE table_type WHEN 'VIEW' THEN 'View' ELSE 'Table' END
        FROM information_schema.tables WHERE table_schema <> 'INFORMATION_SCHEMA' ORDER BY 1, 2
        """;
}

/// <summary>
/// Microsoft Fabric Warehouse (and, for reading, a Lakehouse's SQL analytics endpoint) over its SQL connection string,
/// signed in with Entra ID: an app registration (service principal), the agent's managed identity, or the default
/// Azure credential. Loads append, replace and upsert in one transaction.
/// </summary>
public sealed class FabricConnector : AdoWritableConnector
{
    public const string Key = "fabric";
    public const string ServicePrincipal = "Service principal (app registration)", ManagedIdentity = "Managed identity", DefaultCredential = "Default Azure credential";
    protected internal override string FactoryType => "Microsoft.Data.SqlClient.SqlClientFactory, Microsoft.Data.SqlClient";
    protected internal override DbProviderFactory Factory => global::Microsoft.Data.SqlClient.SqlClientFactory.Instance;
    public override SqlDialect Dialect => new FabricDialect();   // each load gets its own stage name
    public override ConnectorDescriptor Descriptor { get; } = new(
        Key, "Microsoft Fabric", "Warehouse", ConnectionRole.Both,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.Query | ConnectorCapabilities.IncrementalRead
        | ConnectorCapabilities.Write | ConnectorCapabilities.Upsert | ConnectorCapabilities.Transactions | ConnectorCapabilities.Delete,
        [
            new("server", "SQL connection string (server)", FieldKind.Text, Required: true, Placeholder: "xxxxxxxx.datawarehouse.fabric.microsoft.com",
                Help: "Warehouse › Settings › SQL endpoint."),
            new("database", "Warehouse or Lakehouse name", FieldKind.Text, Required: true),
            new("auth", "Sign-in", FieldKind.Choice, Default: ServicePrincipal, Choices: [ServicePrincipal, ManagedIdentity, DefaultCredential]),
            new("clientId", "Application (client) ID", FieldKind.Text, VisibleWhen: "auth=" + ServicePrincipal + "|" + ManagedIdentity,
                Help: "For a user-assigned managed identity, its client ID; leave blank for the system-assigned one."),
            new("secret", "Client secret", FieldKind.Secret),
            new("schemaFilter", "Schemas to discover", FieldKind.Text, Placeholder: "dbo"),
            BulkField("Large loads go to a compressed file in an Azure Storage folder and are read with one COPY INTO (needs the staging folder and a service principal)."),
            new("stagingFolder", "Staging folder (Azure Storage)", FieldKind.Url, Placeholder: "https://account.blob.core.windows.net/staging/dataforge",
                Help: "A container (and folder) the service principal can write (Storage Blob Data Contributor). No SAS token: the same sign-in is used."),
            new("tenantId", "Entra ID tenant ID (for the staging folder)", FieldKind.Text, VisibleWhen: "auth=" + ServicePrincipal),
        ], [], "Microsoft Fabric Warehouse with Entra ID sign-in: reads, incremental loads, and loads into tables (append, replace, upsert); large loads through Azure Storage and COPY INTO. Lakehouse SQL endpoints are read-only.");

    /// <summary>File loads need somewhere both Daxora ETL and Fabric can reach with the service principal; otherwise rows go in as INSERTs.</summary>
    public override Task<ITableWriter> OpenWriterAsync(ConnectorContext context, TargetTableSpec spec, CancellationToken ct)
    {
        var mode = Mode(context);
        IBulkTransport? transport = null;
        if (mode != BulkMode.Never && context.Get("stagingFolder").Length > 0)
        {
            if (context.Get("auth", ServicePrincipal) != ServicePrincipal || context.Get("tenantId").Length == 0 || string.IsNullOrEmpty(context.Secret))
                throw new InvalidOperationException("Bulk loads through the staging folder use the service principal: choose that sign-in and enter the tenant ID, or set bulk load to Never.");
            FabricStorageTransport.Folder(context.Get("stagingFolder"));
            transport = new FabricStorageTransport(context.Get("stagingFolder"), context.Get("tenantId"), context.Get("clientId"), context.Secret!, context.Timeout,
                context.Get("tokenUrlOverride").Length > 0 ? context.Get("tokenUrlOverride") : null);
        }
        else if (mode == BulkMode.Always) throw new InvalidOperationException("Bulk load is set to Always, but no staging folder is set.");
        return Task.FromResult<ITableWriter>(new AdoTableWriter(Factory, ConnectionString(context), Dialect, spec, transport, mode));
    }

    protected internal override string ConnectionString(ConnectorContext c)
    {
        var server = c.Get("server").Trim();
        if (server.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) server = server[4..];
        server = server.Split(',')[0];
        if (!System.Text.RegularExpressions.Regex.IsMatch(server, @"^[A-Za-z0-9.-]+\.(fabric\.microsoft\.com|pbidedicated\.windows\.net)$"))
            throw new ArgumentException("Enter the SQL connection string's server, ending in .datawarehouse.fabric.microsoft.com.");
        var db = c.Get("database");
        if (db.Length == 0) throw new ArgumentException("Enter the warehouse name.");
        var auth = c.Get("auth", ServicePrincipal);
        var b = new global::Microsoft.Data.SqlClient.SqlConnectionStringBuilder();
        b["Data Source"] = server + ",1433";
        b["Initial Catalog"] = db;
        b["Encrypt"] = "True";
        b["TrustServerCertificate"] = false;
        b["Authentication"] = auth switch
        {
            ManagedIdentity => "Active Directory Managed Identity",
            DefaultCredential => "Active Directory Default",
            _ => "Active Directory Service Principal",
        };
        if (auth == ServicePrincipal)
        {
            if (c.Get("clientId").Length == 0 || string.IsNullOrEmpty(c.Secret)) throw new ArgumentException("A service principal needs its application (client) ID and a client secret.");
            b["User ID"] = c.Get("clientId");
            b["Password"] = c.Secret!;
        }
        else if (auth == ManagedIdentity && c.Get("clientId").Length > 0) b["User ID"] = c.Get("clientId");
        b["Application Name"] = "Daxora ETL";
        return b.ConnectionString;
    }

    protected override string DiscoverySql => """
        SELECT TABLE_SCHEMA, TABLE_NAME, CASE TABLE_TYPE WHEN 'VIEW' THEN 'View' ELSE 'Table' END
        FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA NOT IN ('sys', 'INFORMATION_SCHEMA', 'queryinsights') ORDER BY 1, 2
        """;
}

/// <summary>Any ODBC driver installed on the agent and web server (DSN or driver connection string). Source only.</summary>
public sealed partial class OdbcConnector : AdoDatabaseConnector
{
    public const string Key = "odbc";
    protected internal override string FactoryType => "System.Data.Odbc.OdbcFactory, System.Data.Odbc";
    public override SqlDialect Dialect => new OdbcDialect();
    public override ConnectorDescriptor Descriptor { get; } = new(
        Key, "ODBC", "Database", ConnectionRole.Source,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.Query | ConnectorCapabilities.IncrementalRead,
        [
            new("connection", "ODBC connection string (without password)", FieldKind.Text, Required: true, Placeholder: "DSN=Warehouse;UID=etl   or   Driver={…};Server=…;Database=…"),
            new("secret", "Password (sent as PWD)", FieldKind.Secret),
            new("schemaFilter", "Schemas to discover", FieldKind.Text),
        ], [], "Any engine with an ODBC driver installed on the servers (DB2, Teradata, Informix, Access, …). Read only.");
    protected internal override string ConnectionString(ConnectorContext c)
    {
        var cs = c.Get("connection").Trim().TrimEnd(';');
        if (cs.Contains("PWD=", StringComparison.OrdinalIgnoreCase) || cs.Contains("Password=", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Put the password in the password field, not in the connection string, so it is stored encrypted.");
        return string.IsNullOrEmpty(c.Secret) ? cs : $"{cs};PWD={c.Secret}";
    }
    protected override string DiscoverySql => throw new NotSupportedException();

    public override async Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct)
    {
        await using var con = Open(context);
        await con.OpenAsync(ct);
        var filters = context.Get("schemaFilter").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tables = await con.GetSchemaAsync("Tables", ct);
        var list = new List<CatalogObject>();
        foreach (System.Data.DataRow r in tables.Rows)
        {
            var schema = tables.Columns.Contains("TABLE_SCHEM") ? r["TABLE_SCHEM"]?.ToString() ?? "" : "";
            var name = r["TABLE_NAME"]?.ToString() ?? "";
            var type = tables.Columns.Contains("TABLE_TYPE") ? r["TABLE_TYPE"]?.ToString() ?? "" : "TABLE";
            if (type.Contains("SYSTEM", StringComparison.OrdinalIgnoreCase) || (filters.Count > 0 && !filters.Contains(schema))) continue;
            list.Add(new CatalogObject(schema.Length > 0 ? ConnectorExtensions.JoinObjectPath(schema, name) : name, name, type.Contains("VIEW", StringComparison.OrdinalIgnoreCase) ? "View" : "Table", schema, null, null));
            if (list.Count >= ConnectorLimits.MaxDiscoveredObjects) break;
        }
        return new(list, list.Count >= ConnectorLimits.MaxDiscoveredObjects);
    }

    public override async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        // Objects without a schema part are plain table names.
        if (options.Query is null && !objectPath.Contains('.'))
        {
            var where = options.HasFilter ? $" WHERE {Dialect.Quote(options.FilterColumn!)} > ? ORDER BY {Dialect.Quote(options.FilterColumn!)}" : "";
            var reader = await AdoRowReader.OpenAsync(Open(context), $"SELECT * FROM {Dialect.Quote(objectPath)}{where}", (int)Math.Max(30, context.Timeout.TotalSeconds), ct,
                options.HasFilter ? ("p0", options.FilterAfter!) : null);
            return options.MaxRows is > 0 ? new LimitedReader(reader, options.MaxRows.Value) : reader;
        }
        return await base.OpenReaderAsync(context, objectPath, options with { Where = null }, ct);
    }
}

/// <summary>Reads the connection string a connector would use (tests and diagnostics; the secret is part of it, so never log it).</summary>
public sealed class ConnectionStringProbe
{
    public string Cs(AdoDatabaseConnector c, ConnectorContext ctx) => c.ConnectionString(ctx);
}
