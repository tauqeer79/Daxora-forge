using System.Data.Common;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Data;

namespace DataEngineering.Connectors.Sql;

/// <summary>
/// PostgreSQL change capture through a logical replication slot (one per pipeline) and the built-in test_decoding plugin.
/// Each run: note the current WAL position U, move the slot up to the last committed watermark, read the transactions
/// committed up to U, keep the keys of the table's changed rows, and read those rows as they are now (present: upsert,
/// gone: delete). The new watermark is U. Only key values are taken from the change stream, so column types and large
/// (TOASTed) values never need decoding. Needs wal_level = logical, a primary key on the table, and a login with the
/// REPLICATION attribute. A slot keeps WAL on the source until it is advanced: a pipeline that stops running holds WAL
/// back, so drop its slot when the pipeline is retired (the run log names it).
/// </summary>
public static class PostgresChangeCapture
{
    public const int KeysPerQuery = 500;

    public sealed record Column(string Name, string Type, int KeyOrder);
    public sealed record TableInfo(IReadOnlyList<Column> Columns, string WalLevel, SlotInfo? Slot)
    {
        public IReadOnlyList<Column> Keys => Columns.Where(c => c.KeyOrder > 0).OrderBy(c => c.KeyOrder).ToList();
    }
    public sealed record SlotInfo(long Confirmed, string Plugin, bool SameDatabase);

    // ------------------------------------------------------------------ LSN

    public static long ParseLsn(string lsn)
    {
        var p = lsn.Split('/');
        if (p.Length != 2) throw new FormatException($"Not an LSN: {lsn}");
        return (long)((ulong.Parse(p[0], NumberStyles.HexNumber) << 32) | ulong.Parse(p[1], NumberStyles.HexNumber));
    }

    public static string FormatLsn(long v) => $"{(ulong)v >> 32:X}/{(ulong)v & 0xffffffff:X}";

    /// <summary>Slot names: lower-case letters, digits and _, at most 63 characters.</summary>
    public static string SlotName(string stream)
    {
        var s = Regex.Replace(stream.ToLowerInvariant(), "[^a-z0-9_]", "_");
        return s.Length > 63 ? s[..63] : s;
    }

    // ------------------------------------------------------------------ test_decoding output

    public enum ChangeKind { Insert, Update, Delete, Truncate, Other }

    public sealed record DecodedChange(ChangeKind Kind, IReadOnlyDictionary<string, string?> OldKey, IReadOnlyDictionary<string, string?> Tuple);

    /// <summary>The table prefix test_decoding writes, e.g. <c>table public."Cars": </c>.</summary>
    public static string Prefix(string schema, string table) => $"table {QuoteIdent(schema)}.{QuoteIdent(table)}: ";

    /// <summary>PostgreSQL's quote_identifier: quoted unless lower-case letters, digits and _ (not starting with a digit) and not a keyword.</summary>
    public static string QuoteIdent(string s) =>
        Regex.IsMatch(s, "^[a-z_][a-z0-9_$]*$") && !Keywords.Contains(s) ? s : "\"" + s.Replace("\"", "\"\"") + "\"";

