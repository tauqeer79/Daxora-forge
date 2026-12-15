using System.Collections.Concurrent;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Application.Operations;

/// <summary>One change stream on a source, matched to the pipeline it belongs to.</summary>
public sealed record ChangeStreamRow(Guid ConnectionId, string Connection, string Name, Guid? PipelineId, string? Pipeline, string Status, long RetainedBytes, bool Active, string Position)
{
    /// <summary>No pipeline reads it in change-capture mode any more: it only holds WAL back.</summary>
    public bool Orphan => Status == ChangeStreamService.Orphan;
    public bool Lagging => !Orphan && RetainedBytes >= ChangeStreamService.LagWarningBytes;
}

public sealed record ChangeStreamCheck(DateTimeOffset At, IReadOnlyList<ChangeStreamRow> Streams, IReadOnlyList<string> Errors)
{
    public IReadOnlyDictionary<Guid, string>? ErrorsByConnection { get; init; }
}

/// <summary>The latest check per tenant: in memory, and in shared state so every web server shows the same result.</summary>
public sealed class ChangeStreamStatus(ISharedState? shared = null)
{
    private readonly ConcurrentDictionary<string, ChangeStreamCheck> _last = new();
    public const string Key = "change-streams:last";
    public ChangeStreamCheck? Last => _last.TryGetValue(TenantContext.Current, out var c) ? c : null;

    public async Task<ChangeStreamCheck?> LastAsync(CancellationToken ct = default)
    {
        var mine = Last;
        if (shared is null) return mine;
        try
        {
            if (await shared.GetAsync(Key, ct) is { } json && System.Text.Json.JsonSerializer.Deserialize<ChangeStreamCheck>(json) is { } other && (mine is null || other.At > mine.At))
            {
                _last[TenantContext.Current] = other;
                return other;
            }
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException) { }
        return mine;
    }

    public void Set(ChangeStreamCheck c) => _last[TenantContext.Current] = c;

    public async Task SetAsync(ChangeStreamCheck c, CancellationToken ct = default)
    {
        Set(c);
        if (shared is not null) await shared.SetAsync(Key, System.Text.Json.JsonSerializer.Serialize(c), TimeSpan.FromDays(2), ct);
    }
}

