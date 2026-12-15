using System.Diagnostics;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.Governance;

/// <summary>A live, read-only result of a pipeline's saved design: nothing copied or written.</summary>
public sealed record VirtualView(string Pipeline, int Version, IReadOnlyList<FlowColumn> Columns, IReadOnlyList<object?[]> Rows, IReadOnlyList<string> Masked,
    long SourceRowsRead, bool Complete, string? PushedWhere, long Rejected, double Seconds);

/// <summary>
/// Read-only data virtualization, deliberately narrow: the saved design of a pipeline is computed on demand from its
/// source (leading filters pushed to a database source) and shown without loading anything. The same masking as
/// previews applies, every read is audited, rows are capped, and designs whose answer would need more of the source
/// than the cap allows are refused instead of answered partially.
/// </summary>
public sealed class VirtualViewService(PipelineAppService pipelines, SensitiveDataService sensitive, AccessGuard guard, AuditWriter audit)
{
    public const int MaxRows = 1000;
    /// <summary>Source rows one live read may scan (whole-input designs must fit in it).</summary>
    public const long SourceCap = 200_000;

    public async Task<VirtualView> ReadAsync(Guid pipelineId, int rows = 100, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct);
        rows = Math.Clamp(rows, 1, MaxRows);
        var sw = Stopwatch.StartNew();
        var live = await pipelines.LiveReadAsync(p, rows, SourceCap, ct);
        var (masked, hidden) = await sensitive.ApplyAsync(p, new OutputPreview(live.Columns, live.Rows, [], [], live.SourceRowsRead), ct);
        sw.Stop();
        await audit.WriteAsync(user.UserName, "virtual.read", p.Name,
            $"version {p.CurrentVersion}: {live.Rows.Count} row(s) from {live.SourceRowsRead:N0} source row(s){(hidden.Count > 0 ? $"; masked {string.Join(", ", hidden)}" : "")}", ct: ct);
        return new(p.Name, p.CurrentVersion, live.Columns, masked.Rows, hidden, live.SourceRowsRead, live.Complete, live.PushedWhere, live.Rejected, sw.Elapsed.TotalSeconds);
    }
}
