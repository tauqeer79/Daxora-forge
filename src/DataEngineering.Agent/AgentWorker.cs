using System.Runtime.InteropServices;
using DataEngineering.Domain.Agents;
using Microsoft.Extensions.Options;

namespace DataEngineering.Runtime;

/// <summary>Main loop: heartbeat, ask for work while below Agent:MaxParallelRuns, run each lease in parallel, repeat.</summary>
/// <remarks>With Agent:Training on, it also asks for one Data IQ training job at a time (see <see cref="TrainingExecutor"/>).</remarks>
public sealed class AgentWorker(ControlPlaneClient client, RunExecutor executor, IOptions<AgentOptions> options, ILogger<AgentWorker> log,
    TrainingExecutor? trainer = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        var problems = o.Validate().ToList();
        if (problems.Count > 0)
        {
            foreach (var p in problems) log.LogCritical("Configuration: {Problem}", p);
            log.LogCritical("The agent will not start until appsettings.json (section Agent) is fixed.");
            return;
        }

        var hello = new AgentHello(
            string.IsNullOrWhiteSpace(o.Name) ? Environment.MachineName : o.Name,
            typeof(AgentWorker).Assembly.GetName().Version?.ToString() ?? "0",
            Environment.MachineName,
            RuntimeInformation.OSDescription,
            o.Training && trainer is not null ? [AgentApi.TrainingCapability] : null);
        log.LogInformation("Runtime agent starting; control plane {Url}", o.ControlPlaneUrl);

        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var lastBeat = DateTimeOffset.MinValue;
        var backoff = TimeSpan.FromSeconds(o.PollSeconds);
        var running = new List<Task>();
        Task? training = null;
        log.LogInformation("Runs up to {Max} pipeline(s) at the same time", o.MaxParallelRuns);
        while (!stoppingToken.IsCancellationRequested)
        {
            running.RemoveAll(t => t.IsCompleted);
            try
            {
                if (DateTimeOffset.UtcNow - lastBeat > TimeSpan.FromSeconds(20))
                {
                    process.Refresh();
                    var current = process.TotalProcessorTime;
                    var seconds = elapsed.Elapsed.TotalSeconds;
                    elapsed.Restart();
                    await client.HeartbeatAsync(hello with {
                        Slots = o.MaxParallelRuns, ActiveRuns = running.Count,
                        WorkingSetMiB = process.WorkingSet64 / 1048576,
                        CpuPercent = seconds < 1 ? null : Math.Round(Math.Clamp(
                            (current - cpu).TotalSeconds * 100 / seconds / Environment.ProcessorCount, 0, 100), 1)
                    }, stoppingToken);
                    cpu = current;
                    lastBeat = DateTimeOffset.UtcNow;
                }
                if (running.Count < o.MaxParallelRuns)
                {
                    var lease = await client.LeaseAsync(stoppingToken);
                    if (lease is not null)
                    {
                        log.LogInformation("Leased run {RunId} (version {Version}); {Count} running", lease.RunId, lease.Version, running.Count + 1);
                        running.Add(Task.Run(async () =>
                        {
                            try { await executor.ExecuteAsync(lease, stoppingToken); }
                            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Run {RunId} crashed", lease.RunId); }
                        }, CancellationToken.None));
                        continue;   // ask again straight away while there is spare capacity
                    }
                }
                if (trainer is not null && o.Training && training is not { IsCompleted: false })
                {
                    var job = await client.TrainingLeaseAsync(stoppingToken);
                    if (job is not null)
                    {
                        log.LogInformation("Leased training job {Job}: {Title}", job.JobId, job.Title);
                        training = Task.Run(async () =>
                        {
                            try { await trainer.ExecuteAsync(job, stoppingToken); }
                            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Training job {Job} crashed", job.JobId); }
                        }, CancellationToken.None);
                    }
                }
                backoff = TimeSpan.FromSeconds(o.PollSeconds);
            }
            catch (UnauthorizedAccessException ex)
            {
                log.LogCritical("{Message}", ex.Message);
                backoff = TimeSpan.FromMinutes(1);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Control plane unreachable: {Message}", ex.InnerException is { } inner ? $"{ex.Message.Replace(", see inner exception", "")} ({inner.Message})" : ex.Message);
                backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, 60));
            }
            // Wake up early when a run finishes, so freed capacity is used without waiting a full poll.
            var delay = Task.Delay(backoff, stoppingToken);
            try { await (running.Count > 0 ? Task.WhenAny(running.Append(delay)) : delay); } catch (OperationCanceledException) { }
        }
        try { await Task.WhenAll(training is null ? running : running.Append(training)); } catch { /* each run already reported its outcome */ }
    }
}
