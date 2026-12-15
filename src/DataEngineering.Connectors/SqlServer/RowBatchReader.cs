using System.Collections;
using System.Data.Common;
using System.Globalization;

namespace DataEngineering.Connectors.SqlServer;

/// <summary>
/// A batch of rows read by SqlBulkCopy directly, without copying them into a DataTable first. Values that are not
/// already of the column's type are converted the way a typed DataTable column would convert them.
/// </summary>
internal sealed class RowBatchReader(IReadOnlyList<object?[]> rows, IReadOnlyList<string> names, IReadOnlyList<Type> types) : DbDataReader
{
    private int _i = -1;

    public override bool Read() => ++_i < rows.Count;
    public override int FieldCount => names.Count;
    public override string GetName(int ordinal) => names[ordinal];
    public override int GetOrdinal(string name)
    {
        for (var k = 0; k < names.Count; k++) if (string.Equals(names[k], name, StringComparison.OrdinalIgnoreCase)) return k;
        throw new IndexOutOfRangeException(name);
    }
    public override Type GetFieldType(int ordinal) => types[ordinal];
    public override bool IsDBNull(int ordinal) => rows[_i][ordinal] is null;

    public override object GetValue(int ordinal)
    {
        var v = rows[_i][ordinal];
        if (v is null) return DBNull.Value;
        var t = types[ordinal];
        if (v.GetType() == t) return v;
        if (t == typeof(string)) return Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
        if (t == typeof(Guid) && v is string g) return Guid.Parse(g);
        if (t == typeof(DateTime) && v is DateOnly d) return d.ToDateTime(TimeOnly.MinValue);
        if (t == typeof(DateTimeOffset) && v is DateTime dt) return new DateTimeOffset(dt);
        return v is IConvertible ? Convert.ChangeType(v, t, CultureInfo.InvariantCulture) : v;
    }

    public override int GetValues(object[] values)
    {
        var n = Math.Min(values.Length, FieldCount);
        for (var k = 0; k < n; k++) values[k] = GetValue(k);
        return n;
    }

    public override object this[int ordinal] => GetValue(ordinal);
    public override object this[string name] => GetValue(GetOrdinal(name));
    public override int Depth => 0;
    public override bool HasRows => rows.Count > 0;
    public override bool IsClosed => false;
    public override int RecordsAffected => -1;
    public override bool NextResult() => false;
    public override IEnumerator GetEnumerator() => throw new NotSupportedException();
    public override string GetDataTypeName(int ordinal) => types[ordinal].Name;
    public override bool GetBoolean(int ordinal) => (bool)GetValue(ordinal);
    public override byte GetByte(int ordinal) => (byte)GetValue(ordinal);
    public override char GetChar(int ordinal) => (char)GetValue(ordinal);
    public override DateTime GetDateTime(int ordinal) => (DateTime)GetValue(ordinal);
    public override decimal GetDecimal(int ordinal) => (decimal)GetValue(ordinal);
    public override double GetDouble(int ordinal) => (double)GetValue(ordinal);
    public override float GetFloat(int ordinal) => Convert.ToSingle(GetValue(ordinal), CultureInfo.InvariantCulture);
    public override Guid GetGuid(int ordinal) => (Guid)GetValue(ordinal);
    public override short GetInt16(int ordinal) => Convert.ToInt16(GetValue(ordinal), CultureInfo.InvariantCulture);
    public override int GetInt32(int ordinal) => (int)GetValue(ordinal);
    public override long GetInt64(int ordinal) => (long)GetValue(ordinal);
    public override string GetString(int ordinal) => (string)GetValue(ordinal);
    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
    {
        var b = (byte[])GetValue(ordinal);
        if (buffer is null) return b.Length;
        var n = (int)Math.Max(0, Math.Min(length, b.Length - dataOffset));
        Array.Copy(b, dataOffset, buffer, bufferOffset, n);
        return n;
    }
    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
    {
        var s = (string)GetValue(ordinal);
        if (buffer is null) return s.Length;
        var n = (int)Math.Max(0, Math.Min(length, s.Length - dataOffset));
        s.CopyTo((int)dataOffset, buffer, bufferOffset, n);
        return n;
    }
}
