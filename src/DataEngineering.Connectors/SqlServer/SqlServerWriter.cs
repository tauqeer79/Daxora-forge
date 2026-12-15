using System.Data;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using DataEngineering.Connectors.Sql;
using Microsoft.Data.SqlClient;

namespace DataEngineering.Connectors.SqlServer;

public static class SqlServerTypes
{
    public static string Quote(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier) || identifier.Length > 128)
            throw new ArgumentException($"'{identifier}' is not a valid SQL Server identifier (1 to 128 characters).");
        return "[" + identifier.Replace("]", "]]") + "]";
    }

    public static string Ddl(ColumnType t) => t.Type switch
    {
        CanonicalType.String => t.Length is > 0 and <= 4000 ? $"nvarchar({t.Length})" : "nvarchar(max)",
        CanonicalType.Int32 => "int",
        CanonicalType.Int64 => "bigint",
        CanonicalType.Decimal => $"decimal({Math.Clamp(t.Precision ?? 18, 1, 38)},{Math.Clamp(t.Scale ?? 2, 0, Math.Clamp(t.Precision ?? 18, 1, 38))})",
        CanonicalType.Double => "float",
        CanonicalType.Boolean => "bit",
        CanonicalType.Date => "date",
        CanonicalType.DateTime => "datetime2(7)",
        CanonicalType.DateTimeOffset => "datetimeoffset(7)",
        CanonicalType.Guid => "uniqueidentifier",
        CanonicalType.Binary => "varbinary(max)",
        _ => "nvarchar(max)"
    };

    public static Type Clr(ColumnType t) => t.Type switch
    {
        CanonicalType.String => typeof(string),
        CanonicalType.Int32 => typeof(int),
        CanonicalType.Int64 => typeof(long),
        CanonicalType.Decimal => typeof(decimal),
        CanonicalType.Double => typeof(double),
        CanonicalType.Boolean => typeof(bool),
        CanonicalType.Date or CanonicalType.DateTime => typeof(DateTime),
        CanonicalType.DateTimeOffset => typeof(DateTimeOffset),
        CanonicalType.Guid => typeof(Guid),
        CanonicalType.Binary => typeof(byte[]),
        _ => typeof(string)
    };

    /// <summary>Broad families used by the preflight to spot a mapping that cannot fit an existing column.</summary>
    public static string Family(string sqlType) => sqlType.ToLowerInvariant() switch
    {
        "char" or "nchar" or "varchar" or "nvarchar" or "text" or "ntext" or "sysname" => "text",
        "tinyint" or "smallint" or "int" or "bigint" or "decimal" or "numeric" or "money" or "smallmoney" or "float" or "real" => "number",
        "bit" => "boolean",
        "date" or "datetime" or "datetime2" or "smalldatetime" or "datetimeoffset" => "date",
        "uniqueidentifier" => "guid",
        "binary" or "varbinary" or "image" or "timestamp" or "rowversion" => "binary",
        _ => "other"
    };

    public static string Family(CanonicalType t) => t switch
    {
        CanonicalType.String => "text",
        CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double => "number",
        CanonicalType.Boolean => "boolean",
        CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset => "date",
        CanonicalType.Guid => "guid",
        CanonicalType.Binary => "binary",
        _ => "other"
    };
}

/// <summary>
/// Loads one table with SqlBulkCopy. Everything (truncate or recreate plus every batch) runs in one
/// transaction, so a failed Replace leaves the previous data intact.
/// </summary>
public sealed class SqlServerWriter(string connectionString, TargetTableSpec spec) : ITableWriter, ITextWideningWriter, IKeyDeleteWriter, IInDatabaseWriter, IPartitionWriter
{
    private (string Column, DateTime From, DateTime To)? _range;
    public void ReplaceRange(string column, DateTime from, DateTime to) => _range = (column, from, to);

    public static string BuildRangeDeleteSql(string table, string column) =>
        $"DELETE FROM {table} WHERE {SqlServerTypes.Quote(column)} >= @from AND {SqlServerTypes.Quote(column)} < @to";

    private SqlCommand InDbCommand(string sql, object? watermark)
    {
        var cmd = new SqlCommand(watermark is null ? sql.Replace("{wm}", "NULL") : sql.Replace("{wm}", "@wm"), _db!, _tx) { CommandTimeout = spec.CommandTimeoutSeconds };
        if (watermark is not null) cmd.Parameters.AddWithValue("@wm", watermark);
        return cmd;
    }

