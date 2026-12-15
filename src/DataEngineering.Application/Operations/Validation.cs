using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

/// <summary>What one connector has done on this installation over the period: its connections, its runs and what they proved.</summary>
public sealed record ConnectorEvidence(string Key, string Name, string Category, int Connections, int ConnectionsTestedOk, int ConnectionsFailingTest, int ConnectionsNeverTested,
    int RunsAsSource, int RunsAsTarget, int Succeeded, int Failed, long RowsWritten, double? MedianRowsPerSecond, DateTimeOffset? LastSuccess, IReadOnlyList<string> Proven)
{
    /// <summary>Share of finished runs (not cancelled) that succeeded; null when none finished.</summary>
    public double? SuccessRate => Succeeded + Failed == 0 ? null : 100.0 * Succeeded / (Succeeded + Failed);
}

/// <summary>How failures ended: retried and recovered, lost agents, late results taken back, drift stops.</summary>
public sealed record RecoveryEvidence(int FailedRuns, int Retries, int RetriesSucceeded, int AgentLost, int LateResultsAccepted, int DriftStops, int Cancelled);

/// <summary>Destination reconciliation outcomes of successful runs.</summary>
public sealed record ReconcileEvidence(int Passed, int Failed, int NotChecked);

public sealed record AgentEvidence(Guid Id, string Name, string Version, string Host, DateTimeOffset? LastSeen, bool Online, bool Revoked, int Runs, int Failed, int Lost);

public enum UnverifiedReason { NotExercised, NeverTested, LastTestFailed }

/// <summary>Something this installation offers but has no recorded evidence for in the period: a declared capability (What) or a connection.</summary>
public sealed record UnverifiedItem(string Connector, UnverifiedReason Reason, string What, DateTimeOffset? At = null);

public sealed record ValidationReport(int Days, int Runs, int Succeeded, int Failed, int Cancelled, IReadOnlyList<ConnectorEvidence> Connectors, RecoveryEvidence Recovery,
    ReconcileEvidence Reconciliation, IReadOnlyList<AgentEvidence> Agents, IReadOnlyList<UnverifiedItem> Unverified);

