namespace DataEngineering.Domain;

/// <summary>Where a guided data engineering task stands. Stages are reached in order; Monitor is reached once the pipeline exists.</summary>
public enum GuidedStage { Connect, Understand, Prepare, Publish, Automate, Monitor }

/// <summary>How often the result should refresh. Custom carries a cron expression; None means only when a person runs it.</summary>
public enum GuidedRefresh { None, Nightly, Weekly, Hourly, Custom }

public sealed class GuidedSource
{
    public Guid ConnectionId { get; set; }
    public string ConnectionName { get; set; } = "";
    public string ObjectPath { get; set; } = "";
    /// <summary>The object's own name: customers.csv, Orders (from dbo.Orders or [dbo].[Orders]), orders (from mem.orders).</summary>
    public string Name
    {
        get
        {
            var last = ObjectPath.Replace('\\', '/').Split('/').Last().Trim();
            var ext = System.IO.Path.GetExtension(last).TrimStart('.').ToLowerInvariant();
            if (ext is "csv" or "txt" or "tsv" or "xlsx" or "xls" or "json" or "parquet" or "xml" or "jsonl" or "gz" or "zip") return last;
            return last.Split('.').Last().Trim('[', ']', '"', '`');
        }
    }
}

/// <summary>What the person asked for, as the interpreter understood it. Kept so the plan can explain itself and be rebuilt after edits.</summary>
public sealed class GuidedIntent
{
    public List<string> TableWords { get; set; } = [];
    public List<string> MeasureWords { get; set; } = [];
    public bool Clean { get; set; }
    public bool Dedupe { get; set; }
    public bool Join { get; set; }
    public bool Aggregate { get; set; }
    /// <summary>month, week, day, quarter or year; null when no period was named.</summary>
    public string? Period { get; set; }
    public bool Predict { get; set; }
    public string? DestinationWord { get; set; }
    public GuidedRefresh Refresh { get; set; } = GuidedRefresh.None;
    public bool Incremental { get; set; }
    public bool Validate { get; set; }
    /// <summary>"en" or "ar": the language the request was written in.</summary>
    public string Language { get; set; } = "en";
    /// <summary>"rules" (the built-in reader) or "ai" (the LLM plan, validated against real metadata).</summary>
    public string Planner { get; set; } = "rules";
    /// <summary>The request names a warehouse, dimensions or a star schema, or several outputs: plan several pipelines.</summary>
    public bool Warehouse { get; set; }
    /// <summary>"per X" / "by X" words: attributes the totals are split by (product, area, segment...).</summary>
    public List<string> ByWords { get; set; } = [];
    /// <summary>Words the interpreter could not place; shown, never guessed.</summary>
    public List<string> Unplaced { get; set; } = [];
    /// <summary>Maintenance: "update my monthly sales pipeline to include customer region".</summary>
    public bool Maintenance { get; set; }
    public string? PipelineWords { get; set; }
    public List<string> AddWords { get; set; } = [];
    /// <summary>Which table the duplicates should be removed from ("remove duplicate customers" → customers); null = the main table.</summary>
    public string? DedupeWord { get; set; }

    // Exact choices (from the AI plan after validation, from answered questions or from business definitions). Each names a
    // real object and column; the planner prefers them over its own heuristics.
    /// <summary>"object.column" of each figure to total.</summary>
    public List<string> MeasureColumns { get; set; } = [];
    /// <summary>"object.column" of each attribute the totals are split by.</summary>
    public List<string> GroupColumns { get; set; } = [];
    public List<GuidedFilter> Filters { get; set; } = [];
    /// <summary>"from.column>to.column" joins the request or the AI named; still proven by profiling and approved by a person.</summary>
    public List<string> RelationshipHints { get; set; } = [];
    /// <summary>Upsert, Replace or Append when the request said so.</summary>
    public string? WriteMode { get; set; }
    /// <summary>"object.column" of the last-changed date for incremental loading.</summary>
    public string? IncrementalColumn { get; set; }
    public string? RefreshTime { get; set; }
    /// <summary>The business objective in one sentence (AI plan).</summary>
    public string Objective { get; set; } = "";
}

