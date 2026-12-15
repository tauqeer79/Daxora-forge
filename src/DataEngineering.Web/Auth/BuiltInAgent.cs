using System.Security.Cryptography;
using DataEngineering.Application;
using DataEngineering.Domain;
using DataEngineering.Runtime;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Options;

namespace DataEngineering.Web.Auth;

/// <summary>
/// Runs pipelines inside the web application, so a single install needs nothing else.
/// It registers (or re-keys) one agent named "built-in · {machine}" for the default tenant, then runs the same engine as
/// the standalone Runtime agent, calling this app's own agent API over loopback. Turn it off with
/// DataEngineering:BuiltInAgent:Enabled=false when runs should happen on separate agent servers.
/// </summary>
public sealed class BuiltInAgentHost(IServiceProvider services, IServer server, IHostApplicationLifetime lifetime, IConfiguration config,
    DataEngineering.Infrastructure.Storage.MetadataOptions storage, ILoggerFactory loggers) : BackgroundService
{
    public static string AgentName => $"built-in · {Environment.MachineName}";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("DataEngineering:BuiltInAgent:Enabled", true)) return;
        var log = loggers.CreateLogger<BuiltInAgentHost>();
        // Wait until Kestrel is listening so we know our own address.
        var started = new TaskCompletionSource();
        using (lifetime.ApplicationStarted.Register(() => started.TrySetResult()))
        using (stoppingToken.Register(() => started.TrySetCanceled()))
            try { await started.Task; } catch (TaskCanceledException) { return; }

        var url = ControlPlaneUrl(server);
        if (url is null) { log.LogWarning("Built-in agent not started: no local address to call."); return; }

        // Fresh token on every start; only its hash is stored.
        var token = "deagent_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        using (TenantContext.Use(TenantContext.Default))
        using (var scope = services.CreateScope())
        {
            var agents = scope.ServiceProvider.GetRequiredService<IAgentRepository>();
            var existing = (await agents.ListAsync(stoppingToken)).FirstOrDefault(a => a.Name == AgentName);
            var agent = existing ?? new RuntimeAgent { Name = AgentName, CreatedBy = "system" };
            agent.TokenHash = DataEngineering.Application.Pipelines.AgentGateway.Hash(token);
            agent.TokenHint = token[^4..];
            agent.IsRevoked = false;
            await agents.SaveAsync(agent, stoppingToken);
        }

        var options = Options.Create(new AgentOptions
        {
            ControlPlaneUrl = url, Token = token, Name = AgentName, PollSeconds = 2,
            MaxParallelRuns = Math.Clamp(config.GetValue("DataEngineering:BuiltInAgent:MaxParallelRuns", 2), 1, 32),   // shares the web server's CPU and memory
            WorkPath = Path.Combine(storage.DataPath, "agent", "work"),
            OutputRoot = config["DataEngineering:BuiltInAgent:OutputRoot"] is { Length: > 0 } o ? o : Path.Combine(storage.DataPath, "output"),
        });
        var client = new ControlPlaneClient(options, allowLocalCertificate: true);
        var executor = new RunExecutor(client, options, loggers.CreateLogger<RunExecutor>());
        var worker = new AgentWorker(client, executor, options, loggers.CreateLogger<AgentWorker>());
        log.LogInformation("Built-in agent running pipelines inside the web app ({Url}).", url);
        await worker.StartAsync(stoppingToken);
        try { await Task.Delay(Timeout.Infinite, stoppingToken); } catch (OperationCanceledException) { }
        await worker.StopAsync(CancellationToken.None);
    }

    /// <summary>Prefer a loopback http address, then any address rewritten to localhost.</summary>
    private static string? ControlPlaneUrl(IServer server)
    {
        var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        var parsed = addresses.Select(a => Uri.TryCreate(a.Replace("://+", "://localhost").Replace("://*", "://localhost").Replace("://[::]", "://localhost").Replace("://0.0.0.0", "://localhost"), UriKind.Absolute, out var u) ? u : null)
            .Where(u => u is not null).Select(u => u!).ToList();
        var pick = parsed.FirstOrDefault(u => u.Scheme == "http") ?? parsed.FirstOrDefault();
        return pick is null ? null : $"{pick.Scheme}://localhost:{pick.Port}";
    }
}
