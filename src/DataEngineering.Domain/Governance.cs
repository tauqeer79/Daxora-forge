namespace DataEngineering.Domain;

// ------------------------------------------------------------------ data quality

public enum QualityRuleKind { NotNull, Unique, Range, Pattern, AllowedValues, Expression, RowCount, Freshness, DataType, ReferenceExists, RowCountVariance, SqlCheck }

/// <summary>
/// What happens to rows that break a rule. Warn records and loads them; Reject drops them and loads the rest;
/// Quarantine drops them and writes them, with the reason, to a quarantine file on the agent; Fail stops the load
/// before the target commits. Reject and Quarantine apply to row-level rules only.
/// </summary>
public enum QualitySeverity { Warn, Fail, Reject, Quarantine }

/// <summary>A check on the rows a pipeline is about to write (after every step). Part of the compiled package.</summary>
public sealed class QualityRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public bool PreserveKeyText { get; set; }
    public QualityRuleKind Kind { get; set; } = QualityRuleKind.NotNull;
    public bool Enabled { get; set; } = true;
    public QualitySeverity Severity { get; set; } = QualitySeverity.Warn;
    /// <summary>Columns checked (NotNull, Range, Pattern, AllowedValues, Freshness use the first; Unique uses all, as one key).</summary>
    public List<string> Columns { get; set; } = [];
    /// <summary>Range bounds (inclusive) or RowCount bounds. Text in invariant format; blank means open.</summary>
    public string? Min { get; set; }
    public string? Max { get; set; }
    /// <summary>.NET regular expression that the whole text value must match.</summary>
    public string? Pattern { get; set; }
    public List<string> Values { get; set; } = [];
    /// <summary>Boolean expression every row must satisfy (same language as Filter steps).</summary>
    public string? Expression { get; set; }
    /// <summary>Freshness: the newest value of the column must be within this many hours of the run.</summary>
    public double? MaxAgeHours { get; set; }
    /// <summary>Share of rows allowed to fail before the rule counts as breached (0 = none).
    /// RowCountVariance: the allowed change against the previous successful run, in percent.</summary>
    public double TolerancePercent { get; set; }
    /// <summary>DataType: the type every non-empty value must convert to (e.g. text that must hold dates).</summary>
    public ColumnType? ExpectedType { get; set; }
    /// <summary>ReferenceExists: the object whose column must contain each value (foreign-key integrity);
    /// SqlCheck: the connection the query runs on.</summary>
    public OtherSource? Reference { get; set; }
    public string? ReferenceColumn { get; set; }
    public List<string> ReferenceColumns { get; set; } = [];
    public IReadOnlyList<string> ReferencedKey() => ReferenceColumns.Count > 0 ? ReferenceColumns : ReferenceColumn is { Length: > 0 } c ? [c] : [];
    /// <summary>SqlCheck: a read-only SELECT written by a person (never generated) returning one number, checked against Min/Max.</summary>
    public string? Query { get; set; }

    public string Describe()
    {
        var c = string.Join(", ", Columns);
        return Kind switch
        {
            QualityRuleKind.NotNull => $"{c} is never empty",
            QualityRuleKind.Unique => $"{c} is unique",
            QualityRuleKind.Range => $"{c} between {Min ?? "−∞"} and {Max ?? "+∞"}",
            QualityRuleKind.Pattern => $"{c} matches {Pattern}",
            QualityRuleKind.AllowedValues => $"{c} in ({string.Join(", ", Values.Take(6))}{(Values.Count > 6 ? ", …" : "")})",
            QualityRuleKind.Expression => Expression ?? "",
            QualityRuleKind.RowCount => $"row count between {Min ?? "0"} and {Max ?? "∞"}",
            QualityRuleKind.Freshness => $"newest {c} within {MaxAgeHours:0.##} h",
            QualityRuleKind.DataType => $"{c} converts to {ExpectedType}",
            QualityRuleKind.ReferenceExists => $"{c} exists in {Reference?.ObjectPath}.({string.Join(", ", ReferencedKey())})",
            QualityRuleKind.RowCountVariance => $"row count within ±{TolerancePercent:0.##}% of the previous run",
            QualityRuleKind.SqlCheck => $"SQL check on {Reference?.ConnectionName} between {Min ?? "−∞"} and {Max ?? "+∞"}",
            _ => Kind.ToString(),
        };
    }
}

public sealed class QualityResult
{
    public string RuleId { get; set; } = "";
    public string Name { get; set; } = "";
    public QualityRuleKind Kind { get; set; }
    public QualitySeverity Severity { get; set; }
    public long Checked { get; set; }
    public long Failed { get; set; }
    public double FailedPercent => Checked == 0 ? 0 : 100.0 * Failed / Checked;
    public bool Passed { get; set; }
    public string Detail { get; set; } = "";
    public List<string> Samples { get; set; } = [];
}

// ------------------------------------------------------------------ schema drift

/// <summary>What a pipeline does when its source schema changed since the design was compiled.</summary>
public enum DriftPolicy
{
    /// <summary>Fail when a mapped column is gone or changed type; added or unmapped changes only warn.</summary>
    FailOnBreaking,
    /// <summary>Fail on any difference, including new columns.</summary>
    FailOnAnyChange,
    /// <summary>Record and warn; a removed mapped column still fails because the run cannot read it.</summary>
    WarnOnly,
}

public enum SchemaChangeKind { Added, Removed, TypeChanged, NullabilityChanged, LengthChanged, ObjectRemoved }

