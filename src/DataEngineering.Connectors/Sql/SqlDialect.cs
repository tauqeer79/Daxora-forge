using System.Data.Common;
using System.Globalization;
using System.Reflection;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

/// <summary>
/// What differs between relational engines for reading and writing: quoting, types, paging, staging and upsert.
/// Statements are built only from validated identifiers and parameters, never from row values.
/// </summary>
public abstract class SqlDialect
{
    public abstract string Name { get; }
    public abstract string Quote(string identifier);
    public abstract string Ddl(ColumnType t);
    public virtual string Table(string schema, string table) => string.IsNullOrEmpty(schema) ? Quote(table) : $"{Quote(schema)}.{Quote(table)}";
    public virtual string Param(int i) => $"@p{i}";
    public abstract string Limit(string selectSql, long rows);
    /// <summary>Parameters allowed in one statement (multi-row INSERT is sized to stay below it).</summary>
    public virtual int MaxParameters => 30_000;
    public virtual bool TransactionalDdl => true;
    /// <summary>Last-mile value adjustment for the driver (e.g. DateTime kinds for Npgsql).</summary>
    public virtual object Value(object v, ColumnType t) => v;
    public abstract string ExistsSql { get; }               // params: @s schema, @t table → count
    public abstract string ColumnsSql { get; }              // params: @s, @t → name, type, is_nullable ('YES'/'NO')
    public abstract string StageName { get; }
    public abstract string CreateStage(IReadOnlyList<(string Name, ColumnType Type)> columns);
    /// <summary>SQL that makes a text column wider without losing data; null where the engine cannot.</summary>
    /// <summary>Current character length of one column (params s, t, c like ExistsSql); null result = unlimited.</summary>
    public virtual string? ColumnLengthSql => null;
    public virtual string? WidenColumn(string table, string column, ColumnType type, bool nullable) => null;
    public virtual string DropStage => $"DROP TABLE IF EXISTS {StageName}";
    public virtual string Truncate(string table) => $"DELETE FROM {table}";
    /// <summary>Key clause of CREATE TABLE for upsert targets ("" where the engine does not take one inline).</summary>
    public virtual string PrimaryKey(IReadOnlyList<string> keys) => $",\n  PRIMARY KEY ({string.Join(", ", keys.Select(Quote))})";
    /// <summary>The stage has no auto-numbered de_seq column: the writer numbers staged rows itself (last row per key wins).</summary>
    public virtual bool WriterNumbersStage => false;
    /// <summary>The stage is an ordinary table (no session temp tables): it is dropped when the load ends, committed or not.</summary>
    public virtual bool StageIsPermanent => false;
    /// <summary>The stage's row-order column (filled by the writer for bulk files and where the engine has no auto-numbering).</summary>
    public virtual string StageSequenceColumn => "de_seq";
    /// <summary>UPDATE then INSERT from the stage; the last staged row per key wins. Returns (update, insert).</summary>
    public abstract (string Update, string Insert) Upsert(string table, IReadOnlyList<string> columns, IReadOnlyList<string> keys);

    public string Family(string nativeType)
    {
        var t = nativeType.ToLowerInvariant();
        if (t.Contains("char") || t.Contains("text") || t.Contains("clob") || t is "uuid" or "json" or "jsonb" or "xml" or "enum") return "text";
        if (t.Contains("int") || t.Contains("numeric") || t.Contains("decimal") || t.Contains("number") || t.Contains("float") || t.Contains("double") || t.Contains("real") || t == "money") return "number";
        if (t.Contains("bool") || t == "bit") return "boolean";
        if (t.Contains("date") || t.Contains("time")) return "date";
        if (t.Contains("blob") || t.Contains("binary") || t == "bytea" || t == "raw") return "binary";
        return "other";
    }

    public static string Family(CanonicalType t) => t switch
    {
        CanonicalType.String or CanonicalType.Guid => "text",
        CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal or CanonicalType.Double => "number",
        CanonicalType.Boolean => "boolean",
        CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset => "date",
        CanonicalType.Binary => "binary",
        _ => "other",
    };

