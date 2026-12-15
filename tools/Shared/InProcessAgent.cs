using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain.Agents;
using DataEngineering.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataEngineering.Tools;

/// <summary>
/// The real agent engine (RunExecutor) in this process: its control-plane calls go straight to AgentGateway instead of over HTTP.
/// Used by the live database tests and the benchmark tool, so a run reads, transforms and writes exactly as on an agent server.
/// Compiled into tests/DataEngineering.Tests and tools/DataEngineering.Bench (not shipped).
/// </summary>
public sealed class InProcessAgent : HttpMessageHandler
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private readonly IServiceProvider _services;
    private readonly string _token;
    private readonly RunExecutor _executor;
    public string Work { get; }

    public InProcessAgent(IServiceProvider services, string token, int batchHint = 0)
    {
        _services = services; _token = token;
        Work = Path.Combine(Path.GetTempPath(), "de-agent", Guid.NewGuid().ToString("N"));
        var options = Microsoft.Extensions.Options.Options.Create(new AgentOptions
            { ControlPlaneUrl = "http://in-process/", Token = token, Name = "in-process", WorkPath = Path.Combine(Work, "work"), OutputRoot = Path.Combine(Work, "output") });
        var http = new HttpClient(this) { BaseAddress = new Uri("http://in-process/"), Timeout = TimeSpan.FromHours(2) };
        http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        _executor = new RunExecutor(new ControlPlaneClient(http), options, NullLogger<RunExecutor>.Instance);
    }

    private AgentGateway Gateway() => _services.CreateScope().ServiceProvider.GetRequiredService<AgentGateway>();

    /// <summary>Queues a run of the pipeline, executes it with the real engine, and returns the finished run and its log.</summary>
    public async Task<RunDetail> RunAsync(Guid pipelineId, IReadOnlyDictionary<string, string>? values = null)
    {
        var queued = await _services.CreateScope().ServiceProvider.GetRequiredService<RunAppService>().RunNowAsync(pipelineId, values);
        return await DrainAsync(queued.Run.Id);
    }

    /// <summary>Leases and executes queued runs (one at a time) until the given run has finished.</summary>
    public async Task<RunDetail> DrainAsync(Guid runId)
    {
        for (var i = 0; i < 500; i++)
        {
            var gw = Gateway();
            var agent = (await gw.AuthenticateAsync(_token))!;
            await gw.HeartbeatAsync(agent, new("in-process", "1.63", Environment.MachineName, Environment.OSVersion.ToString()));
            var lease = await gw.LeaseAsync(agent);
            if (lease is null) break;
            await _executor.ExecuteAsync(lease, CancellationToken.None);
            if (lease.RunId == runId) break;
        }
        return await _services.CreateScope().ServiceProvider.GetRequiredService<RunAppService>().GetAsync(runId);
    }

    /// <summary>Leases and executes up to <paramref name="parallel"/> queued runs at once until the queue is empty (several pipelines at once).</summary>
    public async Task DrainParallelAsync(int parallel)
    {
        var running = new List<Task>();
        while (true)
        {
            running.RemoveAll(t => t.IsCompleted);
            if (running.Count < parallel)
            {
                var gw = Gateway();
                var agent = (await gw.AuthenticateAsync(_token))!;
                await gw.HeartbeatAsync(agent, new("in-process", "1.63", Environment.MachineName, Environment.OSVersion.ToString()));
                if (await gw.LeaseAsync(agent) is { } lease) { running.Add(Task.Run(() => _executor.ExecuteAsync(lease, CancellationToken.None))); continue; }
                if (running.Count == 0) return;
            }
            await Task.WhenAny(running.Append(Task.Delay(200)));
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var gw = Gateway();
        var agent = await gw.AuthenticateAsync(request.Headers.Authorization?.Parameter, ct);
        if (agent is null) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var path = request.RequestUri!.AbsolutePath.TrimStart('/');
        var parts = path.Split('/');
        async Task<T> Body<T>() => (await request.Content!.ReadFromJsonAsync<T>(Web, ct))!;
        HttpResponseMessage Json(object? o) => new(HttpStatusCode.OK) { Content = JsonContent.Create(o, options: Web) };
        if (path == "api/agent/heartbeat") { await gw.HeartbeatAsync(agent, await Body<AgentHello>(), ct); return Json(new { }); }
        if (parts.Length >= 5 && parts[2] == "runs" && Guid.TryParse(parts[3], out var runId))
        {
            switch (parts[4])
            {
                case "progress": return Json(await gw.ProgressAsync(agent, runId, await Body<RunProgress>(), ct));
                case "complete": await gw.CompleteAsync(agent, runId, await Body<RunCompletion>(), ct); return Json(new { });
                case "files" when parts.Length == 6:
                    var file = await gw.ResolveFileAsync(agent, runId, parts[5], ct);
                    return file is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(File.OpenRead(file)) };
            }
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { if (Directory.Exists(Work)) Directory.Delete(Work, true); } catch (IOException) { /* best effort */ }
    }
}