/// <summary>A typed row filter: never free code. Operators: =, <>, in, not in, >, >=, <, <=, is null, is not null.</summary>
public sealed class GuidedFilter
{
    public string Object { get; set; } = "";
    public string Column { get; set; } = "";
    public string Operator { get; set; } = "=";
    public List<string> Values { get; set; } = [];
    public string Reason { get; set; } = "";
}

/// <summary>A question asked only when the data allows more than one sound answer. Options are real columns, tables or choices.</summary>
public sealed class GuidedQuestion
{
    public string Id { get; set; } = "";
    /// <summary>measure, exclude, key, write, term: decides what an answer changes.</summary>
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public string? Answer { get; set; }
    /// <summary>Context the answer applies to (an object, a column, a term).</summary>
    public string Subject { get; set; } = "";
    public string Column { get; set; } = "";
    /// <summary>Values the question is about (the cancelled statuses the profile found).</summary>
    public List<string> Values { get; set; } = [];
    /// <summary>Offer to save the answer as a project business definition.</summary>
    public bool CanRemember { get; set; }
    public bool Remember { get; set; }
}

/// <summary>A project's approved business meaning of a word: "revenue" = sales.NetAmount, "active customer" = status = 'Active'.</summary>
public sealed class GuidedTerm
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    /// <summary>The word people use, lower case ("revenue", "customer", "location").</summary>
    public string Term { get; set; } = "";
    /// <summary>Measure, Key, Attribute or Rule.</summary>
    public string Kind { get; set; } = "Measure";
    /// <summary>The object (table or file name) the meaning lives in; matched by name across connections.</summary>
    public string Object { get; set; } = "";
    public string Column { get; set; } = "";
    /// <summary>Rule: a typed condition (column, operator, value), never free code.</summary>
    public string Operator { get; set; } = "";
    public string Value { get; set; } = "";
    public string Description { get; set; } = "";
    public string ApprovedBy { get; set; } = "";
    public DateTimeOffset ApprovedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum GuidedRole { Dimension, Fact, Aggregate, Single }

/// <summary>One pipeline of a multi-pipeline plan (a dimension, the fact, a summary), with what it reads and what must load first.</summary>
public sealed class GuidedPlanItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public GuidedRole Role { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The source object(s) in plain words, for the flow picture.</summary>
    public List<string> Reads { get; set; } = [];
    public PipelineDefinition Design { get; set; } = new();
    /// <summary>Plan items that must load before this one (it reads their output, or a summary needs its fact).</summary>
    public List<Guid> DependsOn { get; set; } = [];
    public List<string> Notes { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public Guid? PipelineId { get; set; }
    /// <summary>Load level for the scenario: items on the same level do not depend on each other and start together.</summary>
    public int Level { get; set; }
}

/// <summary>Who hears about a pipeline's runs. Saved on the pipeline; the alert service reads it with the SMTP settings.</summary>
public sealed class PipelineNotifications
{
    public bool OnFailure { get; set; } = true;
    /// <summary>First success after a failure.</summary>
    public bool OnRecovery { get; set; } = true;
    public bool OnSuccess { get; set; }
    public bool NotifyOwner { get; set; } = true;
    /// <summary>Members with the Operator, Editor or Owner role in the pipeline's project.</summary>
    public bool NotifyOperators { get; set; }
    /// <summary>Chosen project members (user ids); only members who can open the project are kept.</summary>
    public List<Guid> Members { get; set; } = [];
    public string SavedBy { get; set; } = "";
    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A relationship the Understand stage found, with the evidence a person approves it on.</summary>
public sealed class GuidedRelationship
{
    public List<ForeignKeyMember> Columns { get; set; } = [];
    public IReadOnlyList<ForeignKeyMember> Members() => Columns.Count > 0 ? Columns : [new(FromColumn, ToColumn)];
    public List<KeyPair> LookupKeys(Func<string,string> left, Func<string,string> right) =>
        Members().Select(m => new KeyPair(left(m.Source), right(m.Target))).ToList();