    public async Task<object?> ScalarAsync(string sql, object? watermark, CancellationToken ct)
    {
        await using var cmd = InDbCommand(sql, watermark);
        var v = await cmd.ExecuteScalarAsync(ct);
        return v is DBNull ? null : v;
    }

    public async Task<long> InsertSelectAsync(string select, IReadOnlyList<string> columns, object? watermark, CancellationToken ct)
    {
        if (_rec is not null && _rec.Columns.Count > 0)
        {
            await using var m = InDbCommand(_rec.MeasureSql($"({select}) AS rec", SqlServerTypes.Quote), watermark);
            await using var r = await m.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            _rec.AddTotals(_rec.Read(r).Sums);
        }
        await using var cmd = InDbCommand($"INSERT INTO {(Staged ? Stage : _table)}{TableLockHint} ({string.Join(", ", columns.Select(SqlServerTypes.Quote))}) {select}", watermark);
        var n = await cmd.ExecuteNonQueryAsync(ct);
        _written += n;
        return n;
    }

    private const string DeleteStage = "#de_delete";
    private long _deletesStaged;

    public static string BuildDeleteSql(string table, IReadOnlyList<string> keys) =>
        $"DELETE t FROM {table} AS t JOIN {DeleteStage} AS d ON " + string.Join(" AND ", keys.Select(k => $"t.{SqlServerTypes.Quote(k)} = d.{SqlServerTypes.Quote(k)}"));

    public async Task StageDeletesAsync(IReadOnlyList<object?[]> keys, CancellationToken ct)
    {
        if (keys.Count == 0) return;
        if (spec.KeyColumns is not { Count: > 0 } kc) throw new InvalidOperationException("Deletes need key columns.");
        if (_deletesStaged == 0)
            await ExecAsync($"SELECT TOP (0) {string.Join(", ", kc.Select(SqlServerTypes.Quote))} INTO {DeleteStage} FROM {_table}", ct);
        using var table = new DataTable();
        foreach (var k in kc) table.Columns.Add(k, SqlServerTypes.Clr(spec.Columns.First(c => c.Name.Equals(k, StringComparison.OrdinalIgnoreCase)).Type)).AllowDBNull = true;
        foreach (var row in keys) table.Rows.Add(row.Select(v => v ?? DBNull.Value).ToArray());
        using var bulk = new SqlBulkCopy(_db!, SqlBulkCopyOptions.KeepNulls, _tx) { DestinationTableName = DeleteStage, BulkCopyTimeout = spec.CommandTimeoutSeconds };
        foreach (var k in kc) bulk.ColumnMappings.Add(k, k);
        await bulk.WriteToServerAsync(table, ct);
        _deletesStaged += keys.Count;
    }

    private SqlConnection? _db;
    private SqlTransaction? _tx;
    private bool _completed;
    private long _written;
    private const string Stage = "#de_stage";
    private bool Upsert => spec.WriteMode == WriteMode.Upsert;
    private bool History => spec.WriteMode == WriteMode.History;
    private bool Staged => Upsert || History;
    /// <summary>
    /// The load transaction already owns the whole table (created, recreated or emptied in it), so a table lock
    /// blocks no one extra and lets SQL Server log the insert minimally and in parallel. Never set for a range replace,
    /// where other partitions of the same table may be loading at the same time.
    /// </summary>
    private bool _ownsTable;
    private string TableLockHint => Staged || _ownsTable ? " WITH (TABLOCK)" : "";
    private TargetReconciler? _rec;
    private readonly string _table = $"{SqlServerTypes.Quote(spec.Schema)}.{SqlServerTypes.Quote(spec.Table)}";
    private CommitLedger Ledger => CommitLedger.SqlServer(spec.Schema);