    protected static void CheckIdentifier(string id, int max)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > max || id.Any(char.IsControl))
            throw new ArgumentException($"'{id}' is not a valid identifier (1 to {max} characters).");
    }

    /// <summary>Loads an ADO.NET provider by type name (the package ships with the app), so no code binds to its API.</summary>
    public static DbProviderFactory LoadFactory(string assemblyQualifiedType)
    {
        var type = Type.GetType(assemblyQualifiedType, throwOnError: false)
                   ?? throw new InvalidOperationException($"The database driver {assemblyQualifiedType.Split(',')[1].Trim()} is not installed with this program.");
        var field = type.GetField("Instance", BindingFlags.Public | BindingFlags.Static)
                    ?? throw new InvalidOperationException($"{type.FullName} is not an ADO.NET provider factory.");
        return (DbProviderFactory)field.GetValue(null)!;
    }

    public static string Num(double v) => v.ToString(CultureInfo.InvariantCulture);
}

public sealed class PostgresDialect : SqlDialect
{
    public override string? ColumnLengthSql => "SELECT character_maximum_length FROM information_schema.columns WHERE table_schema = @s AND table_name = @t AND column_name = @c";
    public override string? WidenColumn(string table, string column, ColumnType type, bool nullable) => $"ALTER TABLE {table} ALTER COLUMN {Quote(column)} TYPE {Ddl(type)}";
    public static readonly PostgresDialect Instance = new();
    public override string Name => "PostgreSQL";
    public override string Quote(string id) { CheckIdentifier(id, 63); return "\"" + id.Replace("\"", "\"\"") + "\""; }
    public override string Ddl(ColumnType t) => t.Type switch
    {
        CanonicalType.String => t.Length is > 0 and <= 10485760 ? $"varchar({t.Length})" : "text",
        CanonicalType.Int32 => "integer",
        CanonicalType.Int64 => "bigint",
        CanonicalType.Decimal => $"numeric({Math.Clamp(t.Precision ?? 18, 1, 1000)},{Math.Clamp(t.Scale ?? 2, 0, Math.Clamp(t.Precision ?? 18, 1, 1000))})",
        CanonicalType.Double => "double precision",
        CanonicalType.Boolean => "boolean",
        CanonicalType.Date => "date",
        CanonicalType.DateTime => "timestamp",
        CanonicalType.DateTimeOffset => "timestamptz",
        CanonicalType.Guid => "uuid",
        CanonicalType.Binary => "bytea",
        _ => "text",
    };
    public override string Limit(string sql, long rows) => $"{sql} LIMIT {rows}";
    // Npgsql refuses UTC DateTimes for "timestamp" and non-UTC ones for "timestamptz".
    public override object Value(object v, ColumnType t) => (v, t.Type) switch
    {
        (DateTime d, CanonicalType.DateTime or CanonicalType.Date) => DateTime.SpecifyKind(d, DateTimeKind.Unspecified),
        (DateTime d, CanonicalType.DateTimeOffset) => DateTime.SpecifyKind(d, DateTimeKind.Utc),
        (DateTimeOffset o, _) => o.ToUniversalTime(),
        _ => v,
    };
    public override string ExistsSql => "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = @s AND table_name = @t";
    public override string ColumnsSql => "SELECT column_name, data_type, is_nullable FROM information_schema.columns WHERE table_schema = @s AND table_name = @t";
    public override string StageName => "de_stage";
    public override string CreateStage(IReadOnlyList<(string Name, ColumnType Type)> cols) =>
        $"CREATE TEMP TABLE de_stage ({string.Join(", ", cols.Select(c => $"{Quote(c.Name)} {Ddl(c.Type)}"))}, de_seq bigserial) ON COMMIT DROP";
    public override string Truncate(string table) => $"TRUNCATE TABLE {table}"; // transactional in PostgreSQL

    public override (string Update, string Insert) Upsert(string table, IReadOnlyList<string> cols, IReadOnlyList<string> keys)
    {
        var k = string.Join(", ", keys.Select(Quote));
        var latest = $"(SELECT DISTINCT ON ({k}) * FROM de_stage ORDER BY {k}, de_seq DESC) s";
        var on = string.Join(" AND ", keys.Select(x => $"t.{Quote(x)} = s.{Quote(x)}"));
        var set = cols.Where(c => !keys.Contains(c, StringComparer.OrdinalIgnoreCase)).Select(c => $"{Quote(c)} = s.{Quote(c)}").ToList();
        var all = string.Join(", ", cols.Select(Quote));
        var update = set.Count == 0 ? "SELECT 0" : $"UPDATE {table} AS t SET {string.Join(", ", set)} FROM {latest} WHERE {on}";
        var insert = $"INSERT INTO {table} ({all}) SELECT {string.Join(", ", cols.Select(c => "s." + Quote(c)))} FROM {latest} WHERE NOT EXISTS (SELECT 1 FROM {table} AS t WHERE {on})";
        return (update, insert);
    }
}

