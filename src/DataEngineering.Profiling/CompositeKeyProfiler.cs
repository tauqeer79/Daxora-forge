using DataEngineering.Domain;

namespace DataEngineering.Profiling;

/// <summary>Tests minimal column pairs on a complete, bounded scan. No synthetic key or target constraint is created.</summary>
internal static class CompositeKeyProfiler
{
    // Preserve tuple association across separate profile runs without storing the raw data or row order.
    public static List<PairSignature> Signatures(IReadOnlyList<ColumnProfile> columns, IReadOnlyList<object?[]> rows)
    {
        if (rows.Count is < 3 or > 512) return [];
        var eligible = columns.Where(c => c.HasValueSet && !c.Unique && c.Distinct > 1).ToList();
        if (eligible.Count is < 2 or > 4) return [];
        var result = new List<PairSignature>();
        for (int i = 0; i < eligible.Count; i++)
        for (int j = i + 1; j < eligible.Count; j++)
        {
            var a = eligible[i]; var b = eligible[j];
            var forward = new HashSet<ulong>();
            var reverse = new HashSet<ulong>();
            long valid = 0;
            foreach (var row in rows)
            {
                if (a.Ordinal >= row.Length || b.Ordinal >= row.Length || row[a.Ordinal] is not { } av || row[b.Ordinal] is not { } bv) continue;
                if (string.IsNullOrWhiteSpace(av.ToString()) || string.IsNullOrWhiteSpace(bv.ToString())) continue;
                var ah = ProfileEngine.HashValue(av); var bh = ProfileEngine.HashValue(bv);
                forward.Add(TupleHash(ah, bh)); reverse.Add(TupleHash(bh, ah));
                valid++;
            }
            result.Add(new(a.Name, b.Name, valid, forward.Order().ToArray(), reverse.Order().ToArray()));
        }
        return result;
    }

    private static ulong TupleHash(ulong a, ulong b)
    {
        Span<byte> pair = stackalloc byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(pair, a);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(pair[8..], b);
        Span<byte> digest = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(pair, digest);
        return System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(digest);
    }

    public static List<string[]> Find(IReadOnlyList<ColumnProfile> columns, IReadOnlyList<object?[]> rows)
    {
        var candidates = columns.Where(c => c.HasValueSet && !c.Unique && c.Nulls == 0 && c.Distinct > 1).ToList();
        var result = new List<string[]>();
        // Do not bias a wide table toward whichever columns arrived first.
        if (candidates.Count > 10 || rows.Count < 2) return result;
        var values = candidates.ToDictionary(c => c.Ordinal,
            c => rows.Select(row => ProfileEngine.Normalise(row[c.Ordinal]!)).ToArray());
        for (int i = 0; i < candidates.Count; i++)
        for (int j = i + 1; j < candidates.Count; j++)
        {
            var a = candidates[i];
            var b = candidates[j];
            if (a.Distinct * b.Distinct < rows.Count) continue;
            var pairs = new HashSet<(string, string)>();
            if (Enumerable.Range(0, rows.Count).All(k => pairs.Add((values[a.Ordinal][k], values[b.Ordinal][k]))))
                result.Add([a.Name, b.Name]);
        }
        return result;
    }
}
