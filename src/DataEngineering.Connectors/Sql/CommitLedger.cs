using System.Data.Common;
using DataEngineering.Connectors.Abstractions;

namespace DataEngineering.Connectors.Sql;

public enum LedgerEngine { SqlServer, Postgres, MySql, Oracle }

/// <summary>
/// The destination-side commit ledger behind <see cref="CommitFence"/>. Two small tables live next to the target table:
/// daxora_load_fence (one row per fenced table: the epoch of the attempt that last committed) and daxora_load_ledger
/// (one row per committed load: load key, attempt, epoch, watermark and counts). Both are written in the load transaction,
/// so a load and its ledger row commit or roll back together; the fence row stays locked until the load ends, so two
/// attempts of the same load never write at the same time.
/// </summary>
public sealed class CommitLedger(LedgerEngine engine, string schema, Func<string, string> quote, Func<int, string> param)
{
    public const string FenceTable = "daxora_load_fence";
    public const string LedgerTable = "daxora_load_ledger";

    public static CommitLedger For(SqlDialect dialect, string schema) => dialect switch
    {
        PostgresDialect => new(LedgerEngine.Postgres, schema, dialect.Quote, dialect.Param),
        MySqlDialect => new(LedgerEngine.MySql, schema, dialect.Quote, dialect.Param),
        OracleDialect => new(LedgerEngine.Oracle, schema, dialect.Quote, dialect.Param),
        _ => throw new NotSupportedException($"{dialect.Name} has no commit ledger."),
    };

    /// <summary>Dialects whose writer keeps the ledger. Warehouses with their own transaction rules (Snowflake, Fabric) do not.</summary>
    public static bool Supports(SqlDialect dialect) => dialect is PostgresDialect or MySqlDialect or OracleDialect;

    public static CommitLedger SqlServer(string schema) =>
        new(LedgerEngine.SqlServer, schema, n => "[" + n.Replace("]", "]]") + "]", i => $"@p{i}");

    private const int MySqlKeyLength = 255;

