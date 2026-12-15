using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Data;
using Microsoft.Data.SqlClient;

namespace DataEngineering.Connectors.SqlServer;

/// <summary>
/// SQL Server Change Tracking: net inserts, updates and deletes since the last synced version.
/// Requires ALTER DATABASE … SET CHANGE_TRACKING = ON and ALTER TABLE … ENABLE CHANGE_TRACKING on the source table,
/// a primary key on the table and VIEW CHANGE TRACKING permission for the connection's login.
/// </summary>
public static class SqlServerChangeTracking
{
    public sealed record TableInfo(bool Enabled, IReadOnlyList<string> Keys, IReadOnlyList<string> Columns, long Current, long? MinValid);

    internal const string InfoSql = """
        DECLARE @id int = OBJECT_ID(@obj);
        SELECT CASE WHEN EXISTS (SELECT 1 FROM sys.change_tracking_tables WHERE object_id = @id) THEN 1 ELSE 0 END,
               CHANGE_TRACKING_CURRENT_VERSION(), CHANGE_TRACKING_MIN_VALID_VERSION(@id), @id;
        SELECT c.name FROM sys.indexes i
          JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
          JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
         WHERE i.object_id = @id AND i.is_primary_key = 1 ORDER BY ic.key_ordinal;
        SELECT name FROM sys.columns WHERE object_id = @id ORDER BY column_id;
        """;

    internal static async Task<TableInfo> InfoAsync(string connectionString, string table, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = InfoSql;
        var prm = cmd.CreateParameter();
        prm.ParameterName = "@obj";
        prm.Value = table;
        cmd.Parameters.Add(prm);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        if (r.IsDBNull(3)) throw new InvalidOperationException($"Table {table} was not found.");
        var enabled = r.GetInt32(0) == 1;
        var current = r.IsDBNull(1) ? -1 : Convert.ToInt64(r.GetValue(1));
        long? min = r.IsDBNull(2) ? null : Convert.ToInt64(r.GetValue(2));
        var keys = new List<string>();
        await r.NextResultAsync(ct);
        while (await r.ReadAsync(ct)) keys.Add(r.GetString(0));
        var cols = new List<string>();
        await r.NextResultAsync(ct);
        while (await r.ReadAsync(ct)) cols.Add(r.GetString(0));
        return new(enabled, keys, cols, current, min);
    }

    /// <summary>Validates the table and returns the SQL that reads it; pure so it can be tested without a server.</summary>
    public static (string Sql, bool Initial) Plan(string table, TableInfo info, long? since)
    {
        if (info.Current < 0) throw new InvalidOperationException("Change tracking is not enabled on this database (ALTER DATABASE … SET CHANGE_TRACKING = ON).");
        if (!info.Enabled) throw new InvalidOperationException($"Change tracking is not enabled on {table} (ALTER TABLE {table} ENABLE CHANGE_TRACKING).");
        if (info.Keys.Count == 0) throw new InvalidOperationException($"{table} has no primary key; change tracking needs one.");
        var op = SqlServerTypes.Quote(IChangeReader.OperationColumn);
        var cols = info.Columns.Where(c => !c.Equals(IChangeReader.OperationColumn, StringComparison.OrdinalIgnoreCase)).ToList();
        if (since is null)
            return ($"SELECT 'I' AS {op}, {string.Join(", ", cols.Select(SqlServerTypes.Quote))} FROM {table}", true);
        if (info.MinValid is { } min && since.Value < min)
            throw new InvalidOperationException($"Change tracking history for {table} was cleaned up past the last synced version ({since} < minimum valid {min}). " +
                                                "Reset the watermark on the pipeline to run a full reload, or lengthen the database's CHANGE_RETENTION.");
        var keySet = new HashSet<string>(info.Keys, StringComparer.OrdinalIgnoreCase);
        var select = cols.Select(c => (keySet.Contains(c) ? "ct." : "t.") + SqlServerTypes.Quote(c) + " AS " + SqlServerTypes.Quote(c));
        var join = string.Join(" AND ", info.Keys.Select(k => $"t.{SqlServerTypes.Quote(k)} = ct.{SqlServerTypes.Quote(k)}"));
        return ($"SELECT ct.SYS_CHANGE_OPERATION AS {op}, {string.Join(", ", select)} FROM CHANGETABLE(CHANGES {table}, @since) AS ct " +
                $"LEFT JOIN {table} AS t ON {join} ORDER BY ct.SYS_CHANGE_VERSION", false);
    }

    internal static async Task<IRowReader> OpenAsync(string connectionString, string table, long? since, int timeout, CancellationToken ct)
    {
        // The version is captured before reading: changes made during the read may be applied again next run (idempotent upsert/delete).
        var info = await InfoAsync(connectionString, table, ct);
        var (sql, initial) = Plan(table, info, since);
        var inner = await AdoRowReader.OpenAsync(new SqlConnection(connectionString), sql, timeout, ct, initial ? null : ("@since", since!.Value));
        return new ChangeReader(inner, info.Current, initial, info.Keys);
    }

    private sealed class ChangeReader(IRowReader inner, long version, bool initial, IReadOnlyList<string> keys) : IChangeReader
    {
        public IReadOnlyList<SourceColumn> Columns => inner.Columns;
        public bool FilterPushedDown => true;
        public long SyncVersion => version;
        public bool IsInitialLoad => initial;
        public IReadOnlyList<string> KeyColumns => keys;
        public IAsyncEnumerable<object?[]> ReadAsync(CancellationToken ct) => inner.ReadAsync(ct);
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
