using DataEngineering.Domain;
using DataEngineering.Domain.Ir;

namespace DataEngineering.DataQuality;

/// <summary>Compares the source schema the design was compiled against with what the source returns now.</summary>
public static class SchemaDrift
{
    public sealed record Actual(string Name, string NativeType, CanonicalType? Canonical, bool? Nullable = null, int? Length = null);

    public static List<SchemaChange> Compare(IReadOnlyList<IrSourceColumn> expected, IReadOnlyList<Actual> actual)
    {
        var changes = new List<SchemaChange>();
        if (expected.Count == 0) return changes; // packages from before IR 1.3 carry no expected schema
        var now = actual.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var before = expected.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var e in expected)
        {
            if (!now.TryGetValue(e.Name, out var a))
                changes.Add(new SchemaChange { Kind = SchemaChangeKind.Removed, Column = e.Name, Expected = Describe(e.Type, e.Canonical), Mapped = e.Mapped, Key = e.Key });
            else if (e.Canonical is { } ec && a.Canonical is { } ac && ec != ac && !ReadExactly(e, a))
                changes.Add(new SchemaChange { Kind = SchemaChangeKind.TypeChanged, Column = e.Name, Expected = Describe(e.Type, ec), Actual = Describe(a.NativeType, ac), Mapped = e.Mapped, Key = e.Key });
            else
            {
                if (e.Nullable == false && a.Nullable == true)
                    changes.Add(new SchemaChange { Kind = SchemaChangeKind.NullabilityChanged, Column = e.Name, Expected = "NOT NULL", Actual = "NULL", Mapped = e.Mapped, Key = e.Key });
                if (e.Length is { } el && a.Canonical == CanonicalType.String && a.Length != el && !(a.Length is null && el <= 0))
                    changes.Add(new SchemaChange { Kind = SchemaChangeKind.LengthChanged, Column = e.Name, Expected = el.ToString(), Actual = a.Length is { } al and > 0 ? al.ToString() : "max", Mapped = e.Mapped, Key = e.Key });
            }
        }
        foreach (var a in actual.Where(a => !before.ContainsKey(a.Name)))
            changes.Add(new SchemaChange { Kind = SchemaChangeKind.Added, Column = a.Name, Actual = Describe(a.NativeType, a.Canonical) });
        return changes;
    }

    /// <summary>
    /// The same source column now read as an exact decimal (Oracle NUMBER(p,s), read as a double before 1.64): not a change at the source.
    /// </summary>
    private static bool ReadExactly(IrSourceColumn e, Actual a) =>
        e.Canonical == CanonicalType.Double && a.Canonical == CanonicalType.Decimal && string.Equals(e.Type, a.NativeType, StringComparison.OrdinalIgnoreCase);

    public static SchemaChange ObjectRemoved(string objectPath) => new() { Kind = SchemaChangeKind.ObjectRemoved, Column = objectPath, Mapped = true };

    /// <summary>True when the run must stop. A mapped column that is gone always stops it: the run cannot read it.</summary>
    public static bool Stops(DriftPolicy policy, IReadOnlyList<SchemaChange> changes) =>
        changes.Any(c => c.Kind is SchemaChangeKind.Removed or SchemaChangeKind.ObjectRemoved && c.Mapped) || policy switch
        {
            DriftPolicy.FailOnAnyChange => changes.Count > 0,
            DriftPolicy.FailOnBreaking => changes.Any(c => c.Breaking),
            _ => false,
        };

    public static string Summary(IReadOnlyList<SchemaChange> changes) =>
        string.Join("; ", changes.Take(8).Select(c => c.ToString())) + (changes.Count > 8 ? $"; and {changes.Count - 8} more" : "");

    private static string Describe(string native, CanonicalType? canonical) =>
        canonical is null ? (string.IsNullOrEmpty(native) ? "text" : native) : string.IsNullOrEmpty(native) || native.Equals(canonical.ToString(), StringComparison.OrdinalIgnoreCase) ? canonical.ToString()! : $"{native} ({canonical})";
}
