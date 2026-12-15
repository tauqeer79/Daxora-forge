using System.Data.Common;
using System.Globalization;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Data;

namespace DataEngineering.Connectors.Oracle;

/// <summary>
/// Oracle change capture with Flashback Version Query (no LogMiner, no extra option or edition). Each run takes the current
/// SCN, lists the keys of every row version that started or ended since the last synced SCN, and joins them to the table
/// as of the current SCN: present → upsert, gone → delete. Reads are consistent at that SCN. Needs a primary key, the
/// FLASHBACK privilege on the table (GRANT FLASHBACK ON owner.table TO etl_user), and enough undo retention to cover the
/// time between runs; DDL on the table (ALTER, TRUNCATE) breaks the history and needs a full reload.
/// </summary>
public static class OracleChangeCapture
{
    public sealed record Column(string Name, int KeyOrder);
    public sealed record TableInfo(IReadOnlyList<Column> Columns)
    {
        public IReadOnlyList<string> Keys => Columns.Where(c => c.KeyOrder > 0).OrderBy(c => c.KeyOrder).Select(c => c.Name).ToList();
    }

    static string Lit(string s) => "'" + s.Replace("'", "''") + "'";

    public static string InfoSql(string owner, string table) => $"""
        SELECT c.column_name, NVL(k.position, 0)
          FROM all_tab_columns c
          LEFT JOIN (SELECT cc.column_name, cc.position FROM all_constraints ac
                       JOIN all_cons_columns cc ON cc.owner = ac.owner AND cc.constraint_name = ac.constraint_name
                      WHERE ac.owner = {Lit(owner)} AND ac.table_name = {Lit(table)} AND ac.constraint_type = 'P') k ON k.column_name = c.column_name
         WHERE c.owner = {Lit(owner)} AND c.table_name = {Lit(table)}
         ORDER BY c.column_id
        """;

    /// <summary>
    /// The current SCN: V$DATABASE or DBMS_FLASHBACK when granted, otherwise from the clock. The clock's SCN is a few seconds
    /// behind: nothing is lost (the next run starts there), but changes committed in the last seconds wait for the next run.
    /// </summary>
    public const string ScnSql = "SELECT CURRENT_SCN FROM V$DATABASE";
    public const string ScnFlashbackSql = "SELECT DBMS_FLASHBACK.GET_SYSTEM_CHANGE_NUMBER FROM DUAL";
    public const string ScnFallbackSql = "SELECT TIMESTAMP_TO_SCN(SYSTIMESTAMP) FROM DUAL";

    /// <summary>The read for this run; pure so it is tested without a server. SCNs are numbers the platform produced, written as literals.</summary>
    public static (string Sql, bool Initial) Plan(string owner, string table, TableInfo info, long? since, long upper)
    {
        if (info.Columns.Count == 0) throw new InvalidOperationException($"Table {owner}.{table} was not found (check the owner, the name's case, and SELECT rights).");
        var keys = info.Keys;
        if (keys.Count == 0) throw new InvalidOperationException($"{owner}.{table} has no primary key; change capture needs one.");
        var q = OracleConnector.Quote;
        var t = $"{q(owner)}.{q(table)}";
        var op = q(IChangeReader.OperationColumn);
        var cols = info.Columns.Select(c => c.Name).Where(c => c != IChangeReader.OperationColumn).ToList();
        var at = upper.ToString(CultureInfo.InvariantCulture);
        if (since is null)
            return ($"SELECT 'I' AS {op}, {string.Join(", ", cols.Select(q))} FROM {t} AS OF SCN {at}", true);
        if (since.Value > upper) throw new InvalidOperationException($"The last synced SCN ({since}) is ahead of the database's current SCN ({upper}); the source may have been restored. Reset the pipeline's watermark to reload.");
        var from = since.Value.ToString(CultureInfo.InvariantCulture);
        var keySet = keys.ToHashSet(StringComparer.Ordinal);
        var select = cols.Select(c => (keySet.Contains(c) ? "c." : "t.") + q(c) + " AS " + q(c));
        var join = string.Join(" AND ", keys.Select(k => $"t.{q(k)} = c.{q(k)}"));
        var keyList = string.Join(", ", keys.Select(q));
        return ($"SELECT CASE WHEN t.{q(keys[0])} IS NULL THEN 'D' ELSE 'U' END AS {op}, {string.Join(", ", select)} " +
                $"FROM (SELECT DISTINCT {keyList} FROM {t} VERSIONS BETWEEN SCN {from} AND {at} " +
                $"WHERE VERSIONS_STARTSCN >= {from} OR VERSIONS_ENDSCN >= {from}) c " +
                $"LEFT JOIN {t} AS OF SCN {at} t ON {join}", false);
    }

