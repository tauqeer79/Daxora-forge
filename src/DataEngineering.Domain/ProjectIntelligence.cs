namespace DataEngineering.Domain;

// Project Intelligence: findings about a project's pipelines, built only from recorded facts (runs, logs, drift,
// profiles, models, quality results, costs), with typed improvement plans that go through preview, test, compare,
// approval, apply and verification. Nothing here is learned or generated: every sentence is a template filled with
// measured values, so it can be checked and translated.

/// <summary>A sentence as an English template ({0}, {1}…) and its values, so screens can show it in any language.</summary>
public sealed class Phrase
{
    public string Format { get; set; } = "";
    public List<string> Args { get; set; } = [];

    public Phrase() { }
    public Phrase(string format, params object?[] args)
    {
        Format = format;
        Args = args.Select(a => a switch
        {
            null => "",
            IFormattable f => f.ToString(a is double or float or decimal ? "N1" : a is long or int ? "N0" : null, System.Globalization.CultureInfo.InvariantCulture),
            _ => a.ToString() ?? "",
        }).ToList();
    }

    /// <summary>The English sentence.</summary>
    public override string ToString() => Args.Count == 0 ? Format : string.Format(System.Globalization.CultureInfo.InvariantCulture, Format, Args.Cast<object>().ToArray());
    public bool IsEmpty => Format.Length == 0;
}

public enum FindingKind
{
    RepeatedFailure,
    SchemaDrift,
    Stale,
    SlowerRuns,
    SlowerWrites,
    UnusualVolume,
    MoreRejects,
    FrequentRetries,
    QualityDrop,
    RecurringRuleFailure,
    PerformanceAdvice,
    MissingQualityChecks,
    KeyIntegrity,
    ModelOrphans,
    FailureCost,
    AgentWait,
    NewSource,
}

/// <summary>Confirmed: a recorded fact (a failure, a drift event, a missed freshness target). Possible: a deviation from the pipeline's own history that may be normal.</summary>
public enum FindingCertainty { Confirmed, Possible }

/// <summary>Problem: something is broken or wrong now. Improvement: works, but measurably could be better. Information: worth knowing.</summary>
public enum FindingCategory { Problem, Improvement, Information }

public enum FindingSeverity { High, Medium, Low }

public enum FindingStatus { New, UnderReview, Acknowledged, Applied, Dismissed, Resolved }

public enum FindingConfidence { High, Medium, Low }

/// <summary>One measured value a finding rests on, with where it was read (a run, a profile, a drift event…).</summary>
public sealed class FindingEvidence
{
    public Phrase Label { get; set; } = new();
    public string Value { get; set; } = "";
    /// <summary>A link inside the app to the record the value came from (/runs/{id}, /profiles/…); blank when it is a count over several.</summary>
    public string Link { get; set; } = "";
    public DateTimeOffset? At { get; set; }
}