public sealed class MySqlDialect : SqlDialect
{
    public override string? ColumnLengthSql => "SELECT character_maximum_length FROM information_schema.columns WHERE table_schema = @s AND table_name = @t AND column_name = @c";
    public override string? WidenColumn(string table, string column, ColumnType type, bool nullable) => $"ALTER TABLE {table} MODIFY {Quote(column)} {Ddl(type)}{(nullable ? " NULL" : " NOT NULL")}";
    public static readonly MySqlDialect Instance = new();
    public override string Name => "MySQL";
    public override string Quote(string id) { CheckIdentifier(id, 64); return "`" + id.Replace("`", "``") + "`"; }
    public override string Ddl(ColumnType t) => t.Type switch
    {
        CanonicalType.String => t.Length is > 0 and <= 16000 ? $"varchar({t.Length})" : "longtext",
        CanonicalType.Int32 => "int",
        CanonicalType.Int64 => "bigint",
        CanonicalType.Decimal => $"decimal({Math.Clamp(t.Precision ?? 18, 1, 65)},{Math.Clamp(t.Scale ?? 2, 0, Math.Min(30, Math.Clamp(t.Precision ?? 18, 1, 65)))})",
        CanonicalType.Double => "double",
        CanonicalType.Boolean => "tinyint(1)",
        CanonicalType.Date => "date",
        CanonicalType.DateTime or CanonicalType.DateTimeOffset => "datetime(6)",
        CanonicalType.Guid => "char(36)",
        CanonicalType.Binary => "longblob",
        _ => "longtext",
    };
    public override string Limit(string sql, long rows) => $"{sql} LIMIT {rows}";
    public override bool TransactionalDdl => false; // CREATE/DROP TABLE commit implicitly in MySQL
    public override string ExistsSql => "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = @s AND table_name = @t";
    public override string ColumnsSql => "SELECT column_name, data_type, is_nullable FROM information_schema.columns WHERE table_schema = @s AND table_name = @t";
    public override string StageName => "de_stage";
    // Temporary tables do not commit the transaction and disappear with the session.
    public override string CreateStage(IReadOnlyList<(string Name, ColumnType Type)> cols) =>
        $"CREATE TEMPORARY TABLE de_stage ({string.Join(", ", cols.Select(c => $"{Quote(c.Name)} {Ddl(c.Type)}"))}, de_seq bigint AUTO_INCREMENT PRIMARY KEY)";
    public override string DropStage => "DROP TEMPORARY TABLE IF EXISTS de_stage";

    public override (string Update, string Insert) Upsert(string table, IReadOnlyList<string> cols, IReadOnlyList<string> keys)
    {
        var k = string.Join(", ", keys.Select(Quote));
        var latest = $"(SELECT * FROM (SELECT x.*, ROW_NUMBER() OVER (PARTITION BY {k} ORDER BY de_seq DESC) AS de_rn FROM de_stage x) y WHERE de_rn = 1) s";
        var on = string.Join(" AND ", keys.Select(x => $"t.{Quote(x)} = s.{Quote(x)}"));
        var set = cols.Where(c => !keys.Contains(c, StringComparer.OrdinalIgnoreCase)).Select(c => $"t.{Quote(c)} = s.{Quote(c)}").ToList();
        var all = string.Join(", ", cols.Select(Quote));
        var update = set.Count == 0 ? "SELECT 0" : $"UPDATE {table} AS t JOIN {latest} ON {on} SET {string.Join(", ", set)}";
        var insert = $"INSERT INTO {table} ({all}) SELECT {string.Join(", ", cols.Select(c => "s." + Quote(c)))} FROM {latest} WHERE NOT EXISTS (SELECT 1 FROM {table} AS t WHERE {on})";
        return (update, insert);
    }
}

