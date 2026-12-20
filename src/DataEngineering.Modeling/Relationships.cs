using DataEngineering.Domain;

namespace DataEngineering.Modeling;

public sealed record ProfiledObject(ObjectProfile Profile, Func<string, ulong[]?> ValueSet)
{
    public string Name => Profile.ObjectPath;

    /// <summary>"dbo.Customers" → "customers", "orders.csv" → "orders", "Sales.OrderLines" → "orderlines".</summary>
    public string Stem
    {
        get
        {
            var n = Profile.ObjectPath;
            var dot = n.LastIndexOf('.');
            if (n.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) n = n[..dot];
            else if (dot > 0) n = n[(dot + 1)..];
            return new string(n.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        }
    }
}

public sealed record RelationshipCandidate(ProfiledObject From, ColumnProfile FromColumn, ProfiledObject To, ColumnProfile ToColumn, RelationshipEvidence Evidence, double Confidence);

/// <summary>
/// Finds and scores relationships from stored value sets: type compatibility, uniqueness of the target,
/// value coverage (referential integrity), cardinality and name similarity. Every number is computed;
/// nothing is guessed.
/// </summary>
public static class RelationshipFinder
{
    public static IReadOnlyList<RelationshipCandidate> Find(IReadOnlyList<ProfiledObject> objects)
    {
        var found = new List<RelationshipCandidate>();
        foreach (var to in objects)
        foreach (var key in to.Profile.Columns.Where(c => c.HasValueSet && c.Nulls == 0 && c.Distinct >= 2 && (c.Unique || OwnIdentifier(to, c))))
        {
            // A table's own identifier that repeats (the same customer loaded twice) is still a target, but only for a column of the
            // exact same name; the evidence records it as not unique, so it is never accepted without a person.
            var keySet = to.ValueSet(key.Name);
            if (keySet is null) continue;
            foreach (var from in objects)
            foreach (var col in from.Profile.Columns.Where(c => c.HasValueSet))
            {
                if (from == to && col.Name == key.Name) continue;
                if (from == to) continue; // self-references are added manually
                var declarations = from.Profile.ConnectionId == to.Profile.ConnectionId
                    ? from.Profile.DeclaredSchema?.ForeignKeys.Where(f => f.TargetPath == to.Name
                        && f.Columns.Any(c => c.Source == col.Name && c.Target == key.Name)).ToList() : null;
                var declared = declarations?.FirstOrDefault(f => !f.Disabled && !f.Untrusted && f.Columns.Count == 1);
                // Part of a composite FK is never evidence for joining on that component alone.
                if (declared is null && declarations is { Count: > 0 }) continue;
                var name = NameScore(from, col, to, key);
                if (!key.Unique && name < 1.0) continue;
                // A unique column pointing at another unique column with no name link is usually two surrogate keys, not a relationship.
                if (declared is null && col.Unique && name < 0.6) continue;
                if (declared is null && col.Distinct < 3 && name < 0.6) continue;
                // Repeated codes with different labels can be real foreign keys even in small integer domains.
                // Value-only candidates still require the stricter coverage threshold below and human review.
                var set = from.ValueSet(col.Name);
                if (set is null) continue;
                var ev = Evidence(from.Profile, col, set, to.Profile, key, keySet, name);
                if (!ev.TypeCompatible) continue;
                if (ev.Coverage < 0.5) continue;
                if (declared is null && name < 0.5 && ev.Coverage < 0.98) continue;
                ev.DeclaredConstraint = declared?.Name;
                // Two unique descriptive attributes can have identical dictionaries in unrelated dimensions.
                // Keep the observed match for review without using it as a structural foreign key.
                ev.AmbiguousIdentity = declared is null && col.Unique && key.Unique
                    && (HasDifferentDeclaredKey(from.Profile.DeclaredSchema, col.Name)
                        && HasDifferentDeclaredKey(to.Profile.DeclaredSchema, key.Name)
                        || ev.Exact && ev.Matched == set.Length && ev.Matched == keySet.Length
                        && IsDeclaredPrimary(from.Profile.DeclaredSchema, col.Name)
                        && IsDeclaredPrimary(to.Profile.DeclaredSchema, key.Name));
                // A measured quantity can fit inside a much larger sequential key range by chance.
                // Keep the candidate for review but do not use it to infer a parent or foreign key.
                if (declared is null && ev.Exact && name < 0.5 && ev.Matched < keySet.Length
                    && col.Is(ColumnFlags.Measure) && !col.Is(ColumnFlags.Identifier) && !col.Is(ColumnFlags.Code))
                    ev.AmbiguousIdentity = true;
                found.Add(new(from, col, to, key, ev, Score(ev)));
            }
        }
        // Preserve equally supported targets so approval can surface the ambiguity.
        return found.GroupBy(c => (c.From.Profile.ConnectionId, c.From.Name, c.FromColumn.Name))
            .SelectMany(g => g.GroupBy(c => (Declared: c.Evidence.DeclaredConstraint is not null, c.Confidence))
                .OrderByDescending(rank => rank.Key.Declared).ThenByDescending(rank => rank.Key.Confidence).First())
            .OrderByDescending(c => c.Confidence).ToList();
    }