public sealed class SchemaChange
{
    public SchemaChangeKind Kind { get; set; }
    public string Column { get; set; } = "";
    public string Expected { get; set; } = "";
    public string Actual { get; set; } = "";
    /// <summary>The change affects a column the pipeline reads.</summary>
    public bool Mapped { get; set; }
    /// <summary>The column is part of the pipeline's business key.</summary>
    public bool Key { get; set; }
    /// <summary>Removed, retyped, a key that became nullable, a longer text that may truncate, or the whole object gone.</summary>
    public bool Breaking => Kind == SchemaChangeKind.ObjectRemoved
        || Mapped && (Kind is SchemaChangeKind.Removed or SchemaChangeKind.TypeChanged || Kind == SchemaChangeKind.NullabilityChanged && Key || Kind == SchemaChangeKind.LengthChanged && Grew);
    public bool Grew => int.TryParse(Expected, out var e) && (Actual == "max" || int.TryParse(Actual, out var a) && a > e);

    public override string ToString() => Kind switch
    {
        SchemaChangeKind.Added => $"new column {Column} ({Actual})",
        SchemaChangeKind.Removed => $"{(Key ? "key column " : "")}{Column} removed{(Mapped ? " (mapped)" : "")}",
        SchemaChangeKind.NullabilityChanged => $"{(Key ? "key column " : "")}{Column} now allows NULLs{(Mapped ? " (mapped)" : "")}",
        SchemaChangeKind.LengthChanged => $"{Column} length {Expected} → {Actual}{(Mapped ? " (mapped)" : "")}",
        SchemaChangeKind.ObjectRemoved => $"source object {Column} no longer exists",
        _ => $"{Column} changed type {Expected} → {Actual}{(Mapped ? " (mapped)" : "")}",
    };
}

public sealed class SchemaDriftEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PipelineId { get; set; }
    public string PipelineName { get; set; } = "";
    public int Version { get; set; }
    public Guid? RunId { get; set; }
    public string ConnectionName { get; set; } = "";
    public string ObjectPath { get; set; } = "";
    public DateTimeOffset DetectedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>"Run" (found by the agent) or "Check" (found by a check from the web).</summary>
    public string DetectedBy { get; set; } = "Run";
    public List<SchemaChange> Changes { get; set; } = [];
    public bool StoppedRun { get; set; }
    /// <summary>The same unacknowledged change seen again updates this event instead of creating another.</summary>
    public int Occurrences { get; set; } = 1;
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.UtcNow;
    public string Signature => string.Join("|", Changes.Select(c => $"{c.Kind}:{c.Column}:{c.Actual}").Order());
    public bool Acknowledged { get; set; }
    public string AcknowledgedBy { get; set; } = "";
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public string Note { get; set; } = "";
}

// ------------------------------------------------------------------ catalog

public enum DataClassification { Unclassified, Public, Internal, Confidential, Restricted }

public sealed class CatalogColumn
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    /// <summary>Explicit sensitivity; null means "use the profiler's finding".</summary>
    public bool? Sensitive { get; set; }
}

/// <summary>Business metadata for one table, view, sheet or file. Technical facts come from profiles and pipelines.</summary>
public sealed class CatalogEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConnectionId { get; set; }
    public string ObjectPath { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Description { get; set; } = "";
    public string Owner { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public DataClassification Classification { get; set; }
    public bool Certified { get; set; }
    public string CertifiedBy { get; set; } = "";
    public List<CatalogColumn> Columns { get; set; } = [];
    public DateTimeOffset? LastScannedAt { get; set; }
    public List<string> ScannedColumns { get; set; } = [];
    /// <summary>Row count reported by the source at the last scan (metadata, may lag).</summary>
    public long? ScannedRows { get; set; }
    /// <summary>AI-drafted descriptions awaiting approval; never shown as the description until approved.</summary>
    public string? DraftDescription { get; set; }
    public List<CatalogColumn> DraftColumns { get; set; } = [];
    public string DraftBy { get; set; } = "";
    public DateTimeOffset? DraftAt { get; set; }
    public string UpdatedBy { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}


/// <summary>Display names for classifications under the organisation's scheme.</summary>
public static class ClassificationLabels
{
    public static readonly string[] Schemes = ["Standard", "DubaiData"];
    public static string Label(DataClassification c, string? scheme) => scheme == "DubaiData"
        ? c switch { DataClassification.Public => "Open", DataClassification.Internal => "Shared", DataClassification.Confidential => "Confidential", DataClassification.Restricted => "Secret", _ => "Unclassified" }
        : c.ToString();
}

/// <summary>UAE PDPL-style categories of personal data, from the column name.</summary>
public static class PersonalData
{
    public static string Category(string column)
    {
        var n = column.ToLowerInvariant().Replace("_", " ").Replace("-", " ");
        bool Has(params string[] w) => w.Any(n.Contains);
        if (Has("password", "pwd", "secret")) return "Credentials";
        if (Has("iban", "card", "salary", "wage", "account no", "account number", "tax")) return "Financial";
        if (Has("emirates id", "emiratesid", "national id", "passport", "ssn", "license", "licence", "dob", "birth", "eid")) return "Identity document";
        if (Has("email", "e mail", "phone", "mobile", "address", "contact", "makani")) return "Contact";
        if (Has("name")) return "Name";
        if (Has("health", "medical", "religion", "ethnic", "biometric")) return "Sensitive (special category)";
        return "Personal";
    }
}