/// <summary>Oracle as a destination: rows go in with array binding; upsert is a MERGE executed with array binding (last row wins by order).</summary>
public sealed class OracleDialect : SqlDialect
{
    public override string? ColumnLengthSql => "SELECT char_length FROM all_tab_columns WHERE owner = :s AND table_name = :t AND column_name = :c";
    public override string? WidenColumn(string table, string column, ColumnType type, bool nullable) => type.Length is null ? null : $"ALTER TABLE {table} MODIFY ({Quote(column)} {Ddl(type)})";
    public static readonly OracleDialect Instance = new();
    public override string Name => "Oracle";
    public override string Quote(string id) { CheckIdentifier(id, 128); if (id.Contains('"')) throw new ArgumentException($"'{id}' is not a valid Oracle identifier."); return "\"" + id + "\""; }
    public override string Param(int i) => $":p{i}";
    public override string Ddl(ColumnType t) => t.Type switch
    {
        CanonicalType.String => t.Length is > 0 and <= 4000 ? $"VARCHAR2({t.Length} CHAR)" : "CLOB",
        CanonicalType.Int32 => "NUMBER(10)",
        CanonicalType.Int64 => "NUMBER(19)",
        CanonicalType.Decimal => $"NUMBER({Math.Clamp(t.Precision ?? 18, 1, 38)},{Math.Clamp(t.Scale ?? 2, 0, Math.Clamp(t.Precision ?? 18, 1, 38))})",
        CanonicalType.Double => "BINARY_DOUBLE",
        CanonicalType.Boolean => "NUMBER(1)",
        CanonicalType.Date => "DATE",
        CanonicalType.DateTime => "TIMESTAMP",
        CanonicalType.DateTimeOffset => "TIMESTAMP WITH TIME ZONE",
        CanonicalType.Guid => "VARCHAR2(36)",
        CanonicalType.Binary => "BLOB",
        _ => "CLOB",
    };
    public override string Limit(string sql, long rows) => $"{sql} FETCH FIRST {rows} ROWS ONLY";
    public override bool TransactionalDdl => false; // DDL commits implicitly in Oracle
    public override string ExistsSql => "SELECT COUNT(*) FROM all_tables WHERE owner = :s AND table_name = :t";
    public override string ColumnsSql => "SELECT column_name, data_type, CASE nullable WHEN 'Y' THEN 'YES' ELSE 'NO' END FROM all_tab_columns WHERE owner = :s AND table_name = :t";
    public override string StageName => throw new NotSupportedException("Oracle upserts use MERGE with array binding, not a stage table.");
    public override string CreateStage(IReadOnlyList<(string Name, ColumnType Type)> columns) => throw new NotSupportedException();
    public override (string Update, string Insert) Upsert(string table, IReadOnlyList<string> columns, IReadOnlyList<string> keys) => throw new NotSupportedException();

    public string Merge(string table, IReadOnlyList<string> cols, IReadOnlyList<string> keys)
    {
        var src = string.Join(", ", cols.Select((c, i) => $"{Param(i)} AS {Quote(c)}"));
        var on = string.Join(" AND ", keys.Select(k => $"t.{Quote(k)} = s.{Quote(k)}"));
        var set = cols.Where(c => !keys.Contains(c, StringComparer.OrdinalIgnoreCase)).Select(c => $"t.{Quote(c)} = s.{Quote(c)}").ToList();
        return $"MERGE INTO {table} t USING (SELECT {src} FROM dual) s ON ({on})"
               + (set.Count > 0 ? $" WHEN MATCHED THEN UPDATE SET {string.Join(", ", set)}" : "")
               + $" WHEN NOT MATCHED THEN INSERT ({string.Join(", ", cols.Select(Quote))}) VALUES ({string.Join(", ", cols.Select(c => "s." + Quote(c)))})";
    }
}

