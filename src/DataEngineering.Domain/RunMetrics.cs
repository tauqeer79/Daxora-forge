namespace DataEngineering.Domain;

/// <summary>
/// What a run measured, stage by stage, as reported by the agent that ran it. Every figure is measured, except the
/// byte sizes, which are estimates of the in-memory size of the values (UTF-16 text, 8 bytes per number or date).
/// </summary>
public sealed class RunMetrics
{
    public List<BranchReceipt> BranchReceipts { get; set; } = [];
    public List<StageMetric> Stages { get; set; } = [];
    /// <summary>Where the rows were transformed: "Agent" or "Destination database".</summary>
    public string ExecutionLocation { get; set; } = "";
    /// <summary>The WHERE clause sent to the source, when filters or the watermark were pushed down.</summary>
    public string? PushedFilter { get; set; }
    public long QuarantinedRows { get; set; }
    public long BytesReadEstimate { get; set; }
    public long BytesWrittenEstimate { get; set; }
    public int BatchSize { get; set; }
    public int Batches { get; set; }
    public double TotalSeconds { get; set; }
    /// <summary>Peak working set of the agent process during the run; it includes other runs the agent ran at the same time.</summary>
    public long AgentPeakMemoryMb { get; set; }
    /// <summary>Other runs the agent had in progress when this one started (0 when it ran alone).</summary>
    public int ConcurrentRuns { get; set; }
    public int AgentProcessors { get; set; }
    public long AgentMemoryMb { get; set; }
    public List<string> Warnings { get; set; } = [];
}
public sealed record BranchReceipt(Guid Id,long Rows,bool Reconciled,long Rejected=0);

/// <param name="Kind">Prepare, Read, Step, Quality, Load, Branch or Commit.</param>
/// <param name="Location">Source database, Agent or Destination database.</param>
/// <param name="Seconds">Wall-clock time spent in this stage alone.</param>
/// <param name="HeldRows">Most rows the stage held in memory at once (blocking steps and lookup tables).</param>
public sealed record StageMetric(string Name, string Kind, string Location, long RowsIn, long RowsOut, long RowsRejected, double Seconds,
    long HeldRows = 0, string Note = "");
