using System.Data;
using System.Data.Common;
using System.Text.Json;
using DataEngineering.Application;
using DataEngineering.Domain;
using Microsoft.Data.SqlClient;

namespace DataEngineering.Infrastructure.Storage;

/// <summary>
/// SQL Server metadata provider for multi-instance web deployments. Every collection is a set of JSON documents in
/// one table, read on every call (no per-instance cache), and read-modify-write operations take a range lock on the
/// collection so two web servers cannot claim the same run or overwrite each other. Packages, run logs and uploads
/// stay on DataPath, which must then be a shared folder.
/// </summary>
public sealed class SqlMetadataStore(string connectionString)
{
    public const string Documents = "de_documents";
    public const string Audit = "de_audit";
    private volatile bool _ready;
    private readonly SemaphoreSlim _bootstrap = new(1,1);

    public string ConnectionString => connectionString;

    /// <summary>
    /// Creates the metadata database when it does not exist (needs CREATE DATABASE permission; otherwise run
    /// deploy/sql/01-create-metadata-database.sql as a DBA). Tables are created on first use.
    /// </summary>
    public async Task<bool> EnsureDatabaseAsync(CancellationToken ct)
    {
        var b = new SqlConnectionStringBuilder();
        b.ConnectionString = connectionString;
        var name = b.TryGetValue("Initial Catalog", out var n) && n?.ToString() is { Length: > 0 } s ? s
                 : b.TryGetValue("Database", out var d) && d?.ToString() is { Length: > 0 } s2 ? s2
                 : throw new InvalidOperationException("ConnectionStrings:Metadata must name a database (Database=BI_NextGen_Metadata).");
        b["Initial Catalog"] = "master";
        await using var db = new SqlConnection(b.ConnectionString);
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "IF DB_ID(@n) IS NULL BEGIN DECLARE @sql nvarchar(400) = N'CREATE DATABASE ' + QUOTENAME(@n); EXEC (@sql); SELECT 1; END ELSE SELECT 0;";
        P(cmd, "@n", name);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) == 1;
    }

    /// <summary>Schema [de]: one table per entity with readable computed columns (see SqlMetadataSchema).</summary>
    public static string SchemaSql => SqlMetadataSchema.Sql;

    internal async Task<SqlConnection> OpenAsync(CancellationToken ct)
    {
        var db = new SqlConnection(connectionString);
        try
        {
            await db.OpenAsync(ct);
            if (_ready) return db;
            await _bootstrap.WaitAsync(ct);
            try
            {
                if (_ready) return db;
                // Serialize DDL across independent hosts. A failed bootstrap must be retryable.
                await using var tx = await db.BeginTransactionAsync(ct);
                await ExecAsync(db, tx, """
                    DECLARE @rc int;
                    EXEC @rc = sp_getapplock @Resource=N'Daxora.Metadata.Schema', @LockMode='Exclusive',
                        @LockOwner='Transaction', @LockTimeout=25000;
                    IF @rc < 0 THROW 51000, 'Metadata schema lock unavailable.', 1;
                    """, ct);
                foreach (var part in System.Text.RegularExpressions.Regex.Split(SchemaSql, @"\n(?=-- )").Where(p => p.Trim().Length > 0))
                    await ExecAsync(db, tx, part, ct);
                await tx.CommitAsync(ct);
                _ready = true;
            }
            finally { _bootstrap.Release(); }
            return db;
        }
        catch { await db.DisposeAsync(); throw; }
    }

    internal static DbParameter P(DbCommand cmd, string name, object? value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value ?? DBNull.Value;
        cmd.Parameters.Add(p);
        return p;
    }

    internal static async Task<int> ExecAsync(DbConnection db, DbTransaction? tx, string sql, CancellationToken ct, params (string, object?)[] args)
    {
        await using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (n, v) in args) P(cmd, n, v);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static async Task<List<(Guid Id, string Json)>> ReadAsync(DbConnection db, DbTransaction? tx, string sql, CancellationToken ct, params (string, object?)[] args)
    {
        await using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (n, v) in args) P(cmd, n, v);
        var list = new List<(Guid, string)>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add((r.GetGuid(0), r.GetString(1)));
        return list;
    }

    private static string T(string collection) => SqlMetadataSchema.TableFor(collection);
    // Every statement is scoped to the current tenant (TenantContext.Current); rows of other tenants are never read or written.
    private static (string, object?) Tenant => ("@tenant", TenantContext.Current);
    private static string ListSql(string c) => $"SELECT id, json FROM {T(c)} WHERE tenant_id = @tenant";
    private static string GetSql(string c) => $"SELECT id, json FROM {T(c)} WHERE tenant_id = @tenant AND id = @id";
    /// <summary>UPDLOCK + HOLDLOCK on the tenant's key range: concurrent mutators (other web servers) queue behind each other until commit.</summary>
    private static string LockedListSql(string c) => $"SELECT id, json FROM {T(c)} WITH (UPDLOCK, HOLDLOCK) WHERE tenant_id = @tenant";
    private static string UpsertSql(string c) => $"""
        UPDATE {T(c)} WITH (UPDLOCK, SERIALIZABLE) SET json = @json, updated_utc = SYSUTCDATETIME() WHERE tenant_id = @tenant AND id = @id;
        IF @@ROWCOUNT = 0 INSERT {T(c)} (tenant_id, id, json) VALUES (@tenant, @id, @json);
        """;
    private static string DeleteSql(string c) => $"DELETE FROM {T(c)} WHERE tenant_id = @tenant AND id = @id";

    public async Task<List<string>> ListAsync(string collection, CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        return (await ReadAsync(db, null, ListSql(collection), ct, Tenant)).Select(x => x.Json).ToList();
    }

    public async Task<string?> GetAsync(string collection, Guid id, CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        return (await ReadAsync(db, null, GetSql(collection), ct, Tenant, ("@id", id))).Select(x => x.Json).FirstOrDefault();
    }

    public async Task UpsertAsync(string collection, Guid id, string json, CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        await ExecAsync(db, null, UpsertSql(collection), ct, Tenant, ("@id", id), ("@json", json));
    }

    public async Task<bool> DeleteAsync(string collection, Guid id, CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        return await ExecAsync(db, null, DeleteSql(collection), ct, Tenant, ("@id", id)) > 0;
    }

    /// <summary>
    /// Rows matching a WHERE clause built by the platform (never user text; values go in parameters), newest first,
    /// paged in the database. Used for run history, which grows large.
    /// </summary>
    public async Task<List<string>> QueryAsync(string collection, string where, string orderBy, int skip, int? take, CancellationToken ct, params (string, object?)[] args)
    {
        var sql = $"SELECT id, json FROM {T(collection)} WHERE tenant_id = @tenant AND ({where}) ORDER BY {orderBy}" +
                  (take is { } t ? $" OFFSET {Math.Max(0, skip)} ROWS FETCH NEXT {Math.Max(0, t)} ROWS ONLY" : skip > 0 ? $" OFFSET {skip} ROWS" : "");
        // A deadlock can be reported while consuming a page, after ExecuteReader.
        // Retry the whole read with its original tenant, discarding any partial page.
        // Never retry transactional claims or writes here.
        var parameters = new (string,object?)[] { Tenant }.Concat(args).ToArray();
        var retry=SqlConfigurableRetryFactory.CreateFixedRetryProvider(new SqlRetryLogicOption
        {
            NumberOfTries=3, DeltaTime=TimeSpan.FromMilliseconds(125), TransientErrors=[1205]
        });
        return await retry.ExecuteAsync(this,async () =>
        {
            await using var db=await OpenAsync(ct);
            return (await ReadAsync(db,null,sql,ct,parameters)).Select(x=>x.Json).ToList();
        },ct);
    }

    public async Task<int> CountAsync(string collection, string where, CancellationToken ct, params (string, object?)[] args)
    {
        await using var db = await OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = $"SELECT COUNT_BIG(*) FROM {T(collection)} WHERE tenant_id = @tenant AND ({where})";
        foreach (var (n, v) in (IEnumerable<(string, object?)>)[Tenant, .. args]) P(cmd, n, v);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    /// <summary>The newest matching row per value of a column (e.g. each pipeline's latest run).</summary>
    public async Task<List<string>> LatestPerAsync(string collection, string partitionColumn, string orderColumn, string where, CancellationToken ct, params (string, object?)[] args)
    {
        await using var db = await OpenAsync(ct);
        var sql = $"SELECT id, json FROM (SELECT id, json, ROW_NUMBER() OVER (PARTITION BY {partitionColumn} ORDER BY {orderColumn} DESC) AS rn " +
                  $"FROM {T(collection)} WHERE tenant_id = @tenant AND ({where})) x WHERE rn = 1";
        return (await ReadAsync(db, null, sql, ct, [Tenant, .. args])).Select(x => x.Json).ToList();
    }

    /// <summary>Locks the collection, lets the caller decide what to write and delete, and commits both atomically.</summary>
    public Task<TResult> InTransactionAsync<TResult>(string collection,
        Func<IReadOnlyList<(Guid Id, string Json)>, (IReadOnlyList<(Guid Id, string Json)> Upserts, IReadOnlyList<Guid> Deletes, TResult Result)> change, CancellationToken ct) =>
        InTransactionAsync(collection, null, change, ct);

    /// <summary>As above, but reads and locks only the rows matching <paramref name="lockWhere"/> (e.g. queued and running runs, not the whole history).</summary>
    public async Task<TResult> InTransactionAsync<TResult>(string collection, string? lockWhere,
        Func<IReadOnlyList<(Guid Id, string Json)>, (IReadOnlyList<(Guid Id, string Json)> Upserts, IReadOnlyList<Guid> Deletes, TResult Result)> change, CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            var rows = await ReadAsync(db, tx, LockedListSql(collection) + (lockWhere is null ? "" : $" AND ({lockWhere})"), ct, Tenant);
            var (upserts, deletes, result) = change(rows);
            foreach (var (id, json) in upserts) await ExecAsync(db, tx, UpsertSql(collection), ct, Tenant, ("@id", id), ("@json", json));
            foreach (var id in deletes) await ExecAsync(db, tx, DeleteSql(collection), ct, Tenant, ("@id", id));
            await tx.CommitAsync(ct);
            return result;
        }
        catch { try { await tx.RollbackAsync(CancellationToken.None); } catch { /* connection lost: the server rolls back */ } throw; }
    }

    /// <summary>The tenant's audit trail as JSON lines, oldest first (backups).</summary>
    public async Task<List<string>> ExportAuditAsync(CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT json FROM de.audit_log WHERE tenant_id = @tenant ORDER BY seq";
        P(cmd, "@tenant", TenantContext.Current);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await r.ReadAsync(ct)) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>The Data Protection key ring stored in the database (backups); empty when keys are kept in a folder.</summary>
    public async Task<List<(string Name, string Xml)>> ExportKeysAsync(CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "IF OBJECT_ID(N'de.dp_keys', N'U') IS NOT NULL SELECT name, xml FROM de.dp_keys ORDER BY created_utc";
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<(string, string)>();
        while (await r.ReadAsync(ct)) list.Add((r.GetString(0), r.GetString(1)));
        return list;
    }

    public async Task<bool> IsEmptyAsync(CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT (SELECT COUNT_BIG(*) FROM de.users WHERE tenant_id = @tenant) + (SELECT COUNT_BIG(*) FROM de.connections WHERE tenant_id = @tenant) + (SELECT COUNT_BIG(*) FROM de.pipelines WHERE tenant_id = @tenant)";
        P(cmd, "@tenant", TenantContext.Current);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) == 0;
    }

    /// <summary>Moves rows from the earlier two-table layout (dbo.de_documents / dbo.de_audit) into the per-entity tables, once.</summary>
    public async Task<int> MigrateDocumentsAsync(CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        await using (var check = db.CreateCommand())
        {
            check.CommandText = $"SELECT CASE WHEN OBJECT_ID(N'dbo.{Documents}', N'U') IS NULL THEN 0 ELSE 1 END";
            if (Convert.ToInt32(await check.ExecuteScalarAsync(ct)) == 0 || !await IsEmptyAsync(ct)) return 0;
        }
        var moved = 0;
        foreach (var table in SqlMetadataSchema.Tables)
        {
            var collection = table == "settings" ? "settings" : table.Replace('_', '-');
            moved += await ExecAsync(db, null, $"INSERT {T(collection)} (tenant_id, id, json) SELECT N'default', d.id, d.json FROM dbo.{Documents} d " +
                $"WHERE d.collection = @c AND NOT EXISTS (SELECT 1 FROM {T(collection)} x WHERE x.tenant_id = N'default' AND x.id = d.id)", ct, ("@c", collection));
        }
        await using (var a = db.CreateCommand())
        {
            a.CommandText = $"IF OBJECT_ID(N'dbo.{Audit}', N'U') IS NOT NULL INSERT de.audit_log (tenant_id, at, actor, action, target, success, details, json) " +
                $"SELECT N'default', at, ISNULL(JSON_VALUE(json,'$.Actor'),''), ISNULL(JSON_VALUE(json,'$.Action'),''), ISNULL(JSON_VALUE(json,'$.Target'),''), success, JSON_VALUE(json,'$.Details'), json FROM dbo.{Audit}";
            moved += await a.ExecuteNonQueryAsync(ct);
        }
        return moved;
    }

    /// <summary>One-time move of an existing file-based installation into an empty SQL Server metadata database.</summary>
    public async Task<int> ImportFilesAsync(string metadataPath, CancellationToken ct)
    {
        if (!Directory.Exists(metadataPath) || !await IsEmptyAsync(ct)) return 0;
        var imported = 0;
        foreach (var file in Directory.EnumerateFiles(metadataPath, "*.json"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(file, ct));
            if (name == "settings") { await UpsertAsync("settings", Guid.Empty, doc.RootElement.GetRawText(), ct); imported++; continue; }
            if (doc.RootElement.ValueKind != JsonValueKind.Array) continue;
            var key = name == "watermarks" ? "PipelineId" : "Id";
            foreach (var item in doc.RootElement.EnumerateArray())
                if (item.TryGetProperty(key, out var idProp) && idProp.TryGetGuid(out var id)) { await UpsertAsync(name, id, item.GetRawText(), ct); imported++; }
        }
        var audit = Path.Combine(metadataPath, "audit.jsonl");
        if (File.Exists(audit))
        {
            var log = new SqlAuditLog(this);
            foreach (var line in await File.ReadAllLinesAsync(audit, ct))
                if (line.Length > 0 && JsonSerializer.Deserialize<AuditEntry>(line, SqlAuditLog.Compact) is { } e) { await log.WriteAsync(e, ct); imported++; }
        }
        return imported;
    }
}

