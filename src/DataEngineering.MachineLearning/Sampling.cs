namespace DataEngineering.Intelligence;

public enum SampleMethod { Random, Stratified, Systematic, TopN, TimeWindow, ClassBalanced }

public sealed record SampleSpec(SampleMethod Method, int Size, int Seed = 42, string? Column = null, bool Descending = true,
    DateTime? From = null, DateTime? To = null);

public sealed record SampleResult(IReadOnlyList<int> Rows, string Description);

/// <summary>Reproducible sampling: the same seed and spec over the same rows always returns the same rows, in source order.</summary>
public static class Sampling
{
    public static SampleResult Take(Frame f, SampleSpec s)
    {
        if (s.Size <= 0) throw new ArgumentException("Sample size must be at least 1.");
        var all = Enumerable.Range(0, f.Rows).ToList();
        var rng = new Random(s.Seed);
        switch (s.Method)
        {
            case SampleMethod.Random:
            {
                var picked = Shuffle(all, rng).Take(s.Size).Order().ToList();
                return new(picked, $"Simple random sample of {picked.Count:N0} rows (seed {s.Seed}).");
            }
            case SampleMethod.Systematic:
            {
                var step = Math.Max(1, f.Rows / Math.Max(1, s.Size));
                var start = rng.Next(step);
                var picked = all.Where(i => i >= start && (i - start) % step == 0).Take(s.Size).ToList();
                return new(picked, $"Every {step}th row starting at row {start + 1} (seed {s.Seed}).");
            }
            case SampleMethod.Stratified:
            {
                var col = f[Need(s.Column, "Stratified sampling needs a column to stratify by.")];
                var groups = all.GroupBy(i => col.Str[i] ?? "(empty)").ToList();
                var picked = new List<int>();
                foreach (var g in groups)
                {
                    // Proportional allocation; every stratum keeps at least one row so small groups are represented.
                    var quota = Math.Max(1, (int)Math.Round((double)s.Size * g.Count() / f.Rows));
                    picked.AddRange(Shuffle(g.ToList(), rng).Take(quota));
                }
                return new(picked.Order().ToList(), $"Stratified by {col.Name}: {groups.Count} groups, proportional, at least one row each (seed {s.Seed}).");
            }
            case SampleMethod.ClassBalanced:
            {
                var col = f[Need(s.Column, "Class-balanced sampling needs the class column.")];
                var groups = all.Where(i => !col.IsMissing(i)).GroupBy(i => col.Str[i]!).ToList();
                if (groups.Count < 2) throw new ArgumentException($"'{col.Name}' has fewer than two classes.");
                var per = Math.Max(1, s.Size / groups.Count);
                var smallest = groups.Min(g => g.Count());
                var take = Math.Min(per, smallest);
                var picked = groups.SelectMany(g => Shuffle(g.ToList(), rng).Take(take)).Order().ToList();
                return new(picked, $"{take:N0} rows from each of {groups.Count} classes of {col.Name}" + (take < per ? $" (limited by the smallest class, {smallest:N0} rows)" : "") + $" (seed {s.Seed}).");
            }
            case SampleMethod.TopN:
            {
                var col = f[Need(s.Column, "Top N needs a column to rank by.")];
                Func<int, IComparable> key = col.Kind switch
                {
                    IqKind.Numeric or IqKind.Boolean => i => col.Num[i],
                    IqKind.Date => i => col.Dates[i] ?? DateTime.MinValue,
                    _ => i => col.Str[i] ?? "",
                };
                var present = all.Where(i => !col.IsMissing(i));
                var ordered = s.Descending ? present.OrderByDescending(key).ThenBy(i => i) : present.OrderBy(key).ThenBy(i => i);
                var picked = ordered.Take(s.Size).ToList();
                return new(picked, $"{picked.Count:N0} rows with the {(s.Descending ? "highest" : "lowest")} {col.Name}.");
            }
            case SampleMethod.TimeWindow:
            {
                var col = f[Need(s.Column, "A time window needs a date column.")];
                if (col.Kind != IqKind.Date) throw new ArgumentException($"'{col.Name}' is not a date column.");
                var inWindow = all.Where(i => col.Dates[i] is { } d && (s.From is null || d >= s.From) && (s.To is null || d < s.To.Value.AddDays(1))).ToList();
                var picked = inWindow.Count <= s.Size ? inWindow : Shuffle(inWindow, rng).Take(s.Size).Order().ToList();
                return new(picked, $"{col.Name} from {s.From:yyyy-MM-dd} to {s.To:yyyy-MM-dd}: {inWindow.Count:N0} rows in the window" + (picked.Count < inWindow.Count ? $", {picked.Count:N0} sampled (seed {s.Seed})." : "."));
            }
        }
        throw new ArgumentException("Unknown sampling method.");
    }

    private static string Need(string? v, string message) => string.IsNullOrWhiteSpace(v) ? throw new ArgumentException(message) : v;

    /// <summary>Fisher–Yates on a copy.</summary>
    public static List<int> Shuffle(List<int> items, Random rng)
    {
        var a = items.ToList();
        for (var i = a.Count - 1; i > 0; i--) { var j = rng.Next(i + 1); (a[i], a[j]) = (a[j], a[i]); }
        return a;
    }
}
