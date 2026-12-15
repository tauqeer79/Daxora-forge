using DataEngineering.Application.Operations;

namespace DataEngineering.Web.Auth;

/// <summary>Reports this web server every 30 seconds, so Admin › Runtime Settings lists every server behind the load balancer.</summary>
public sealed class WebHeartbeat(IServiceScopeFactory scopes, ILogger<WebHeartbeat> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<WebInstanceService>().HeartbeatAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogDebug(ex, "Web server heartbeat failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