    public async Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct)
    {
        var notes = new List<string>();
        _db = new SqlConnection(connectionString);
        await _db.OpenAsync(ct);
        if (spec.Fence is { } fence)
        {
            // The ledger tables are created outside the load transaction, so a rolled-back load never removes them.
            await using (var schemaCmd = new SqlCommand("IF SCHEMA_ID(@s) IS NULL EXEC(N'CREATE SCHEMA ' + @q)", _db) { CommandTimeout = spec.CommandTimeoutSeconds })
            {
                schemaCmd.Parameters.AddWithValue("@s", spec.Schema);
                schemaCmd.Parameters.AddWithValue("@q", SqlServerTypes.Quote(spec.Schema));
                await schemaCmd.ExecuteNonQueryAsync(ct);
            }
            await Ledger.EnsureAsync(_db, spec.CommandTimeoutSeconds, ct);
            _tx = _db.BeginTransaction();
            await Ledger.ClaimAsync(_db, _tx, fence.KeyFor(spec.Schema, spec.Table), fence, spec.CommandTimeoutSeconds, ct);
            notes.Add($"Commit ledger: this load is fenced in {spec.Schema}.{CommitLedger.LedgerTable}; another attempt of the same load waits here and then writes nothing.");
        }
        else _tx = _db.BeginTransaction();

        var exists = await ScalarAsync("SELECT OBJECT_ID(@t, 'U')", ct, ("@t", _table)) is not null and not DBNull;

        if (exists && spec.WriteMode == WriteMode.Recreate)
        {
            await ExecAsync($"DROP TABLE {_table}", ct);
            notes.Add($"Dropped {_table} (write mode Recreate).");
            exists = false;
            _ownsTable = true;
        }

        if (!exists)
        {
            if (!spec.CreateIfMissing && spec.WriteMode != WriteMode.Recreate)
                throw new InvalidOperationException($"Target table {_table} does not exist and 'create if missing' is off.");
            _ownsTable = !History;
            await ExecAsync("IF SCHEMA_ID(@s) IS NULL EXEC(N'CREATE SCHEMA ' + @q)", ct, ("@s", spec.Schema), ("@q", SqlServerTypes.Quote(spec.Schema)));
            var cols = string.Join(",\n  ", spec.Columns.Select(c => $"{SqlServerTypes.Quote(c.Name)} {SqlServerTypes.Ddl(c.Type)} {(c.Nullable ? "NULL" : "NOT NULL")}"));
            if (History)
            {
                if (spec.KeyColumns is not { Count: > 0 } hk) throw new InvalidOperationException("History needs key columns.");
                await ExecAsync(BuildHistoryCreateSql(_table, spec.Table, cols, hk), ct);
                notes.Add($"Created {_table} with {spec.Columns.Count} columns plus history columns {string.Join(", ", WriteModes.HistoryColumns)}, and an index on {string.Join(", ", hk)} for the current version.");
                exists = true;
            }
            else
            {
            var pk = Upsert && spec.KeyColumns is { Count: > 0 } keys
                ? $",\n  CONSTRAINT {SqlServerTypes.Quote($"PK_{spec.Table}")} PRIMARY KEY ({string.Join(", ", keys.Select(SqlServerTypes.Quote))})"
                : "";
            await ExecAsync($"CREATE TABLE {_table} (\n  {cols}{pk}\n)", ct);
            notes.Add($"Created {_table} with {spec.Columns.Count} columns{(pk.Length > 0 ? $" and a primary key on {string.Join(", ", spec.KeyColumns!)}" : "")}.");
            }
        }
        else
        {
            notes.AddRange(await CheckExistingAsync(ct));
            if (spec.WriteMode == WriteMode.Replace && _range is { } r)
            {
                await ExecAsync(BuildRangeDeleteSql(_table, r.Column), ct, ("@from", r.From), ("@to", r.To));
                notes.Add($"Deleted the partition {r.Column} from {r.From:yyyy-MM-dd} up to {r.To:yyyy-MM-dd} in {_table} (inside the load transaction); the rest of the table is untouched.");
            }
            else if (spec.WriteMode == WriteMode.Replace)
            {
                try
                {
                    await ExecAsync($"TRUNCATE TABLE {_table}", ct);
                    notes.Add($"Truncated {_table} (write mode Replace, inside the load transaction).");
                    _ownsTable = true;
                }
                catch (SqlException)
                {
                    // TRUNCATE is refused when foreign keys reference the table; DELETE is slower but allowed.
                    await ExecAsync($"DELETE FROM {_table}", ct);
                    notes.Add($"Deleted all rows from {_table} (TRUNCATE not permitted, e.g. referenced by a foreign key).");
                    _ownsTable = true;
                }
            }
        }
        if (Staged)
        {
            if (spec.KeyColumns is not { Count: > 0 }) throw new InvalidOperationException($"{spec.WriteMode} needs key columns.");
            var stageCols = string.Join(", ", spec.Columns.Select(c => $"{SqlServerTypes.Quote(c.Name)} {SqlServerTypes.Ddl(c.Type)} NULL"));
            await ExecAsync($"CREATE TABLE {Stage} ({stageCols}, [__de_seq] bigint IDENTITY(1,1) NOT NULL)", ct);
            notes.Add(History
                ? $"History: rows are staged, then compared with the current version per {string.Join(", ", spec.KeyColumns)}; changed rows get a new version."
                : $"Upsert: rows are staged in a session temp table, then merged into {_table} on {string.Join(", ", spec.KeyColumns)}.");
        }
        if (spec.Reconcile is { } rs)
        {
            _rec = new TargetReconciler(rs, spec.Columns);
            _rec.Before = await MeasureAsync(ct);
            notes.Add($"Reconciliation: {_table} has {_rec.Before.Value.Rows:N0} row(s) before the load; rows{(_rec.Columns.Count > 0 ? " and totals of " + string.Join(", ", _rec.Columns) : "")} are checked again before commit.");
        }
        return notes;
    }

    /// <summary>
    /// MERGE from the stage. When the source repeats a key, the last row read wins (ROW_NUMBER over the stage sequence),
    /// so MERGE never sees duplicates. OUTPUT $action gives exact insert and update counts.
    /// </summary>
    public static string BuildMergeSql(string table, IReadOnlyList<TargetColumn> columns, IReadOnlyList<string> keys)
    {
        string Q(string n) => SqlServerTypes.Quote(n);
        var keySet = keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var all = columns.Select(c => Q(c.Name)).ToList();
        var on = string.Join(" AND ", keys.Select(k => $"T.{Q(k)} = S.{Q(k)}"));
        var updates = columns.Where(c => !keySet.Contains(c.Name)).Select(c => $"T.{Q(c.Name)} = S.{Q(c.Name)}").ToList();
        var partition = string.Join(", ", keys.Select(Q));
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("DECLARE @actions TABLE (a nvarchar(10));");
        sb.AppendLine($"MERGE {table} WITH (HOLDLOCK) AS T");
        sb.AppendLine($"USING (SELECT {string.Join(", ", all)} FROM (SELECT *, ROW_NUMBER() OVER (PARTITION BY {partition} ORDER BY [__de_seq] DESC) AS [__de_rn] FROM {Stage}) x WHERE [__de_rn] = 1) AS S");
        sb.AppendLine($"ON {on}");
        if (updates.Count > 0) sb.AppendLine($"WHEN MATCHED THEN UPDATE SET {string.Join(", ", updates)}");
        sb.AppendLine($"WHEN NOT MATCHED BY TARGET THEN INSERT ({string.Join(", ", all)}) VALUES ({string.Join(", ", all.Select(a => "S." + a))})");
        sb.AppendLine("OUTPUT $action INTO @actions;");
        sb.Append("SELECT SUM(CASE WHEN a = 'INSERT' THEN 1 ELSE 0 END), SUM(CASE WHEN a = 'UPDATE' THEN 1 ELSE 0 END) FROM @actions;");
        return sb.ToString();
    }

    /// <summary>The upsert of an empty table: the last row per key from the stage, inserted in one statement. Counts match MERGE's (all inserts).</summary>
    public static string BuildFirstLoadSql(string table, IReadOnlyList<TargetColumn> columns, IReadOnlyList<string> keys)
    {
        var all = string.Join(", ", columns.Select(c => SqlServerTypes.Quote(c.Name)));
        var partition = string.Join(", ", keys.Select(SqlServerTypes.Quote));
        return $"INSERT INTO {table} WITH (TABLOCK) ({all}) SELECT {all} FROM (SELECT *, ROW_NUMBER() OVER (PARTITION BY {partition} ORDER BY [__de_seq] DESC) AS [__de_rn] FROM {Stage}) x WHERE [__de_rn] = 1;\n" +
               "SELECT CAST(@@ROWCOUNT AS bigint), CAST(0 AS bigint);";
    }

    public static string BuildHistoryCreateSql(string table, string tableName, string columnsDdl, IReadOnlyList<string> keys)
    {
        string Q(string n) => SqlServerTypes.Quote(n);
        return $"CREATE TABLE {table} (\n  {Q(WriteModes.HistoryId)} bigint IDENTITY(1,1) NOT NULL,\n  {columnsDdl},\n"
             + $"  {Q(WriteModes.ValidFrom)} datetime2(3) NOT NULL,\n  {Q(WriteModes.ValidTo)} datetime2(3) NULL,\n  {Q(WriteModes.IsCurrent)} bit NOT NULL,\n"
             + $"  CONSTRAINT {Q($"PK_{tableName}")} PRIMARY KEY ({Q(WriteModes.HistoryId)})\n);\n"
             + $"CREATE INDEX {Q($"IX_{tableName}_current")} ON {table} ({string.Join(", ", keys.Select(Q))}, {Q(WriteModes.IsCurrent)});";
    }

    /// <summary>
    /// SCD type 2 from the stage (last row per key wins). A row changed when any non-key column differs, NULL-safe
    /// (EXCEPT treats NULLs as equal). Changed rows: current version closed at @now, new version inserted.
    /// New keys: inserted. Unchanged: untouched. Keys missing from the source keep their current version.
    /// Returns (new keys, changed rows).
    /// </summary>
    public static string BuildHistorySql(string table, IReadOnlyList<TargetColumn> columns, IReadOnlyList<string> keys)
    {
        string Q(string n) => SqlServerTypes.Quote(n);
        var keySet = keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var all = columns.Select(c => Q(c.Name)).ToList();
        var tracked = columns.Where(c => !keySet.Contains(c.Name)).Select(c => Q(c.Name)).ToList();
        var on = string.Join(" AND ", keys.Select(k => $"T.{Q(k)} = S.{Q(k)}"));
        var partition = string.Join(", ", keys.Select(Q));
        var cur = $"T.{Q(WriteModes.IsCurrent)} = 1";
        var changed = tracked.Count == 0 ? "1 = 0"
            : $"EXISTS (SELECT {string.Join(", ", tracked.Select(c => "S." + c))} EXCEPT SELECT {string.Join(", ", tracked.Select(c => "T." + c))})";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("DECLARE @now datetime2(3) = SYSUTCDATETIME();");
        sb.AppendLine($"SELECT {string.Join(", ", all)} INTO #de_latest FROM (SELECT *, ROW_NUMBER() OVER (PARTITION BY {partition} ORDER BY [__de_seq] DESC) AS [__de_rn] FROM {Stage}) x WHERE [__de_rn] = 1;");
        sb.AppendLine($"SELECT S.* INTO #de_changed FROM #de_latest S JOIN {table} T ON {on} AND {cur} WHERE {changed};");
        sb.AppendLine("DECLARE @changed bigint = @@ROWCOUNT;");
        sb.AppendLine($"UPDATE T SET {Q(WriteModes.ValidTo)} = @now, {Q(WriteModes.IsCurrent)} = 0 FROM {table} T JOIN #de_changed S ON {on} WHERE {cur};");
        sb.AppendLine($"INSERT INTO {table} ({string.Join(", ", all)}, {Q(WriteModes.ValidFrom)}, {Q(WriteModes.ValidTo)}, {Q(WriteModes.IsCurrent)})");
        sb.AppendLine($"SELECT {string.Join(", ", all.Select(a => "S." + a))}, @now, NULL, 1 FROM #de_latest S WHERE NOT EXISTS (SELECT 1 FROM {table} T WHERE {on} AND {cur});");
        sb.AppendLine("DECLARE @inserted bigint = @@ROWCOUNT;");
        sb.AppendLine("DROP TABLE #de_latest; DROP TABLE #de_changed;");
        sb.Append("SELECT @inserted - @changed, @changed;");
        return sb.ToString();
    }

    private async Task<List<string>> CheckExistingAsync(CancellationToken ct)
    {
        var notes = new List<string>();
        var existing = new Dictionary<string, (string Type, bool Nullable, bool Insertable, bool HasDefault)>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = new SqlCommand("""
            SELECT c.name, TYPE_NAME(c.user_type_id), c.is_nullable,
                   CASE WHEN c.is_identity = 1 OR c.is_computed = 1 THEN 0 ELSE 1 END,
                   CASE WHEN c.default_object_id <> 0 THEN 1 ELSE 0 END
            FROM sys.columns c WHERE c.object_id = OBJECT_ID(@t)
            """, _db!, _tx))
        {
            cmd.Parameters.AddWithValue("@t", _table);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                existing[r.GetString(0)] = (r.GetString(1), r.GetBoolean(2), r.GetInt32(3) == 1, r.GetInt32(4) == 1);
        }

        var errors = new List<string>();
        foreach (var c in spec.Columns)
        {
            if (!existing.TryGetValue(c.Name, out var e)) { errors.Add($"column {c.Name} does not exist in {_table}"); continue; }
            if (!e.Insertable) errors.Add($"column {c.Name} is an identity or computed column and cannot be loaded");
            else if (SqlServerTypes.Family(e.Type) != SqlServerTypes.Family(c.Type.Type) && SqlServerTypes.Family(e.Type) != "text")
                errors.Add($"column {c.Name} is {e.Type} in the table but mapped as {c.Type}");
        }
        var mapped = spec.Columns.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (History)
        {
            foreach (var h in WriteModes.HistoryColumns.Skip(1))
                if (!existing.ContainsKey(h)) errors.Add($"history column {h} is missing (History mode needs {string.Join(", ", WriteModes.HistoryColumns.Skip(1))}); use a new table or Recreate");
            foreach (var h in WriteModes.HistoryColumns) mapped.Add(h);
        }
        if (Staged)
            foreach (var k in spec.KeyColumns ?? [])
                if (existing.TryGetValue(k, out var ke) && ke.Nullable)
                    notes.Add($"Warning: key column {k} allows NULL in the table; rows with NULL keys never match and are inserted again.");
        foreach (var (name, e) in existing)
            if (!mapped.Contains(name) && !e.Nullable && !e.HasDefault && e.Insertable)
                errors.Add($"required column {name} in {_table} is not mapped and has no default");
        if (errors.Count > 0)
            throw new InvalidOperationException("Target table does not match the mapping: " + string.Join("; ", errors) + ". Use write mode Recreate, or fix the mapping.");
        notes.Add($"Preflight passed: {_table} has every mapped column with a compatible type.");
        return notes;
    }

    private TextWidths? _widths;
    private List<string>? _names;
    private List<Type>? _types;
    public IReadOnlyList<string> TakeWideningNotes() => _widths?.Take() ?? [];

    public async Task WriteBatchAsync(IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        _widths ??= new TextWidths(spec.Columns);
        foreach (var (i, type, from, longest) in _widths.Needed(rows))
        {
            var c = spec.Columns[i];
            // The table may already be wider than the mapping (an earlier run widened it): never narrow it.
            var actual = TextWidths.Actual(await ScalarAsync("SELECT CHARACTER_MAXIMUM_LENGTH FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = COALESCE(NULLIF(@s, ''), SCHEMA_NAME()) AND TABLE_NAME = @t AND COLUMN_NAME = @c", ct,
                ("s", spec.Schema), ("t", spec.Table), ("c", c.Name)));
            if (actual is null || actual >= longest) { _widths.Set(i, actual); if (Staged && (actual ?? int.MaxValue) > from) await ExecAsync($"ALTER TABLE {Stage} ALTER COLUMN {SqlServerTypes.Quote(c.Name)} {SqlServerTypes.Ddl(type with { Length = actual })} NULL", ct); continue; }
            await ExecAsync($"ALTER TABLE {_table} ALTER COLUMN {SqlServerTypes.Quote(c.Name)} {SqlServerTypes.Ddl(type)} {(c.Nullable ? "NULL" : "NOT NULL")}", ct);
            if (Staged) await ExecAsync($"ALTER TABLE {Stage} ALTER COLUMN {SqlServerTypes.Quote(c.Name)} {SqlServerTypes.Ddl(type)} NULL", ct);
            _widths.Note(c.Name, from, longest, type);
        }
        _names ??= spec.Columns.Select(c => c.Name).ToList();
        _types ??= spec.Columns.Select(c => SqlServerTypes.Clr(c.Type)).ToList();
        await using var table = new RowBatchReader(rows, _names, _types);
        using var bulk = new SqlBulkCopy(_db!, SqlBulkCopyOptions.KeepNulls | SqlBulkCopyOptions.CheckConstraints | (Staged || _ownsTable ? SqlBulkCopyOptions.TableLock : 0), _tx)
        {
            DestinationTableName = Staged ? Stage : _table,
            BatchSize = spec.BatchSize,
            BulkCopyTimeout = spec.CommandTimeoutSeconds,
            EnableStreaming = true,
        };
        foreach (var c in spec.Columns) bulk.ColumnMappings.Add(c.Name, c.Name);
        await bulk.WriteToServerAsync(table, ct);
        _written += rows.Count;
        _rec?.Observe(rows);
    }

    public async Task<WriteSummary> CompleteAsync(CancellationToken ct)
    {
        var summary = new WriteSummary(_written, 0);
        if (Staged)
        {
            // An upsert into an empty table only inserts: one INSERT … SELECT with a table lock is far cheaper than MERGE.
            // The exclusive lock taken by the check is held until commit, so no other session can add rows in between.
            var empty = Upsert && Convert.ToInt32(await ScalarAsync($"SELECT CASE WHEN EXISTS (SELECT 1 FROM {_table} WITH (TABLOCKX, HOLDLOCK)) THEN 0 ELSE 1 END", ct)) == 1;
            var sql = History ? BuildHistorySql(_table, spec.Columns, spec.KeyColumns!)
                : empty ? BuildFirstLoadSql(_table, spec.Columns, spec.KeyColumns!)
                : BuildMergeSql(_table, spec.Columns, spec.KeyColumns!);
            await using var cmd = new SqlCommand(sql, _db!, _tx) { CommandTimeout = spec.CommandTimeoutSeconds };
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
                summary = new WriteSummary(r.IsDBNull(0) ? 0 : Convert.ToInt64(r.GetValue(0)), r.IsDBNull(1) ? 0 : Convert.ToInt64(r.GetValue(1)));
        }
        if (_deletesStaged > 0)
        {
            await using var del = new SqlCommand(BuildDeleteSql(_table, spec.KeyColumns!), _db!, _tx) { CommandTimeout = spec.CommandTimeoutSeconds };
            summary = summary with { Deleted = await del.ExecuteNonQueryAsync(ct) };
        }
        if (_rec is not null)
        {
            var after = await MeasureAsync(ct);
            var (expected, sums, note) = spec.WriteMode switch
            {
                WriteMode.Upsert => (summary.Inserted - summary.Deleted, false, "upsert: new keys minus deletes"),
                WriteMode.History => (summary.Inserted + summary.Updated, false, "history: new keys plus new versions"),
                _ => (_written, true, spec.WriteMode.ToString().ToLowerInvariant()),
            };
            var result = _rec.Evaluate(after, expected, sums, note);
            summary = summary with { Reconciliation = result };
            if (!result.Passed && _rec.FailOnMismatch)
                throw new InvalidOperationException("Reconciliation failed, so the load was rolled back: " + string.Join(" ", result.Lines.Where(l => l.Contains("MISMATCH"))));
        }
        if (spec.Fence is { } f) await Ledger.RecordAsync(_db!, _tx!, f.KeyFor(spec.Schema, spec.Table), f, summary, spec.CommandTimeoutSeconds, ct);
        await LoadFaults.AtAsync(LoadFaults.BeforeCommit);
        _tx!.Commit();
        _completed = true;
        await LoadFaults.AtAsync(LoadFaults.AfterCommit);
        return summary;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_completed && _tx is not null)
        {
            try { _tx.Rollback(); } catch { /* connection may already be broken; the server rolls back on close */ }
        }
        if (_db is not null) await _db.DisposeAsync();
    }

    private async Task<(long Rows, decimal?[] Sums)> MeasureAsync(CancellationToken ct)
    {
        await using var cmd = new SqlCommand(_rec!.MeasureSql(_table, SqlServerTypes.Quote), _db!, _tx) { CommandTimeout = spec.CommandTimeoutSeconds };
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return _rec.Read(r);
    }

    private async Task ExecAsync(string sql, CancellationToken ct, params (string Name, object Value)[] args)
    {
        await using var cmd = new SqlCommand(sql, _db!, _tx) { CommandTimeout = spec.CommandTimeoutSeconds };
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<object?> ScalarAsync(string sql, CancellationToken ct, params (string Name, object Value)[] args)
    {
        await using var cmd = new SqlCommand(sql, _db!, _tx) { CommandTimeout = spec.CommandTimeoutSeconds };
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
        return await cmd.ExecuteScalarAsync(ct);
    }
}