    public Guid Id { get; set; }
    public string FromObject { get; set; } = "";
    public string FromColumn { get; set; } = "";
    public string ToObject { get; set; } = "";
    public string ToColumn { get; set; } = "";
    /// <summary>Share of sampled rows on the from side that found a match (0..1); null when it was not measured.</summary>
    public double? Coverage { get; set; }
    public long? Matched { get; set; }
    public long? Orphans { get; set; }
    public bool ToUnique { get; set; }
    public string Status { get; set; } = "Proposed";
    /// <summary>Strong, Ambiguous or Weak, from measured evidence only (RelationshipSafety). Only Strong may be accepted without a person.</summary>
    public string Verdict { get; set; } = "";
    /// <summary>Plain reasons behind the verdict: coverage, uniqueness, orphans, nulls, types, sample, competing candidates.</summary>
    public List<string> Reasons { get; set; } = [];
    public double? FromNullPct { get; set; }
    public bool TypeCompatible { get; set; } = true;
    public bool Exact { get; set; }
    public string Cardinality { get; set; } = "";
}

public sealed class GuidedFinding
{
    public string Object { get; set; } = "";
    public long Rows { get; set; }
    public int Columns { get; set; }
    public string? Key { get; set; }
    public double DuplicatePct { get; set; }
    public List<string> EmptyColumns { get; set; } = [];
    public string? DateColumn { get; set; }
    public List<string> MeasureColumns { get; set; } = [];
    public Guid ProfileId { get; set; }
}

/// <summary>
/// One guided task: from the words typed to the pipeline that runs. Project-scoped, owned by the person who started it,
/// saved after every stage so leaving and coming back loses nothing. Version guards against two people saving over each other.
/// </summary>
public sealed class GuidedDraft
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Guid OwnerId { get; set; }
    public string OwnerName { get; set; } = "";
    public string Request { get; set; } = "";
    public string Title { get; set; } = "";
    public GuidedStage Stage { get; set; } = GuidedStage.Connect;
    public GuidedIntent Intent { get; set; } = new();
    public List<GuidedSource> Sources { get; set; } = [];
    public Guid? ModelId { get; set; }
    public List<GuidedFinding> Findings { get; set; } = [];
    public List<GuidedRelationship> Relationships { get; set; } = [];
    public bool Understood { get; set; }
    /// <summary>The pipeline as proposed and edited, before it is saved as a real pipeline.</summary>
    public PipelineDefinition? Design { get; set; }
    public List<string> PlanNotes { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public bool PlanApproved { get; set; }
    public bool DestinationConfirmed { get; set; }
    public GuidedRefresh Refresh { get; set; } = GuidedRefresh.None;
    public string RefreshTime { get; set; } = "02:00";
    public string RefreshCron { get; set; } = "";
    public bool NotifyOnFailure { get; set; } = true;
    /// <summary>The notification choices; applied to every pipeline the task creates or edits.</summary>
    public PipelineNotifications Notify { get; set; } = new();
    public bool ScheduleConfirmed { get; set; }
    public Guid? PipelineId { get; set; }
    public Guid? ScheduleId { get; set; }
    public Guid? LastRunId { get; set; }
    public List<string> Questions { get; set; } = [];
    public List<string> Decisions { get; set; } = [];
    public bool Discarded { get; set; }
    /// <summary>Questions with inline choices (which amount, exclude cancelled, which key, update or replace).</summary>
    public List<GuidedQuestion> Clarifications { get; set; } = [];
    /// <summary>Several pipelines (dimensions, fact, summaries) when the request is a warehouse; empty for a single pipeline (Design).</summary>
    public List<GuidedPlanItem> Plan { get; set; } = [];
    /// <summary>Star (dimensions flattened) or Snowflake (one dimension per table).</summary>
    public string Shape { get; set; } = "Star";
    public Guid? ScenarioId { get; set; }
    /// <summary>Set when the task edits an existing pipeline: its id and the version the edit started from.</summary>
    public Guid? EditingPipelineId { get; set; }
    public int? BaseVersion { get; set; }
    /// <summary>The version this task saved (edits); deployment waits for its own approval.</summary>
    public int? SavedVersion { get; set; }
    /// <summary>What the change affects downstream (pipelines reading the output, scenarios, the table's columns).</summary>
    public List<string> Impact { get; set; } = [];
    /// <summary>Problems in the AI's plan that were dropped by validation (an unknown table or column), shown to the person.</summary>
    public List<string> Dropped { get; set; } = [];
    public int Version { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string UpdatedBy { get; set; } = "";
}