/// <summary>
/// The enterprise validation view: what this installation has actually run, per connector, with success rates, throughput,
/// recovery, reconciliation and agent health, and the declared capabilities that no successful run has exercised.
/// Built only from recorded runs, connection tests and agent heartbeats; it is a record, not a certification.
/// </summary>
public sealed class ValidationService(IRunRepository runs, IPipelineRepository pipelines, IConnectionRepository connections, IAgentRepository agents,
    IPackageStore packages, IConnectorRegistry registry, AccessGuard guard, Platform.ProjectService projects)
{
    /// <summary>The run's source and target as they were in the version that ran.</summary>
    public sealed record RunShape(string SourceKey, string TargetKey, WriteMode WriteMode, string LoadMode);

    public async Task<ValidationReport> ReportAsync(int days = 30, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        days = Math.Clamp(days, 1, 365);
        var scope = await projects.ScopeAsync(ct);
        var defs = (await pipelines.ListAsync(ct)).Where(p => scope.Sees(p.ProjectId)).ToDictionary(p => p.Id);
        var conns = (await connections.ListAsync(ct)).Where(c => scope.Sees(c.ProjectId)).ToList();
        var keyOf = (await connections.ListAsync(ct)).ToDictionary(c => c.Id, c => c.ConnectorKey);
        var since = DateTimeOffset.UtcNow.AddDays(-days);
        var list = (await runs.QueryAsync(new RunQuery { FinishedOnly = true, QueuedSince = since.AddDays(-1) }, ct))
            .Where(r => (r.StartedAt ?? r.QueuedAt) >= since && defs.ContainsKey(r.PipelineId)).ToList();

        // Connector keys come from the package of the version that ran; the current design is the fallback when it is gone.
        var shapes = new Dictionary<(Guid, int), RunShape?>();
        var byRun = new Dictionary<Guid, RunShape>();
        foreach (var r in list)
        {
            if (!shapes.TryGetValue((r.PipelineId, r.Version), out var shape))
            {
                try
                {
                    if (await packages.LoadAsync(r.PipelineId, r.Version, ct) is { } bytes)
                    {
                        var p = Compiler.PackageSerializer.Read(bytes).Pipeline;
                        shape = new(p.Source.ConnectorKey, p.Target.ConnectorKey, p.Target.WriteMode, p.Load.Mode);
                    }
                }
                catch (Exception) { shape = null; }   // an unreadable package: fall back to the design
                if (shape is null && defs.TryGetValue(r.PipelineId, out var d)
                    && keyOf.TryGetValue(d.Source.ConnectionId, out var sk) && keyOf.TryGetValue(d.Target.ConnectionId, out var tk))
                    shape = new(sk, tk, d.Target.WriteMode, d.LoadMode.ToString());
                shapes[(r.PipelineId, r.Version)] = shape;
            }
            if (shape is not null) byRun[r.Id] = shape;
        }
        return Build(days, list, byRun, conns, await agents.ListAsync(ct), registry.Descriptors);
    }

    public static ValidationReport Build(int days, IReadOnlyList<RunRecord> list, IReadOnlyDictionary<Guid, RunShape> shapes, IReadOnlyList<Connection> conns,
        IReadOnlyList<RuntimeAgent> agentList, IReadOnlyList<ConnectorDescriptor> descriptors)
    {
        var desc = descriptors.ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);
        var keys = conns.Select(c => c.ConnectorKey).Concat(shapes.Values.SelectMany(s => new[] { s.SourceKey, s.TargetKey }))
            .Where(k => !string.IsNullOrEmpty(k)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var connectors = new List<ConnectorEvidence>();
        var unverified = new List<UnverifiedItem>();
        foreach (var key in keys)
        {
            var d = desc.GetValueOrDefault(key);
            var name = d?.DisplayName ?? key;
            var mine = conns.Where(c => string.Equals(c.ConnectorKey, key, StringComparison.OrdinalIgnoreCase)).ToList();
            bool Src(RunRecord r) => shapes.TryGetValue(r.Id, out var s) && string.Equals(s.SourceKey, key, StringComparison.OrdinalIgnoreCase);
            bool Tgt(RunRecord r) => shapes.TryGetValue(r.Id, out var s) && string.Equals(s.TargetKey, key, StringComparison.OrdinalIgnoreCase);
            var involved = list.Where(r => Src(r) || Tgt(r)).ToList();
            var ok = involved.Where(r => r.Status == RunStatus.Succeeded).ToList();
            var rates = ok.Where(r => r.RowsRead > 0 && r.Duration is { TotalSeconds: >= 1 })
                .Select(r => r.RowsRead / r.Duration!.Value.TotalSeconds).OrderBy(x => x).ToList();

            // What successful runs proved, as declared capabilities.
            var proven = new List<(ConnectorCapabilities Cap, string Label)>();
            if (ok.Any(Src)) proven.Add((ConnectorCapabilities.Read, "Read"));
            if (ok.Any(r => Src(r) && shapes[r.Id].LoadMode == "Incremental")) proven.Add((ConnectorCapabilities.IncrementalRead, "Incremental read"));
            if (ok.Any(r => Src(r) && shapes[r.Id].LoadMode == "ChangeTracking")) proven.Add((ConnectorCapabilities.Cdc, "Change capture"));
            if (ok.Any(Tgt)) proven.Add((ConnectorCapabilities.Write, ""));   // any successful load wrote; listed by mode below
            foreach (var mode in ok.Where(Tgt).Select(r => shapes[r.Id].WriteMode).Distinct().Order())
                proven.Add((mode switch { WriteMode.Upsert => ConnectorCapabilities.Upsert, WriteMode.History => ConnectorCapabilities.History, _ => ConnectorCapabilities.Write },
                    $"Write: {mode}"));

            connectors.Add(new(key, name, d?.Category ?? "", mine.Count,
                mine.Count(c => c.LastTestSucceeded == true), mine.Count(c => c.LastTestSucceeded == false), mine.Count(c => c.LastTestedAt is null),
                involved.Count(Src), involved.Count(Tgt), ok.Count, involved.Count(r => r.Status == RunStatus.Failed),
                ok.Where(Tgt).Sum(r => r.RowsWritten), rates.Count == 0 ? null : rates[rates.Count / 2],
                ok.Count == 0 ? null : ok.Max(r => r.EndedAt ?? r.StartedAt), proven.Where(p => p.Label != "").Select(p => p.Label).ToList()));

            // Declared but not exercised. Only for connectors this installation has connections to: the catalogue itself is not the point.
            if (mine.Count == 0 || d is null) continue;
            var roles = mine.Aggregate(ConnectionRole.None, (a, c) => a | c.Role);
            var check = new List<(ConnectorCapabilities Cap, string Label, bool Applies)>
            {
                (ConnectorCapabilities.Read, "Read", roles.HasFlag(ConnectionRole.Source)),
                (ConnectorCapabilities.IncrementalRead, "Incremental read", roles.HasFlag(ConnectionRole.Source)),
                (ConnectorCapabilities.Cdc, "Change capture", roles.HasFlag(ConnectionRole.Source)),
                (ConnectorCapabilities.Write, "Write", roles.HasFlag(ConnectionRole.Destination)),
                (ConnectorCapabilities.Upsert, "Upsert", roles.HasFlag(ConnectionRole.Destination)),
                (ConnectorCapabilities.History, "History (SCD2)", roles.HasFlag(ConnectionRole.Destination)),
            };
            foreach (var (cap, label, applies) in check)
                if (applies && d.Supports(cap) && !proven.Any(p => p.Cap == cap))
                    unverified.Add(new(name, UnverifiedReason.NotExercised, label));
            foreach (var c in mine.Where(c => c.LastTestedAt is null))
                unverified.Add(new(name, UnverifiedReason.NeverTested, c.Name));
            foreach (var c in mine.Where(c => c.LastTestSucceeded == false))
                unverified.Add(new(name, UnverifiedReason.LastTestFailed, c.Name, c.LastTestedAt));
        }

        var failed = list.Where(r => r.Status == RunStatus.Failed).ToList();
        var retries = list.Where(r => r.RetryOfRunId is not null && r.Status != RunStatus.Cancelled).ToList();
        var recovery = new RecoveryEvidence(failed.Count, retries.Count, retries.Count(r => r.Status == RunStatus.Succeeded), failed.Count(Pipelines.AgentGateway.LeaseExpired),
            list.Count(r => r.Status == RunStatus.Cancelled && r.Error.StartsWith("Not needed: run ", StringComparison.Ordinal)),
            failed.Count(r => r.Drift.Count > 0), list.Count(r => r.Status == RunStatus.Cancelled));
        var succeeded = list.Where(r => r.Status == RunStatus.Succeeded).ToList();
        var reconcile = new ReconcileEvidence(succeeded.Count(r => r.ReconcilePassed == true), list.Count(r => r.ReconcilePassed == false), succeeded.Count(r => r.ReconcilePassed is null));

        var agentRows = agentList.Select(a =>
        {
            var ran = list.Where(r => r.AgentId == a.Id).ToList();
            return new AgentEvidence(a.Id, a.Name, a.Version, a.Host, a.LastSeenAt, a.IsOnline, a.IsRevoked, ran.Count,
                ran.Count(r => r.Status == RunStatus.Failed), ran.Count(Pipelines.AgentGateway.LeaseExpired));
        }).OrderBy(a => a.Revoked).ThenByDescending(a => a.Runs).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();

        return new(days, list.Count, succeeded.Count, failed.Count, list.Count(r => r.Status == RunStatus.Cancelled),
            connectors.OrderByDescending(c => c.Succeeded + c.Failed).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            recovery, reconcile, agentRows, unverified);
    }
}
