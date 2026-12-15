using DataEngineering.Application;
using DataEngineering.Application.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Scheduler;

public sealed class ScenarioCompletionWorker(IServiceScopeFactory scopes, ScenarioNotifications notifications,
    ILogger<ScenarioCompletionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (tenant, scenario) in notifications.ReadAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                if (!await scope.ServiceProvider.GetRequiredService<ILeaderLock>().IsLeaderAsync(stoppingToken)) continue;
                var tenants = await scope.ServiceProvider.GetRequiredService<ITenantDirectory>().ListAsync(stoppingToken);
                if (!tenants.Any(t => t.Id == tenant && t.IsActive)) continue;
                using var context = TenantContext.Use(tenant);
                using var tenantScope = scopes.CreateScope();
                await tenantScope.ServiceProvider.GetRequiredService<ScenarioRunner>().AdvanceRunningAsync(scenario, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Could not advance scenario {Scenario} on run completion. The scheduled scan will retry.", scenario);
            }
        }
    }
}