public sealed class SqlSettingsStore(SqlMetadataStore sql) : ISettingsStore
{
    public async Task<PlatformSettings> GetAsync(CancellationToken ct = default) =>
        await sql.GetAsync("settings", Guid.Empty, ct) is { } json ? JsonSerializer.Deserialize<PlatformSettings>(json, Json.Options) ?? new() : new();

    public Task SaveAsync(PlatformSettings settings, CancellationToken ct = default) =>
        sql.UpsertAsync("settings", Guid.Empty, JsonSerializer.Serialize(settings, Json.Options), ct);
}

public sealed class SqlAuditLog(SqlMetadataStore sql) : IAuditLog
{
    internal static readonly JsonSerializerOptions Compact = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public async Task WriteAsync(AuditEntry entry, CancellationToken ct = default)
    {
        await using var db = await sql.OpenAsync(CancellationToken.None);
        await SqlMetadataStore.ExecAsync(db, null, "INSERT de.audit_log (tenant_id, at, actor, action, target, success, details, json) VALUES (@tenant, @at, @actor, @action, @target, @ok, @details, @json)", CancellationToken.None,
            ("@tenant", TenantContext.Current),
            ("@at", entry.At), ("@actor", Clip(entry.Actor, 100)), ("@action", Clip(entry.Action, 100)), ("@target", Clip(entry.Target, 400)),
            ("@ok", entry.Success), ("@details", Clip(entry.Details, 2000)), ("@json", JsonSerializer.Serialize(entry, Compact)));
    }