    /// <summary>"CUSTOMER_ID" in CUSTOMERS, with at least 80% distinct values: the table's identifier, even with duplicate rows.</summary>
    private static bool IsDeclaredPrimary(DeclaredSchema? schema, string column) =>
        schema?.PrimaryColumns() is [var key] && key == column;

    private static bool HasDifferentDeclaredKey(DeclaredSchema? schema, string column) =>
        schema?.PrimaryColumns().Count > 0 && !schema.Indexes.Any(i => i.Unique && !i.Disabled && i.Filter is null &&
            i.Columns.Where(m => !m.Included).Select(m => m.Name).SequenceEqual([column]));

    static bool OwnIdentifier(ProfiledObject o, ColumnProfile c)
    {
        var rows = o.Profile.RowsScanned;
        if (rows <= 0 || c.Distinct < rows * 0.8) return false;
        var f = new string(c.Name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        var stem = o.Stem;
        var singular = stem.EndsWith("ies") ? stem[..^3] + "y" : stem.EndsWith("ses") ? stem[..^2] : stem.EndsWith('s') ? stem[..^1] : stem;
        return singular.Length > 2 && (f == singular + "id" || f == stem + "id" || f == singular + "key" || f == singular + "code");
    }

    public static RelationshipEvidence Evidence(ObjectProfile fromProfile, ColumnProfile from, ulong[] fromSet,
        ObjectProfile toProfile, ColumnProfile to, ulong[] toSet, double nameScore)
    {
        var matched = CountIntersection(fromSet, toSet);
        var (compatible, note) = Compatible(from.Type.Type, to.Type.Type);
        var coverage = fromSet.Length == 0 ? 0 : (double)matched / fromSet.Length;
        return new RelationshipEvidence
        {
            TypeCompatible = compatible,
            TypeNote = note,
            FromDistinct = fromSet.Length,
            Matched = matched,
            Coverage = Math.Round(coverage, 4),
            Orphans = fromSet.Length - matched,
            ToUnique = to.Unique && to.Nulls == 0,
            FromUnique = from.Unique,
            FromNullPct = from.NullPct,
            NameScore = nameScore,
            Cardinality = to.Unique ? (from.Unique ? Cardinality.OneToOne : Cardinality.ManyToOne) : from.Unique ? Cardinality.OneToMany : Cardinality.ManyToMany,
            Exact = fromProfile.IsComplete && toProfile.IsComplete,
        };
    }

    public static double Score(RelationshipEvidence e) =>
        Math.Round(Math.Clamp(0.6 * e.Coverage + 0.25 * e.NameScore + (e.ToUnique ? 0.15 : 0), 0, 1), 3);

    /// <summary>1.0 same name; 0.9 "CustomerId" → Customers.Id; 0.8 shared stem; 0.3 otherwise.</summary>
    public static double NameScore(ProfiledObject from, ColumnProfile fromCol, ProfiledObject to, ColumnProfile toCol)
    {
        static string N(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        var f = N(fromCol.Name);
        var k = N(toCol.Name);
        var stem = to.Stem;
        var singular = stem.EndsWith("ies") ? stem[..^3] + "y" : stem.EndsWith("ses") ? stem[..^2] : stem.EndsWith('s') ? stem[..^1] : stem;
        if (f == k && k != "id") return 1.0;
        if (k is "id" or "key" or "code" && (f == singular + k || f == stem + k)) return 0.9;
        if (f.EndsWith(k) && k.Length >= 2 && (f.StartsWith(singular) || f.StartsWith(stem))) return 0.9;
        if (k.Length > 3 && f.Contains(k)) return 0.8;
        if (singular.Length > 3 && f.Contains(singular)) return 0.6;
        return 0.3;
    }

    internal static (bool, string) Compatible(CanonicalType a, CanonicalType b)
    {
        static string Fam(CanonicalType t) => t switch
        {
            CanonicalType.Int32 or CanonicalType.Int64 or CanonicalType.Decimal => "integer",
            CanonicalType.String => "text",
            CanonicalType.Guid => "guid",
            _ => t.ToString()
        };
        var fa = Fam(a); var fb = Fam(b);
        if (fa == fb) return (true, $"{a} → {b}");
        if (fa is "integer" or "text" && fb is "integer" or "text") return (true, $"{a} → {b} (values compared as normalised text; a conversion is needed)");
        return (false, $"{a} and {b} cannot be joined");
    }

    /// <summary>Both arrays are sorted ascending.</summary>
    public static long CountIntersection(ulong[] a, ulong[] b)
    {
        long n = 0;
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i] == b[j]) { n++; i++; j++; }
            else if (a[i] < b[j]) i++;
            else j++;
        }
        return n;
    }
}