    static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "all", "analyse", "analyze", "and", "any", "array", "as", "asc", "asymmetric", "both", "case", "cast", "check", "collate", "column", "constraint", "create",
        "current_catalog", "current_date", "current_role", "current_time", "current_timestamp", "current_user", "default", "deferrable", "desc", "distinct", "do",
        "else", "end", "except", "false", "fetch", "for", "foreign", "from", "grant", "group", "having", "in", "initially", "intersect", "into", "lateral", "leading",
        "limit", "localtime", "localtimestamp", "not", "null", "offset", "on", "only", "or", "order", "placing", "primary", "references", "returning", "select",
        "session_user", "some", "symmetric", "system_user", "table", "then", "to", "trailing", "true", "union", "unique", "user", "using", "variadic", "when", "where",
        "window", "with", "authorization", "binary", "collation", "concurrently", "cross", "current_schema", "freeze", "full", "ilike", "inner", "is", "isnull", "join",
        "left", "like", "natural", "notnull", "outer", "overlaps", "right", "similar", "tablesample", "verbose",
    };

    /// <summary>Parses one test_decoding line for the table (the "table schema.name: " prefix already removed).</summary>
    public static DecodedChange Parse(string body)
    {
        var colon = body.IndexOf(": ", StringComparison.Ordinal);
        var op = colon < 0 ? body.TrimEnd(':') : body[..colon];
        var kind = op switch { "INSERT" => ChangeKind.Insert, "UPDATE" => ChangeKind.Update, "DELETE" => ChangeKind.Delete, "TRUNCATE" => ChangeKind.Truncate, _ => ChangeKind.Other };
        var oldKey = new Dictionary<string, string?>(StringComparer.Ordinal);
        var tuple = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (colon < 0 || kind is ChangeKind.Truncate or ChangeKind.Other) return new(kind, oldKey, tuple);
        var s = body[(colon + 2)..];
        var target = tuple;
        var i = 0;
        while (i < s.Length)
        {
            while (i < s.Length && s[i] == ' ') i++;
            if (i >= s.Length) break;
            if (string.CompareOrdinal(s, i, "old-key: ", 0, 9) == 0) { target = oldKey; i += 9; continue; }
            if (string.CompareOrdinal(s, i, "new-tuple: ", 0, 11) == 0) { target = tuple; i += 11; continue; }
            if (string.CompareOrdinal(s, i, "(no-tuple-data)", 0, 15) == 0) { i += 15; continue; }
            // Column name: an identifier, possibly "quoted" with "" inside.
            string name;
            if (s[i] == '"')
            {
                var sb = new StringBuilder();
                i++;
                while (i < s.Length)
                {
                    if (s[i] == '"') { if (i + 1 < s.Length && s[i + 1] == '"') { sb.Append('"'); i += 2; continue; } i++; break; }
                    sb.Append(s[i++]);
                }
                name = sb.ToString();
            }
            else
            {
                var start = i;
                while (i < s.Length && s[i] != '[') i++;
                name = s[start..i];
            }
            // [type], which can itself contain brackets (integer[]).
            if (i >= s.Length || s[i] != '[') throw new FormatException($"Unexpected change format near: {Snippet(s, i)}");
            var depth = 0;
            do { if (s[i] == '[') depth++; else if (s[i] == ']') depth--; i++; } while (i < s.Length && depth > 0);
            if (i >= s.Length || s[i] != ':') throw new FormatException($"Unexpected change format near: {Snippet(s, i)}");
            i++;
            string? value;
            if (i < s.Length && s[i] == '\'')
            {
                var sb = new StringBuilder();
                i++;
                while (i < s.Length)
                {
                    if (s[i] == '\'') { if (i + 1 < s.Length && s[i + 1] == '\'') { sb.Append('\''); i += 2; continue; } i++; break; }
                    sb.Append(s[i++]);
                }
                value = sb.ToString();
            }
            else
            {
                var start = i;
                while (i < s.Length && s[i] != ' ') i++;
                value = s[start..i];
                if (value == "null") value = null;
            }
            target[name] = value;
        }
        return new(kind, oldKey, tuple);
    }

    static string Snippet(string s, int i) => s.Substring(Math.Max(0, i - 20), Math.Min(40, s.Length - Math.Max(0, i - 20)));

    /// <summary>
    /// Keys of the rows the changes touched, in first-seen order. An update that changes the key touches the old key too
    /// (it will be found gone and deleted). A TRUNCATE cannot be expressed as row changes and stops the run.
    /// </summary>
    public static List<string?[]> TouchedKeys(IEnumerable<string> lines, string prefix, IReadOnlyList<string> keyColumns)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var keys = new List<string?[]>();
        void Add(IReadOnlyDictionary<string, string?> values, string line)
        {
            var k = new string?[keyColumns.Count];
            for (var j = 0; j < k.Length; j++)
            {
                if (!values.TryGetValue(keyColumns[j], out var v)) throw new InvalidOperationException($"A change has no value for key column {keyColumns[j]}; check the table's REPLICA IDENTITY (it must be DEFAULT, using the primary key). {Snippet(line, 0)}");
                if (v == "unchanged-toast-datum") throw new InvalidOperationException($"Key column {keyColumns[j]} holds a large value PostgreSQL did not include in the change; very long keys are not supported.");
                k[j] = v;
            }
            if (seen.Add(string.Join("\u001f", k.Select(x => x ?? "\u0000")))) keys.Add(k);
        }
        foreach (var line in lines)
        {
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var c = Parse(line[prefix.Length..]);
            switch (c.Kind)
            {
                case ChangeKind.Truncate:
                    throw new InvalidOperationException("The source table was truncated. Changes cannot express that; reset the pipeline's watermark to reload the table in full.");
                case ChangeKind.Insert:
                    Add(c.Tuple, line); break;
                case ChangeKind.Update:
                    if (c.OldKey.Count > 0) Add(c.OldKey, line);
                    Add(c.Tuple, line); break;
                case ChangeKind.Delete:
                    if (c.Tuple.Count == 0) throw new InvalidOperationException("A delete arrived without key values; the table needs a primary key and REPLICA IDENTITY DEFAULT.");
                    Add(c.Tuple, line); break;
            }
        }
        return keys;
    }

    // ------------------------------------------------------------------ SQL

    // indkey is an int2vector, whose subscripts start at 0: the key position is counted from its lower bound, so the first key column is 1.
    public const string InfoSql = """
        SELECT a.attname, format_type(a.atttypid, a.atttypmod), COALESCE(array_position(i.indkey::int2[], a.attnum) - array_lower(i.indkey::int2[], 1) + 1, 0)
          FROM pg_attribute a
          JOIN pg_class c ON c.oid = a.attrelid
          JOIN pg_namespace n ON n.oid = c.relnamespace
          LEFT JOIN pg_index i ON i.indrelid = c.oid AND i.indisprimary
         WHERE n.nspname = @s AND c.relname = @t AND a.attnum > 0 AND NOT a.attisdropped
         ORDER BY a.attnum
        """;

    public static string SlotSql(string slot) =>
        $"SELECT (confirmed_flush_lsn - '0/0'::pg_lsn)::bigint, plugin, database = current_database() FROM pg_replication_slots WHERE slot_name = '{slot}'";

    /// <summary>Daxora ETL's slots in the connected database, with the WAL each one holds back on the source.</summary>
    public const string ListSlotsSql = """
        SELECT slot_name, COALESCE((pg_current_wal_lsn() - restart_lsn)::bigint, 0), active, COALESCE(confirmed_flush_lsn::text, '')
          FROM pg_replication_slots
         WHERE slot_name LIKE 'dataforge\_%' AND database = current_database()
         ORDER BY slot_name
        """;

    public static string DropSlotSql(string slot)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(slot, "^dataforge_[a-z0-9_]{1,53}$")) throw new ArgumentException($"'{slot}' is not a Daxora ETL replication slot.");
        return $"SELECT pg_drop_replication_slot('{slot}')";
    }

    public static async Task<IReadOnlyList<ChangeStreamInfo>> ListAsync(Func<DbConnection> connect, int timeout, CancellationToken ct)
    {
        await using var db = connect();
        await db.OpenAsync(ct);
        await using var cmd = Command(db, ListSlotsSql, timeout);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ChangeStreamInfo>();
        while (await r.ReadAsync(ct)) list.Add(new(r.GetString(0), Convert.ToInt64(r.GetValue(1), CultureInfo.InvariantCulture), r.GetBoolean(2), r.GetString(3)));
        return list;
    }

    public static async Task DropAsync(Func<DbConnection> connect, string slot, int timeout, CancellationToken ct)
    {
        var sql = DropSlotSql(slot);
        await using var db = connect();
        await db.OpenAsync(ct);
        await Scalar(db, sql, timeout, ct);
    }

    public static string CreateSlotSql(string slot) => $"SELECT (lsn - '0/0'::pg_lsn)::bigint FROM pg_create_logical_replication_slot('{slot}', 'test_decoding')";

    public static string AdvanceSql(string slot, long to) => $"SELECT pg_replication_slot_advance('{slot}', '{FormatLsn(to)}'::pg_lsn)";

    /// <summary>The table's changes in transactions committed up to <paramref name="upTo"/>; other tables' lines are filtered out on the server.</summary>
    public static string PeekSql(string slot, long upTo, string prefix) =>
        $"SELECT data FROM pg_logical_slot_peek_changes('{slot}', '{FormatLsn(upTo)}'::pg_lsn, NULL, 'include-xids', '0', 'skip-empty-xacts', '1') " +
        $"WHERE left(data, {prefix.Length}) = '{prefix.Replace("'", "''")}' ORDER BY lsn";

    /// <summary>The rows of the given keys as they are now: present → 'U' with every column, gone → 'D' with the key values (typed).</summary>
    public static string FetchSql(string schema, string table, TableInfo info, int keyCount)
    {
        var keys = info.Keys;
        foreach (var k in keys)
            if (!Regex.IsMatch(k.Type, @"^[A-Za-z0-9_ .,()""\[\]]+$")) throw new InvalidOperationException($"Key column {k.Name} has a type change capture cannot use ({k.Type}).");
        var op = PostgresDialect.Instance.Quote(IChangeReader.OperationColumn);
        var keySet = keys.Select(k => k.Name).ToHashSet(StringComparer.Ordinal);
        var rows = Enumerable.Range(0, keyCount).Select(r => "(" + string.Join(", ", keys.Select((k, j) => $"CAST(@p{r * keys.Count + j} AS {k.Type})")) + ")");
        var q = PostgresDialect.Instance.Quote;
        var select = info.Columns.Where(c => c.Name != IChangeReader.OperationColumn).Select(c => (keySet.Contains(c.Name) ? "k." : "t.") + q(c.Name) + " AS " + q(c.Name));
        var join = string.Join(" AND ", keys.Select(k => $"t.{q(k.Name)} = k.{q(k.Name)}"));
        return $"SELECT CASE WHEN t.{q(keys[0].Name)} IS NULL THEN 'D' ELSE 'U' END AS {op}, {string.Join(", ", select)} " +
               $"FROM (VALUES {string.Join(", ", rows)}) AS k({string.Join(", ", keys.Select(k => q(k.Name)))}) " +
               $"LEFT JOIN {PostgresDialect.Instance.Table(schema, table)} AS t ON {join}";
    }

    public static string InitialSql(string schema, string table, TableInfo info)
    {
        var q = PostgresDialect.Instance.Quote;
        return $"SELECT 'I' AS {q(IChangeReader.OperationColumn)}, {string.Join(", ", info.Columns.Where(c => c.Name != IChangeReader.OperationColumn).Select(c => q(c.Name)))} " +
               $"FROM {PostgresDialect.Instance.Table(schema, table)}";
    }

    /// <summary>Checks before reading; pure so it is tested without a server.</summary>
    public static void Check(string schema, string table, TableInfo info, long? since)
    {
        if (info.Columns.Count == 0) throw new InvalidOperationException($"Table {schema}.{table} was not found.");
        if (info.Keys.Count == 0) throw new InvalidOperationException($"{schema}.{table} has no primary key; change capture needs one.");
        if (!string.Equals(info.WalLevel, "logical", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"PostgreSQL is running with wal_level = {info.WalLevel}. Change capture needs wal_level = logical (ALTER SYSTEM SET wal_level = logical, then restart PostgreSQL; on managed services turn on logical replication).");
        if (info.Slot is { } s)
        {
            if (!s.SameDatabase) throw new InvalidOperationException("A replication slot with this pipeline's name belongs to another database. Drop it, or connect to the database it was created in.");
            if (s.Plugin != "test_decoding") throw new InvalidOperationException($"A replication slot with this pipeline's name uses the {s.Plugin} plugin; Daxora ETL needs its own test_decoding slot. Drop the other slot.");
            if (since is { } v && v < s.Confirmed)
                throw new InvalidOperationException($"The replication slot has already moved past the last synced position ({FormatLsn(v)} < {FormatLsn(s.Confirmed)}), so changes in between are gone. Reset the pipeline's watermark to reload the table in full.");
        }
        else if (since is not null)
            throw new InvalidOperationException("This pipeline's replication slot no longer exists on the source (it was dropped), so changes since the last run are gone. Reset the pipeline's watermark to reload the table in full; the slot is created again.");
    }

    // ------------------------------------------------------------------ run

    public static async Task<IRowReader> OpenAsync(Func<DbConnection> connect, string schema, string table, string stream, long? since, int timeout, CancellationToken ct)
    {
        var slot = SlotName(stream);
        TableInfo info;
        long upTo;
        List<string?[]> keys = [];
        await using (var db = connect())
        {
            await db.OpenAsync(ct);
            var cols = new List<Column>();
            await using (var cmd = Command(db, InfoSql, timeout, ("s", schema), ("t", table)))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct)) cols.Add(new(r.GetString(0), r.GetString(1), Convert.ToInt32(r.GetValue(2), CultureInfo.InvariantCulture)));
            var wal = Convert.ToString(await Scalar(db, "SHOW wal_level", timeout, ct), CultureInfo.InvariantCulture) ?? "";
            SlotInfo? slotInfo = null;
            await using (var cmd = Command(db, SlotSql(slot), timeout))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                if (await r.ReadAsync(ct)) slotInfo = new(r.IsDBNull(0) ? 0 : Convert.ToInt64(r.GetValue(0), CultureInfo.InvariantCulture), r.GetString(1), r.GetBoolean(2));
            info = new(cols, wal, slotInfo);
            Check(schema, table, info, since);
            if (slotInfo is null)
            {
                var created = Convert.ToInt64(await Scalar(db, CreateSlotSql(slot), timeout, ct), CultureInfo.InvariantCulture);
                info = info with { Slot = new(created, "test_decoding", true) };
            }
            if (since is null)
            {
                // Initial load: every row now; the next run reads changes committed after the slot's position.
                var start = info.Slot!.Confirmed;
                var inner = await AdoRowReader.OpenAsync(connect(), InitialSql(schema, table, info), timeout, ct);
                return new ChangeReader(inner.Columns, inner.ReadAsync, start, true, info.Keys.Select(k => k.Name).ToList(), slot, inner);
            }
            upTo = Convert.ToInt64(await Scalar(db, "SELECT (pg_current_wal_lsn() - '0/0'::pg_lsn)::bigint", timeout, ct), CultureInfo.InvariantCulture);
            if (since.Value > info.Slot!.Confirmed) await Scalar(db, AdvanceSql(slot, since.Value), timeout, ct);
            var prefix = Prefix(schema, table);
            var lines = new List<string>();
            await using (var cmd = Command(db, PeekSql(slot, upTo, prefix), Math.Max(timeout, 300)))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct)) lines.Add(r.GetString(0));
            keys = TouchedKeys(lines, prefix, info.Keys.Select(k => k.Name).ToList());
        }
        // Column shape from an empty read, then the touched rows in batches.
        var probe = await AdoRowReader.OpenAsync(connect(), InitialSql(schema, table, info) + " LIMIT 0", timeout, ct);
        var columns = probe.Columns;
        await probe.DisposeAsync();
        return new ChangeReader(columns, ct2 => Batches(connect, schema, table, info, keys, timeout, ct2), Math.Max(upTo, since.Value), false, info.Keys.Select(k => k.Name).ToList(), slot, null, keys.Count);
    }

    private static async IAsyncEnumerable<object?[]> Batches(Func<DbConnection> connect, string schema, string table, TableInfo info, List<string?[]> keys, int timeout,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var width = info.Keys.Count;
        foreach (var chunk in keys.Chunk(KeysPerQuery))
        {
            var prm = new List<(string, object)>();
            for (var r = 0; r < chunk.Length; r++)
                for (var j = 0; j < width; j++) prm.Add(($"p{r * width + j}", (object?)chunk[r][j] ?? DBNull.Value));
            await using var reader = await AdoRowReader.OpenAsync(connect(), FetchSql(schema, table, info, chunk.Length), timeout, ct, prm);
            await foreach (var row in reader.ReadAsync(ct)) yield return row;
        }
    }

    private static DbCommand Command(DbConnection db, string sql, int timeout, params (string Name, object Value)[] prms)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = timeout;
        foreach (var (n, v) in prms) { var p = cmd.CreateParameter(); p.ParameterName = n; p.Value = v; cmd.Parameters.Add(p); }
        return cmd;
    }

    private static async Task<object?> Scalar(DbConnection db, string sql, int timeout, CancellationToken ct)
    {
        await using var cmd = Command(db, sql, timeout);
        return await cmd.ExecuteScalarAsync(ct);
    }

    private sealed class ChangeReader(IReadOnlyList<SourceColumn> columns, Func<CancellationToken, IAsyncEnumerable<object?[]>> rows, long version, bool initial, IReadOnlyList<string> keys,
        string slot, IRowReader? owned, int touched = 0) : IChangeReader, IChangeDescription
    {
        public IReadOnlyList<SourceColumn> Columns => columns;
        public bool FilterPushedDown => true;
        public long SyncVersion => version;
        public bool IsInitialLoad => initial;
        public IReadOnlyList<string> KeyColumns => keys;
        public string Describe => initial
            ? $"PostgreSQL change capture: initial full read; replication slot {slot} holds changes from position {FormatLsn(version)} for the next run. If this pipeline is retired, drop the slot (SELECT pg_drop_replication_slot('{slot}')) so the source stops keeping WAL for it."
            : $"PostgreSQL change capture: {touched:N0} changed row key(s) up to position {FormatLsn(version)} (slot {slot}).";
        public IAsyncEnumerable<object?[]> ReadAsync(CancellationToken ct) => rows(ct);
        public ValueTask DisposeAsync() => owned?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
