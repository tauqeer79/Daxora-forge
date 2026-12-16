using System.Globalization;
using DataEngineering.Domain;

namespace DataEngineering.Modeling;

/// <summary>Catalog-directed composite verification and two-column profile proposals for review.</summary>
public static class CompositeRelationships
{
    // Prune by the target's declared tuple and observed scalar inclusion, without enumerating column permutations.
    public static IEnumerable<(string Source, string Target, List<ForeignKeyMember> Members)> CatalogCandidates(IReadOnlyList<ProfiledObject> objects)
    {
        foreach (var target in objects)
        {
            if (target.Profile.DeclaredSchema is not { } catalog) continue;
            var keys = catalog.Indexes
                .Where(index => (index.Primary || index.UniqueConstraint) && !index.Disabled && index.Filter is null)
                .OrderByDescending(index => index.Primary).ThenBy(index => index.Name, StringComparer.Ordinal)
                .Select(index => index.Columns.Where(column => !column.Included && column.Ordinal > 0)
                    .OrderBy(column => column.Ordinal).Select(column => column.Name).ToList())
                .Where(columns => columns.Count > 0)
                .DistinctBy(columns => System.Text.Json.JsonSerializer.Serialize(columns));
            foreach (var key in keys)
            foreach (var source in objects.Where(o => o != target && o.Profile.ConnectionId == target.Profile.ConnectionId))
            {
                if (key.Count == 1)
                {
                    // Small scalar domains use the existing exact value-set finder. A capped
                    // declared parent instead requires a whole-table comparison in the database.
                    var parent = target.Profile.Columns.SingleOrDefault(c => c.Name == key[0]);
                    if (parent is null || parent.Is(ColumnFlags.Sensitive) || (target.Profile.IsComplete && !parent.DistinctCapped)) continue;
                    foreach (var child in source.Profile.Columns.Where(c => c.NonNull >= 3 && c.Distinct >= 3 &&
                        !c.Is(ColumnFlags.Sensitive) && !c.Is(ColumnFlags.Measure) && NativeComparable(c.Type.Type,parent.Type.Type) &&
                        (c.DistinctCapped || c.NonNull > c.Distinct) &&
                        source.Profile.DeclaredSchema?.ForeignKeys.Any(f => !f.Disabled && !f.Untrusted && f.Columns.Any(m => m.Source == c.Name)) != true))
                        yield return (source.Name,target.Name,[new(child.Name,parent.Name)]);
                    continue;
                }
                var members=new List<ForeignKeyMember>();
                foreach(var part in key)
                {
                    var targetColumn=target.Profile.Columns.SingleOrDefault(c=>c.Name==part);
                    if(targetColumn is null || targetColumn.Is(ColumnFlags.Sensitive)) break;
                    var parentValues=target.ValueSet(part);
                    // Temporal key members have no stored scalar hash set. Prune by physical type and require native tuple verification.
                    var temporal = targetColumn.Type.Type is CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset;
                    if (!temporal && target.Profile.IsComplete && !targetColumn.DistinctCapped && parentValues is not { Length: >= 2 }) break;
                    var viable=source.Profile.Columns.Where(c => !c.Is(ColumnFlags.Sensitive) && !c.Is(ColumnFlags.Measure) &&
                        NativeComparable(c.Type.Type,targetColumn.Type.Type) && (c.HasValueSet || c.DistinctCapped || temporal && c.NonNull >= 3 && c.Distinct >= 2) &&
                        (!target.Profile.IsComplete || !source.Profile.IsComplete || temporal && !DisjointCalendarDates(c, targetColumn) || targetColumn.DistinctCapped || c.DistinctCapped ||
                        source.ValueSet(c.Name) is { Length: >= 2 } childValues && parentValues is not null &&
                        RelationshipFinder.CountIntersection(childValues,parentValues) >= childValues.Length*RelationshipEvidence.AcceptCoverage)).ToList();
                    if(viable.Count!=1 || members.Any(m=>m.Source==viable[0].Name)) break;
                    members.Add(new(viable[0].Name,part));
                }
                if (members.Count != key.Count) continue;
                var alreadyDeclared = source.Profile.DeclaredSchema?.ForeignKeys.Any(f => !f.Disabled && !f.Untrusted &&
                    f.TargetPath == target.Name && f.Columns.Count == members.Count && f.Columns.All(members.Contains)) == true;
                if (!alreadyDeclared) yield return (source.Name,target.Name,members);
            }
        }
    }

    // Raw values are unnecessary when complete DATE domains have no intersecting day.
    // Persisted older profiles and non-calendar timestamp formats keep all eligible candidates.
    private static bool DisjointCalendarDates(ColumnProfile child, ColumnProfile parent)
    {
        if (child.Type.Type is not (CanonicalType.Date or CanonicalType.DateTime)
            || parent.Type.Type is not (CanonicalType.Date or CanonicalType.DateTime)) return false;
        static bool TryDay(string? value, out DateOnly day) =>
            DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
        return TryDay(child.Min, out var firstChild) && TryDay(child.Max, out var lastChild)
            && TryDay(parent.Min, out var firstParent) && TryDay(parent.Max, out var lastParent)
            && firstChild <= lastChild && firstParent <= lastParent
            && (lastChild < firstParent || lastParent < firstChild);
    }
    private static bool NativeComparable(CanonicalType left, CanonicalType right) =>
        left == right || (left is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal &&
            right is CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal);
    public static List<CompositeLink> Find(IReadOnlyList<ObjectProfile> profiles)
    {
        var links = new List<CompositeLink>();
        foreach (var target in profiles.Where(p => p.IsComplete))
        foreach (var key in target.PairSignatures.Where(k => k.NonNullRows == target.RowsScanned && k.Forward.Length == k.NonNullRows))
        foreach (var source in profiles.Where(p => p.IsComplete && p.Id != target.Id))
        foreach (var pair in source.PairSignatures)
        {
            void Consider(string first, string second, ulong[] values)
            {
                if (values.Length < 3) return;
                bool Compatible(string from, string to) => RelationshipFinder.Compatible(
                    source.Columns.First(c => c.Name == from).Type.Type, target.Columns.First(c => c.Name == to).Type.Type).Item1;
                if (!Compatible(first, key.First) || !Compatible(second, key.Second)) return;
                var matched = (int)RelationshipFinder.CountIntersection(values, key.Forward);
                if ((double)matched / values.Length < RelationshipEvidence.AcceptCoverage) return;
                links.Add(new(source.ObjectPath, target.ObjectPath, [new(first, key.First), new(second, key.Second)],
                    pair.NonNullRows, source.RowsScanned - pair.NonNullRows, values.Length, matched, values.Length == pair.NonNullRows));
            }
            Consider(pair.First, pair.Second, pair.Forward);
            Consider(pair.Second, pair.First, pair.Reverse);
        }
        return links;
    }
}
