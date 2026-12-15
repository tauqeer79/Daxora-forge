using DataEngineering.Domain;

namespace DataEngineering.Application.Modeling;

public static class ProfileGuidance
{
    /// <summary>Plain-language findings used to pre-fill the AI goal; all measured, nothing guessed.</summary>
    public static IEnumerable<string> Findings(ObjectProfile p)
    {
        foreach (var c in p.Columns.Where(c => c.NullPct > 0).OrderByDescending(c => c.NullPct).Take(3))
            yield return $"{c.Name} is {100 * c.NullPct:0.#}% empty";
        foreach (var c in p.Columns.Where(c => c.Outliers > 0 && c.Mean is not null).OrderByDescending(c => c.Outliers).Take(2))
            yield return $"{c.Name} has {c.Outliers:N0} outliers (range {c.Min} to {c.Max})";
        foreach (var c in p.Columns.Where(c => c.Type.Type == CanonicalType.String && p.RowsScanned > 0 && c.Distinct >= 0.9 * p.RowsScanned && (c.MaxLength ?? 0) > 60).Take(2))
            yield return $"{c.Name} is free text";
        if (p.DuplicateRows > 0) yield return $"{p.DuplicateRows:N0} duplicate rows";
    }

    public static string SuggestedGoal(ObjectProfile p)
    {
        var table = new string(System.IO.Path.GetFileNameWithoutExtension(p.ObjectPath).Where(ch => char.IsLetterOrDigit(ch) || ch == '_').ToArray());
        var parts = new List<string> { $"Load {p.ObjectPath} into a clean table {table}." };
        var keys = p.Columns.Where(c => c.Unique && c.NullPct == 0).Select(c => c.Name).Take(1).ToList();
        parts.Add(keys.Count > 0 ? $"{keys[0]} was unique and non-null in the profiled rows. Validate it before using it as a key." : "There is no single unique column; choose a combined key if needed.");
        foreach (var c in p.Columns.Where(c => c.NullPct > 0).Take(3)) parts.Add($"Handle empty {c.Name}.");
        foreach (var c in p.Columns.Where(c => c.Outliers > 0 && c.Mean is not null).Take(2)) parts.Add($"Flag {c.Name} for review because outliers were measured between {c.Min} and {c.Max}.");
        foreach (var c in p.Columns.Where(c => c.Type.Type == CanonicalType.String && p.RowsScanned > 0 && c.Distinct >= 0.9 * p.RowsScanned && (c.MaxLength ?? 0) > 60).Take(2)) parts.Add($"Review the free-text column {c.Name} before deciding whether to include it.");
        if (p.DuplicateRows > 0) parts.Add("Flag duplicate rows for review and preserve repeated transactions until their business grain is confirmed.");
        parts.Add("Add sensible quality rules.");
        return string.Join(" ", parts);
    }
}
