using DataEngineering.Application;
using DataEngineering.Application.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Scheduler;

/// <summary>Checks schedules every 20 seconds and queues due runs. Runs inside the web server (one instance).</summary>
public sealed class SchedulerWorker(IServiceProvider services, SchedulerStatus status, ILogger<SchedulerWorker> log) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(20);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        log.LogInformation("Scheduler started; checking every {Seconds} s", Interval.TotalSeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = services.CreateScope();
                if (!await scope.ServiceProvider.GetRequiredService<ILeaderLock>().IsLeaderAsync(stoppingToken))
                {
                    // Another web instance holds the scheduler lock; stay on standby and take over if it goes away.
                    status.Standby = true;
                    status.LastTickAt = DateTimeOffset.UtcNow;
                    await Task.Delay(Interval, stoppingToken);
                    continue;
                }
                status.Standby = false;
                var fired = 0;
                // One scheduler serves every active tenant; each pass runs inside that tenant's context.
                foreach (var tenant in (await scope.ServiceProvider.GetRequiredService<ITenantDirectory>().ListAsync(stoppingToken)).Where(t => t.IsActive))
                    using (TenantContext.Use(tenant.Id))
                    {
                        using var tenantScope = services.CreateScope();
                        fired += await tenantScope.ServiceProvider.GetRequiredService<ScheduleRunner>().TickAsync(DateTimeOffset.UtcNow, stoppingToken);
                        fired += await tenantScope.ServiceProvider.GetRequiredService<ScenarioRunner>().TickAsync(DateTimeOffset.UtcNow, stoppingToken);
                        fired += await tenantScope.ServiceProvider.GetRequiredService<DataEngineering.Application.Operations.AggregateLayerService>().TickAsync(DateTimeOffset.UtcNow, stoppingToken);
                        fired += await tenantScope.ServiceProvider.GetRequiredService<DataEngineering.Application.Governance.DashboardMailService>().TickAsync(DateTimeOffset.UtcNow, stoppingToken);
                        fired += await tenantScope.ServiceProvider.GetRequiredService<DataEngineering.Application.Operations.ChangeStreamService>().TickAsync(DateTimeOffset.UtcNow, stoppingToken);
                        fired += await tenantScope.ServiceProvider.GetRequiredService<DataEngineering.Application.Pipelines.StreamService>().TickAsync(DateTimeOffset.UtcNow, stoppingToken);
                        foreach (var task in tenantScope.ServiceProvider.GetServices<IScheduledTask>())
                            fired += await task.TickAsync(DateTimeOffset.UtcNow, stoppingToken);
                        await tenantScope.ServiceProvider.GetRequiredService<FreshnessService>().CheckAsync(DateTimeOffset.UtcNow, stoppingToken);
                        await tenantScope.ServiceProvider.GetRequiredService<AttentionService>().DailySummaryAsync(DateTimeOffset.UtcNow, stoppingToken);
                    }
                if (fired > 0) log.LogInformation("Scheduler queued {Count} run(s)", fired);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                status.LastError = ex.Message;
                log.LogError(ex, "Scheduler pass failed");
            }
            await Task.Delay(Interval, stoppingToken);
        }
    }
}

public static class SchedulerRegistration
{
    public static IServiceCollection AddDataEngineeringScheduler(this IServiceCollection services) => services.AddSingleton<ScenarioNotifications>().AddHostedService<SchedulerWorker>().AddHostedService<ScenarioCompletionWorker>();
}
