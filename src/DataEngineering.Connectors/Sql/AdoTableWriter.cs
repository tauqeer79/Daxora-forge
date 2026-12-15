using System.Data;
using System.Data.Common;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

/// <summary>
/// Loads a table on any ADO.NET engine with a dialect. Rows go in as multi-row parameterised INSERTs (Oracle: array
/// binding) inside one transaction committed by CompleteAsync. Upsert stages rows and runs UPDATE + INSERT
/// (Oracle: MERGE). Where DDL is not transactional (MySQL, Oracle) tables are created before the transaction starts
/// and Replace uses DELETE, so a failed load still leaves the previous rows.
/// </summary>
public sealed class AdoTableWriter(DbProviderFactory factory, string connectionString, SqlDialect dialect, TargetTableSpec spec,
    IBulkTransport? bulk = null, BulkMode bulkMode = BulkMode.Auto, int bulkThreshold = AdoTableWriter.DefaultBulkThreshold) : ITextWideningWriter, ITableWriter, IKeyDeleteWriter, IInDatabaseWriter, IPartitionWriter
{
    public const int DefaultBulkThreshold = 50_000;
    // Bulk loads: rows wait in memory until the threshold, then go to a compressed CSV that the warehouse COPYs at the end.
    private readonly List<object?[]> _pending = [];
    private BulkCsvFile? _file;
    private string? _uploaded;
    private bool BulkOn => bulk is not null && bulkMode != BulkMode.Never;

    private (string Column, DateTime From, DateTime To)? _range;
    public void ReplaceRange(string column, DateTime from, DateTime to) => _range = (column, from, to);

    public static string BuildRangeDeleteSql(SqlDialect d, string table, string column) =>
        $"DELETE FROM {table} WHERE {d.Quote(column)} >= {d.Param(0)} AND {d.Quote(column)} < {d.Param(1)}";

    private DbCommand InDbCommand(string sql, object? watermark)
    {
        var cmd = _db!.CreateCommand();
        cmd.Transaction = _tx;
        cmd.CommandTimeout = spec.CommandTimeoutSeconds;
        if (watermark is null) cmd.CommandText = sql.Replace("{wm}", "NULL");
        else
        {
            cmd.CommandText = sql.Replace("{wm}", dialect.Param(0));
            var p = cmd.CreateParameter();
            p.ParameterName = "p0";
            p.Value = watermark;
            cmd.Parameters.Add(p);
        }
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
        if (dialect is OracleDialect) throw new InvalidOperationException("In-database loads are not available for Oracle.");
        if (_rec is not null && _rec.Columns.Count > 0)
        {
            await using var m = InDbCommand(_rec.MeasureSql($"({select}) AS rec", dialect.Quote), watermark);
            await using var r = await m.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            _rec.AddTotals(_rec.Read(r).Sums);
        }
        var target = Staged ? dialect.StageName : _table;
        var sql = Staged && dialect.WriterNumbersStage
            ? $"INSERT INTO {target} ({string.Join(", ", columns.Select(dialect.Quote))}, {dialect.Quote(dialect.StageSequenceColumn)}) SELECT q.*, {_seq} + ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) FROM ({select}) AS q"
            : $"INSERT INTO {target} ({string.Join(", ", columns.Select(dialect.Quote))}) {select}";
        await using var cmd = InDbCommand(sql, watermark);
        var n = await cmd.ExecuteNonQueryAsync(ct);
        if (Staged && dialect.WriterNumbersStage) _seq += n;
        _written += n;
        return n;
    }

    private readonly List<object?[]> _deletes = [];

    public Task StageDeletesAsync(IReadOnlyList<object?[]> keys, CancellationToken ct)
    {
        if (Keys.Count == 0) throw new InvalidOperationException("Deletes need key columns.");
        _deletes.AddRange(keys);
        return Task.CompletedTask;
    }

    private async Task<long> ApplyDeletesAsync(CancellationToken ct)
    {
        long deleted = 0;
        var keyTypes = Keys.Select(k => spec.Columns.First(c => c.Name.Equals(k, StringComparison.OrdinalIgnoreCase)).Type).ToList();
        var perStatement = Math.Max(1, Math.Min(500, dialect.MaxParameters / Math.Max(1, Keys.Count)));
        for (var start = 0; start < _deletes.Count; start += perStatement)
        {
            await using var cmd = _db!.CreateCommand();
            cmd.Transaction = _tx;
            cmd.CommandTimeout = spec.CommandTimeoutSeconds;
            var p = 0;
            var ors = new List<string>();
            foreach (var key in _deletes.Skip(start).Take(perStatement))
            {
                var ands = new List<string>();
                for (var i = 0; i < Keys.Count; i++)
                {
                    var prm = cmd.CreateParameter();
                    prm.ParameterName = $"p{p}";
                    prm.Value = Db(key[i], keyTypes[i]);
                    cmd.Parameters.Add(prm);
                    ands.Add($"{dialect.Quote(Keys[i])} = {dialect.Param(p++)}");
                }
                ors.Add("(" + string.Join(" AND ", ands) + ")");
            }
            // History keeps every version: a delete closes the current one instead of removing rows.
            cmd.CommandText = History
                ? $"UPDATE {_table} SET {dialect.Quote(WriteModes.ValidTo)} = {PostgresHistoryNow}, {dialect.Quote(WriteModes.IsCurrent)} = false WHERE {dialect.Quote(WriteModes.IsCurrent)} AND ({string.Join(" OR ", ors)})"
                : $"DELETE FROM {_table} WHERE {string.Join(" OR ", ors)}";
            deleted += await cmd.ExecuteNonQueryAsync(ct);
        }
        return deleted;
    }

    private DbConnection? _db;
    private DbTransaction? _tx;
    private bool _completed;
    private long _written;
    private bool Upsert => spec.WriteMode == WriteMode.Upsert;
    /// <summary>History (SCD type 2) is written on PostgreSQL only; the save check refuses it for the other engines this writer serves.</summary>
    private bool History => spec.WriteMode == WriteMode.History;
    private bool Staged => Upsert || History;
    private readonly string _table = dialect.Table(spec.Schema, spec.Table);
    private IReadOnlyList<string> Keys => spec.KeyColumns ?? [];
    private TargetReconciler? _rec;

    public async Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct)
    {
        var notes = new List<string>();
        _db = factory.CreateConnection() ?? throw new InvalidOperationException("The driver returned no connection.");
        _db.ConnectionString = connectionString;
        await _db.OpenAsync(ct);
        if (Staged && Keys.Count == 0) throw new InvalidOperationException($"{spec.WriteMode} needs key columns.");
        if (History && dialect is not PostgresDialect) throw new InvalidOperationException($"History (SCD type 2) is not available for {dialect.Name} destinations.");

        var exists = Convert.ToInt64(await ScalarAsync(dialect.ExistsSql, ct, ("s", SchemaName()), ("t", TableName()))) > 0;
        if (!exists && (spec.CreateIfMissing || spec.WriteMode == WriteMode.Recreate) &&
            dialect is PostgresDialect && !string.IsNullOrWhiteSpace(spec.Schema))
        {
            var hasSchema = await ScalarAsync("SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_namespace WHERE nspname = @s)", ct, ("s", spec.Schema));
            if (hasSchema is false)
            {
                // The ledger also lives in this schema. Serialize its initial namespace creation
                // before the ledger and data transactions so concurrent first loads can proceed.
                await using var creation = await _db.BeginTransactionAsync(ct);
                await using var create = _db.CreateCommand();
                create.Transaction = creation;
                create.CommandTimeout = spec.CommandTimeoutSeconds;
                create.CommandText = "SELECT pg_advisory_xact_lock(hashtextextended(@schema, 0))";
                var name = create.CreateParameter();
                name.ParameterName = "schema";
                name.Value = spec.Schema;
                create.Parameters.Add(name);
                await create.ExecuteNonQueryAsync(ct);
                create.Parameters.Clear();
                create.CommandText = $"CREATE SCHEMA IF NOT EXISTS {dialect.Quote(spec.Schema)}";
                await create.ExecuteNonQueryAsync(ct);
                await creation.CommitAsync(ct);
                notes.Add($"Ensured PostgreSQL destination schema {dialect.Quote(spec.Schema)}.");
            }
        }
        if (Fenced)
        {
            await _ledger!.EnsureAsync(_db, spec.CommandTimeoutSeconds, ct);
            // Where DDL commits on its own, a Recreate would drop the table before the fence is taken: check first.
            if (!dialect.TransactionalDdl && (await _ledger.ReadAsync(_db, FenceKey, spec.Fence!.LoadKey, spec.CommandTimeoutSeconds, ct)).ThisLoad is { } done)
                throw new LoadAlreadyCommittedException(done);
        }
        if (dialect.TransactionalDdl)
        {
            _tx = await _db.BeginTransactionAsync(ct);
            if (Fenced) await ClaimAsync(notes, ct);
        }

        if (exists && spec.WriteMode == WriteMode.Recreate)
        {
            await ExecAsync($"DROP TABLE {_table}", ct);
            notes.Add($"Dropped {_table} (write mode Recreate{(dialect.TransactionalDdl ? "" : "; this engine commits DDL immediately")}).");
            exists = false;
        }
        if (!exists)
        {
            if (!spec.CreateIfMissing && spec.WriteMode != WriteMode.Recreate)
                throw new InvalidOperationException($"Target table {_table} does not exist and 'create if missing' is off.");
            var cols = string.Join(",\n  ", spec.Columns.Select(c => $"{dialect.Quote(c.Name)} {dialect.Ddl(c.Type)}{(c.Nullable ? "" : " NOT NULL")}"));
            if (History)
            {
                await ExecAsync(BuildPostgresHistoryCreateSql(_table, spec.Table, cols, Keys), ct);
                notes.Add($"Created {_table} with {spec.Columns.Count} columns plus history columns {string.Join(", ", WriteModes.HistoryColumns)}, and an index on {string.Join(", ", Keys)} for the current version.");
            }
            else
            {
            var pk = Upsert ? dialect.PrimaryKey(Keys) : "";
            await ExecAsync($"CREATE TABLE {_table} (\n  {cols}{pk}\n)", ct);
            notes.Add($"Created {_table} with {spec.Columns.Count} columns{(pk.Length > 0 ? $" and a primary key on {string.Join(", ", Keys)}" : "")}.");
            }
        }
        else notes.AddRange(await CheckExistingAsync(ct));

        // Where DDL commits on its own (Snowflake, Fabric), the stage is made before the transaction so it cannot commit the load early.
        var stageFirst = Staged && dialect is not OracleDialect && !dialect.TransactionalDdl;
        if (stageFirst) await CreateStageAsync(notes, ct);
        if (_tx is null)
        {
            _tx = await _db.BeginTransactionAsync(ct);
            if (Fenced) await ClaimAsync(notes, ct);
        }
        if (exists && spec.WriteMode == WriteMode.Replace && _range is { } range)
        {
            await using (var del = Command(BuildRangeDeleteSql(dialect, _table, range.Column), ("p0", dialect.Value(range.From, new ColumnType(CanonicalType.DateTime))), ("p1", dialect.Value(range.To, new ColumnType(CanonicalType.DateTime)))))
                await del.ExecuteNonQueryAsync(ct);
            notes.Add($"Deleted the partition {range.Column} from {range.From:yyyy-MM-dd} up to {range.To:yyyy-MM-dd} in {_table} (inside the load transaction); the rest of the table is untouched.");
        }
        else if (exists && spec.WriteMode == WriteMode.Replace)
        {
            await ExecAsync(dialect.Truncate(_table), ct);
            notes.Add($"Emptied {_table} inside the load transaction (write mode Replace); a failed load rolls this back.");
        }
        if (Staged && dialect is not OracleDialect && !stageFirst) await CreateStageAsync(notes, ct);
        else if (Upsert && dialect is OracleDialect) notes.Add($"Upsert: rows are merged into {_table} on {string.Join(", ", Keys)} with array-bound MERGE.");
        if (spec.Reconcile is { } rs)
        {
            if (Upsert && dialect is OracleDialect) notes.Add("Reconciliation: not available for Oracle upserts (the array-bound MERGE does not report inserts separately).");
            else
            {
                _rec = new TargetReconciler(rs, spec.Columns);
                _rec.Before = await MeasureAsync(ct);
                notes.Add($"Reconciliation: {_table} has {_rec.Before.Value.Rows:N0} row(s) before the load; rows{(_rec.Columns.Count > 0 ? " and totals of " + string.Join(", ", _rec.Columns) : "")} are checked again before commit.");
            }
        }
        if (dialect is PostgresDialect && _db is Npgsql.NpgsqlConnection && !BulkOn) notes.Add($"Rows go to {(Staged ? "the stage" : _table)} with COPY, one per batch, inside the load transaction.");
        return notes;
    }

    private readonly CommitLedger? _ledger = spec.Fence is not null && CommitLedger.Supports(dialect) ? CommitLedger.For(dialect, spec.Schema) : null;
    private bool Fenced => _ledger is not null;
    private string FenceKey => spec.Fence!.KeyFor(spec.Schema, spec.Table);

    private async Task ClaimAsync(List<string> notes, CancellationToken ct)
    {
        await _ledger!.ClaimAsync(_db!, _tx!, FenceKey, spec.Fence!, spec.CommandTimeoutSeconds, ct);
        notes.Add($"Commit ledger: this load is fenced in {spec.Schema}.{CommitLedger.LedgerTable}; another attempt of the same load waits here and then writes nothing.");
    }

    private bool _stageCreated;

    private async Task CreateStageAsync(List<string> notes, CancellationToken ct)
    {
        await ExecAsync(dialect.DropStage, ct);
        await ExecAsync(dialect.CreateStage(spec.Columns.Select(c => (c.Name, c.Type)).ToList()), ct);
        _stageCreated = true;
        notes.Add(History
            ? $"History: rows are staged in a transaction temp table, then compared with the current version per {string.Join(", ", Keys)}; changed rows get a new version (last row per key wins)."
            : dialect.StageIsPermanent
            ? $"Upsert: rows are staged in {dialect.StageName}, merged into {_table} on {string.Join(", ", Keys)} (last row per key wins), and the stage is dropped at the end."
            : $"Upsert: rows are staged in a session temp table, then merged into {_table} on {string.Join(", ", Keys)} (last row per key wins).");
    }

    /// <summary>Drops a permanent stage table; runs after commit or rollback, outside the transaction.</summary>
    private async Task DropPermanentStageAsync()
    {
        if (!_stageCreated || !dialect.StageIsPermanent || _db is null) return;
        _stageCreated = false;
        try
        {
            await using var cmd = _db.CreateCommand();
            cmd.CommandText = dialect.DropStage;
            cmd.CommandTimeout = spec.CommandTimeoutSeconds;
            await cmd.ExecuteNonQueryAsync();
        }
        catch (DbException) { /* the stage name is unique per load; a leftover is harmless and visible by its de_stage_ prefix */ }
    }

    private long _seq;

    private async Task CleanupBulkAsync()
    {
        try { if (_uploaded is { } u) { _uploaded = null; await bulk!.CleanupAsync(u); } }
        catch (Exception) { /* a leftover staged file is named dataforge… and harmless; the local copy is still deleted below */ }
        finally { if (_file is { } f) { _file = null; await f.DisposeAsync(); } }
    }

    // Identifiers are created quoted, so the catalog stores them exactly as given.
    private string SchemaName() => spec.Schema;
    private string TableName() => spec.Table;

    private async Task<List<string>> CheckExistingAsync(CancellationToken ct)
    {
        var existing = new Dictionary<string, (string Type, bool Nullable)>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = Command(dialect.ColumnsSql, ("s", SchemaName()), ("t", TableName())))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) existing[r.GetString(0)] = (r.GetString(1), string.Equals(r.GetString(2), "YES", StringComparison.OrdinalIgnoreCase));
        var errors = new List<string>();
        foreach (var c in spec.Columns)
        {
            if (!existing.TryGetValue(c.Name, out var e)) { errors.Add($"column {c.Name} does not exist in {_table}"); continue; }
            var fam = dialect.Family(e.Type);
            if (fam != "text" && fam != "other" && fam != SqlDialect.Family(c.Type.Type) && !(fam == "number" && c.Type.Type == CanonicalType.Boolean))
                errors.Add($"column {c.Name} is {e.Type} in the table but mapped as {c.Type}");
        }
        if (History)
            foreach (var h in WriteModes.HistoryColumns.Skip(1))
                if (!existing.ContainsKey(h)) errors.Add($"history column {h} is missing (History mode needs {string.Join(", ", WriteModes.HistoryColumns.Skip(1))}); use a new table or Recreate");
        if (errors.Count > 0)
            throw new InvalidOperationException("Target table does not match the mapping: " + string.Join("; ", errors) + ". Use write mode Recreate, or fix the mapping.");
        return [$"Preflight passed: {_table} has every mapped column with a compatible type."];
    }

    private TextWidths? _widths;
    public IReadOnlyList<string> TakeWideningNotes() => _widths?.Take() ?? [];

    public async Task WriteBatchAsync(IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        _widths ??= new TextWidths(spec.Columns);
        foreach (var (i, type, from, longest) in _widths.Needed(rows))
        {
            var c = spec.Columns[i];
            if (dialect.ColumnLengthSql is { } lenSql)
            {
                // The table may already be wider than the mapping (an earlier run widened it): never narrow it.
                var actual = TextWidths.Actual(await ScalarAsync(lenSql, ct, ("s", SchemaName()), ("t", TableName()), ("c", c.Name)));
                if (actual is null || actual >= longest)
                {
                    _widths.Set(i, actual);
                    if (_stageCreated && dialect.WidenColumn(dialect.StageName, c.Name, type with { Length = actual }, true) is { } st) await ExecAsync(st, ct);
                    continue;
                }
            }
            if (dialect.WidenColumn(_table, c.Name, type, c.Nullable) is not { } sql) continue;   // this engine cannot widen: the database reports the long value
            await ExecAsync(sql, ct);
            if (_stageCreated && dialect.WidenColumn(dialect.StageName, c.Name, type, true) is { } stageSql) await ExecAsync(stageSql, ct);
            _widths.Note(c.Name, from, longest, type);
        }
        _rec?.Observe(rows);
        if (BulkOn)
        {
            if (_file is null && (bulkMode == BulkMode.Always || _pending.Count + rows.Count > bulkThreshold))
            {
                _file = new BulkCsvFile();
                await WriteFileAsync(_pending);
                _pending.Clear();
            }
            if (_file is not null) await WriteFileAsync(rows); else _pending.AddRange(rows);
            _written += rows.Count;
            return;
        }
        await InsertRowsAsync(rows, ct);
        _written += rows.Count;
    }

    private async Task WriteFileAsync(IEnumerable<object?[]> rows)
    {
        var converted = rows.Select(r => r.Select((v, i) => v is null ? null : (object?)Db(v, spec.Columns[i].Type)).ToArray());
        var last = await _file!.WriteAsync(converted, Staged ? _seq : null);
        if (last is { } l) _seq = l;
    }

    /// <summary>Uploads the load file and COPYs it into the table (or the upsert stage) inside the load transaction.</summary>
    private async Task CopyFileAsync(CancellationToken ct)
    {
        await _file!.CloseAsync();
        _uploaded = await bulk!.UploadAsync(_file.Path, ct);
        var cols = spec.Columns.Select(c => dialect.Quote(c.Name)).ToList();
        if (Staged) cols.Add(dialect.Quote(dialect.StageSequenceColumn));
        await ExecAsync(bulk.CopySql(Staged ? dialect.StageName : _table, cols, _uploaded), ct);
    }

    private async Task InsertRowsAsync(IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        if (dialect is OracleDialect ora) { await OracleArrayAsync(ora, rows, ct); return; }
        if (dialect is PostgresDialect && _db is Npgsql.NpgsqlConnection pg) { await PostgresCopyAsync(pg, rows, ct); return; }
        var target = Staged ? dialect.StageName : _table;
        var numbered = Staged && dialect.WriterNumbersStage;
        var cols = string.Join(", ", spec.Columns.Select(c => dialect.Quote(c.Name))) + (numbered ? ", " + dialect.Quote(dialect.StageSequenceColumn) : "");
        var perStatement = Math.Max(1, Math.Min(1000, dialect.MaxParameters / Math.Max(1, spec.Columns.Count + (numbered ? 1 : 0))));
        for (var start = 0; start < rows.Count; start += perStatement)
        {
            var chunk = rows.Skip(start).Take(perStatement).ToList();
            await using var cmd = _db!.CreateCommand();
            cmd.Transaction = _tx;
            cmd.CommandTimeout = spec.CommandTimeoutSeconds;
            var values = new List<string>(chunk.Count);
            var p = 0;
            foreach (var row in chunk)
            {
                var names = new string[row.Length];
                for (var i = 0; i < row.Length; i++)
                {
                    var prm = cmd.CreateParameter();
                    prm.ParameterName = $"p{p}";
                    prm.Value = Db(row[i], spec.Columns[i].Type);
                    cmd.Parameters.Add(prm);
                    names[i] = dialect.Param(p++);
                }
                if (numbered)
                {
                    var seq = cmd.CreateParameter();
                    seq.ParameterName = $"p{p}";
                    seq.Value = ++_seq;
                    cmd.Parameters.Add(seq);
                    names = [.. names, dialect.Param(p++)];
                }
                values.Add("(" + string.Join(", ", names) + ")");
            }
            cmd.CommandText = $"INSERT INTO {target} ({cols}) VALUES {string.Join(", ", values)}";
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>
    /// PostgreSQL: one COPY … FROM STDIN (CSV) per batch, inside the load transaction. The server parses each value with
    /// the column's own type, exactly as it would a parameter. NULL is an empty unquoted field; text is always quoted.
    /// </summary>
    private async Task PostgresCopyAsync(Npgsql.NpgsqlConnection pg, IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        var numbered = Staged && dialect.WriterNumbersStage;
        var cols = string.Join(", ", spec.Columns.Select(c => dialect.Quote(c.Name))) + (numbered ? ", " + dialect.Quote(dialect.StageSequenceColumn) : "");
        var line = new System.Text.StringBuilder(256);
        await using var w = await pg.BeginTextImportAsync($"COPY {(Staged ? dialect.StageName : _table)} ({cols}) FROM STDIN (FORMAT csv)", ct);
        foreach (var row in rows)
        {
            line.Clear();
            for (var i = 0; i < row.Length; i++)
            {
                if (i > 0) line.Append(',');
                CopyField(line, row[i] is null ? null : Db(row[i], spec.Columns[i].Type), spec.Columns[i].Type);
            }
            if (numbered) line.Append(',').Append(++_seq);
            line.Append('\n');
            await w.WriteAsync(line.ToString().AsMemory(), ct);
        }
    }

    internal static void CopyField(System.Text.StringBuilder sb, object? v, ColumnType t)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        switch (v)
        {
            case null or DBNull: return;
            case bool b: sb.Append(b ? 't' : 'f'); return;
            case int or long or short or byte or sbyte or uint or ulong or ushort or decimal: sb.Append(((IFormattable)v).ToString(null, inv)); return;
            case double d: sb.Append(double.IsNaN(d) ? "NaN" : double.IsPositiveInfinity(d) ? "Infinity" : double.IsNegativeInfinity(d) ? "-Infinity" : d.ToString("R", inv)); return;
            case float f: sb.Append(float.IsNaN(f) ? "NaN" : float.IsPositiveInfinity(f) ? "Infinity" : float.IsNegativeInfinity(f) ? "-Infinity" : f.ToString("R", inv)); return;
            // Microseconds, truncated like the driver's own parameter encoding.
            case DateTime dt when t.Type == CanonicalType.Date: sb.Append(dt.ToString("yyyy-MM-dd", inv)); return;
            case DateTime dt when dt.Kind == DateTimeKind.Utc: sb.Append(dt.ToString("yyyy-MM-dd HH:mm:ss.ffffff", inv)).Append("+00"); return;
            case DateTime dt: sb.Append(dt.ToString("yyyy-MM-dd HH:mm:ss.ffffff", inv)); return;
            case DateTimeOffset o: sb.Append(o.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.ffffff", inv)).Append("+00"); return;
            case Guid g: sb.Append(g.ToString()); return;
            case byte[] bytes: sb.Append("\\x").Append(Convert.ToHexString(bytes)); return;
        }
        var text = v as string ?? Convert.ToString(v, inv) ?? "";
        sb.Append('"').Append(text.Replace("\"", "\"\"")).Append('"');
    }

    /// <summary>ODP.NET array binding: one round trip per batch. Set through reflection so no code binds to the driver's API.</summary>
    private async Task OracleArrayAsync(OracleDialect ora, IReadOnlyList<object?[]> rows, CancellationToken ct)
    {
        await using var cmd = _db!.CreateCommand();
        cmd.Transaction = _tx;
        cmd.CommandTimeout = spec.CommandTimeoutSeconds;
        var names = spec.Columns.Select(c => c.Name).ToList();
        cmd.CommandText = Upsert
            ? ora.Merge(_table, names, Keys)
            : $"INSERT INTO {_table} ({string.Join(", ", names.Select(ora.Quote))}) VALUES ({string.Join(", ", names.Select((_, i) => ora.Param(i)))})";
        var arrayBind = cmd.GetType().GetProperty("ArrayBindCount");
        var bindByName = cmd.GetType().GetProperty("BindByName");
        bindByName?.SetValue(cmd, true);
        for (var i = 0; i < spec.Columns.Count; i++)
        {
            var prm = cmd.CreateParameter();
            prm.ParameterName = $"p{i}";
            prm.DbType = DbTypeOf(spec.Columns[i].Type);
            prm.Value = rows.Select(r => Db(r[i], spec.Columns[i].Type)).ToArray();
            cmd.Parameters.Add(prm);
        }
        if (arrayBind is null) throw new InvalidOperationException("The Oracle driver does not support array binding.");
        arrayBind.SetValue(cmd, rows.Count);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>The transaction's start time in UTC: every version a load opens or closes carries the same instant.</summary>
    private const string PostgresHistoryNow = "(now() AT TIME ZONE 'UTC')::timestamp(3)";

    public static string BuildPostgresHistoryCreateSql(string table, string tableName, string columnsDdl, IReadOnlyList<string> keys)
    {
        var d = PostgresDialect.Instance;
        var name = $"ux_{tableName}_current";
        if (name.Length > 63) name = name[..50] + "_" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name)))[..8].ToLowerInvariant();
        // The partial unique index keeps one current version per key, so two writers can never both open one.
        return $"CREATE TABLE {table} (\n  {d.Quote(WriteModes.HistoryId)} bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,\n  {columnsDdl},\n"
             + $"  {d.Quote(WriteModes.ValidFrom)} timestamp(3) NOT NULL,\n  {d.Quote(WriteModes.ValidTo)} timestamp(3) NULL,\n  {d.Quote(WriteModes.IsCurrent)} boolean NOT NULL\n);\n"
             + $"CREATE UNIQUE INDEX {d.Quote(name)} ON {table} ({string.Join(", ", keys.Select(d.Quote))}) WHERE {d.Quote(WriteModes.IsCurrent)};";
    }

    /// <summary>
    /// SCD type 2 on PostgreSQL from the stage (last row per key wins). A row changed when any non-key column differs,
    /// NULL-safe (IS DISTINCT FROM). Changed rows: the current version is closed and a new one opened at the same instant.
    /// New keys: inserted. Unchanged: untouched. Keys missing from the source keep their current version.
    /// Returns (new keys, changed rows), like the SQL Server writer.
    /// </summary>
    public static string BuildPostgresHistorySql(string table, IReadOnlyList<TargetColumn> columns, IReadOnlyList<string> keys)
    {
        var d = PostgresDialect.Instance;
        string Q(string n) => d.Quote(n);
        var keySet = keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var all = columns.Select(c => Q(c.Name)).ToList();
        var tracked = columns.Where(c => !keySet.Contains(c.Name)).Select(c => Q(c.Name)).ToList();
        var k = string.Join(", ", keys.Select(Q));
        var on = string.Join(" AND ", keys.Select(x => $"t.{Q(x)} = s.{Q(x)}"));
        var cur = $"t.{Q(WriteModes.IsCurrent)}";
        var changed = tracked.Count == 0 ? "false"
            : $"({string.Join(", ", tracked.Select(c => "s." + c))}) IS DISTINCT FROM ({string.Join(", ", tracked.Select(c => "t." + c))})";
        if (tracked.Count == 1) changed = $"s.{tracked[0]} IS DISTINCT FROM t.{tracked[0]}";
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"CREATE TEMP TABLE de_latest ON COMMIT DROP AS SELECT DISTINCT ON ({k}) {string.Join(", ", all)} FROM de_stage ORDER BY {k}, de_seq DESC;");
        sb.AppendLine($"CREATE TEMP TABLE de_changed ON COMMIT DROP AS SELECT s.* FROM de_latest s JOIN {table} t ON {on} AND {cur} WHERE {changed};");
        sb.AppendLine($"UPDATE {table} AS t SET {Q(WriteModes.ValidTo)} = {PostgresHistoryNow}, {Q(WriteModes.IsCurrent)} = false FROM de_changed s WHERE {on} AND {cur};");
        sb.AppendLine($"WITH ins AS (INSERT INTO {table} ({string.Join(", ", all)}, {Q(WriteModes.ValidFrom)}, {Q(WriteModes.ValidTo)}, {Q(WriteModes.IsCurrent)})");
        sb.AppendLine($"  SELECT {string.Join(", ", all.Select(a => "s." + a))}, {PostgresHistoryNow}, NULL, true FROM de_latest s WHERE NOT EXISTS (SELECT 1 FROM {table} t WHERE {on} AND {cur}) RETURNING 1)");
        sb.Append("SELECT (SELECT count(*) FROM ins) - (SELECT count(*) FROM de_changed), (SELECT count(*) FROM de_changed);");
        return sb.ToString();
    }

    public async Task<WriteSummary> CompleteAsync(CancellationToken ct)
    {
        if (_file is not null) await CopyFileAsync(ct);
        else if (_pending.Count > 0) { await InsertRowsAsync(_pending, ct); _pending.Clear(); }
        var summary = new WriteSummary(_written, 0);
        if (History)
        {
            await using var cmd = Command(BuildPostgresHistorySql(_table, spec.Columns, Keys));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct)) summary = new WriteSummary(Convert.ToInt64(r.GetValue(0)), Convert.ToInt64(r.GetValue(1)));
        }
        else if (Upsert && dialect is not OracleDialect)
        {
            var (update, insert) = dialect.Upsert(_table, spec.Columns.Select(c => c.Name).ToList(), Keys);
            var updated = update.StartsWith("SELECT") ? 0 : await ExecAsync(update, ct);
            var inserted = await ExecAsync(insert, ct);
            summary = new WriteSummary(inserted, updated);
        }
        if (_deletes.Count > 0) summary = summary with { Deleted = await ApplyDeletesAsync(ct) };
        if (_rec is not null)
        {
            var (expected, sums, note) = spec.WriteMode switch
            {
                WriteMode.Upsert => (summary.Inserted - summary.Deleted, false, "upsert: new keys minus deletes"),
                WriteMode.History => (summary.Inserted + summary.Updated, false, "history: new keys plus new versions"),
                _ => (_written, true, spec.WriteMode.ToString().ToLowerInvariant()),
            };
            var result = _rec.Evaluate(await MeasureAsync(ct), expected, sums, note);
            summary = summary with { Reconciliation = result };
            if (!result.Passed && _rec.FailOnMismatch)
                throw new InvalidOperationException("Reconciliation failed, so the load was rolled back: " + string.Join(" ", result.Lines.Where(l => l.Contains("MISMATCH"))));
        }
        if (Fenced) await _ledger!.RecordAsync(_db!, _tx!, FenceKey, spec.Fence!, summary, spec.CommandTimeoutSeconds, ct);
        await LoadFaults.AtAsync(LoadFaults.BeforeCommit);
        await _tx!.CommitAsync(ct);
        _completed = true;
        await LoadFaults.AtAsync(LoadFaults.AfterCommit);
        await DropPermanentStageAsync();
        await CleanupBulkAsync();
        return summary;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_completed && _tx is not null) { try { await _tx.RollbackAsync(); } catch { /* the server rolls back on close */ } }
        await DropPermanentStageAsync();
        await CleanupBulkAsync();
        if (_db is not null) await _db.DisposeAsync();
    }

    private object Db(object? v, ColumnType t) => v switch
    {
        null => DBNull.Value,
        Guid g when dialect is not PostgresDialect => g.ToString(),
        _ => dialect.Value(v, t),
    };

    private static DbType DbTypeOf(ColumnType t) => t.Type switch
    {
        CanonicalType.Int32 => DbType.Int32,
        CanonicalType.Int64 => DbType.Int64,
        CanonicalType.Decimal => DbType.Decimal,
        CanonicalType.Double => DbType.Double,
        CanonicalType.Boolean => DbType.Boolean,
        CanonicalType.Date => DbType.Date,
        CanonicalType.DateTime => DbType.DateTime,
        CanonicalType.DateTimeOffset => DbType.DateTimeOffset,
        CanonicalType.Binary => DbType.Binary,
        _ => DbType.String,
    };

    private DbCommand Command(string sql, params (string Name, object Value)[] args)
    {
        var cmd = _db!.CreateCommand();
        cmd.Transaction = _tx;
        cmd.CommandText = sql;
        cmd.CommandTimeout = spec.CommandTimeoutSeconds;
        foreach (var (n, v) in args)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = n;
            p.Value = v;
            cmd.Parameters.Add(p);
        }
        return cmd;
    }

    private async Task<(long Rows, decimal?[] Sums)> MeasureAsync(CancellationToken ct)
    {
        await using var cmd = Command(_rec!.MeasureSql(_table, dialect.Quote));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return _rec.Read(r);
    }

    private async Task<int> ExecAsync(string sql, CancellationToken ct)
    {
        await using var cmd = Command(sql);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<object?> ScalarAsync(string sql, CancellationToken ct, params (string Name, object Value)[] args)
    {
        await using var cmd = Command(sql, args);
        return await cmd.ExecuteScalarAsync(ct);
    }
}
