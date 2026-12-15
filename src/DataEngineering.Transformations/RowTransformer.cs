using DataEngineering.Domain;
using DataEngineering.Domain.Ir;

namespace DataEngineering.Transformations;

public sealed record RowRejection(long RowNumber, string Column, string Reason);

public sealed class RunFailedException(string message) : Exception(message);

/// <summary>
/// Applies the compiled column list to source rows: select, rename (by position), convert, null checks.
/// Built once per run; per-row work is array indexing plus conversion.
/// </summary>
public sealed class RowTransformer
{
    private readonly IrColumn[] _columns;
    private readonly int[] _sourceIndex;

    public RowTransformer(IReadOnlyList<IrColumn> columns, IReadOnlyList<string> sourceColumns)
    {
        _columns = columns.OrderBy(c => c.Ordinal).ToArray();
        _sourceIndex = new int[_columns.Length];
        var lookup = sourceColumns.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i, StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        for (var i = 0; i < _columns.Length; i++)
        {
            if (lookup.TryGetValue(_columns[i].SourceName, out var idx)) _sourceIndex[i] = idx;
            else missing.Add(_columns[i].SourceName);
        }
        if (missing.Count > 0)
            throw new RunFailedException($"Source no longer has column(s): {string.Join(", ", missing)}. Re-open the pipeline to refresh its columns.");
    }

    public IReadOnlyList<IrColumn> Columns => _columns;

    /// <summary>When the destination can widen text columns, a value longer than its column is kept (the writer widens the column and warns).</summary>
    public bool WidenText { get; set; }

    /// <summary>Returns the target row, or null with a rejection when the row must be skipped.</summary>
    public object?[]? Transform(object?[] source, long rowNumber, out RowRejection? rejection)
    {
        rejection = null;
        var output = new object?[_columns.Length];
        for (var i = 0; i < _columns.Length; i++)
        {
            var col = _columns[i];
            var raw = _sourceIndex[i] < source.Length ? source[_sourceIndex[i]] : null;
            if (!ValueConverter.TryConvert(raw, col.TargetType, col.Format, col.Trim, out var value, out var error)
                && !(WidenText && col.TargetType is { Type: CanonicalType.String, Length: > 0 }
                     && ValueConverter.TryConvert(raw, col.TargetType with { Length = null }, col.Format, col.Trim, out value, out _)))
            {
                switch (col.OnError)
                {
                    case OnConversionError.SetNull when col.Nullable:
                        value = null;
                        break;
                    case OnConversionError.FailRun:
                        throw new RunFailedException($"Row {rowNumber}, column {col.TargetName}: {error}.");
                    default:
                        rejection = new(rowNumber, col.TargetName, error!);
                        return null;
                }
            }
            if (value is null && !col.Nullable)
            {
                if (col.OnError == OnConversionError.FailRun)
                    throw new RunFailedException($"Row {rowNumber}, column {col.TargetName}: value is required.");
                rejection = new(rowNumber, col.TargetName, "value is required (column is not nullable)");
                return null;
            }
            output[i] = value;
        }
        return output;
    }
}