    /// <summary>Oracle errors that mean the history is no longer available, in words.</summary>
    public static string? Explain(string message) =>
        message.Contains("ORA-30052") || message.Contains("ORA-01555") || message.Contains("ORA-08180") || message.Contains("ORA-08181")
            ? "Oracle no longer has the history back to the last synced SCN (undo retention is shorter than the time since the last run). Reset the pipeline's watermark to reload the table in full, and raise UNDO_RETENTION or run the pipeline more often."
        : message.Contains("ORA-01466")
            ? "The table's definition changed (ALTER or TRUNCATE) since the last run, so Oracle cannot compare versions across it. Reset the pipeline's watermark to reload the table in full."
        : message.Contains("ORA-01031")
            ? "The connection's user needs the FLASHBACK privilege on this table: GRANT FLASHBACK ON owner.table TO etl_user (and SELECT)."
        : null;

    public static async Task<IRowReader> OpenAsync(Func<DbConnection> connect, string owner, string table, long? since, int timeout, CancellationToken ct)
    {
        TableInfo info;
        long upper;
        bool exact;
        await using (var db = connect())
        {
            await db.OpenAsync(ct);
            var cols = new List<Column>();
            await using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = InfoSql(owner, table);
                cmd.CommandTimeout = timeout;
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) cols.Add(new(r.GetString(0), Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture)));
            }
            info = new(cols);
            (upper, exact) = await ScnAsync(db, timeout, ct);
        }
        var (sql, initial) = Plan(owner, table, info, since, upper);
        try
        {
            var inner = await AdoRowReader.OpenAsync(connect(), sql, timeout, ct);
            return new ChangeReader(inner, upper, initial, info.Keys, since, exact);
        }
        catch (DbException ex) when (Explain(ex.Message) is { } why) { throw new InvalidOperationException($"{why} ({ex.Message.Split('\n')[0]})", ex); }
    }

    private static async Task<(long Scn, bool Exact)> ScnAsync(DbConnection db, int timeout, CancellationToken ct)
    {
        foreach (var sql in new[] { ScnSql, ScnFlashbackSql, ScnFallbackSql })
        {
            try
            {
                await using var cmd = db.CreateCommand();
                cmd.CommandText = sql;
                cmd.CommandTimeout = timeout;
                return (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture), sql != ScnFallbackSql);
            }
            catch (DbException ex) when (sql != ScnFallbackSql && (ex.Message.Contains("ORA-00942") || ex.Message.Contains("ORA-01031") || ex.Message.Contains("ORA-00904") || ex.Message.Contains("PLS-00201"))) { }
        }
        throw new InvalidOperationException("Could not read the database's current SCN.");
    }

    private sealed class ChangeReader(IRowReader inner, long scn, bool initial, IReadOnlyList<string> keys, long? since, bool exact) : IChangeReader, IChangeDescription
    {
        public IReadOnlyList<SourceColumn> Columns => inner.Columns;
        public bool FilterPushedDown => true;
        public long SyncVersion => scn;
        public bool IsInitialLoad => initial;
        public IReadOnlyList<string> KeyColumns => keys;
        public string Describe => (initial
            ? $"Oracle change capture: initial full read as of SCN {scn}; the next run reads row versions after it (Flashback Version Query, limited by undo retention)."
            : $"Oracle change capture: rows changed between SCN {since} and {scn} (inserts, updates and deletes; read consistently as of SCN {scn}).")
            + (exact ? "" : " The SCN comes from the clock (no SELECT on V_$DATABASE or EXECUTE on DBMS_FLASHBACK), so changes committed in the last few seconds are read by the next run.");
        public IAsyncEnumerable<object?[]> ReadAsync(CancellationToken ct) => inner.ReadAsync(ct);
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
