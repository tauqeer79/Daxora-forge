using DataEngineering.Domain;

namespace DataEngineering.Application.Modeling;

/// <summary>Strong: measured evidence alone is enough. Ambiguous: plausible, but a person must choose. Weak: the evidence argues against it.</summary>
public enum RelationshipVerdict { Strong, Ambiguous, Weak }

/// <summary>
/// Judges a candidate relationship on measured evidence only: referential coverage, orphans, key uniqueness on the target,
/// cardinality, nulls, type compatibility, the size of the sample, and whether another candidate competes for the same pair
/// of tables. A confidence score is never enough on its own: only a Strong verdict may be accepted without a person, and
/// every reason is written in words so the person sees why a join was (or was not) recommended.
/// </summary>
public static class RelationshipSafety
{
    /// <summary>Coverage at or above this (with a unique target and compatible types) is Strong when nothing competes.</summary>
    public const double StrongCoverage = 0.98;
    /// <summary>Below this the join would drop or blank too many rows: Weak.</summary>
    public const double WeakCoverage = 0.5;
    /// <summary>Fewer distinct values than this on the from side is too small a sample to trust.</summary>
    public const long MinDistinct = 5;
    public const double MaxNullShare = 0.2;

    public static (RelationshipVerdict Verdict, List<string> Reasons) Assess(ModelRelationship r, IReadOnlyList<ModelRelationship> all)
    {
        var reasons = new List<string>();
        var e = r.Evidence;
        if (e is null) return (RelationshipVerdict.Weak, ["No measured evidence: the two columns were not profiled with their values."]);
        var weak = false; var ambiguous = false;
        reasons.Add($"{e.Coverage:P1} of {e.FromDistinct:N0} distinct values found a match{(e.Orphans > 0 ? $" ({e.Orphans:N0} without one)" : "")}{(e.Exact ? "" : "; measured on sampled rows")}.");
        if (e.AmbiguousIdentity) { ambiguous = true; reasons.Add("The measured values support multiple interpretations. Confirm the business relationship and its direction."); }
        if (!e.Exact) { ambiguous = true; reasons.Add("A complete profile is required for automatic approval."); }
        if (e.Orphans > 0) { ambiguous = true; reasons.Add("Review the unmatched keys before approving this join."); }
        if (e.Coverage < WeakCoverage) { weak = true; reasons.Add("Most values have no match, so this is probably not the same identifier."); }
        else if (e.Coverage < StrongCoverage) { ambiguous = true; reasons.Add($"Coverage is below {StrongCoverage:P0}: some rows would get empty looked-up columns."); }
        if (!e.TypeCompatible) { weak = true; reasons.Add("The column types do not match" + (e.TypeNote.Length > 0 ? $" ({e.TypeNote})." : ".")); }
        if (!e.ToUnique) { weak = true; reasons.Add("The target column is not unique, so a join would multiply rows."); }
        else reasons.Add("The target column is unique (one row per value).");
        if (e.Cardinality is Cardinality.ManyToMany) { weak = true; reasons.Add("Many-to-many: values repeat on both sides."); }
        else if (e.Cardinality is Cardinality.ManyToOne or Cardinality.OneToOne) reasons.Add(e.Cardinality == Cardinality.ManyToOne ? "Many rows point to one row: a normal lookup." : "One to one.");
        if (e.FromNullPct > MaxNullShare) { ambiguous = true; reasons.Add($"{e.FromNullPct:P0} of the from column is empty."); }
        if (e.FromDistinct < MinDistinct) { ambiguous = true; reasons.Add($"Only {e.FromDistinct:N0} distinct values were measured: too few to be sure."); }
        var rivals = all.Where(x => x.Id != r.Id && x.Status != RelationshipStatus.Rejected
            && (x.FromEntityId == r.FromEntityId && (x.ToEntityId == r.ToEntityId || x.FromColumn == r.FromColumn) || x.FromEntityId == r.ToEntityId && x.ToEntityId == r.FromEntityId)).ToList();
        if (rivals.Count > 0)
        {
            ambiguous = true;
            reasons.Add($"{rivals.Count} other candidate relationship(s) compete for this join ({string.Join(", ", rivals.Take(3).Select(x => $"{x.FromColumn} → {x.ToColumn}"))}); choose the right identifier.");
        }
        if (e.DeclaredConstraint is { } fk) reasons.Add($"The database declares foreign key {fk}.");
        else if (r.FromColumn.Equals(r.ToColumn, StringComparison.OrdinalIgnoreCase) || e.NameScore >= 0.6) reasons.Add("The column names agree.");
        else { ambiguous = true; reasons.Add("The column names differ, so the match rests on the values alone."); }
        var verdict = weak ? RelationshipVerdict.Weak : ambiguous ? RelationshipVerdict.Ambiguous : RelationshipVerdict.Strong;
        return (verdict, reasons);
    }

    /// <summary>True when the relationship may be accepted without a person: Strong evidence and nothing competing.</summary>
    public static bool MayAutoAccept(ModelRelationship r, IReadOnlyList<ModelRelationship> all) =>
        r.Evidence?.Sufficient == true && Assess(r, all).Verdict == RelationshipVerdict.Strong;
}
