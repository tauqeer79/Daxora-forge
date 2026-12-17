using System.Data.Common;
using System.Runtime.CompilerServices;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Data;

/// <summary>Streams rows from any ADO.NET provider. Owns the connection, command and reader.</summary>
public sealed class AdoRowReader : IRowReader
{
    private readonly DbConnection _connection;
    private readonly DbCommand _command;
    private readonly DbDataReader _reader;

    private readonly bool[] _exact;

    private AdoRowReader(DbConnection connection, DbCommand command, DbDataReader reader, IReadOnlyList<SourceColumn> columns, bool filtered, bool[] exact)
    {
        FilterPushedDown = filtered;
        _exact = exact;
        _connection = connection;
        _command = command;
        _reader = reader;
        Columns = columns;
    }

    public IReadOnlyList<SourceColumn> Columns { get; }
    public bool FilterPushedDown { get; }
    public bool WherePushedDown { get; set; }

    public static async Task<AdoRowReader> OpenAsync(DbConnection connection, string sql, int timeoutSeconds, CancellationToken ct,
        (string Name, object Value)? parameter = null) =>
        await OpenAsync(connection, sql, timeoutSeconds, ct, parameter is { } one ? [one] : [], parameter is not null);

    public static async Task<AdoRowReader> OpenAsync(DbConnection connection, string sql, int timeoutSeconds, CancellationToken ct,
        IReadOnlyList<(string Name, object Value)> parameters, bool filtered = false)
    {
        try
        {
            await connection.OpenAsync(ct);
            var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = timeoutSeconds;
            foreach (var prm in parameters)
            {
                var p = cmd.CreateParameter();
                p.ParameterName = prm.Name;
                // SqlClient otherwise infers legacy datetime and rounds the boundary to milliseconds.
                if (p is Microsoft.Data.SqlClient.SqlParameter typed && prm.Value is DateTime)
                {
                    typed.SqlDbType = System.Data.SqlDbType.DateTime2;
                    typed.Scale = 7;
                }
                p.Value = prm.Value;
                cmd.Parameters.Add(p);
            }
            var reader = await cmd.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess, ct);
            var schema = await reader.GetColumnSchemaAsync(ct);
            var columns = schema.Select(c => new SourceColumn(
                c.ColumnName,
                PhysicalType(connection, c),
                c.AllowDBNull ?? true,
                c.DataTypeName ?? c.DataType?.Name ?? "",
                IsTyped: true)).ToList();
            var exact = new bool[columns.Count];
            if (reader is global::Oracle.ManagedDataAccess.Client.OracleDataReader ora) OracleExactNumbers(ora, columns, exact);
            return new AdoRowReader(connection, cmd, reader, columns, filtered, exact);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var n = _reader.FieldCount;
        while (await _reader.ReadAsync(ct))
        {
            var row = new object?[n];
            for (var i = 0; i < n; i++)
                row[i] = await _reader.IsDBNullAsync(i, ct) ? null : _exact[i] ? _reader.GetDecimal(i) : _reader.GetValue(i);
            yield return row;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { _command.Cancel(); } catch { /* best effort: stops the server streaming the rest */ }
        await _reader.DisposeAsync();
        await _command.DisposeAsync();
        await _connection.DisposeAsync();
    }

    /// <summary>
    /// ODP.NET hands NUMBER(p,s) with up to 15 digits to .NET as a double, so 110.30 could arrive as 110.29999…;
    /// such columns (not BINARY_DOUBLE or FLOAT) are typed and read as exact decimals instead.
    /// </summary>
    private static void OracleExactNumbers(global::Oracle.ManagedDataAccess.Client.OracleDataReader reader, List<SourceColumn> columns, bool[] exact)
    {
        var table = reader.GetSchemaTable();
        if (table is null) return;
        for (var i = 0; i < columns.Count && i < table.Rows.Count; i++)
        {
            var row = table.Rows[i];
            if (row["DataType"] is not Type t || t != typeof(double) || row["ProviderType"] is not int provider
                || provider != (int)global::Oracle.ManagedDataAccess.Client.OracleDbType.Double) continue;
            var p = row["NumericPrecision"] is short or int ? Convert.ToInt32(row["NumericPrecision"]) : 0;
            var sc = row["NumericScale"] is short or int ? Convert.ToInt32(row["NumericScale"]) : -1;
            if (p is <= 0 or > 38 || sc < 0 || sc > p) continue;
            columns[i] = columns[i] with { Type = new(CanonicalType.Decimal, null, p, sc) };
            exact[i] = true;
        }
    }

    private static ColumnType PhysicalType(DbConnection connection, DbColumn column)
    {
        // Npgsql exposes both timestamp forms as DateTime. Preserve the instant when the
        // native column carries a zone, including in query projections.
        if (connection is Npgsql.NpgsqlConnection && column.DataType == typeof(DateTime) &&
            (string.Equals(column.DataTypeName, "timestamp with time zone", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(column.DataTypeName, "timestamptz", StringComparison.OrdinalIgnoreCase)))
            return new(CanonicalType.DateTimeOffset);
        // These providers expose SQL DATE and TIMESTAMP using the same CLR DateTime type.
        // Oracle DATE stores time of day and continues through its native timestamp mapping.
        if (column.DataType == typeof(DateTime) && string.Equals(column.DataTypeName, "date", StringComparison.OrdinalIgnoreCase)
            && connection is Npgsql.NpgsqlConnection or Microsoft.Data.SqlClient.SqlConnection or global::MySqlConnector.MySqlConnection)
            return new(CanonicalType.Date);
        return MapClrType(column.DataType, column.ColumnSize, column.NumericPrecision, column.NumericScale);
    }
    public static ColumnType MapClrType(Type? t, int? size, int? precision, int? scale)
    {
        t = Nullable.GetUnderlyingType(t ?? typeof(string)) ?? t ?? typeof(string);
        if (t == typeof(string) || t == typeof(char[]) || t == typeof(char))
            return ColumnType.Text(size is > 0 and <= 4000 ? size : null);
        if (t == typeof(byte) || t == typeof(short) || t == typeof(int) || t == typeof(sbyte) || t == typeof(ushort)) return new(CanonicalType.Int32);
        if (t == typeof(long) || t == typeof(uint)) return new(CanonicalType.Int64);
        if (t == typeof(ulong)) return new(CanonicalType.Decimal, null, 20, 0);
        if (t == typeof(decimal))
        {
            var p = precision is > 0 and <= 38 ? precision : 38;
            var s = scale is >= 0 && scale <= p ? scale : 10;
            return new(CanonicalType.Decimal, null, p, s);
        }
        if (t == typeof(double) || t == typeof(float)) return new(CanonicalType.Double);
        if (t == typeof(bool)) return new(CanonicalType.Boolean);
        if (t == typeof(DateTime)) return new(CanonicalType.DateTime);
        if (t == typeof(DateOnly)) return new(CanonicalType.Date);
        if (t == typeof(DateTimeOffset)) return new(CanonicalType.DateTimeOffset);
        if (t == typeof(Guid)) return new(CanonicalType.Guid);
        if (t == typeof(byte[])) return new(CanonicalType.Binary);
        if (t == typeof(TimeSpan)) return ColumnType.Text(32);
        return ColumnType.Text();
    }
}
