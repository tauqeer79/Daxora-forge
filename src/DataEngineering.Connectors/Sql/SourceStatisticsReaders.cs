using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using DataEngineering.Connectors.Abstractions;

namespace DataEngineering.Connectors.Sql;

/// <summary>Catalog figures and optimizer estimates for SQL Server, PostgreSQL and Oracle. Every query here is read-only.</summary>
public static class SourceStatisticsReaders
{
    private static async Task<List<object?[]>> RowsAsync(DbConnection db, string sql, int timeout, CancellationToken ct, params (string Name, object Value)[] prm)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = timeout;
        foreach (var (n, v) in prm) { var p = cmd.CreateParameter(); p.ParameterName = n; p.Value = v; cmd.Parameters.Add(p); }
        var rows = new List<object?[]>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) { var a = new object?[r.FieldCount]; for (var i = 0; i < a.Length; i++) a[i] = r.IsDBNull(i) ? null : r.GetValue(i); rows.Add(a); }
        return rows;
    }

    private static long? L(object? v) => v is null ? null : Convert.ToInt64(v, CultureInfo.InvariantCulture);

    private static List<SourceIndex> Indexes(List<object?[]> rows) => rows
        .GroupBy(r => (string)r[0]!)
        .Select(g => new SourceIndex(g.Key, g.Select(r => (string)r[1]!).ToList(), Convert.ToBoolean(g.First()[2]), Convert.ToBoolean(g.First()[3])))
        .ToList();

    // ---------------------------------------------------------------- SQL Server

    public static async Task<SourceStatistics> SqlServerAsync(DbConnection db, string? schema, string? table, string? query, string? where, int timeout, CancellationToken ct)
    {
        await db.OpenAsync(ct);
        long? rows = null, bytes = null; DateTimeOffset? updated = null; var idx = new List<SourceIndex>();
        string from;
        if (table is not null)
        {
            var name = $"{Q(schema!)}.{Q(table)}";
            from = name;
            var t = await RowsAsync(db, """
                SELECT SUM(CASE WHEN p.index_id IN (0, 1) THEN p.row_count ELSE 0 END), SUM(p.used_page_count) * 8192,
                       (SELECT MAX(STATS_DATE(s.object_id, s.stats_id)) FROM sys.stats s WHERE s.object_id = OBJECT_ID(@t))
                FROM sys.dm_db_partition_stats p WHERE p.object_id = OBJECT_ID(@t)
                """, timeout, ct, ("@t", name));
            if (t.Count > 0) { rows = L(t[0][0]); bytes = L(t[0][1]); updated = t[0][2] is DateTime d ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)) : null; }
            idx = Indexes(await RowsAsync(db, """
                SELECT i.name, c.name, i.is_unique, CASE WHEN i.type = 1 THEN 1 ELSE 0 END
                FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0
                JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                WHERE i.object_id = OBJECT_ID(@t) AND i.name IS NOT NULL ORDER BY i.name, ic.key_ordinal
                """, timeout, ct, ("@t", name)));
        }
        else from = $"({query}) AS q";
        long? estimated = null;
        if (where is not null || query is not null)
        {
            // SHOWPLAN returns the optimizer's plan without running the query.
            await using (var on = db.CreateCommand()) { on.CommandText = "SET SHOWPLAN_XML ON"; await on.ExecuteNonQueryAsync(ct); }
            try
            {
                var plan = await RowsAsync(db, $"SELECT * FROM {from}" + (where is null ? "" : $" WHERE {where}"), timeout, ct);
                if (plan.Count > 0 && plan[0][0] is string xml)
                {
                    var stmt = XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "StmtSimple");
                    if (double.TryParse(stmt?.Attribute("StatementEstRows")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var est)) estimated = (long)Math.Round(est);
                }
            }
            finally { await using var off = db.CreateCommand(); off.CommandText = "SET SHOWPLAN_XML OFF"; await off.ExecuteNonQueryAsync(CancellationToken.None); }
        }
        return new(rows, bytes, idx, estimated, "SQL Server partition statistics and its optimizer's estimate (SHOWPLAN; the query is not run)", updated, db.DataSource);
    }

    private static string Q(string n) => "[" + n.Replace("]", "]]") + "]";

    // ---------------------------------------------------------------- PostgreSQL

    public static async Task<SourceStatistics> PostgresAsync(DbConnection db, string? schema, string? table, string? query, string? where, int timeout, CancellationToken ct)
    {
        await db.OpenAsync(ct);
        long? rows = null, bytes = null; DateTimeOffset? updated = null; var idx = new List<SourceIndex>();
        string from;
        if (table is not null)
        {
            var name = $"{PQ(schema!)}.{PQ(table)}";
            from = name;
            var t = await RowsAsync(db, """
                SELECT GREATEST(c.reltuples, 0)::bigint, pg_total_relation_size(c.oid), GREATEST(s.last_analyze, s.last_autoanalyze)
                FROM pg_class c LEFT JOIN pg_stat_user_tables s ON s.relid = c.oid WHERE c.oid = to_regclass(@t)
                """, timeout, ct, ("t", name));
            if (t.Count > 0) { rows = L(t[0][0]); bytes = L(t[0][1]); updated = t[0][2] switch { DateTime d => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)), DateTimeOffset o => o, _ => null }; }
            idx = Indexes(await RowsAsync(db, """
                SELECT i.relname, a.attname, x.indisunique, x.indisclustered
                FROM pg_index x JOIN pg_class i ON i.oid = x.indexrelid
                JOIN LATERAL unnest(x.indkey) WITH ORDINALITY k(attnum, n) ON true
                JOIN pg_attribute a ON a.attrelid = x.indrelid AND a.attnum = k.attnum
                WHERE x.indrelid = to_regclass(@t) ORDER BY i.relname, k.n
                """, timeout, ct, ("t", name)));
            // reltuples is -1 (shown as 0 here) for a table never analysed.
            if (rows == 0 && updated is null) rows = null;
        }
        else from = $"({query}) q";
        long? estimated = null;
        if (where is not null || query is not null)
        {
            var plan = await RowsAsync(db, $"EXPLAIN (FORMAT JSON) SELECT * FROM {from}" + (where is null ? "" : $" WHERE {where}"), timeout, ct);
            if (plan.Count > 0 && plan[0][0]?.ToString() is { } json)
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement[0].GetProperty("Plan").TryGetProperty("Plan Rows", out var pr)) estimated = (long)pr.GetDouble();
            }
        }
        return new(rows, bytes, idx, estimated, "PostgreSQL planner statistics (pg_class, last ANALYZE) and its EXPLAIN estimate (the query is not run)", updated);
    }

    private static string PQ(string n) => "\"" + n.Replace("\"", "\"\"") + "\"";

    // ---------------------------------------------------------------- Oracle

    public static async Task<SourceStatistics> OracleAsync(DbConnection db, string? owner, string? table, string? query, string? where, int timeout, CancellationToken ct)
    {
        await db.OpenAsync(ct);
        long? rows = null, bytes = null; DateTimeOffset? updated = null; var idx = new List<SourceIndex>();
        string from;
        if (table is not null)
        {
            from = $"{PQ(owner!)}.{PQ(table)}";
            var t = await RowsAsync(db, "SELECT NUM_ROWS, BLOCKS * 8192, LAST_ANALYZED FROM ALL_TABLES WHERE OWNER = :o AND TABLE_NAME = :t", timeout, ct, ("o", owner!), ("t", table));
            if (t.Count > 0) { rows = L(t[0][0]); bytes = L(t[0][1]); updated = t[0][2] is DateTime d ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)) : null; }
            idx = Indexes(await RowsAsync(db, """
                SELECT i.INDEX_NAME, c.COLUMN_NAME, CASE WHEN i.UNIQUENESS = 'UNIQUE' THEN 1 ELSE 0 END, 0
                FROM ALL_INDEXES i JOIN ALL_IND_COLUMNS c ON c.INDEX_OWNER = i.OWNER AND c.INDEX_NAME = i.INDEX_NAME
                WHERE i.TABLE_OWNER = :o AND i.TABLE_NAME = :t ORDER BY i.INDEX_NAME, c.COLUMN_POSITION
                """, timeout, ct, ("o", owner!), ("t", table)));
        }
        else from = $"({query}) q";
        long? estimated = null;
        if (where is not null || query is not null)
        {
            var id = "dx" + Guid.NewGuid().ToString("N")[..20];
            await using (var ex = db.CreateCommand())
            {
                ex.CommandText = $"EXPLAIN PLAN SET STATEMENT_ID = '{id}' FOR SELECT * FROM {from}" + (where is null ? "" : $" WHERE {where}");
                ex.CommandTimeout = timeout;
                await ex.ExecuteNonQueryAsync(ct);
            }
            var plan = await RowsAsync(db, "SELECT CARDINALITY FROM PLAN_TABLE WHERE STATEMENT_ID = :s AND ID = 0", timeout, ct, ("s", id));
            if (plan.Count > 0) estimated = L(plan[0][0]);
            await using var del = db.CreateCommand();
            del.CommandText = $"DELETE FROM PLAN_TABLE WHERE STATEMENT_ID = '{id}'";
            await del.ExecuteNonQueryAsync(CancellationToken.None);
        }
        return new(rows, bytes, idx, estimated, "Oracle optimizer statistics (ALL_TABLES, last DBMS_STATS) and its EXPLAIN PLAN estimate (the query is not run)", updated);
    }
}