/// <summary>Rule-based roles and model style, shown as the baseline the AI can refine.</summary>
public static class ModelAdvisor
{
    public static bool VerifiedReference(DataModel model, ModelRelationship edge,
        IReadOnlyDictionary<Guid,ObjectProfile> profiles)
    {
        if (edge.Status!=RelationshipStatus.Proposed || edge.Origin==RelationshipOrigin.Manual ||
            edge.JoinColumns.Count>1 || edge.AiConfidence is not (>=.95 and <=1) ||
            string.IsNullOrWhiteSpace(edge.AiReasoning) ||
            edge.Evidence is not { DeclaredConstraint:null, Exact:true, TypeCompatible:true,
                AmbiguousIdentity:false, ToUnique:true, FromUnique:false, Cardinality:Cardinality.ManyToOne,
                Coverage:1, FromDistinct:>=3, Orphans:0, FromNullPct:0 } ev ||
            ev.Matched!=ev.FromDistinct || ev.OrphanRows is >0 || ev.NullRows is >0) return false;
        var child=model.Entities.SingleOrDefault(x=>x.Id==edge.FromEntityId);
        var parent=model.Entities.SingleOrDefault(x=>x.Id==edge.ToEntityId);
        if(child?.Role!=EntityRole.Fact || parent?.Role is not (EntityRole.Dimension or EntityRole.Reference) ||
           !profiles.TryGetValue(child.Id,out var f) || !profiles.TryGetValue(parent.Id,out var d) ||
           !f.IsComplete || !d.IsComplete || f.RowsScanned<=ev.Matched ||
           d.DeclaredSchema?.PrimaryColumns() is not [var pk] || pk!=edge.ToColumn ||
           f.DeclaredSchema?.PrimaryColumns().Count is not >0 ||
           f.DeclaredSchema.PrimaryColumns().Contains(edge.FromColumn) ||
           f.DeclaredSchema.ForeignKeys.Any(k=>k.Columns.Any(c=>c.Source==edge.FromColumn))) return false;
        var fk=f.Columns.SingleOrDefault(x=>x.Name==edge.FromColumn);
        var key=d.Columns.SingleOrDefault(x=>x.Name==pk);
        if(fk==null || key==null || fk.DistinctCapped || key.DistinctCapped || !key.Unique ||
           fk.Type.Type!=key.Type.Type || fk.NonNull!=f.RowsScanned ||
           fk.Distinct!=ev.Matched || key.NonNull!=d.RowsScanned || key.Distinct!=d.RowsScanned ||
           !child.Columns.Any(c=>c.Include && c.SourceName==edge.FromColumn &&
               (c.Semantic==ColumnSemantic.ForeignKey || (!c.SemanticReviewed && c.AiSemantic==ColumnSemantic.ForeignKey && c.AiConfidence>=.95))) ||
           !parent.Columns.Any(c=>c.Include && c.SourceName==pk && c.Semantic==ColumnSemantic.Identifier)) return false;
        return !model.Relationships.Any(r=>r.Id!=edge.Id && r.Status!=RelationshipStatus.Rejected &&
            r.FromEntityId==child.Id && (r.FromColumn==edge.FromColumn || r.JoinColumns.Any(m=>m.Source==edge.FromColumn))) &&
            // A composite to a different parent does not compete with this field unless
            // it consumes the same source column. Never split a competing tuple.
            !model.CompositeCandidates.Any(c=>c.Source==child.ObjectPath && c.Status!=RelationshipStatus.Rejected &&
                (c.Target==parent.ObjectPath || c.Columns.Any(m=>m.Source==edge.FromColumn)));
    }
    public static (EntityRole Role, string Reason) SuggestRole(ObjectProfile p, int outgoing, int incoming)
    {
        var declaredKeys = p.DeclaredSchema?.PrimaryColumns() ?? [];
        var foreign = (p.DeclaredSchema?.ForeignKeys ?? []).Where(key => !key.Disabled && !key.Untrusted)
            .SelectMany(key => key.Columns).Select(member => member.Source).ToHashSet(StringComparer.Ordinal);
        var amounts = p.Columns.Where(c => c.Is(ColumnFlags.Measure) && !declaredKeys.Contains(c.Name) && !foreign.Contains(c.Name)).ToList();
        var measures = amounts.Count;
        var dates = p.Columns.Count(c => c.Is(ColumnFlags.Date));
        var signedActivity = incoming == 0 && amounts.Any(HasSignedSumEvidence);
        if (signedActivity && outgoing > 0 && declaredKeys.Count > 0 &&
            p.Columns.Any(c => foreign.Contains(c.Name) && c.NonNull > c.Distinct && !c.DistinctCapped))
            return (EntityRole.Fact,"a declared row key, a recurring referenced entity and signed additive activity preserve transaction grain");
        if (signedActivity && outgoing == 0 && dates > 0 && p.Columns.Any(c => c.Unique && c.Nulls == 0 && c.Is(ColumnFlags.Identifier)))
            return (EntityRole.Fact,"dated signed activity with a unique observed identifier and no incoming references");
        if (outgoing >= 2 && incoming == 0 && measures >= 1)
            return (EntityRole.Fact, $"references {outgoing} other objects, has {measures} measure column(s) and nothing references it");
        if (outgoing >= 1 && measures >= 2 && incoming == 0)
            return (EntityRole.Fact, $"{measures} measure columns and {outgoing} reference(s) to other objects");
        // A transaction table (interactions, orders) refers to several dimensions and has a date or measure; detail rows
        // pointing at it (surveys, order lines) do not make it a dimension.
        if (outgoing >= 2 && (measures >= 1 || dates >= 1) && p.Columns.Count > outgoing + 1)
            return (EntityRole.Fact, $"references {outgoing} other objects and has " + (measures >= 1 ? $"{measures} measure column(s)" : $"{dates} date column(s)") + (incoming > 0 ? $"; the {incoming} table(s) pointing at it are its detail rows" : ""));
        if (outgoing >= 2 && measures == 0 && p.Columns.Count <= outgoing + 2)
            return (EntityRole.Bridge, $"mostly made of {outgoing} keys to other objects");
        if (incoming >= 1)
            return (EntityRole.Dimension, $"referenced by {incoming} relationship(s)");
        if (p.Columns.Count <= 3 && p.RowsScanned <= 500)
            return (EntityRole.Reference, $"small lookup ({p.RowsScanned:N0} rows, {p.Columns.Count} columns)");
        // A long-format indicator table (code, period, value, breakdown): one reference and one measure, nothing points at it,
        // and no key of its own (a table with its own id and one reference, such as a survey per interaction, stays a detail table).
        if (outgoing >= 1 && measures >= 1 && !p.Columns.Any(c => c.Is(ColumnFlags.PrimaryKeyCandidate | ColumnFlags.Identifier)))
            return (EntityRole.Fact, $"{measures} measure column(s) and {outgoing} reference(s) to other objects; nothing references it");
        if (measures >= 1 && dates >= 1)
            return (EntityRole.Fact, $"{measures} measure(s) and {dates} date column(s), no known relationships");
        return (EntityRole.Dimension, "descriptive columns, no measures");
    }

