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
                .Where(columns => columns.Count >= 2)
                .DistinctBy(columns => System.Text.Json.JsonSerializer.Serialize(columns));
            foreach (var key in keys)
            foreach (var source in objects.Where(o => o != target && o.Profile.ConnectionId == target.Profile.ConnectionId))
            {
                var members=new List<ForeignKeyMember>();
                foreach(var part in key)
                {
                    var targetColumn=target.Profile.Columns.SingleOrDefault(c=>c.Name==part);
                    if(targetColumn is null || target.ValueSet(part) is not { Length: >= 2 } parentValues) break;
                    var viable=source.Profile.Columns.Where(c => c.HasValueSet && RelationshipFinder.Compatible(c.Type.Type,targetColumn.Type.Type).Item1 &&
                        source.ValueSet(c.Name) is { Length: >= 2 } childValues &&
                        RelationshipFinder.CountIntersection(childValues,parentValues) >= childValues.Length*RelationshipEvidence.AcceptCoverage).ToList();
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