/// <summary>
/// Snowflake through its ODBC driver: positional parameters, quoted (case-preserving) identifiers. Every DDL statement
/// commits on its own in Snowflake, so tables and the upsert stage are created before the load transaction starts.
/// </summary>
public sealed class SnowflakeDialect : SqlDialect
{
    public override string? ColumnLengthSql => "SELECT character_maximum_length FROM information_schema.columns WHERE table_schema = COALESCE(NULLIF(?, ''), CURRENT_SCHEMA()) AND table_name = ? AND column_name = ?";
    public override string? WidenColumn(string table, string column, ColumnType type, bool nullable) => $"ALTER TABLE {table} ALTER COLUMN {Quote(column)} SET DATA TYPE {Ddl(type)}";
    public static readonly SnowflakeDialect Instance = new();
    public override string Name => "Snowflake";
    public override string Quote(string id) { CheckIdentifier(id, 255); return "\"" + id.Replace("\"", "\"\"") + "\""; }
    public override string Param(int i) => "?";
    public override int MaxParameters => 16_000;
    public override bool TransactionalDdl => false;
    public override string Ddl(ColumnType t) => t.Type switch
    {
        CanonicalType.String => t.Length is > 0 and <= 16_777_216 ? $"VARCHAR({t.Length})" : "VARCHAR",
        CanonicalType.Int32 => "NUMBER(10,0)",
        CanonicalType.Int64 => "NUMBER(19,0)",
        CanonicalType.Decimal => $"NUMBER({Math.Clamp(t.Precision ?? 18, 1, 38)},{Math.Clamp(t.Scale ?? 2, 0, Math.Clamp(t.Precision ?? 18, 1, 38))})",
        CanonicalType.Double => "FLOAT",
        CanonicalType.Boolean => "BOOLEAN",
        CanonicalType.Date => "DATE",
        CanonicalType.DateTime => "TIMESTAMP_NTZ",
        CanonicalType.DateTimeOffset => "TIMESTAMP_TZ",
        CanonicalType.Guid => "VARCHAR(36)",
        CanonicalType.Binary => "BINARY",
        _ => "VARCHAR",
    };
    public override string Limit(string sql, long rows) => $"{sql} LIMIT {rows}";
    // The ODBC driver binds DateTimeOffset unreliably; Snowflake reads the ISO text into TIMESTAMP_TZ exactly.
    public override object Value(object v, ColumnType t) => v is DateTimeOffset o ? o.ToString("yyyy-MM-dd HH:mm:ss.fffffff zzz", CultureInfo.InvariantCulture) : v;
    public override string ExistsSql => "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = COALESCE(NULLIF(?, ''), CURRENT_SCHEMA()) AND table_name = ?";
    public override string ColumnsSql => "SELECT column_name, data_type, is_nullable FROM information_schema.columns WHERE table_schema = COALESCE(NULLIF(?, ''), CURRENT_SCHEMA()) AND table_name = ?";
    public override string StageName => "DE_STAGE";
    public override string StageSequenceColumn => "DE_SEQ";
    public override string CreateStage(IReadOnlyList<(string Name, ColumnType Type)> cols) =>
        $"CREATE OR REPLACE TEMPORARY TABLE DE_STAGE ({string.Join(", ", cols.Select(c => $"{Quote(c.Name)} {Ddl(c.Type)}"))}, DE_SEQ NUMBER AUTOINCREMENT ORDER)";
    public override (string Update, string Insert) Upsert(string table, IReadOnlyList<string> cols, IReadOnlyList<string> keys)
    {
        var k = string.Join(", ", keys.Select(Quote));
        var latest = $"(SELECT * FROM DE_STAGE QUALIFY ROW_NUMBER() OVER (PARTITION BY {k} ORDER BY DE_SEQ DESC) = 1) s";
        var on = string.Join(" AND ", keys.Select(x => $"t.{Quote(x)} = s.{Quote(x)}"));
        var set = cols.Where(c => !keys.Contains(c, StringComparer.OrdinalIgnoreCase)).Select(c => $"{Quote(c)} = s.{Quote(c)}").ToList();
        var update = set.Count == 0 ? "SELECT 0" : $"UPDATE {table} t SET {string.Join(", ", set)} FROM {latest} WHERE {on}";
        var insert = $"INSERT INTO {table} ({string.Join(", ", cols.Select(Quote))}) SELECT {string.Join(", ", cols.Select(c => "s." + Quote(c)))} FROM {latest} WHERE NOT EXISTS (SELECT 1 FROM {table} t WHERE {on})";
        return (update, insert);
    }
}