/// <summary>
/// Watches the replication slots PostgreSQL change capture keeps on sources. A slot holds WAL until it is advanced, so a
/// slot whose pipeline was deleted or switched to another load mode keeps growing on the source's disk. This lists them,
/// flags orphaned and lagging ones in Needs attention, and drops a slot on request (never one a pipeline still reads).
/// </summary>
public sealed class ChangeStreamService(IConnectionRepository connections, IPipelineRepository pipelines, IConnectorRegistry registry,
    Connections.ConnectionAppService connectionService, ChangeStreamStatus status, AccessGuard guard, AuditWriter audit, ILogger<ChangeStreamService> logger, Platform.ProjectService projectScope)
{
    public const string InUse = "In use", Orphan = "Not used by any pipeline";
    public const long LagWarningBytes = 1L << 30;
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    public static string StreamName(Guid pipelineId) => "dataforge_" + pipelineId.ToString("N");

    /// <summary>Matches streams to pipelines; pure so it is tested without a server.</summary>
    public static List<ChangeStreamRow> Classify(Connection conn, IReadOnlyList<ChangeStreamInfo> streams, IReadOnlyList<PipelineDefinition> defs) =>
        streams.Select(s =>
        {
            var p = defs.FirstOrDefault(d => StreamName(d.Id) == s.Name);
            var live = p is not null && p.LoadMode == LoadMode.ChangeTracking && p.Source.ConnectionId == conn.Id;
            return new ChangeStreamRow(conn.Id, conn.Name, s.Name, p?.Id, p?.Name, live ? InUse : Orphan, s.RetainedBytes, s.Active, s.Position);
        }).ToList();

    public async Task<ChangeStreamCheck?> LastAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return await LastVisibleAsync(ct);
    }

    internal async Task<ChangeStreamCheck?> LastVisibleAsync(CancellationToken ct) =>
        await VisibleAsync(await status.LastAsync(ct), ct);

    /// <summary>Only slots on connections the user may open (a project's sources stay inside the project).</summary>
    private async Task<ChangeStreamCheck?> VisibleAsync(ChangeStreamCheck? check, CancellationToken ct)
    {
        if (check is null) return null;
        var scope = await projectScope.ScopeAsync(ct);
        var open = (await connections.ListAsync(ct)).Where(c => scope.Sees(c.ProjectId, sharedAlwaysListed: true)).Select(c => c.Id).ToHashSet();
        var errors = check.ErrorsByConnection?.Where(e => open.Contains(e.Key)).ToDictionary();
        return check with
        {
            Streams = check.Streams.Where(s => open.Contains(s.ConnectionId)).ToList(),
            Errors = errors?.Values.ToList() ?? (scope.CanSeeUnattributedHistory ? check.Errors : []),
            ErrorsByConnection = errors
        };
    }

    public async Task<ChangeStreamCheck> CheckAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return (await VisibleAsync(await RunCheckAsync(ct), ct))!;
    }

    /// <summary>Scheduler: refreshes the check every 15 minutes, only where change-capture sources exist or slots were found before.</summary>
    public async Task<int> TickAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (await status.LastAsync(ct) is { } last && now - last.At < Interval) return 0;
        await RunCheckAsync(ct);
        return 0;
    }

    private async Task<ChangeStreamCheck> RunCheckAsync(CancellationToken ct)
    {
        var defs = await pipelines.ListAsync(ct);
        var previous = await status.LastAsync(ct);
        var seenBefore = previous?.Streams.Select(s => s.ConnectionId).ToHashSet() ?? [];
        // Every source a pipeline reads from (a pipeline may have been switched away from change capture), plus where slots were seen.
        var ids = defs.Select(d => d.Source.ConnectionId).Concat(seenBefore).ToHashSet();
        var rows = new List<ChangeStreamRow>();
        var errors = new Dictionary<Guid, string>();
        foreach (var conn in (await connections.ListAsync(ct)).Where(c => ids.Contains(c.Id) && !c.IsDisabled))
        {
            if (!registry.TryGet(conn.ConnectorKey, out var connector) || connector is not IChangeStreamAdmin admin) continue;
            if (!defs.Any(d => d.Source.ConnectionId == conn.Id && d.LoadMode == LoadMode.ChangeTracking) && !seenBefore.Contains(conn.Id)) continue;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                rows.AddRange(Classify(conn, await admin.ListStreamsAsync(connectionService.BuildContext(conn, TimeSpan.FromSeconds(20)), timeout.Token), defs));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                errors[conn.Id] = $"{conn.Name}: {ex.Message}";
                logger.LogInformation("Change streams on {Connection} could not be read: {Error}", conn.Name, ex.Message);
                // Keep what was known about this source, so an orphan is not forgotten because the source was briefly unreachable.
                if (previous is { } prev) rows.AddRange(prev.Streams.Where(s => s.ConnectionId == conn.Id));
            }
        }
        var check = new ChangeStreamCheck(DateTimeOffset.UtcNow, rows, errors.Values.ToList()) { ErrorsByConnection = errors };
        await status.SetAsync(check, ct);
        return check;
    }

    /// <summary>Drops a Daxora ETL slot that no pipeline reads. A slot in use is refused: switch the pipeline's load mode or delete it first.</summary>
    public async Task DropAsync(Guid connectionId, string name, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (!name.StartsWith("dataforge_", StringComparison.Ordinal)) throw new ValidationException("Only Daxora ETL's own replication slots can be dropped here.");
        var conn = await connections.GetAsync(connectionId, ct) ?? throw new NotFoundException("The connection no longer exists.");
        await projectScope.RequireEditAsync(conn.ProjectId, ct);
        var owner = (await pipelines.ListAsync(ct)).FirstOrDefault(d => StreamName(d.Id) == name);
        if (owner is not null && owner.LoadMode == LoadMode.ChangeTracking && owner.Source.ConnectionId == connectionId)
            throw new ValidationException($"Pipeline '{owner.Name}' still reads this slot. Switch its load mode or delete the pipeline first; dropping the slot would lose its changes.");
        if (!registry.TryGet(conn.ConnectorKey, out var connector) || connector is not IChangeStreamAdmin admin)
            throw new ValidationException($"{conn.Name} has no change streams to manage.");
        try { await admin.DropStreamAsync(connectionService.BuildContext(conn, TimeSpan.FromSeconds(30)), name, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not AppException)
        {
            throw new ValidationException(ex.Message.Contains("is active", StringComparison.OrdinalIgnoreCase)
                ? $"The slot is in use by a running read right now; try again in a minute. ({ex.Message})"
                : $"Could not drop the slot: {ex.Message}");
        }
        await audit.WriteAsync(user.UserName, "change-stream.drop", conn.Name, name, ct: ct);
        if (await status.LastAsync(ct) is { } last) await status.SetAsync(last with { Streams = last.Streams.Where(s => !(s.ConnectionId == connectionId && s.Name == name)).ToList() }, ct);
    }

    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        _ => $"{bytes / 1024.0:0} KB",
    };
}