    private static string Clip(string? s, int n) => s is null ? "" : s.Length > n ? s[..n] : s;

    public async Task<AuditPage> QueryAsync(AuditQuery q, CancellationToken ct = default)
    {
        await using var db = await sql.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        var where = new List<string> { "tenant_id = @tenant" };
        SqlMetadataStore.P(cmd, "@tenant", TenantContext.Current);
        if (q.From is { } f) { where.Add("at >= @from"); SqlMetadataStore.P(cmd, "@from", f); }
        if (q.To is { } t) { where.Add("at <= @to"); SqlMetadataStore.P(cmd, "@to", t); }
        if (q.OnlyFailures) where.Add("success = 0");
        cmd.CommandText = "SELECT json FROM de.audit_log" + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "") + " ORDER BY at DESC, seq DESC";
        var all = new List<AuditEntry>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                if (JsonSerializer.Deserialize<AuditEntry>(r.GetString(0), Compact) is { } e) all.Add(e);
        IEnumerable<AuditEntry> e2 = all;
        if (!string.IsNullOrWhiteSpace(q.Text))
        {
            var s = q.Text.Trim();
            e2 = e2.Where(x => x.Actor.Contains(s, StringComparison.OrdinalIgnoreCase) || x.Action.Contains(s, StringComparison.OrdinalIgnoreCase)
                            || x.Target.Contains(s, StringComparison.OrdinalIgnoreCase) || x.Details.Contains(s, StringComparison.OrdinalIgnoreCase)
                            || x.CorrelationId.Equals(s, StringComparison.OrdinalIgnoreCase));
        }
        var list = e2.ToList();
        return new(list.Skip(q.Skip).Take(q.Take).ToList(), list.Count);
    }

    public async Task<int> PurgeOlderThanAsync(DateTimeOffset cutoff, CancellationToken ct = default)
    {
        await using var db = await sql.OpenAsync(ct);
        return await SqlMetadataStore.ExecAsync(db, null, "DELETE FROM de.audit_log WHERE tenant_id = @tenant AND at < @cutoff", ct, ("@tenant", TenantContext.Current), ("@cutoff", cutoff));
    }
}

