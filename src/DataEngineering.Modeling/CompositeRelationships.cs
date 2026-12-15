using DataEngineering.Domain;

namespace DataEngineering.Modeling;

/// <summary>Bounded two-column inclusion dependencies for review. Scalar lookup paths must never consume one member alone.</summary>
public static class CompositeRelationships
{
    // Prune by the target's declared tuple and observed scalar inclusion, without enumerating column permutations.
    public static IEnumerable<(string Source, string Target, List<ForeignKeyMember> Members)> CatalogCandidates(IReadOnlyList<ProfiledObject> objects)
    {
        foreach (var target in objects)
        {
            var key = target.Profile.DeclaredSchema?.PrimaryColumns();
            if (key is not { Count: >= 2 }) continue;
            foreach (var source in objects.Where(o=>o!=target && o.Profile.ConnectionId==target.Profile.ConnectionId &&
                o.Profile.DeclaredSchema?.ForeignKeys.Any(f=>f.TargetPath==target.Name)!=true))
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
                if(members.Count==key.Count) yield return (source.Name,target.Name,members);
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