    private static readonly System.Text.RegularExpressions.Regex ChangeDate = new("(modif|updat|chang|last_?edit|valid_?from|effective)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// History (SCD Type 2) is recommended for a dimension that facts refer to, that has its own key, and whose profile shows
    /// its rows are edited: a change-date column with more than one distinct value. Facts then keep reporting against the
    /// attributes as they were. Returns null when the evidence is not there.
    /// </summary>
    public static string? SuggestHistory(ObjectProfile p, EntityRole role, IReadOnlyList<string> referencingFacts)
    {
        if (role != EntityRole.Dimension || referencingFacts.Count == 0) return null;
        var key = p.Columns.FirstOrDefault(c => c.Is(ColumnFlags.PrimaryKeyCandidate) && c.Is(ColumnFlags.Identifier));
        var changed = p.Columns.FirstOrDefault(c => c.Is(ColumnFlags.Date) && ChangeDate.IsMatch(c.Name) && c.Distinct > 1);
        if (key is null || changed is null) return null;
        return $"Rows are edited: {changed.Name} has {changed.Distinct:N0}{(changed.DistinctCapped ? "+" : "")} different values ({changed.Min} to {changed.Max}), and {string.Join(", ", referencingFacts)} refer{(referencingFacts.Count == 1 ? "s" : "")} to it by {key.Name}. "
             + "With history, a changed row gets a new version instead of overwriting the old one, so facts keep the attributes as they were when they happened.";
    }

    public static (ModelStyle Style, string Reason) SuggestStyle(IReadOnlyList<ModelEntity> entities, IReadOnlyList<ModelRelationship> rels)
    {
        var live = rels.Where(r => r.Status != RelationshipStatus.Rejected).ToList();
        var facts = entities.Where(e => e.Role == EntityRole.Fact).Select(e => e.Id).ToHashSet();
        var dims = entities.Where(e => e.Role is EntityRole.Dimension or EntityRole.Reference).Select(e => e.Id).ToHashSet();
        var dimToDim = live.Count(r => dims.Contains(r.FromEntityId) && dims.Contains(r.ToEntityId));
        var factToDim = live.Count(r => facts.Contains(r.FromEntityId) && dims.Contains(r.ToEntityId));
        if (facts.Count == 0 && live.Count == 0)
            return (ModelStyle.CuratedViews, "No facts or relationships found; curated views over the sources keep them usable without restructuring.");
        if (facts.Count == 0)
            return (ModelStyle.Normalized, $"{live.Count} relationship(s) but no fact table; keep the normalized structure.");
        var topology = RelationshipTopology.Analyze(entities, live);
        if (topology.HasCycle)
            return (ModelStyle.Normalized, "The candidate graph contains a circular reference. Review its direction and grain before flattening.");
        if (topology.Groups.Count > 1 && facts.Count > 1)
            return (ModelStyle.Hybrid, $"{facts.Count} fact tables across {topology.Groups.Count} connected groups. Validate the grain of each group separately.");
        if (dimToDim > 0)
            return (ModelStyle.Snowflake, $"{factToDim} fact-to-dimension and {dimToDim} dimension-to-dimension relationship(s); flattening those dimensions would give a star.");
        if (facts.Count > 1)
        {
            var shared = live.Where(r => facts.Contains(r.FromEntityId) && dims.Contains(r.ToEntityId))
                .GroupBy(r => r.ToEntityId).Count(g => g.Select(r => r.FromEntityId).Distinct().Count() > 1);
            return (ModelStyle.Hybrid, $"{facts.Count} fact tables and {shared} dimension(s) referenced by multiple facts.");
        }
        return (ModelStyle.Star, $"One fact with {factToDim} relationship(s) to dimensions.");
    }

    public static ColumnSemantic Semantic(ColumnProfile c, bool isForeignKey) =>
        isForeignKey ? ColumnSemantic.ForeignKey
        : c.Is(ColumnFlags.Sensitive) ? ColumnSemantic.Attribute
        : c.Is(ColumnFlags.PrimaryKeyCandidate) && c.Is(ColumnFlags.Identifier) ? ColumnSemantic.Identifier
        : c.Is(ColumnFlags.Measure) ? ColumnSemantic.Measure
        : c.Is(ColumnFlags.Date) ? ColumnSemantic.Date
        : c.Type.Type == CanonicalType.Boolean ? ColumnSemantic.Flag
        : c.Is(ColumnFlags.Code) ? ColumnSemantic.Code
        : c.Is(ColumnFlags.Identifier) ? ColumnSemantic.Identifier
        : (c.MaxLength ?? 0) > 200 ? ColumnSemantic.Text
        : ColumnSemantic.Attribute;

    // A unique sample is not a uniqueness constraint. An enforced child key
    // (including a unique subset of a composite reference) bounds future fan-out.
    public static string PublishedCardinality(ModelRelationship link, DeclaredSchema? schema)
    {
        var observed = link.Evidence?.Cardinality;
        if (observed != Cardinality.OneToOne || schema == null)
            return observed?.ToString() ?? "Unknown";
        IReadOnlyList<ForeignKeyMember> members = link.JoinColumns.Count > 0
            ? link.JoinColumns : [new(link.FromColumn, link.ToColumn)];
        if (link.Evidence?.DeclaredConstraint == null && !schema.ForeignKeys.Any(f =>
                !f.Disabled && !f.Untrusted && f.Columns.SequenceEqual(members)))
            return observed.Value.ToString();
        var child = members.Select(m => m.Source).ToHashSet(StringComparer.Ordinal);
        var constrained = schema.Indexes.Where(i => !i.Disabled && (i.Primary || i.Unique || i.UniqueConstraint)
            && string.IsNullOrWhiteSpace(i.Filter)).Any(i =>
        {
            var key = i.Columns.Where(c => !c.Included).ToArray();
            return key.Length > 0 && key.All(c => c.Ordinal > 0 && child.Contains(c.Name));
        });
        return (constrained ? Cardinality.OneToOne : Cardinality.ManyToOne).ToString();
    }

    public static string? CandidateWatermark(ObjectProfile profile)
    {
        var candidates = profile.Columns.Where(c => c.NonNull > 1 && c.Nulls == 0 && c.Distinct > 1 &&
            (c.Type.Type is CanonicalType.DateTime or CanonicalType.DateTimeOffset && ChangeDate.IsMatch(c.Name) ||
             c.Type.Type is CanonicalType.Int32 or CanonicalType.Int64 && System.Text.RegularExpressions.Regex.IsMatch(
                 FriendlyName(c.Name), @"^(revision|change sequence|change version|update sequence)$",
                 System.Text.RegularExpressions.RegexOptions.IgnoreCase))).Take(2).ToList();
        return candidates.Count == 1 ? candidates[0].Name : null;
    }

    private static bool HasSignedSumEvidence(ColumnProfile c) =>
        DefaultAggregation(c, ColumnSemantic.Measure) == AggregationKind.Sum &&
        decimal.TryParse(c.Min, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var low) && low < 0 &&
        decimal.TryParse(c.Max, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var high) && high > 0;

    // A reviewed exact event grain can exist without any dimension tables.
    // Preserve a submitted SUM only. Never infer one from signed values alone.
    public static bool PreserveReviewedFlow(ModelEntity entity, ObjectProfile profile, ModelColumn field, ColumnProfile observed)
    {
        if (!entity.GrainReviewed || entity.Role != EntityRole.Fact || entity.FactPattern != null ||
            field.Semantic != ColumnSemantic.Measure || field.Aggregation != AggregationKind.Sum ||
            field.MeasurementContext != null || field.AiSemantic != ColumnSemantic.Measure ||
            field.AiAggregation is not AggregationKind.None || field.SourceName != observed.Name ||
            !profile.IsComplete || observed.Type.Type != CanonicalType.Decimal ||
            observed.NonNull != profile.RowsScanned || observed.NonNull < 3 ||
            !HasSignedSumEvidence(observed) || profile.DeclaredSchema is not {} schema)
            return false;
        var key = schema.PrimaryColumns();
        return key.Count == 1 && key[0] == entity.Grain && key[0] != observed.Name &&
            !schema.ForeignKeys.Any(f => f.Columns.Any(m => m.Source == observed.Name)) &&
            entity.Columns.Any(c => c.Include && c.Semantic == ColumnSemantic.Date) &&
            entity.Columns.All(c => c.MeasurementContext == null || c.Include);
    }

    public static bool HasSignedPostingEvidence(ModelEntity entity, ObjectProfile profile, ColumnProfile column)
    {
        // Restrict the default to signed monetary flows at a declared transaction grain.
        // Rates, prices, balances, periodic snapshots and reviewed choices keep their own aggregation.
        if (entity.Role != EntityRole.Fact || entity.FactPattern?.Contains("snapshot", StringComparison.OrdinalIgnoreCase) == true ||
            profile.DeclaredSchema?.PrimaryColumns().Count is not > 0 ||
            !profile.DeclaredSchema.ForeignKeys.Any(f => !f.Disabled && !f.Untrusted) ||
            !column.Is(ColumnFlags.Measure) || !HasSignedSumEvidence(column))
            return false;
        return CurrencyCodeHint(column, ColumnSemantic.Measure) is not null ||
            (HasMonetaryLabel(column, FriendlyName(column.Name).Split(' ')) && entity.Columns.Any(c => c.Include && c.MeasurementContext == "Currency"));
    }

    // A sampled unique string is not sufficient evidence for changing a key. This path
    // needs an independently proven grain and only offers a manual, per-column choice.
    public static bool ReviewableLabel(ModelColumn column, ColumnProfile observed, ObjectProfile profile,
        bool separateVerifiedKey, bool participatesInKey)
    {
        if (participatesInKey || !separateVerifiedKey || !profile.IsComplete || column.SemanticReviewed ||
            column.AiConfidence is not >= .90 || column.AiSemantic is not (ColumnSemantic.Attribute or ColumnSemantic.Text) ||
            column.MeasurementContext != null || observed.Type.Type != CanonicalType.String ||
            observed.Is(ColumnFlags.Sensitive) || observed.NonNull < 2 || observed.TopValues.Count < 2 ||
            observed.Name != column.SourceName || observed.TopValues.Any(v=>!v.Value.Any(char.IsLetter))) return false;
        var suffix = FriendlyName(observed.Name).Split(' ',StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return suffix?.ToLowerInvariant() is "title" or "caption" or "label" or "description" or "name";
    }

    // The profiler counts trimmed values. A complete set of singletons proves
    // no two original labels collapse. Never infer safety from a top-five sample.
    public static bool SafeUniqueLabel(ColumnProfile c, ObjectProfile profile)
    {
        var schema=profile.DeclaredSchema;
        if(!profile.IsComplete || schema==null || schema.PrimaryColumns().Count==0 ||
            schema.PrimaryColumns().Contains(c.Name) || c.NonNull<3 || c.NonNull!=profile.RowsScanned ||
            c.PaddedTextRows==0 || c.BlankTextRows!=0 || c.TopValues.Count!=c.NonNull ||
            c.Is(ColumnFlags.Sensitive) || c.Type.Type!=CanonicalType.String ||
            schema.Indexes.Any(i=>i.Unique && i.Columns.Any(k=>k.Name==c.Name && !k.Included)) ||
            schema.ForeignKeys.Any(f=>f.Columns.Any(k=>k.Source==c.Name))) return false;
        var words=FriendlyName(c.Name).Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(words.Any(w=>new[]{"login","user","account","code","key","id","file","host","domain","system","machine"}.Contains(w,StringComparer.OrdinalIgnoreCase)))
            return false;
        return c.TopValues.All(v=>v.Count==1 && v.Value.Length>=3 && v.Value.All(char.IsLetter) &&
            !v.Value.All(char.IsUpper)) &&
            c.TopValues.Select(v=>v.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count()==c.NonNull;
    }

    public static bool HasDescriptiveTextEvidence(ColumnProfile column, DeclaredSchema? schema)
    {
        if (schema is null || schema.PrimaryColumns().Count == 0 || column.Type.Type != CanonicalType.String ||
            schema.Indexes.Any(i=>i.Unique && i.Columns.Any(k=>k.Name==column.Name && !k.Included))) return false;
        var words = FriendlyName(column.Name).Split(' ',StringSplitOptions.RemoveEmptyEntries);
        // Unique labels in a small sample are still key candidates, but not necessarily identifiers.
        if (words.LastOrDefault()?.Equals("Name", StringComparison.OrdinalIgnoreCase) == true || words.LastOrDefault()?.Equals("Label", StringComparison.OrdinalIgnoreCase) == true)
        {
            if (column.Is(ColumnFlags.Sensitive) || schema.PrimaryColumns().Contains(column.Name) ||
                schema.ForeignKeys.Any(f => f.Columns.Any(k => k.Source == column.Name))) return false;
            return column.TopValues.Count(v => v.Value.Trim().Any(char.IsWhiteSpace)) >= 2;
        }
        return words.Any(word=>word.Equals("Description",StringComparison.OrdinalIgnoreCase) || word.Equals("Caption",StringComparison.OrdinalIgnoreCase) ||
            word.Equals("Notes",StringComparison.OrdinalIgnoreCase) || word.Equals("Title",StringComparison.OrdinalIgnoreCase)) &&
            column.TopValues.Any(value=>value.Value.Trim().Any(char.IsWhiteSpace));
    }
    // ICU/NLS supplies the locale's ISO currency catalog on both supported operating systems.
    // In invariant-globalization deployments there may be no regional data, so abstain.
    private static readonly Lazy<HashSet<string>> CurrencyCodes = new(() =>
    {
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in System.Globalization.CultureInfo.GetCultures(System.Globalization.CultureTypes.SpecificCultures))
        {
            if (culture.Name.Length == 0) continue;
            try
            {
                var code = new System.Globalization.RegionInfo(culture.Name).ISOCurrencySymbol;
                if (code.Length == 3 && code != "XXX") codes.Add(code);
            }
            catch (ArgumentException) { /* Supplemental cultures can lack installed regional data. */ }
        }
        return codes;
    });

    private static bool HasMonetaryLabel(ColumnProfile column, string[] words) =>
        column.SourceType?.Contains("money", StringComparison.OrdinalIgnoreCase) == true ||
        words.Any(w => w.ToLowerInvariant() is "amount" or "price" or "cost" or "fee" or "salary" or "revenue" or "tax" or "balance" or "premium");

    public static string? CurrencyCodeHint(ColumnProfile? evidence, ColumnSemantic role)
    {
        if (role != ColumnSemantic.Measure || evidence is null || evidence.NonNull == 0 ||
            evidence.Type.Type is not (CanonicalType.Decimal or CanonicalType.Double or CanonicalType.Int32 or CanonicalType.Int64))
            return null;
        var words = FriendlyName(evidence.Name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return null;
        // Codes such as ALL and TRY can also be ordinary words. Require monetary context.
        if (!HasMonetaryLabel(evidence, words)) return null;
        var matches = words.Where(CurrencyCodes.Value.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return matches.Count == 1 && (CurrencyCodes.Value.Contains(words[0]) || CurrencyCodes.Value.Contains(words[^1]))
            ? matches[0].ToUpperInvariant() : null;
    }

    public static string? MeasurementContext(ColumnProfile c)
    {
        if (c.Type.Type != CanonicalType.String || c.NonNull == 0) return null;
        var words = FriendlyName(c.Name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Contains("Currency", StringComparer.OrdinalIgnoreCase) || words.Contains("CCY", StringComparer.OrdinalIgnoreCase))
            return "Currency";
        if (words.Contains("Unit", StringComparer.OrdinalIgnoreCase) || words.Contains("UOM", StringComparer.OrdinalIgnoreCase))
            return "Unit";
        return null;
    }

    public static bool SupportedFlow(ModelEntity entity,ObjectProfile profile,ModelColumn column,ColumnProfile c)
    {
        // Unique event values are not identifiers when key and grain evidence is independent.
        var tokens = FriendlyName(c.Name).ToLowerInvariant().Split(' ',StringSplitOptions.RemoveEmptyEntries);
        var contexts = profile.Columns.Where(x => MeasurementContext(x) != null).ToArray();
        var money = tokens is ["amount", "paid" or "received" or "billed" or "collected" or "given" or "refunded"];
        var physical = tokens is ["hours" or "minutes" or "seconds" or "units" or "quantity" or "weight" or "volume" or "duration" or "count",
            "worked" or "billed" or "shipped" or "received" or "delivered" or "sold" or "processed" or "elapsed" or "spent"];
        var fractional = c.Type.Type==CanonicalType.Decimal && column.Semantic==ColumnSemantic.Measure &&
            (column.AiAggregation==AggregationKind.Sum || column.AiConfidence>=.95) && c.Distinct>0 &&
            (physical || money) && contexts.All(x => x.NonNull==profile.RowsScanned && x.Distinct==1 &&
                entity.Columns.Any(f => f.Include && f.SourceName==x.Name && f.MeasurementContext==MeasurementContext(x))) &&
            (!money || contexts.Count(x => MeasurementContext(x)=="Currency")==1);
        // An omitted model aggregation is not a veto of a documented monetary flow.
        if(entity.Role!=EntityRole.Fact || entity.FactPattern!=null || column.SemanticReviewed ||
            column.AggregationReviewed || column.AiSemantic!=ColumnSemantic.Measure || column.AiConfidence is not >=.90 ||
            column.MeasurementContext!=null ||
            (column.Aggregation!=AggregationKind.Sum && !(column.Aggregation==AggregationKind.None &&
                (column.Semantic==ColumnSemantic.Attribute || (column.Semantic==ColumnSemantic.Measure && column.AiAggregation is AggregationKind.Sum or AggregationKind.None)) && (fractional || c.Type.Type is CanonicalType.Int32 or CanonicalType.Int64) &&
                column.AiAggregation is AggregationKind.Sum or AggregationKind.None)) ||
            !profile.IsComplete || profile.DeclaredSchema?.PrimaryColumns().Count is not >0 ||
            !entity.Columns.Any(x=>x.Semantic==ColumnSemantic.Date && x.Include) ||
            c.Type.Type is not (CanonicalType.Decimal or CanonicalType.Int32 or CanonicalType.Int64) || DefaultAggregation(c,ColumnSemantic.Measure)!=AggregationKind.Sum)
            return false;
        var words=FriendlyName(c.Name).Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if (!fractional && c.Type.Type==CanonicalType.Decimal && words.Any(w=>CurrencyCodes.Value.Contains(w)) &&
            (HasMonetaryLabel(c,words) || HasSignedSumEvidence(c))) return true;
        // Preserve an existing SUM for complete transaction flows when AI omitted
        // its function. Never promote an average or override an explicit decision.
        if (c.NonNull!=profile.RowsScanned || c.NonNull<3 ||
            profile.DeclaredSchema.PrimaryColumns().Contains(c.Name) ||
            profile.DeclaredSchema.ForeignKeys.Any(k=>k.Columns.Any(m=>m.Source==c.Name)) ||
            // The compiler always includes every context column in GROUP BY. Unknown
            // or missing context cannot provide the same guarantee.
            entity.Columns.Where(x=>x.MeasurementContext!=null).Any(x=>!x.Include ||
                profile.Columns.SingleOrDefault(field=>field.Name==x.SourceName) is not {} context ||
                context.NonNull!=profile.RowsScanned || MeasurementContext(context)!=x.MeasurementContext) ||
            !fractional && !entity.Columns.Any(x=>x.Include && x.Semantic==ColumnSemantic.ForeignKey)) return false;
        if (fractional) return true;
        var terms=words.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A counted event can be named for the thing sold rather than "units".
        // Require transaction evidence above and a repeated, non-key count.
        if(c.Type.Type is CanonicalType.Int32 or CanonicalType.Int64 &&
            (column.AiAggregation==AggregationKind.Sum || (column.AiAggregation==AggregationKind.None && column.AiConfidence>=.95 &&
             entity.Columns.Any(x=>x.Include && x.Semantic==ColumnSemantic.Measure && x.Aggregation==AggregationKind.Sum && x.SourceName!=c.Name))) &&
            c.Distinct>0 && c.Distinct<c.NonNull && words.Length==2 &&
            (words[0].EndsWith("s",StringComparison.OrdinalIgnoreCase) || terms.Contains("count")) &&
            !terms.Overlaps(["status","class","process","address","series","days","years","months","weeks","business","basis","cumulative","distinct"]) &&
            new[]{"sold","received","shipped","delivered","refunded","processed"}.Contains(words[1],StringComparer.OrdinalIgnoreCase))
            return true;
        if(c.Type.Type!=CanonicalType.Decimal && !terms.Overlaps(["quantity","units","hours"])) return false;
        return !terms.Overlaps(["forecast","budget","target","limit","remaining","outstanding","estimated","ytd","mtd"]) &&
            (terms.Contains("revenue") || (terms.Overlaps(["amount","quantity","units","hours"]) &&
              terms.Overlaps(["paid","received","billed","sold","shipped","worked","collected","refunded","delivered"])));
    }

    public static AggregationKind DefaultAggregation(ColumnProfile c, ColumnSemantic s) => s switch
    {
        ColumnSemantic.Measure when System.Text.RegularExpressions.Regex.IsMatch(FriendlyName(c.Name),
            @"\b(per|unit\s*(?:cost|fee|charge|value|amount)|(?:cost|fee|charge)\s*per\s*\w+|rate|ratio|percent|percentage|pct|balance|weighted|distinct|ytd|mtd|qtd|cumulative|snapshot|margin|yield|index|median|percentile|stock|opening|closing)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) => AggregationKind.None,
        ColumnSemantic.Measure when System.Text.RegularExpressions.Regex.IsMatch(FriendlyName(c.Name),
            @"\b(price|avg|average|score|age)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) => AggregationKind.Avg,
        ColumnSemantic.Measure => AggregationKind.Sum,
        ColumnSemantic.Identifier => AggregationKind.CountDistinct,
        _ => AggregationKind.None
    };

    /// <summary>"customer_first_name" → "Customer First Name"; source names are kept on the column.</summary>
    public static string FriendlyName(string source)
    {
        var s = source;
        var dot = s.LastIndexOf('.');
        if (s.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) s = s[..dot];
        else if (dot > 0) s = s[(dot + 1)..];
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (ch is '_' or '-' or '.') { sb.Append(' '); continue; }
            if (i > 0 && char.IsUpper(ch) && char.IsLower(s[i - 1])) sb.Append(' ');
            sb.Append(ch);
        }
        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Length <= 3 && w.ToUpperInvariant() == w ? w : char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant());
        return string.Join(" ", words);
    }
}