public sealed class SqlMetadataHealth(SqlMetadataStore sql) : IMetadataHealth
{
    public bool IsSqlServer => true;
    public async Task<(bool Ok, string Message)> ProbeAsync(CancellationToken ct = default)
    {
        try
        {
            await using var db = await sql.OpenAsync(ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT (SELECT COUNT_BIG(*) FROM de.users WHERE tenant_id = @tenant), (SELECT COUNT_BIG(*) FROM de.connections WHERE tenant_id = @tenant), (SELECT COUNT_BIG(*) FROM de.pipelines WHERE tenant_id = @tenant), (SELECT COUNT_BIG(*) FROM de.runs WHERE tenant_id = @tenant)";
            SqlMetadataStore.P(cmd, "@tenant", TenantContext.Current);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            return (true, $"SQL Server metadata on {db.DataSource}/{db.Database}, tenant {TenantContext.Current}: {r.GetInt64(0)} users, {r.GetInt64(1)} connections, {r.GetInt64(2)} pipelines, {r.GetInt64(3):N0} runs.");
        }
        catch (Exception ex) { return (false, $"SQL Server metadata is unreachable: {ex.Message}"); }
    }
}

/// <summary>
/// One scheduler across web instances: a session-scoped application lock (sp_getapplock) held on a dedicated connection.
/// If the leader dies its session ends, the lock is released and another instance takes over on its next tick.
/// </summary>
public sealed class SqlLeaderLock(SqlMetadataStore sql) : ILeaderLock, IAsyncDisposable
{
    public const string Resource = "bi-nextgen-de-scheduler";
    private SqlConnection? _held;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<bool> IsLeaderAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_held is { State: ConnectionState.Open })
            {
                try
                {
                    await using var check = _held.CreateCommand();
                    check.CommandText = "SELECT APPLOCK_MODE('public', @r, 'Session')";
                    SqlMetadataStore.P(check, "@r", Resource);
                    if (await check.ExecuteScalarAsync(ct) is string mode && mode == "Exclusive") return true;
                }
                catch { /* connection broken: fall through and try again */ }
                await _held.DisposeAsync();
                _held = null;
            }
            // A session lock must never return to the connection pool.
            var db = new SqlConnection(new SqlConnectionStringBuilder(sql.ConnectionString) { Pooling=false }.ConnectionString);
            try
            {
            await db.OpenAsync(ct);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "DECLARE @rc int; EXEC @rc = sp_getapplock @Resource = @r, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0; SELECT @rc;";
            SqlMetadataStore.P(cmd, "@r", Resource);
            var rc = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
            if (rc >= 0) { _held = db; return true; }
            return false;
            }
            finally { if (_held != db) await db.DisposeAsync(); }
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync() { if (_held is not null) await _held.DisposeAsync(); }
}