/// <summary>
/// Microsoft Fabric Warehouse (T-SQL over TDS). Fabric takes a subset of SQL Server types (UTF-8 varchar, datetime2 up to 6
/// digits, no datetimeoffset), keys are informational only, and identity columns are not available, so the upsert stage is
/// a uniquely named table numbered by the writer and dropped at the end of the load.
/// </summary>
public sealed class FabricDialect : SqlDialect
{
    private readonly string _stage = "de_stage_" + Guid.NewGuid().ToString("N")[..12];
    public override string Name => "Microsoft Fabric";
    public override string Quote(string id) { CheckIdentifier(id, 128); return "[" + id.Replace("]", "]]") + "]"; }
    public override int MaxParameters => 2_000;  // TDS allows 2,100 parameters per statement
    public override bool TransactionalDdl => false;
    public override string Ddl(ColumnType t) => t.Type switch
    {
        // varchar is UTF-8 in Fabric: its length counts bytes, and Arabic letters take two, so room is made for four per character.
        CanonicalType.String => t.Length is > 0 and <= 2000 ? $"varchar({t.Length * 4})" : "varchar(8000)",
        CanonicalType.Int32 => "int",
        CanonicalType.Int64 => "bigint",
        CanonicalType.Decimal => $"decimal({Math.Clamp(t.Precision ?? 18, 1, 38)},{Math.Clamp(t.Scale ?? 2, 0, Math.Clamp(t.Precision ?? 18, 1, 38))})",
        CanonicalType.Double => "float",
        CanonicalType.Boolean => "bit",
        CanonicalType.Date => "date",
        CanonicalType.DateTime or CanonicalType.DateTimeOffset => "datetime2(6)",
        CanonicalType.Guid => "uniqueidentifier",
        CanonicalType.Binary => "varbinary(8000)",
        _ => "varchar(8000)",
    };
    public override object Value(object v, ColumnType t) => v is DateTimeOffset o ? o.UtcDateTime : v;
    public override string Limit(string sql, long rows) => sql.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase) ? $"SELECT TOP ({rows}) " + sql[7..] : sql;
    public override string PrimaryKey(IReadOnlyList<string> keys) => "";
    public override bool WriterNumbersStage => true;
    public override bool StageIsPermanent => true;
    public override string ExistsSql => "SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = COALESCE(NULLIF(@s, ''), SCHEMA_NAME()) AND TABLE_NAME = @t";
    public override string ColumnsSql => "SELECT COLUMN_NAME, DATA_TYPE, IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = COALESCE(NULLIF(@s, ''), SCHEMA_NAME()) AND TABLE_NAME = @t";
    public override string StageName => "[dbo].[" + _stage + "]";
    public override string CreateStage(IReadOnlyList<(string Name, ColumnType Type)> cols) =>
        $"CREATE TABLE {StageName} ({string.Join(", ", cols.Select(c => $"{Quote(c.Name)} {Ddl(c.Type)}"))}, [de_seq] bigint)";
    public override string DropStage => $"DROP TABLE IF EXISTS {StageName}";
    public override (string Update, string Insert) Upsert(string table, IReadOnlyList<string> cols, IReadOnlyList<string> keys)
    {
        var k = string.Join(", ", keys.Select(Quote));
        var latest = $"(SELECT * FROM (SELECT x.*, ROW_NUMBER() OVER (PARTITION BY {k} ORDER BY [de_seq] DESC) AS [de_rn] FROM {StageName} x) y WHERE [de_rn] = 1) s";
        var on = string.Join(" AND ", keys.Select(x => $"t.{Quote(x)} = s.{Quote(x)}"));
        var set = cols.Where(c => !keys.Contains(c, StringComparer.OrdinalIgnoreCase)).Select(c => $"{Quote(c)} = s.{Quote(c)}").ToList();
        var update = set.Count == 0 ? "SELECT 0" : $"UPDATE t SET {string.Join(", ", set)} FROM {table} AS t INNER JOIN {latest} ON {on}";
        var insert = $"INSERT INTO {table} ({string.Join(", ", cols.Select(Quote))}) SELECT {string.Join(", ", cols.Select(c => "s." + Quote(c)))} FROM {latest} WHERE NOT EXISTS (SELECT 1 FROM {table} AS t WHERE {on})";
        return (update, insert);
    }
}

public sealed class OdbcDialect(string open = "\"", string close = "\"") : SqlDialect
{
    public override string Name => "ODBC";
    public override string Quote(string id) { CheckIdentifier(id, 128); return open + id.Replace(close, close + close) + close; }
    public override string Param(int i) => "?";
    public override string Ddl(ColumnType t) => throw new NotSupportedException("ODBC connections are sources only.");
    public override string Limit(string sql, long rows) => sql; // engine-specific; the reader stops after MaxRows
    public override string ExistsSql => throw new NotSupportedException();
    public override string ColumnsSql => throw new NotSupportedException();
    public override string StageName => throw new NotSupportedException();
    public override string CreateStage(IReadOnlyList<(string Name, ColumnType Type)> columns) => throw new NotSupportedException();
    public override (string Update, string Insert) Upsert(string table, IReadOnlyList<string> columns, IReadOnlyList<string> keys) => throw new NotSupportedException();
}
