using System.Globalization;
using System.Text.RegularExpressions;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Data;
using DataEngineering.Domain;
using Microsoft.Data.SqlClient;

namespace DataEngineering.Connectors.SqlServer;

/// <summary>
/// SQL Server Change Data Capture (CDC). Used when a table has CDC but not Change Tracking (net changes, upserted and
/// deleted by key), and always for "Keep every change": every insert, update and delete in commit order, each with its
/// commit time and sequence, appended as rows (an audit history). Positions are LSNs, stored as "cdc:0x…".
/// Needs EXEC sys.sp_cdc_enable_db and sys.sp_cdc_enable_table on the source (SQL Server Agent runs the capture job),
/// and SELECT on the cdc schema for the connection's login. CDC keeps changes for its retention (3 days by default).
/// </summary>
public static class SqlServerCdc
{
    public sealed record Info(string? CaptureInstance, bool NetChanges, IReadOnlyList<string> Columns, IReadOnlyList<string> Keys, byte[]? MinLsn, byte[]? MaxLsn);

    public const string Prefix = "cdc:";

    public static string Format(byte[] lsn) => Prefix + "0x" + Convert.ToHexString(lsn);

    public static byte[]? Parse(string? position)
    {
        if (string.IsNullOrEmpty(position)) return null;
        if (!position.StartsWith(Prefix + "0x", StringComparison.Ordinal))
            throw new InvalidOperationException($"The stored position ({position}) is not a CDC position; this pipeline used Change Tracking before. Reset the pipeline's watermark to reload the table once and continue with CDC.");
        var b = Convert.FromHexString(position[(Prefix.Length + 2)..]);
        if (b.Length != 10) throw new InvalidOperationException($"The stored CDC position ({position}) is damaged; reset the pipeline's watermark.");
        return b;
    }