/// <summary>Single-instance deployments (file metadata): this instance always runs the scheduler.</summary>
public sealed class LocalLeaderLock : ILeaderLock
{
    public Task<bool> IsLeaderAsync(CancellationToken ct) => Task.FromResult(true);
}


public sealed class SqlTenantDirectory(SqlMetadataStore sql) : ITenantDirectory
{
    private IReadOnlyList<Tenant>? _cache;
    private DateTimeOffset _cachedAt;

    public async Task<IReadOnlyList<Tenant>> ListAsync(CancellationToken ct = default)
    {
        if (_cache is not null && DateTimeOffset.UtcNow - _cachedAt < TimeSpan.FromSeconds(30)) return _cache;
        await using var db = await sql.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id, name, host, is_active FROM de.tenants ORDER BY id";
        var list = new List<Tenant>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2), r.GetBoolean(3)));
        _cachedAt = DateTimeOffset.UtcNow;
        return _cache = list;
    }

    /// <summary>Exact host match to an active tenant; null means "default".</summary>
    public async Task<string?> ResolveHostAsync(string host, CancellationToken ct = default) =>
        (await ListAsync(ct)).FirstOrDefault(t => t.IsActive && t.Host.Length > 0 && string.Equals(t.Host, host, StringComparison.OrdinalIgnoreCase))?.Id;

    public async Task SaveAsync(Tenant t, CancellationToken ct = default)
    {
        await using var db = await sql.OpenAsync(ct);
        await SqlMetadataStore.ExecAsync(db, null, """
            UPDATE de.tenants SET name = @name, host = NULLIF(@host, ''), is_active = @active WHERE id = @id;
            IF @@ROWCOUNT = 0 INSERT de.tenants (id, name, host, is_active) VALUES (@id, @name, NULLIF(@host, ''), @active);
            """, ct, ("@id", t.Id), ("@name", t.Name), ("@host", t.Host), ("@active", t.IsActive));
        _cache = null;
    }
}

/// <summary>File metadata: a single on-premises tenant.</summary>
public sealed class SingleTenantDirectory : ITenantDirectory
{
    public Task<IReadOnlyList<Tenant>> ListAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Tenant>>([new(TenantContext.Default, "Default organisation", "", true)]);
    public Task<string?> ResolveHostAsync(string host, CancellationToken ct = default) => Task.FromResult<string?>(null);
    public Task SaveAsync(Tenant tenant, CancellationToken ct = default) => throw new InvalidOperationException("Tenants need the SQL Server metadata provider.");
}