public sealed class FindingStatusChange
{
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string By { get; set; } = "";
    public FindingStatus? From { get; set; }
    public FindingStatus To { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>The typed changes an improvement plan can make. Each is applied by code, never by generated code.</summary>
public enum ImprovementActionKind
{
    /// <summary>A pipeline advisor change (filter earlier, exclude columns, run in the database, remove a step, reuse a column, incremental).</summary>
    Advice,
    /// <summary>A one-click fix the run fixer proposes for a failed run (rename mapping, widen text, upsert, de-duplicate, quarantine…).</summary>
    RunFix,
    /// <summary>Adds quality rules (not null and unique) on the destination key columns.</summary>
    AddKeyChecks,
}

public sealed class ImprovementAction
{
    public ImprovementActionKind Kind { get; set; }
    public Guid PipelineId { get; set; }
    /// <summary>Advice id, or run fix id.</summary>
    public string Ref { get; set; } = "";
    /// <summary>The failed run a RunFix is for.</summary>
    public Guid? RunId { get; set; }
    public List<string> Columns { get; set; } = [];
    /// <summary>What the change does, in words (shown before anything is applied).</summary>
    public Phrase Change { get; set; } = new();
}

public sealed class Finding
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Guid? PipelineId { get; set; }
    public string PipelineName { get; set; } = "";
    /// <summary>Stable identity of the same problem across investigations: kind + pipeline + what it is about.</summary>
    public string Signature { get; set; } = "";
    public FindingKind Kind { get; set; }
    public FindingCategory Category { get; set; }
    public FindingCertainty Certainty { get; set; }
    public FindingSeverity Severity { get; set; }
    public FindingConfidence Confidence { get; set; }
    public Phrase ConfidenceReason { get; set; } = new();
    public Phrase Title { get; set; } = new();
    /// <summary>What was discovered, in one or two sentences.</summary>
    public Phrase Discovery { get; set; } = new();
    public List<FindingEvidence> Evidence { get; set; } = [];
    /// <summary>Why it matters to the people who use the data, from recorded facts (downstream pipelines, freshness, failed time). Empty when none is known.</summary>
    public List<Phrase> Impact { get; set; } = [];
    public Phrase Recommendation { get; set; } = new();
    /// <summary>What should change if the recommendation is applied. Estimated: worded as an expectation, checked after the first run.</summary>
    public Phrase ExpectedOutcome { get; set; } = new();
    /// <summary>A typed change that carries out the recommendation; null when the recommendation needs a person (for example, fix the source system).</summary>
    public ImprovementAction? Action { get; set; }
    /// <summary>Where to act when there is no typed change (a run, the pipeline, the drift page).</summary>
    public string Link { get; set; } = "";
    public FindingStatus Status { get; set; } = FindingStatus.New;
    public List<FindingStatusChange> History { get; set; } = [];
    public DateTimeOffset FirstSeenAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>How many investigations found it (a reopened finding keeps counting).</summary>
    public int Occurrences { get; set; } = 1;
    /// <summary>A hash of the evidence values: a finding whose evidence did not change is not reported again.</summary>
    public string EvidenceHash { get; set; } = "";
    /// <summary>When people were told about this occurrence; null until then. Reset when a resolved finding comes back.</summary>
    public DateTimeOffset? NotifiedAt { get; set; }
    public Guid? PlanId { get; set; }

    public bool IsOpen => Status is FindingStatus.New or FindingStatus.UnderReview or FindingStatus.Acknowledged or FindingStatus.Applied;
}

public enum PlanStepKind { Preview, Test, Compare, Validate, Approve, Apply, Monitor, Verify, Rollback }

public enum PlanStepState { Pending, Passed, Failed, Skipped, Waiting }

public sealed class PlanStep
{
    public PlanStepKind Kind { get; set; }
    public PlanStepState State { get; set; } = PlanStepState.Pending;
    public DateTimeOffset? At { get; set; }
    public string By { get; set; } = "";
    public List<Phrase> Notes { get; set; } = [];
}

public enum PlanState { Draft, Tested, AwaitingApproval, Applied, Verified, VerificationFailed, RolledBack, Abandoned }

/// <summary>A measured value before a change and after it, with the estimate (if any) kept separately.</summary>
public sealed class PlanMeasure
{
    public Phrase Label { get; set; } = new();
    public string Before { get; set; } = "";
    public string Estimated { get; set; } = "";
    public string Actual { get; set; } = "";
}

/// <summary>
/// One improvement on its way from a finding to production: the typed action, the version it starts from and the one it
/// creates, every step with who did it and when, and the before / estimated / actual figures.
/// </summary>
public sealed class ImprovementPlan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FindingId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid PipelineId { get; set; }
    public string PipelineName { get; set; } = "";
    public ImprovementAction Action { get; set; } = new();
    public PlanState State { get; set; } = PlanState.Draft;
    public int FromVersion { get; set; }
    public int? ToVersion { get; set; }
    /// <summary>The version that was deployed when the change was applied (rollback target).</summary>
    public int? DeployedBefore { get; set; }
    public List<PlanStep> Steps { get; set; } = [];
    public List<Phrase> DesignChanges { get; set; } = [];
    /// <summary>True when the test showed output columns removed or retyped and something downstream reads the destination.</summary>
    public bool Breaking { get; set; }
    public List<PlanMeasure> Measures { get; set; } = [];
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? ApprovedBy { get; set; }
    public Guid? VerifiedRunId { get; set; }
}

/// <summary>One analysis of a project: why it ran, what it looked at, what it found.</summary>
public sealed class Investigation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string By { get; set; } = "";
    public List<Phrase> Triggers { get; set; } = [];
    public int PipelinesChecked { get; set; }
    public int PipelinesUnchanged { get; set; }
    public int Created { get; set; }
    public int Reopened { get; set; }
    public int Updated { get; set; }
    public int Resolved { get; set; }
    public double Seconds { get; set; }
    /// <summary>Per pipeline: the facts last analysed (latest finished run, version, drift and profile ids). Unchanged pipelines are skipped.</summary>
    public Dictionary<string, string> Fingerprints { get; set; } = [];
    /// <summary>Project-wide facts last analysed (connections, models, agents).</summary>
    public string ProjectFingerprint { get; set; } = "";
}
