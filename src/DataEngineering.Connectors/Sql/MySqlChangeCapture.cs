using System.Data.Common;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Data;

namespace DataEngineering.Connectors.Sql;

/// <summary>
/// MySQL and MariaDB change capture from the binary log (row format). Each run: note the current binlog position U, read the events
/// from the last synced position up to U as a replica would (no slot or state is left on the server), keep the primary-key
/// values of the table's inserted, updated and deleted rows, and read those rows as they are now (present: upsert, gone:
/// delete). The new watermark is U. Only key values are decoded; other columns are stepped over, so no column type has to
/// be converted. Needs log_bin on, binlog_format = ROW, a primary key, and a login with REPLICATION SLAVE and REPLICATION
/// CLIENT (plus SELECT). The binlog must still hold the last position: keep binlog_expire_logs_seconds longer than the
/// time between runs. TRUNCATE or ALTER on the table cannot be followed by keys and stops the run (reset the watermark).
/// </summary>
public static class MySqlChangeCapture
{
    public const string Prefix = "mysql:";
    public const int KeysPerQuery = 500;

    // ------------------------------------------------------------------ positions

    public sealed record Position(string File, long Pos) : IComparable<Position>
    {
        public static Position Parse(string text)
        {
            var t = text.StartsWith(Prefix, StringComparison.Ordinal) ? text[Prefix.Length..] : text;
            var i = t.LastIndexOf(':');
            if (i <= 0 || !long.TryParse(t[(i + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var pos) || !Regex.IsMatch(t[..i], @"^[A-Za-z0-9_.\-]+\.\d+$"))
                throw new FormatException($"Not a MySQL binlog position: {text}");
            return new(t[..i], pos);
        }
        public long Index => long.Parse(File[(File.LastIndexOf('.') + 1)..], CultureInfo.InvariantCulture);
        /// <summary>A number that grows with the position (file index in the high bits).</summary>
        public long Version => Index << 32 | Pos;
        public override string ToString() => $"{Prefix}{File}:{Pos}";
        public int CompareTo(Position? o) => o is null ? 1 : Index != o.Index ? Index.CompareTo(o.Index) : Pos.CompareTo(o.Pos);
    }

    // ------------------------------------------------------------------ table

    public sealed record Column(string Name, int Ordinal, int KeyOrder, string DataType, bool Unsigned, string? Collation);
    public sealed record TableInfo(IReadOnlyList<Column> Columns)
    {
        public IReadOnlyList<Column> Keys => Columns.Where(c => c.KeyOrder > 0).OrderBy(c => c.KeyOrder).ToList();
    }

    static string Lit(string s) => "'" + s.Replace("\\", "\\\\").Replace("'", "''") + "'";

    public static string InfoSql(string db, string table) => $"""
        SELECT c.COLUMN_NAME, c.ORDINAL_POSITION, COALESCE(k.ORDINAL_POSITION, 0), c.DATA_TYPE, c.COLUMN_TYPE, c.COLLATION_NAME
          FROM information_schema.COLUMNS c
          LEFT JOIN information_schema.KEY_COLUMN_USAGE k
            ON k.TABLE_SCHEMA = c.TABLE_SCHEMA AND k.TABLE_NAME = c.TABLE_NAME AND k.COLUMN_NAME = c.COLUMN_NAME AND k.CONSTRAINT_NAME = 'PRIMARY'
         WHERE c.TABLE_SCHEMA = {Lit(db)} AND c.TABLE_NAME = {Lit(table)}
         ORDER BY c.ORDINAL_POSITION
        """;

    public const string SettingsSql = "SELECT @@log_bin, @@binlog_format, @@binlog_row_image, @@global.binlog_checksum, @@server_id";

    /// <summary>The server's change-capture settings; binlog_row_value_options exists only in MySQL (MariaDB has none).</summary>
    public static async Task<string[]> SettingsAsync(MySqlWire wire, CancellationToken ct)
    {
        var s = (await wire.QueryAsync(SettingsSql, ct))[0];
        string valueOptions;
        try { valueOptions = (await wire.QueryAsync("SELECT IFNULL(@@binlog_row_value_options, '')", ct))[0][0] ?? ""; }
        catch (MySqlWireException ex) when (ex.Code == 1193) { valueOptions = ""; }
        return [s[0] ?? "", s[1] ?? "", s[2] ?? "", s[3] ?? "NONE", s[4] ?? "", valueOptions];
    }

    public static bool IsMariaDb(MySqlWire wire) => wire.ServerVersion.Contains("MariaDB", StringComparison.OrdinalIgnoreCase);

    public static void Check(string db, string table, TableInfo info, string logBin, string format, string rowImage, string valueOptions)
    {
        if (info.Columns.Count == 0) throw new InvalidOperationException($"Table {db}.{table} was not found (check the name and SELECT rights).");
        if (info.Keys.Count == 0) throw new InvalidOperationException($"{db}.{table} has no primary key; change capture needs one.");
        if (logBin != "1" && !logBin.Equals("ON", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The MySQL server is not writing a binary log (log_bin is off). Change capture reads it; turn it on and restart MySQL.");
        if (!format.Equals("ROW", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"The binary log format is {format}. Change capture needs binlog_format = ROW (SET GLOBAL binlog_format = 'ROW', and in the server's configuration).");
        if (rowImage.ToUpperInvariant() is not ("FULL" or "MINIMAL" or "NOBLOB" or "FULL_NODUP"))
            throw new InvalidOperationException($"binlog_row_image = {rowImage} is not supported.");
        if (valueOptions.Contains("PARTIAL_JSON", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("binlog_row_value_options = PARTIAL_JSON writes JSON updates as differences; set it to '' for change capture.");
    }

    /// <summary>A replica id for the dump, stable per pipeline and away from the small numbers servers usually use.</summary>
    public static uint ServerId(string stream)
    {
        var h = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(stream));
        return 0x40000000u | (BitConverter.ToUInt32(h, 0) & 0x3FFFFFFF);
    }

    // ------------------------------------------------------------------ events

    public enum ChangeKind { Insert, Update, Delete }
    public sealed record TableMap(string Db, string Table, byte[] Types, byte[][] Meta);
    public sealed record KeyChange(ChangeKind Kind, object?[] Key);

    /// <summary>
    /// Reads the binlog events from <paramref name="from"/> up to <paramref name="upTo"/> and returns the key values of the
    /// table's changed rows (each key once, in the order first seen).
    /// </summary>
    public static async Task<List<object?[]>> TouchedKeysAsync(IAsyncEnumerable<byte[]> events, bool checksum, Position from, Position upTo,
        string db, string table, TableInfo info, CancellationToken ct)
    {
        var keyOrdinals = info.Keys.Select(k => k.Ordinal - 1).ToArray();
        var keyColumns = info.Keys.ToArray();
        var maps = new Dictionary<ulong, TableMap>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var keys = new List<object?[]>();
        var file = from.File;
        await foreach (var ev in events.WithCancellation(ct))
        {
            if (ev.Length < 19) continue;
            var type = ev[4];
            var logPos = BitConverter.ToUInt32(ev, 13);
            var end = ev.Length - (checksum && type != 15 ? 4 : 0);
            if (checksum && type != 15 && Crc32(ev, 0, ev.Length - 4) != BitConverter.ToUInt32(ev, ev.Length - 4))
                throw new InvalidOperationException($"A binlog event in {file} failed its checksum; the read was stopped.");
            if (type == 4)                                           // ROTATE: the file the next events come from
            {
                var r = new BinReader(ev, 19, end);
                r.Skip(8);
                file = Encoding.UTF8.GetString(r.Bytes(r.Remaining));
                continue;
            }
            // Stop at the position noted before reading (events after it belong to the next run).
            if (logPos > 0 && new Position(file, logPos).CompareTo(upTo) > 0) break;
            switch (type)
            {
                case 2:                                              // QUERY: DDL on the table cannot be followed by keys
                    CheckQuery(ev, end, db, table);
                    break;
                case 165:                                            // MariaDB QUERY_COMPRESSED
                    CheckQuery(ev, end, db, table, compressed: true);
                    break;
                case 19:                                             // TABLE_MAP
                {
                    var map = ReadTableMap(ev, end, out var id);
                    maps[id] = map;
                    break;
                }
                case 23 or 24 or 25 or 30 or 31 or 32:               // WRITE/UPDATE/DELETE rows, v1 and v2
                {
                    var r = new BinReader(ev, 19, end);
                    var id = r.U48();
                    if (!maps.TryGetValue(id, out var map) || !map.Db.Equals(db, StringComparison.OrdinalIgnoreCase) || !map.Table.Equals(table, StringComparison.OrdinalIgnoreCase)) continue;
                    if (map.Types.Length != info.Columns.Count)
                        throw new InvalidOperationException($"{db}.{table} had {map.Types.Length} columns when these changes were written and has {info.Columns.Count} now; its definition changed. Reset the pipeline's watermark to reload the table.");
                    foreach (var key in RowKeys(ev, end, type, map, keyOrdinals, keyColumns))
                        if (seen.Add(KeyText(key))) keys.Add(key);
                    break;
                }
                case 39:
                    throw new InvalidOperationException("The binlog has partial JSON updates (binlog_row_value_options = PARTIAL_JSON); set it to '' for change capture.");
                case >= 166 and <= 171:                              // MariaDB compressed row events (log_bin_compress = ON)
                {
                    var r = new BinReader(ev, 19, end);
                    var id = r.U48();
                    if (!maps.TryGetValue(id, out var map) || !map.Db.Equals(db, StringComparison.OrdinalIgnoreCase) || !map.Table.Equals(table, StringComparison.OrdinalIgnoreCase)) continue;
                    var (plain, plainType) = Decompress(ev, end, type);
                    if (map.Types.Length != info.Columns.Count)
                        throw new InvalidOperationException($"{db}.{table} had {map.Types.Length} columns when these changes were written and has {info.Columns.Count} now; its definition changed. Reset the pipeline's watermark to reload the table.");
                    foreach (var key in RowKeys(plain, plain.Length, plainType, map, keyOrdinals, keyColumns))
                        if (seen.Add(KeyText(key))) keys.Add(key);
                    break;
                }
            }
        }
        return keys;
    }

    public static string KeyText(object?[] key) => string.Join("\u0001", key.Select(v => v switch
    {
        null => "\u0002",
        byte[] b => System.Convert.ToHexString(b),
        DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString(),
    }));

    private static readonly Regex Ddl = new(@"^\s*(?:/\*.*?\*/\s*)*(TRUNCATE|ALTER|DROP|RENAME)\b", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    /// <summary>
    /// MariaDB's compressed rows: the column count and bitmaps stay as they are, then one byte (0x80 | n), the uncompressed
    /// length in n big-endian bytes, and zlib data. Returns the equivalent ordinary row event (without checksum) and its type.
    /// </summary>
    public static (byte[] Event, byte Type) Decompress(byte[] ev, int end, byte type)
    {
        var plainType = type switch { 166 => (byte)23, 167 => (byte)24, 168 => (byte)25, 169 => (byte)30, 170 => (byte)31, _ => (byte)32 };
        var r = new BinReader(ev, 19, end);
        r.Skip(6 + 2);
        if (plainType >= 30) r.Skip(r.U16() - 2);
        var n = (int)r.Lenenc();
        r.Skip((n + 7) / 8 * (plainType is 24 or 31 ? 2 : 1));
        var head = r.U8();
        if ((head & 0x80) == 0) throw new InvalidOperationException("A MariaDB compressed row event has an unexpected format.");
        var length = (int)r.BigEndian(head & 0x07);
        if (length is < 0 or > 1 << 30) throw new InvalidOperationException("A MariaDB compressed row event declares an impossible size.");
        var prefixEnd = r.Pos;
        using var z = new System.IO.Compression.ZLibStream(new MemoryStream(ev, prefixEnd, end - prefixEnd), System.IO.Compression.CompressionMode.Decompress);
        var rows = new byte[length];
        z.ReadExactly(rows);
        var plain = new byte[(prefixEnd - 1 - (head & 0x07)) + length];
        Buffer.BlockCopy(ev, 0, plain, 0, prefixEnd - 1 - (head & 0x07));
        Buffer.BlockCopy(rows, 0, plain, prefixEnd - 1 - (head & 0x07), length);
        plain[4] = plainType;
        return (plain, plainType);
    }

    private static void CheckQuery(byte[] ev, int end, string db, string table, bool compressed = false)
    {
        var r = new BinReader(ev, 19, end);
        r.Skip(4 + 4);
        var dbLen = r.U8();
        r.Skip(2);
        var statusLen = r.U16();
        r.Skip(statusLen);
        var current = Encoding.UTF8.GetString(r.Bytes(dbLen));
        r.Skip(1);
        string sql;
        if (compressed)
        {
            var head = r.U8();
            var length = (int)r.BigEndian(head & 0x07);
            using var z = new System.IO.Compression.ZLibStream(new MemoryStream(ev, r.Pos, end - r.Pos), System.IO.Compression.CompressionMode.Decompress);
            var text = new byte[Math.Clamp(length, 0, 1 << 24)];
            z.ReadExactly(text);
            sql = Encoding.UTF8.GetString(text);
        }
        else sql = Encoding.UTF8.GetString(r.Bytes(r.Remaining));
        var m = Ddl.Match(sql);
        if (!m.Success) return;
        var t = Regex.Escape(table);
        var named = Regex.IsMatch(sql, $@"`?{Regex.Escape(db)}`?\s*\.\s*`?{t}`?(\W|$)", RegexOptions.IgnoreCase)
                    || current.Equals(db, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(sql, $@"(^|[\s,`(]){t}`?(\W|$)", RegexOptions.IgnoreCase);
        if (named)
            throw new InvalidOperationException($"{m.Groups[1].Value.ToUpperInvariant()} ran on {db}.{table} since the last run, which the binlog records as a statement rather than row changes. Reset the pipeline's watermark to reload the table.");
    }

    public static TableMap ReadTableMap(byte[] ev, int end, out ulong id)
    {
        var r = new BinReader(ev, 19, end);
        id = r.U48();
        r.Skip(2);
        var db = Encoding.UTF8.GetString(r.Bytes(r.U8())); r.Skip(1);
        var table = Encoding.UTF8.GetString(r.Bytes(r.U8())); r.Skip(1);
        var n = (int)r.Lenenc();
        var types = r.Bytes(n);
        var metaLen = (int)r.Lenenc();
        var metaEnd = r.Pos + metaLen;
        var meta = new byte[n][];
        for (var i = 0; i < n; i++) meta[i] = r.Bytes(MetaSize(types[i]));
        r.Pos = metaEnd;
        return new(db, table, types, meta);
    }

    private static int MetaSize(byte type) => type switch
    {
        4 or 5 or 17 or 18 or 19 or 245 or 249 or 250 or 251 or 252 or 255 or 242 => 1,   // float, double, temporal fsp, json, blobs, geometry, vector
        15 or 16 or 246 or 247 or 248 or 253 or 254 => 2,                                  // varchar, bit, decimal, enum, set, var_string, string
        _ => 0,
    };

    private static IEnumerable<object?[]> RowKeys(byte[] ev, int end, byte type, TableMap map, int[] keyOrdinals, Column[] keyColumns)
    {
        var r = new BinReader(ev, 19, end);
        r.Skip(6 + 2);
        if (type >= 30) r.Skip(r.U16() - 2);                                 // v2 extra data
        var n = (int)r.Lenenc();
        var present = r.Bytes((n + 7) / 8);
        var update = type is 24 or 31;
        var presentAfter = update ? r.Bytes((n + 7) / 8) : present;
        var keys = new List<object?[]>();
        while (r.Remaining > 0)
        {
            keys.Add(ReadImage(r, map, present, keyOrdinals, keyColumns));
            if (update)
            {
                var after = ReadImage(r, map, presentAfter, keyOrdinals, keyColumns);
                // MINIMAL row images leave unchanged keys out of the after image; a changed key adds the new one.
                if (after.All(v => v is not null)) keys.Add(after);
            }
        }
        return keys;
    }

    private static object?[] ReadImage(BinReader r, TableMap map, byte[] present, int[] keyOrdinals, Column[] keyColumns)
    {
        var n = map.Types.Length;
        var count = 0;
        for (var i = 0; i < n; i++) if ((present[i / 8] >> (i % 8) & 1) != 0) count++;
        var nulls = r.Bytes((count + 7) / 8);
        var key = new object?[keyOrdinals.Length];
        var k = 0;
        for (var i = 0; i < n; i++)
        {
            if ((present[i / 8] >> (i % 8) & 1) == 0) continue;
            var isNull = (nulls[k / 8] >> (k % 8) & 1) != 0;
            k++;
            var slot = Array.IndexOf(keyOrdinals, i);
            if (isNull) continue;
            if (slot >= 0) key[slot] = ReadValue(r, map.Types[i], map.Meta[i], keyColumns[slot]);
            else SkipValue(r, map.Types[i], map.Meta[i]);
        }
        return key;
    }

    // ------------------------------------------------------------------ values

    private static (byte Type, int Length) StringType(byte[] meta)
    {
        int b0 = meta[0], b1 = meta[1];
        if ((b0 & 0x30) != 0x30) return ((byte)(b0 | 0x30), (((b0 & 0x30) ^ 0x30) << 4) | b1);
        return ((byte)b0, b1);
    }

    private static readonly int[] DigBytes = [0, 1, 1, 2, 2, 3, 3, 4, 4, 4];

    private static int DecimalSize(int precision, int scale)
    {
        int intg = precision - scale;
        return intg / 9 * 4 + DigBytes[intg % 9] + scale / 9 * 4 + DigBytes[scale % 9];
    }

    private static int Length(BinReader r, byte type, byte[] meta)
    {
        switch (type)
        {
            case 1: case 13: return 1;
            case 2: return 2;
            case 9: case 10: case 14: case 11: return 3;
            case 3: case 4: case 7: return 4;
            case 5: case 8: case 12: return 8;
            case 6: return 0;
            case 17: return 4 + (meta[0] + 1) / 2;
            case 18: return 5 + (meta[0] + 1) / 2;
            case 19: return 3 + (meta[0] + 1) / 2;
            case 15: case 253: return (meta[0] | meta[1] << 8) < 256 ? r.U8() : r.U16();
            case 16: return meta[1] + (meta[0] > 0 ? 1 : 0);
            case 246: return DecimalSize(meta[0], meta[1]);
            case 247: case 248: return meta[1];
            case 254:
            {
                var (real, len) = StringType(meta);
                return real switch { 247 or 248 => len, _ => len < 256 ? r.U8() : r.U16() };
            }
            case 245: case 249: case 250: case 251: case 252: case 255: case 242:
                return (int)r.UInt(meta[0]);
            default: throw new NotSupportedException($"Column type {type} in the binlog is not supported by change capture.");
        }
    }

    private static void SkipValue(BinReader r, byte type, byte[] meta) => r.Skip(Length(r, type, meta));

    /// <summary>Decodes a key value into the .NET type a MySQL driver returns for the column.</summary>
    public static object? ReadValue(BinReader r, byte type, byte[] meta, Column col)
    {
        switch (type)
        {
            case 1: { var v = r.U8(); return col.Unsigned ? (object)v : (sbyte)v; }
            case 2: { var v = r.U16(); return col.Unsigned ? (object)v : (short)v; }
            case 9: { var v = r.U24(); return col.Unsigned ? (object)v : (int)((v & 0x800000) != 0 ? v | 0xFF000000 : v); }
            case 3: { var v = r.U32(); return col.Unsigned ? (object)v : (int)v; }
            case 8: { var v = r.U64(); return col.Unsigned ? (object)v : (long)v; }
            case 13: { var v = r.U8(); return v == 0 ? 0 : 1900 + v; }
            case 10: case 14:
            {
                var v = r.U24();
                int day = (int)(v & 31), month = (int)(v >> 5 & 15), year = (int)(v >> 9);
                return year == 0 || month == 0 || day == 0 ? null : new DateTime(year, month, day);
            }
            case 18:
            {
                var v = (long)r.BigEndian(5) - 0x8000000000L;
                var frac = Fraction(r, meta[0]);
                var ymd = v >> 17; var ym = ymd >> 5;
                int year = (int)(ym / 13), month = (int)(ym % 13), day = (int)(ymd & 31);
                var hms = v & 0x1FFFF;
                if (year == 0 || month == 0 || day == 0) return null;
                return new DateTime(year, month, day, (int)(hms >> 12), (int)(hms >> 6 & 63), (int)(hms & 63)).AddTicks(frac * 10);
            }
            case 17:
            {
                var secs = (long)r.BigEndian(4);
                var frac = Fraction(r, meta[0]);
                return DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime.AddTicks(frac * 10);
            }
            case 15: case 253:
            {
                var bytes = r.Bytes(Length(r, type, meta));
                return AsText(bytes, col);
            }
            case 254:
            {
                var (real, _) = StringType(meta);
                if (real is 247 or 248) throw new NotSupportedException($"Key column {col.Name} is an ENUM or SET; change capture needs keys of number, text, date or decimal types.");
                var bytes = r.Bytes(Length(r, type, meta));
                return AsText(bytes, col);
            }
            case 246: return Decimal(r.Bytes(DecimalSize(meta[0], meta[1])), meta[0], meta[1]);
            case 4: return BitConverter.ToSingle(r.Bytes(4));
            case 5: return BitConverter.ToDouble(r.Bytes(8));
            default:
                throw new NotSupportedException($"Key column {col.Name} has a type change capture cannot use as a key ({col.DataType}).");
        }
    }

    private static long Fraction(BinReader r, int fsp) => fsp switch
    {
        1 or 2 => (long)r.BigEndian(1) * 10000,
        3 or 4 => (long)r.BigEndian(2) * 100,
        5 or 6 => (long)r.BigEndian(3),
        _ => 0,
    };

    private static object AsText(byte[] bytes, Column col)
    {
        if (col.Collation is null || col.Collation == "binary" || col.DataType is "binary" or "varbinary") return bytes;
        return col.Collation.StartsWith("latin1", StringComparison.OrdinalIgnoreCase) ? Encoding.Latin1.GetString(bytes) : Encoding.UTF8.GetString(bytes);
    }

    /// <summary>MySQL's packed DECIMAL (9 digits per 4 bytes, sign in the top bit, negatives stored inverted).</summary>
    public static decimal Decimal(byte[] raw, int precision, int scale)
    {
        var b = (byte[])raw.Clone();
        var negative = (b[0] & 0x80) == 0;
        b[0] ^= 0x80;
        if (negative) for (var i = 0; i < b.Length; i++) b[i] = (byte)~b[i];
        var r = new BinReader(b, 0);
        int intg = precision - scale, intg0 = intg / 9, intgx = intg % 9, frac0 = scale / 9, fracx = scale % 9;
        var sb = new StringBuilder();
        if (intgx > 0) sb.Append(r.BigEndian(DigBytes[intgx]));
        for (var i = 0; i < intg0; i++) sb.Append(r.BigEndian(4).ToString("D9", CultureInfo.InvariantCulture));
        var whole = sb.Length == 0 ? "0" : sb.ToString().TrimStart('0');
        sb.Clear();
        for (var i = 0; i < frac0; i++) sb.Append(r.BigEndian(4).ToString("D9", CultureInfo.InvariantCulture));
        if (fracx > 0) sb.Append(r.BigEndian(DigBytes[fracx]).ToString("D" + fracx, CultureInfo.InvariantCulture));
        var text = (whole.Length == 0 ? "0" : whole) + (sb.Length > 0 ? "." + sb : "");
        var d = decimal.Parse(text, CultureInfo.InvariantCulture);
        return negative ? -d : d;
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static uint Crc32(byte[] b, int offset, int count)
    {
        var c = 0xffffffffu;
        for (var i = offset; i < offset + count; i++) c = CrcTable[(c ^ b[i]) & 0xff] ^ (c >> 8);
        return c ^ 0xffffffffu;
    }

    // ------------------------------------------------------------------ reading the rows

    static string Q(string id) => MySqlDialect.Instance.Quote(id);

    public static string SelectList(TableInfo info) =>
        string.Join(", ", info.Columns.Where(c => c.Name != IChangeReader.OperationColumn).Select(c => Q(c.Name)));

    public static string InitialSql(string db, string table, TableInfo info) =>
        $"SELECT 'I' AS {Q(IChangeReader.OperationColumn)}, {SelectList(info)} FROM {Q(db)}.{Q(table)}";

    /// <summary>The current rows for a batch of keys; keys not returned were deleted.</summary>
    public static string FetchSql(string db, string table, TableInfo info, int keyCount)
    {
        var keys = info.Keys;
        var width = keys.Count;
        var tuple = width == 1 ? Q(keys[0].Name) : "(" + string.Join(", ", keys.Select(k => Q(k.Name))) + ")";
        var values = Enumerable.Range(0, keyCount).Select(r => width == 1 ? $"@p{r}" : "(" + string.Join(", ", Enumerable.Range(0, width).Select(j => $"@p{r * width + j}")) + ")");
        return $"SELECT 'U' AS {Q(IChangeReader.OperationColumn)}, {SelectList(info)} FROM {Q(db)}.{Q(table)} WHERE {tuple} IN ({string.Join(", ", values)})";
    }

    /// <summary>
    /// The rows a batch produces: what the table returned (marked U), then a delete (D) for each key it did not return,
    /// with the key values in the key columns and nothing else. Pure, so it is tested without a server.
    /// </summary>
    public static IEnumerable<object?[]> WithDeletes(IReadOnlyList<object?[]> fetched, IReadOnlyList<object?[]> keys, IReadOnlyList<SourceColumn> columns, TableInfo info)
    {
        var keyIdx = info.Keys.Select(k => columns.ToList().FindIndex(c => c.Name.Equals(k.Name, StringComparison.OrdinalIgnoreCase))).ToArray();
        string Norm(object?[] key) => KeyText(key.Select((v, i) => v is string s && info.Keys[i].Collation?.EndsWith("_bin", StringComparison.Ordinal) != true ? s.TrimEnd().ToUpperInvariant() : v).ToArray());
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in fetched)
        {
            found.Add(Norm(keyIdx.Select(i => Comparable(row[i])).ToArray()));
            yield return row;
        }
        foreach (var key in keys)
        {
            if (found.Contains(Norm(key.Select(Comparable).ToArray()))) continue;
            var row = new object?[columns.Count];
            row[0] = "D";
            for (var j = 0; j < keyIdx.Length; j++) row[keyIdx[j]] = Convert(key[j], columns[keyIdx[j]]);
            yield return row;
        }
    }

    /// <summary>Numbers compare by value whatever their .NET width (a driver may return Int32 where the binlog gave Int64).</summary>
    private static object? Comparable(object? v) => v switch
    {
        sbyte or byte or short or ushort or int or uint or long => System.Convert.ToInt64(v, CultureInfo.InvariantCulture),
        ulong u => u <= long.MaxValue ? (object)(long)u : u,
        float or double => System.Convert.ToDecimal(v, CultureInfo.InvariantCulture),
        _ => v,
    };

    /// <summary>A deleted key in the column's own type, so it matches what the target's key holds.</summary>
    private static object? Convert(object? v, SourceColumn c)
    {
        if (v is null) return null;
        try
        {
            return c.Type.Type switch
            {
                Domain.CanonicalType.Int32 => System.Convert.ToInt32(v, CultureInfo.InvariantCulture),
                Domain.CanonicalType.Int64 => System.Convert.ToInt64(v, CultureInfo.InvariantCulture),
                Domain.CanonicalType.Decimal => System.Convert.ToDecimal(v, CultureInfo.InvariantCulture),
                Domain.CanonicalType.Double => System.Convert.ToDouble(v, CultureInfo.InvariantCulture),
                Domain.CanonicalType.String when v is not byte[] => System.Convert.ToString(v, CultureInfo.InvariantCulture),
                _ => v,
            };
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException) { return v; }
    }

    // ------------------------------------------------------------------ run

    public sealed record Endpoint(string Host, int Port, string User, string? Password, string SslMode, TimeSpan Timeout);

    public static async Task<IRowReader> OpenAsync(Endpoint ep, Func<DbConnection> connect, string db, string table, string stream, string? since, int timeout, CancellationToken ct)
    {
        TableInfo info;
        Position upTo;
        List<object?[]> keys;
        Position? from = since is { Length: > 0 } ? Position.Parse(since) : null;
        await using (var wire = await MySqlWire.ConnectAsync(ep.Host, ep.Port, ep.User, ep.Password, ep.SslMode, ep.Timeout, ct))
        {
            info = await InfoAsync(wire, db, table, ct);
            var s = await SettingsAsync(wire, ct);
            Check(db, table, info, s[0], s[1], s[2], s[5]);
            upTo = await CurrentAsync(wire, ct);
            if (from is null)
            {
                // Initial load: every row now; the next run reads the binlog from the position noted before reading.
                var inner = await AdoRowReader.OpenAsync(connect(), InitialSql(db, table, info), timeout, ct);
                return new ChangeReader(inner.Columns, inner.ReadAsync, upTo, true, info.Keys.Select(k => k.Name).ToList(), null, inner);
            }
            if (from.CompareTo(upTo) > 0)
                throw new InvalidOperationException($"The last synced position ({from}) is ahead of the server's binlog ({upTo}); the source may have been restored or replaced. Reset the pipeline's watermark to reload.");
            var files = (await wire.QueryAsync("SHOW BINARY LOGS", ct)).Select(r => r[0]).ToHashSet(StringComparer.Ordinal);
            if (!files.Contains(from.File))
                throw new InvalidOperationException($"The binlog file {from.File} with the last synced position has been purged (binlog_expire_logs_seconds is shorter than the time since the last run). Reset the pipeline's watermark to reload the table, and keep binlogs longer or run more often.");
            var checksum = !string.Equals(s[3], "NONE", StringComparison.OrdinalIgnoreCase);
            await wire.ExecuteAsync($"SET @master_binlog_checksum = {Lit(s[3] ?? "NONE")}", ct);
            keys = await TouchedKeysAsync(wire.DumpAsync(from.File, from.Pos, ServerId(stream), ct), checksum, from, upTo, db, table, info, ct);
        }
        var probe = await AdoRowReader.OpenAsync(connect(), InitialSql(db, table, info) + " LIMIT 0", timeout, ct);
        var columns = probe.Columns;
        await probe.DisposeAsync();
        return new ChangeReader(columns, ct2 => Batches(connect, db, table, info, columns, keys, timeout, ct2), upTo, false, info.Keys.Select(k => k.Name).ToList(), from, null, keys.Count);
    }

    public static async Task<TableInfo> InfoAsync(MySqlWire wire, string db, string table, CancellationToken ct) =>
        new((await wire.QueryAsync(InfoSql(db, table), ct)).Select(r => new Column(r[0]!, int.Parse(r[1]!, CultureInfo.InvariantCulture),
            int.Parse(r[2]!, CultureInfo.InvariantCulture), r[3]!, r[4]!.Contains("unsigned", StringComparison.OrdinalIgnoreCase), r[5])).ToList());

    /// <summary>The server's current binlog position (MySQL 8.2+: SHOW BINARY LOG STATUS; earlier MySQL and MariaDB: SHOW MASTER STATUS).</summary>
    public static async Task<Position> CurrentAsync(MySqlWire wire, CancellationToken ct)
    {
        List<string?[]> rows;
        try { rows = await wire.QueryAsync("SHOW BINARY LOG STATUS", ct); }
        catch (MySqlWireException ex) when (ex.Code == 1064) { rows = await wire.QueryAsync("SHOW MASTER STATUS", ct); }
        if (rows.Count == 0 || rows[0][0] is null) throw new InvalidOperationException("The MySQL server reports no binlog position (is log_bin on, and does the login have REPLICATION CLIENT?).");
        return new(rows[0][0]!, long.Parse(rows[0][1]!, CultureInfo.InvariantCulture));
    }

    private static async IAsyncEnumerable<object?[]> Batches(Func<DbConnection> connect, string db, string table, TableInfo info, IReadOnlyList<SourceColumn> columns,
        List<object?[]> keys, int timeout, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var width = info.Keys.Count;
        foreach (var chunk in keys.Chunk(KeysPerQuery))
        {
            var prm = new List<(string, object)>();
            for (var r = 0; r < chunk.Length; r++)
                for (var j = 0; j < width; j++) prm.Add(($"p{r * width + j}", chunk[r][j] ?? DBNull.Value));
            var fetched = new List<object?[]>();
            await using (var reader = await AdoRowReader.OpenAsync(connect(), FetchSql(db, table, info, chunk.Length), timeout, ct, prm))
                await foreach (var row in reader.ReadAsync(ct)) fetched.Add(row);
            foreach (var row in WithDeletes(fetched, chunk, columns, info)) yield return row;
        }
    }

    private sealed class ChangeReader(IReadOnlyList<SourceColumn> columns, Func<CancellationToken, IAsyncEnumerable<object?[]>> rows, Position position, bool initial,
        IReadOnlyList<string> keys, Position? from, IRowReader? owned, int touched = 0) : IChangeReader, IChangeDescription
    {
        public IReadOnlyList<SourceColumn> Columns => columns;
        public bool FilterPushedDown => true;
        public long SyncVersion => position.Version;
        public string SyncPosition => position.ToString();
        public bool IsInitialLoad => initial;
        public IReadOnlyList<string> KeyColumns => keys;
        public string Describe => initial
            ? $"MySQL change capture: initial full read; the next run reads the binlog from {position.File} position {position.Pos}. Keep binlogs (binlog_expire_logs_seconds) longer than the time between runs."
            : $"MySQL change capture: {touched:N0} changed row key(s) in the binlog from {from!.File}:{from.Pos} to {position.File}:{position.Pos}.";
        public IAsyncEnumerable<object?[]> ReadAsync(CancellationToken ct) => rows(ct);
        public ValueTask DisposeAsync() => owned?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