    public static int Compare(byte[] a, byte[] b)
    {
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++) if (a[i] != b[i]) return a[i].CompareTo(b[i]);
        return a.Length.CompareTo(b.Length);
    }

    internal const string InfoSql = """
        DECLARE @id int = OBJECT_ID(@obj);
        IF @id IS NULL BEGIN SELECT CAST(NULL AS sysname), CAST(0 AS bit), CAST(NULL AS binary(10)), CAST(NULL AS binary(10)); RETURN; END
        IF OBJECT_ID('cdc.change_tables') IS NULL OR NOT EXISTS (SELECT 1 FROM sys.tables WHERE object_id = @id AND is_tracked_by_cdc = 1)
        BEGIN SELECT CAST(NULL AS sysname), CAST(0 AS bit), CAST(NULL AS binary(10)), CAST(NULL AS binary(10)); RETURN; END
        DECLARE @ci sysname, @net bit;
        SELECT TOP 1 @ci = capture_instance, @net = supports_net_changes FROM cdc.change_tables WHERE source_object_id = @id ORDER BY create_date DESC;
        SELECT @ci, @net, sys.fn_cdc_get_min_lsn(@ci), sys.fn_cdc_get_max_lsn();
        SELECT cc.column_name FROM cdc.captured_columns cc JOIN cdc.change_tables ct ON ct.object_id = cc.object_id
         WHERE ct.capture_instance = @ci ORDER BY cc.column_ordinal;
        SELECT c.name FROM sys.indexes i
          JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
          JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
         WHERE i.object_id = @id AND i.is_primary_key = 1 ORDER BY ic.key_ordinal;
        """;

    /// <summary>
    /// The read for this run; pure so it is tested without a server. Returns null SQL when there is nothing new
    /// (the position stays). @from and @to are LSN parameters.
    /// </summary>
    public static (string? Sql, bool Initial, byte[]? From, byte[]? To) Plan(string table, Info info, byte[]? since, bool history)
    {
        if (info.CaptureInstance is null)
            throw new InvalidOperationException($"Change Data Capture is not enabled on {table} (EXEC sys.sp_cdc_enable_table), and Change Tracking is not either.");
        if (!Regex.IsMatch(info.CaptureInstance, "^[A-Za-z0-9_]{1,100}$")) throw new InvalidOperationException($"Unexpected CDC capture instance name '{info.CaptureInstance}'.");
        if (info.MaxLsn is null) throw new InvalidOperationException("The CDC capture job has not recorded anything yet (is SQL Server Agent running?).");
        var q = SqlServerTypes.Quote;
        var cols = info.Columns.Where(c => c != IChangeReader.OperationColumn).ToList();
        var list = string.Join(", ", cols.Select(q));
        if (since is null)
        {
            var extra = history
                ? $"'I' AS {q(ChangeTrackingInfo.SourceOperation)}, CAST(SYSUTCDATETIME() AS datetime2) AS {q(ChangeTrackingInfo.SourceTime)}, CONVERT(varchar(22), @to, 1) AS {q(ChangeTrackingInfo.SourceSequence)}"
                : $"'I' AS {q(IChangeReader.OperationColumn)}";
            return ($"SELECT {extra}, {list} FROM {table}", true, null, info.MaxLsn);
        }
        if (info.MinLsn is { } min && Compare(since, min) < 0 && !min.All(b => b == 0))
            throw new InvalidOperationException($"CDC has already cleaned up changes after the last synced position (retention is 3 days by default), so changes in between are gone. Reset the pipeline's watermark to reload the table in full, and run it more often or lengthen CDC retention.");
        if (Compare(since, info.MaxLsn) >= 0) return (null, false, since, since);
        var ci = info.CaptureInstance;
        if (history)
            return ($"SELECT CASE __$operation WHEN 1 THEN 'D' WHEN 2 THEN 'I' ELSE 'U' END AS {q(ChangeTrackingInfo.SourceOperation)}, " +
                    $"CAST(sys.fn_cdc_map_lsn_to_time(__$start_lsn) AS datetime2) AS {q(ChangeTrackingInfo.SourceTime)}, " +
                    $"CONVERT(varchar(22), __$start_lsn, 1) + ':' + CONVERT(varchar(22), __$seqval, 1) AS {q(ChangeTrackingInfo.SourceSequence)}, {list} " +
                    $"FROM cdc.fn_cdc_get_all_changes_{ci}(sys.fn_cdc_increment_lsn(@from), @to, N'all') ORDER BY __$start_lsn, __$seqval", false, since, info.MaxLsn);
        if (!info.NetChanges)
            throw new InvalidOperationException($"{table}'s CDC capture instance was created without net changes (@supports_net_changes = 1 needs a primary key). Turn on \"Keep every change\", or enable Change Tracking on the table.");
        return ($"SELECT CASE __$operation WHEN 1 THEN 'D' ELSE 'U' END AS {q(IChangeReader.OperationColumn)}, {list} " +
                $"FROM cdc.fn_cdc_get_net_changes_{ci}(sys.fn_cdc_increment_lsn(@from), @to, N'all')", false, since, info.MaxLsn);
    }

    internal static async Task<Info> InfoAsync(string connectionString, string table, CancellationToken ct)
    {
        await using var db = new SqlConnection(connectionString);
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = InfoSql;
        var prm = cmd.CreateParameter(); prm.ParameterName = "@obj"; prm.Value = table; cmd.Parameters.Add(prm);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        var ci = r.IsDBNull(0) ? null : r.GetString(0);
        var net = !r.IsDBNull(1) && r.GetBoolean(1);
        var min = r.IsDBNull(2) ? null : (byte[])r.GetValue(2);
        var max = r.IsDBNull(3) ? null : (byte[])r.GetValue(3);
        var cols = new List<string>(); var keys = new List<string>();
        if (ci is not null)
        {
            if (await r.NextResultAsync(ct)) while (await r.ReadAsync(ct)) cols.Add(r.GetString(0));
            if (await r.NextResultAsync(ct)) while (await r.ReadAsync(ct)) keys.Add(r.GetString(0));
        }
        return new(ci, net, cols, keys, min, max);
    }

    /// <summary>Whether a table is tracked by CDC (to choose it when Change Tracking is off).</summary>
    internal static async Task<bool> EnabledAsync(string connectionString, string table, CancellationToken ct) =>
        (await InfoAsync(connectionString, table, ct)).CaptureInstance is not null;

    internal static async Task<IRowReader> OpenAsync(string connectionString, string table, string? sinceText, bool history, int timeout, CancellationToken ct)
    {
        var info = await InfoAsync(connectionString, table, ct);
        var since = Parse(sinceText);
        var (sql, initial, from, to) = Plan(table, info, since, history);
        var prms = new List<(string, object)>();
        if (from is not null) prms.Add(("@from", from));
        if (to is not null) prms.Add(("@to", to));
        IRowReader inner;
        if (sql is null)
        {
            // Nothing new: an empty read with the table's shape.
            var cols = history ? $"'I' AS {SqlServerTypes.Quote(ChangeTrackingInfo.SourceOperation)}, CAST(NULL AS datetime2) AS {SqlServerTypes.Quote(ChangeTrackingInfo.SourceTime)}, CAST(NULL AS varchar(50)) AS {SqlServerTypes.Quote(ChangeTrackingInfo.SourceSequence)}"
                : $"'U' AS {SqlServerTypes.Quote(IChangeReader.OperationColumn)}";
            inner = await AdoRowReader.OpenAsync(new SqlConnection(connectionString), $"SELECT TOP (0) {cols}, {string.Join(", ", info.Columns.Select(SqlServerTypes.Quote))} FROM {table}", timeout, ct);
        }
        else inner = await AdoRowReader.OpenAsync(new SqlConnection(connectionString), sql, timeout, ct, prms);
        // The CDC functions return every column as nullable; the source's shape (for drift checks) is the table's.
        var nullable = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        await using (var db = new SqlConnection(connectionString))
        {
            await db.OpenAsync(ct);
            await using var cmd = new SqlCommand("SELECT name, is_nullable FROM sys.columns WHERE object_id = OBJECT_ID(@t)", db) { CommandTimeout = timeout };
            cmd.Parameters.AddWithValue("@t", table);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) nullable[r.GetString(0)] = r.GetBoolean(1);
        }
        var columns = inner.Columns.Select(c => nullable.TryGetValue(c.Name, out var n) ? c with { Nullable = n } : c).ToList();
        return new Reader(inner, columns, Format(to ?? since!), initial, info.Keys, history, since is null ? null : Format(since));
    }

    private sealed class Reader(IRowReader inner, IReadOnlyList<SourceColumn> columns, string position, bool initial, IReadOnlyList<string> keys, bool history, string? since) : IChangeReader, IChangeDescription
    {
        public IReadOnlyList<SourceColumn> Columns => columns;
        public bool FilterPushedDown => true;
        public long SyncVersion => 0;
        public string SyncPosition => position;
        public bool IsInitialLoad => initial;
        public IReadOnlyList<string> KeyColumns => keys;
        public string Describe => initial
            ? $"SQL Server CDC: initial full read; the next run reads changes after {position}."
            : history ? $"SQL Server CDC: every change from {since} up to {position}, in commit order, appended with its operation, time and sequence."
                      : $"SQL Server CDC: net changes from {since} up to {position} (inserts, updates and deletes).";
        public IAsyncEnumerable<object?[]> ReadAsync(CancellationToken ct) => inner.ReadAsync(ct);
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
