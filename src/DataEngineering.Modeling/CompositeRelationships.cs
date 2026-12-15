using DataEngineering.Domain;

namespace DataEngineering.Modeling;

/// <summary>Bounded two-column inclusion dependencies for review. Scalar lookup paths must never consume one member alone.</summary>
public static class CompositeRelationships
{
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