    /// <summary>The fence key as stored: on MySQL a key longer than its column keeps its start and ends with a SHA-256 of the whole key.</summary>
    private string K(string fenceKey)
    {
        if (engine != LedgerEngine.MySql || fenceKey.Length <= MySqlKeyLength) return fenceKey;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fenceKey))).ToLowerInvariant();
        return fenceKey[..(MySqlKeyLength - hash.Length - 1)] + "#" + hash;
    }

    private string T(string name) => string.IsNullOrEmpty(schema) ? quote(name) : $"{quote(schema)}.{quote(name)}";
    private string Fence => T(FenceTable);
    private string Ledger => T(LedgerTable);

    private (string Text, string Big, string Time, string Now) Types => engine switch
    {
        LedgerEngine.SqlServer => ("nvarchar(450)", "bigint", "datetime2", "SYSUTCDATETIME()"),
        LedgerEngine.Postgres => ("text", "bigint", "timestamp", "(now() AT TIME ZONE 'utc')"),
        // MySQL limits a key to 3072 bytes (768 utf8mb4 characters): the ledger key is (fence_key, load_key), so 255 each.
        LedgerEngine.MySql => ($"varchar({MySqlKeyLength})", "bigint", "datetime(6)", "UTC_TIMESTAMP(6)"),
        _ => ("VARCHAR2(400 CHAR)", "NUMBER(19)", "TIMESTAMP", "SYS_EXTRACT_UTC(SYSTIMESTAMP)"),
    };

    private string[] CreateSql()
    {
        var (text, big, time, _) = Types;
        var fence = $"CREATE TABLE {Fence} ({quote("fence_key")} {text} NOT NULL PRIMARY KEY, {quote("epoch")} {big} NOT NULL, {quote("attempt_id")} {text} NOT NULL, {quote("updated_at")} {time} NOT NULL)";
        var ledger = $"CREATE TABLE {Ledger} ({quote("fence_key")} {text} NOT NULL, {quote("load_key")} {text} NOT NULL, {quote("attempt_id")} {text} NOT NULL, {quote("epoch")} {big} NOT NULL, " +
                     $"{quote("watermark")} {(engine == LedgerEngine.Oracle ? "VARCHAR2(4000 CHAR)" : engine == LedgerEngine.SqlServer ? "nvarchar(4000)" : engine == LedgerEngine.MySql ? "varchar(4000)" : "text")} NULL, " +
                     $"{quote("rows_inserted")} {big} NOT NULL, {quote("rows_updated")} {big} NOT NULL, {quote("rows_deleted")} {big} NOT NULL, {quote("committed_at")} {time} NOT NULL, " +
                     $"PRIMARY KEY ({quote("fence_key")}, {quote("load_key")}))";
        return engine switch
        {
            LedgerEngine.SqlServer =>
            [
                $"IF OBJECT_ID(N'{Fence.Replace("'", "''")}', N'U') IS NULL {fence}",
                $"IF OBJECT_ID(N'{Ledger.Replace("'", "''")}', N'U') IS NULL {ledger}",
            ],
            LedgerEngine.Postgres or LedgerEngine.MySql => [fence.Replace("CREATE TABLE", "CREATE TABLE IF NOT EXISTS"), ledger.Replace("CREATE TABLE", "CREATE TABLE IF NOT EXISTS")],
            _ => [fence, ledger],   // Oracle: "already exists" is ignored
        };
    }

    /// <summary>Creates the ledger tables if needed, outside any transaction (DDL commits on its own on some engines).</summary>
    public async Task EnsureAsync(DbConnection db, int timeout, CancellationToken ct)
    {
        foreach (var sql in CreateSql())
        {
            try { await ExecAsync(db, null, sql, timeout, ct); }
            catch (DbException ex) when (AlreadyExists(ex)) { /* created by another load at the same time */ }
        }
    }

    private bool AlreadyExists(DbException ex) => engine switch
    {
        LedgerEngine.Oracle => ex.Message.Contains("ORA-00955", StringComparison.Ordinal),
        LedgerEngine.SqlServer => ex.Message.Contains("There is already an object named", StringComparison.Ordinal),
        LedgerEngine.Postgres => ex.Message.Contains("23505", StringComparison.Ordinal) || ex.Message.Contains("already exists", StringComparison.Ordinal),
        _ => ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>
    /// Inside the load transaction, before anything is written: takes the fence row lock (waiting for any other attempt
    /// of this table to finish), then refuses the load if its load key already committed or a newer attempt committed.
    /// </summary>
    public async Task ClaimAsync(DbConnection db, DbTransaction tx, string fenceKey, CommitFence fence, int timeout, CancellationToken ct)
    {
        fenceKey = K(fenceKey);
        var (_, _, _, now) = Types;
        string F(string c) => quote(c);
        switch (engine)
        {
            case LedgerEngine.SqlServer:
                await ExecAsync(db, tx, $"IF NOT EXISTS (SELECT 1 FROM {Fence} WITH (UPDLOCK, HOLDLOCK) WHERE {F("fence_key")} = {param(0)}) " +
                                        $"INSERT INTO {Fence} ({F("fence_key")}, {F("epoch")}, {F("attempt_id")}, {F("updated_at")}) VALUES ({param(0)}, 0, '', {now})", timeout, ct, fenceKey);
                break;
            case LedgerEngine.Postgres:
                await ExecAsync(db, tx, $"INSERT INTO {Fence} ({F("fence_key")}, {F("epoch")}, {F("attempt_id")}, {F("updated_at")}) VALUES ({param(0)}, 0, '', {now}) ON CONFLICT DO NOTHING", timeout, ct, fenceKey);
                break;
            case LedgerEngine.MySql:
                await ExecAsync(db, tx, $"INSERT IGNORE INTO {Fence} ({F("fence_key")}, {F("epoch")}, {F("attempt_id")}, {F("updated_at")}) VALUES ({param(0)}, 0, '', {now})", timeout, ct, fenceKey);
                break;
            default:
                try { await ExecAsync(db, tx, $"INSERT INTO {Fence} ({F("fence_key")}, {F("epoch")}, {F("attempt_id")}, {F("updated_at")}) VALUES ({param(0)}, 0, ' ', {now})", timeout, ct, fenceKey); }
                catch (DbException ex) when (ex.Message.Contains("ORA-00001", StringComparison.Ordinal)) { /* the row exists; Oracle keeps the transaction */ }
                break;
        }
        var lockSql = engine == LedgerEngine.SqlServer
            ? $"SELECT {F("epoch")} FROM {Fence} WITH (UPDLOCK, HOLDLOCK) WHERE {F("fence_key")} = {param(0)}"
            : $"SELECT {F("epoch")} FROM {Fence} WHERE {F("fence_key")} = {param(0)} FOR UPDATE";
        var committedEpoch = Convert.ToInt64(await ScalarAsync(db, tx, lockSql, timeout, ct, fenceKey) ?? 0L, System.Globalization.CultureInfo.InvariantCulture);

        if (await FindAsync(db, tx, fenceKey, fence.LoadKey, timeout, ct) is { } done) throw new LoadAlreadyCommittedException(done);
        if (committedEpoch > fence.Epoch) throw new StaleAttemptException(fence.Epoch, committedEpoch);
    }

    /// <summary>Records this load, still inside the load transaction, just before COMMIT.</summary>
    public async Task RecordAsync(DbConnection db, DbTransaction tx, string fenceKey, CommitFence fence, WriteSummary summary, int timeout, CancellationToken ct)
    {
        fenceKey = K(fenceKey);
        var (_, _, _, now) = Types;
        string F(string c) => quote(c);
        await ExecAsync(db, tx, $"UPDATE {Fence} SET {F("epoch")} = {param(1)}, {F("attempt_id")} = {param(2)}, {F("updated_at")} = {now} WHERE {F("fence_key")} = {param(0)}",
            timeout, ct, fenceKey, fence.Epoch, fence.AttemptId.ToString("N"));
        await ExecAsync(db, tx, $"INSERT INTO {Ledger} ({F("fence_key")}, {F("load_key")}, {F("attempt_id")}, {F("epoch")}, {F("watermark")}, {F("rows_inserted")}, {F("rows_updated")}, {F("rows_deleted")}, {F("committed_at")}) " +
                                $"VALUES ({param(0)}, {param(1)}, {param(2)}, {param(3)}, {param(4)}, {param(5)}, {param(6)}, {param(7)}, {now})",
            timeout, ct, fenceKey, fence.LoadKey.ToString("N"), fence.AttemptId.ToString("N"), fence.Epoch, (object?)fence.Watermark ?? DBNull.Value,
            summary.Inserted, summary.Updated, summary.Deleted);
        fence.Applied = true;
    }

    /// <summary>Reads the ledger without locking (before a run starts): this load's commit and the newest commit for the table.</summary>
    public async Task<LedgerState> ReadAsync(DbConnection db, string fenceKey, Guid loadKey, int timeout, CancellationToken ct)
    {
        fenceKey = K(fenceKey);
        var exists = engine switch
        {
            LedgerEngine.SqlServer => $"SELECT CASE WHEN OBJECT_ID(N'{Ledger.Replace("'", "''")}', N'U') IS NULL THEN 0 ELSE 1 END",
            LedgerEngine.Postgres => $"SELECT CASE WHEN to_regclass({param(0)}) IS NULL THEN 0 ELSE 1 END",
            LedgerEngine.MySql => $"SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = {(string.IsNullOrEmpty(schema) ? "DATABASE()" : param(0))} AND table_name = '{LedgerTable}'",
            _ => $"SELECT COUNT(*) FROM all_tables WHERE owner = {param(0)} AND table_name = '{LedgerTable}'",
        };
        var arg = engine switch { LedgerEngine.Postgres => (object)Ledger, _ => schema };
        if (Convert.ToInt64(await ScalarAsync(db, null, exists, timeout, ct, arg), System.Globalization.CultureInfo.InvariantCulture) == 0) return new(null, null);
        var mine = await FindAsync(db, null, fenceKey, loadKey, timeout, ct);
        string F(string c) => quote(c);
        var latestSql = $"SELECT {Columns} FROM {Ledger} WHERE {F("fence_key")} = {param(0)} AND {F("epoch")} = (SELECT MAX({F("epoch")}) FROM {Ledger} WHERE {F("fence_key")} = {param(0)})";
        LedgerCommit? latest = null;
        await using (var cmd = Command(db, null, latestSql, timeout, fenceKey))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            if (await r.ReadAsync(ct)) latest = Read(r);
        return new(mine, latest);
    }

    private string Columns => string.Join(", ", new[] { "load_key", "attempt_id", "epoch", "watermark", "rows_inserted", "rows_updated", "rows_deleted", "committed_at" }.Select(quote));

    private async Task<LedgerCommit?> FindAsync(DbConnection db, DbTransaction? tx, string fenceKey, Guid loadKey, int timeout, CancellationToken ct)
    {
        string F(string c) => quote(c);
        await using var cmd = Command(db, tx, $"SELECT {Columns} FROM {Ledger} WHERE {F("fence_key")} = {param(0)} AND {F("load_key")} = {param(1)}", timeout, fenceKey, loadKey.ToString("N"));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    private static LedgerCommit Read(DbDataReader r)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return new(Guid.Parse(Convert.ToString(r.GetValue(0), inv)!.Trim()), Guid.Parse(Convert.ToString(r.GetValue(1), inv)!.Trim()), Convert.ToInt64(r.GetValue(2), inv),
            r.IsDBNull(3) ? null : Convert.ToString(r.GetValue(3), inv), Convert.ToInt64(r.GetValue(4), inv), Convert.ToInt64(r.GetValue(5), inv), Convert.ToInt64(r.GetValue(6), inv),
            Convert.ToDateTime(r.GetValue(7), inv));
    }

    private DbCommand Command(DbConnection db, DbTransaction? tx, string sql, int timeout, params object?[] args)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.CommandTimeout = timeout;
        for (var i = 0; i < args.Length; i++)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = engine == LedgerEngine.Oracle ? $"p{i}" : $"@p{i}";
            p.Value = args[i] ?? DBNull.Value;
            cmd.Parameters.Add(p);
        }
        if (engine == LedgerEngine.Oracle) cmd.GetType().GetProperty("BindByName")?.SetValue(cmd, true);
        return cmd;
    }

    private async Task ExecAsync(DbConnection db, DbTransaction? tx, string sql, int timeout, CancellationToken ct, params object?[] args)
    {
        await using var cmd = Command(db, tx, sql, timeout, args);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<object?> ScalarAsync(DbConnection db, DbTransaction? tx, string sql, int timeout, CancellationToken ct, params object?[] args)
    {
        await using var cmd = Command(db, tx, sql, timeout, args);
        var v = await cmd.ExecuteScalarAsync(ct);
        return v is DBNull ? null : v;
    }
}
