using System.Threading.Channels;

namespace DataEngineering.Application.Operations;

/// <summary>Hints for the scheduler. The regular durable scan handles restart, overflow and standby instances.</summary>
public sealed class ScenarioNotifications
{
    private readonly Channel<(string Tenant, Guid Scenario)> _queue =
        Channel.CreateBounded<(string, Guid)>(new BoundedChannelOptions(512) {
            SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite
        });

    public void Notify(Guid scenario) => _queue.Writer.TryWrite((TenantContext.Current, scenario));
    public IAsyncEnumerable<(string Tenant, Guid Scenario)> ReadAsync(CancellationToken ct) => _queue.Reader.ReadAllAsync(ct);
}
