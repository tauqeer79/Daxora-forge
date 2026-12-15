namespace DataEngineering.Domain;

/// <summary>Runs a pipeline's deployed version on a cron schedule in a time zone. Never overlaps with an active run.</summary>
public sealed class PipelineSchedule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PipelineId { get; set; }
    public string PipelineName { get; set; } = "";
    /// <summary>Five fields: minute hour day-of-month month day-of-week.</summary>
    public string Cron { get; set; } = "0 2 * * *";
    public string TimeZone { get; set; } = "Asia/Dubai";
    public bool Enabled { get; set; } = true;
    public string Note { get; set; } = "";
    public DateTimeOffset? NextRunAt { get; set; }
    public DateTimeOffset? LastFiredAt { get; set; }
    public Guid? LastRunId { get; set; }
    /// <summary>What happened the last time it was due: "Queued run …", or why it was skipped.</summary>
    public string LastOutcome { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum DeploymentKind { Deploy, Rollback, Import }

/// <summary>One change of the deployed version of a pipeline in this environment. Append-only history.</summary>
public sealed class Deployment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PipelineId { get; set; }
    public string PipelineName { get; set; } = "";
    public int Version { get; set; }
    public int? PreviousVersion { get; set; }
    public string Sha256 { get; set; } = "";
    public DeploymentKind Kind { get; set; }
    public string Environment { get; set; } = "";
    public string By { get; set; } = "";
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public string Note { get; set; } = "";
}

public enum NotificationKind { RunFailed, RunSucceeded, AgentOffline, Test, SchemaDrift, QualityBreach, Scenario, Stale, DailySummary, DashboardDigest, RunReport, Model, RunRecovered }

/// <summary>An alert the platform tried to send, with the outcome.</summary>
public sealed class NotificationRecord
{
    /// <summary>The owning project's scope when the notification was issued. Older entries may only carry a run reference.</summary>
    public bool ScopeRecorded { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public NotificationKind Kind { get; set; }
    public string Subject { get; set; } = "";
    public string Recipients { get; set; } = "";
    public bool Sent { get; set; }
    public string Error { get; set; } = "";
    public Guid? RunId { get; set; }
    public string Target { get; set; } = "";
}

/// <summary>A credential that lets an external system (another scheduler, an event, a script) start one pipeline.</summary>
public sealed class TriggerToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PipelineId { get; set; }
    public string Name { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public string Hint { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastUsedAt { get; set; }
    public bool Revoked { get; set; }
}

/// <summary>When a scenario step runs, judged on the previous step's run.</summary>
public enum ScenarioCondition
{
    /// <summary>Previous step succeeded.</summary>
    AfterSuccess,
    /// <summary>Previous step succeeded and no data-quality rule was breached (warnings included).</summary>
    AfterCleanQuality,
    /// <summary>Run regardless of how the previous step ended.</summary>
    Always
}

public enum ScenarioAlert { Never, OnFailure, Always }

public enum ScenarioStatus { Idle, Running, Succeeded, Failed, Stopped }

public sealed class ScenarioStep
{
    public int? ApprovedVersion { get; set; }
    public Guid PipelineId { get; set; }
    public string PipelineName { get; set; } = "";
    public ScenarioCondition Condition { get; set; } = ScenarioCondition.AfterSuccess;
    /// <summary>Starts together with the step before it (an independent branch); the next sequential step waits for the whole group.</summary>
    public bool WithPrevious { get; set; }
}

public sealed class ScenarioStepResult
{
    public int Index { get; set; }
    public string Pipeline { get; set; } = "";
    public Guid? RunId { get; set; }
    public string Outcome { get; set; } = "";
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>One execution of a scenario: which steps ran and how each ended.</summary>
public sealed class ScenarioExecution
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Trigger { get; set; } = "";
    /// <summary>Started by the schedule: steps run deployed versions only.</summary>
    public bool Scheduled { get; set; } = true;
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAt { get; set; }
    public ScenarioStatus Status { get; set; } = ScenarioStatus.Running;
    public List<ScenarioStepResult> Steps { get; set; } = [];
}

/// <summary>
/// Pipelines run one after another (deployed versions only). Each step after the first has a condition on the
/// previous step's run. Starts on its cron schedule or on demand; never overlaps itself. Optional email at the end.
/// </summary>
public sealed class Scenario
{
    /// <summary>Workspace this item belongs to; null means shared with everyone who has the role to see it.</summary>
    public Guid? ProjectId { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<ScenarioStep> Steps { get; set; } = [];
    /// <summary>Empty = on demand only.</summary>
    public string Cron { get; set; } = "";
    public string TimeZone { get; set; } = "Asia/Dubai";
    public bool Enabled { get; set; } = true;
    public ScenarioAlert Alert { get; set; } = ScenarioAlert.OnFailure;
    /// <summary>Extra recipients on top of the global alert list.</summary>
    public string AlertRecipients { get; set; } = "";
    public DateTimeOffset? NextRunAt { get; set; }

    // Live state
    public ScenarioStatus LastStatus { get; set; } = ScenarioStatus.Idle;
    public int CurrentStep { get; set; } = -1;
    public Guid? ActiveRunId { get; set; }
    /// <summary>Every run of the step group in progress (steps started together); ActiveRunId is the first of them.</summary>
    public List<Guid> ActiveRunIds { get; set; } = [];
    public ScenarioExecution? Current { get; set; }
    /// <summary>Newest first, last 25.</summary>
    public List<ScenarioExecution> History { get; set; } = [];

    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
