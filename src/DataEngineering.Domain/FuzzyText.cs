using System.Globalization;
using System.Text;

namespace DataEngineering.Domain;

/// <summary>
/// Fuzzy text matching for near-duplicate detection. Names are normalised first (case, accents, Arabic letter variants,
/// punctuation and spaces removed, doubled letters collapsed) so "Mohammed Al-Ali" and "mohamed alali" become equal;
/// what is left is compared with Jaro–Winkler similarity (0 to 1).
/// </summary>
public static class FuzzyText
{
    public static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var d = s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) continue; // accents, Arabic diacritics
            var c = ch switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ة' => 'ه',
                'ى' or 'ئ' => 'ي',
                'ؤ' => 'و',
                'ـ' => '\0', // tatweel
                _ => ch,
            };
            if (c == '\0' || !char.IsLetterOrDigit(c)) continue;
            if (sb.Length > 0 && sb[^1] == c && !char.IsDigit(c)) continue; // collapse doubled letters (mohammed → mohamed)
            sb.Append(c);
        }
        // FormD splits some Arabic letters (e.g. آ into ا + mark); recompose the rest.
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Jaro–Winkler similarity of two (already normalised) strings: 1 = identical, about 0.9+ = likely the same.</summary>
    public static double JaroWinkler(string a, string b)
    {
        if (a == b) return 1;
        if (a.Length == 0 || b.Length == 0) return 0;
        var window = Math.Max(0, Math.Max(a.Length, b.Length) / 2 - 1);
        var ma = new bool[a.Length]; var mb = new bool[b.Length];
        var matches = 0;
        for (var i = 0; i < a.Length; i++)
        {
            for (int j = Math.Max(0, i - window), end = Math.Min(b.Length - 1, i + window); j <= end; j++)
            {
                if (mb[j] || a[i] != b[j]) continue;
                ma[i] = mb[j] = true; matches++; break;
            }
        }
        if (matches == 0) return 0;
        var t = 0; var k = 0;
        for (var i = 0; i < a.Length; i++)
        {
            if (!ma[i]) continue;
            while (!mb[k]) k++;
            if (a[i] != b[k]) t++;
            k++;
        }
        var m = (double)matches;
        var jaro = (m / a.Length + m / b.Length + (m - t / 2.0) / m) / 3;
        var prefix = 0;
        while (prefix < Math.Min(4, Math.Min(a.Length, b.Length)) && a[prefix] == b[prefix]) prefix++;
        return jaro + prefix * 0.1 * (1 - jaro);
    }

    /// <summary>Mean similarity over the key columns (each value already normalised). A column empty on both rows is left out
    /// (missing data is not evidence of a match); empty on one side only counts as 0.</summary>
    public static double Similarity(string[] a, string[] b)
    {
        var s = 0.0; var n = 0;
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i].Length == 0 && b[i].Length == 0) continue;
            s += JaroWinkler(a[i], b[i]); n++;
        }
        return n == 0 ? 0 : s / n;
    }

    /// <summary>
    /// Groups near-duplicate keys. Exact normalised duplicates group directly; distinct keys are compared with their
    /// neighbours in two sort orders (by text, and by reversed text so early typos are caught), window rows each.
    /// Returns for each input index: group number (1-based, by first appearance) and similarity to the group's first member.
    /// </summary>
    public static (int[] Group, double[] Score) Cluster(IReadOnlyList<string[]> keys, double threshold, int window = 25)
    {
        var n = keys.Count;
        var distinct = new Dictionary<string, int>();
        var uniq = new List<string[]>();
        var ofRow = new int[n];
        for (var i = 0; i < n; i++)
        {
            var joined = string.Join('\u0001', keys[i]);
            var blank = keys[i].All(v => v.Length == 0); // rows with nothing to compare stay on their own
            if (blank || !distinct.TryGetValue(joined, out var u)) { u = uniq.Count; if (!blank) distinct[joined] = u; uniq.Add(keys[i]); }
            ofRow[i] = u;
        }
        var parent = Enumerable.Range(0, uniq.Count).ToArray();
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        string Flat(string[] k) => string.Join(' ', k);
        string Rev(string[] k) { var c = Flat(k).ToCharArray(); Array.Reverse(c); return new string(c); }
        foreach (var order in new Func<string[], string>[] { Flat, Rev })
        {
            var sorted = Enumerable.Range(0, uniq.Count).OrderBy(u => order(uniq[u]), StringComparer.Ordinal).ToArray();
            for (var p = 0; p < sorted.Length; p++)
                for (var q = p + 1; q < Math.Min(sorted.Length, p + 1 + window); q++)
                {
                    var (x, y) = (sorted[p], sorted[q]);
                    if (Find(x) == Find(y)) continue;
                    if (uniq[x].All(v => v.Length == 0) || uniq[y].All(v => v.Length == 0)) continue; // empty keys never match
                    if (Similarity(uniq[x], uniq[y]) >= threshold) parent[Find(x)] = Find(y);
                }
        }
        var group = new int[n]; var score = new double[n];
        var number = new Dictionary<int, (int No, int First)>();
        for (var i = 0; i < n; i++)
        {
            var root = Find(ofRow[i]);
            if (!number.TryGetValue(root, out var g)) number[root] = g = (number.Count + 1, ofRow[i]);
            group[i] = g.No;
            score[i] = Math.Round(Similarity(uniq[g.First], uniq[ofRow[i]]), 4);
        }
        return (group, score);
    }

    /// <summary>
    /// Best fuzzy match per query among stored keys (lookup between two tables). Exact normalised matches are found
    /// directly; otherwise the 50 stored keys sharing the most 3-letter pieces are scored and the best one at or above
    /// the threshold wins.
    /// </summary>
    public sealed class Index
    {
        private readonly List<string[]> _keys = [];
        private readonly Dictionary<string, int> _exact = new();
        private readonly Dictionary<string, List<int>> _grams = new();
        public int Count => _keys.Count;

        /// <summary>Adds normalised key values; returns false for a duplicate (the first one is kept) or an all-blank key.</summary>
        public bool Add(string[] key)
        {
            if (key.All(k => k.Length == 0)) return false;
            var joined = string.Join('\u0001', key);
            if (_exact.ContainsKey(joined)) return false;
            var id = _keys.Count;
            _keys.Add(key); _exact[joined] = id;
            foreach (var g in Grams(key)) { if (!_grams.TryGetValue(g, out var l)) _grams[g] = l = []; if (l.Count == 0 || l[^1] != id) l.Add(id); }
            return true;
        }

        public (int Id, double Score) Best(string[] key, double threshold)
        {
            if (key.All(k => k.Length == 0)) return (-1, 0);
            if (_exact.TryGetValue(string.Join('\u0001', key), out var hit)) return (hit, 1);
            var counts = new Dictionary<int, int>();
            foreach (var g in Grams(key))
                if (_grams.TryGetValue(g, out var ids)) foreach (var id in ids) counts[id] = counts.GetValueOrDefault(id) + 1;
            var best = -1; var bestScore = 0.0;
            foreach (var (id, _) in counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Take(50))
            {
                var sc = Similarity(key, _keys[id]);
                if (sc > bestScore) { bestScore = sc; best = id; }
            }
            return bestScore >= threshold ? (best, Math.Round(bestScore, 4)) : (-1, 0);
        }

        private static IEnumerable<string> Grams(string[] key)
        {
            var seen = new HashSet<string>();
            for (var c = 0; c < key.Length; c++)
            {
                var t = $"{c}\u0002 {key[c]} ";   // column-tagged, padded so short names still have pieces
                for (var i = 0; i + 3 <= t.Length; i++) { var g = t.Substring(i, 3); if (seen.Add(c + g)) yield return c + g; }
            }
        }
    }
}
