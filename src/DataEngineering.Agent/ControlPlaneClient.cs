using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DataEngineering.Domain.Agents;
using DataEngineering.Intelligence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataEngineering.Runtime;

/// <summary>Outbound-only HTTP client to the control plane. The agent never listens on a port.</summary>
public sealed class ControlPlaneClient
{
    private readonly HttpClient _http;
    private readonly ILogger? _log;

    public ControlPlaneClient(IOptions<AgentOptions> options) : this(options, false) { }

    /// <summary>The agent service's client: also logs while a run's result waits for the control plane.</summary>
    public ControlPlaneClient(IOptions<AgentOptions> options, ILogger<ControlPlaneClient> log) : this(options, false) => _log = log;

    /// <param name="allowLocalCertificate">Built-in agent only: accept the web app's own development certificate on localhost.</param>
    public ControlPlaneClient(IOptions<AgentOptions> options, bool allowLocalCertificate)
    {
        var o = options.Value;
        var handler = new HttpClientHandler();
        if (allowLocalCertificate && Uri.TryCreate(o.ControlPlaneUrl, UriKind.Absolute, out var u) && u.IsLoopback)
            handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;
        _http = new HttpClient(handler) { BaseAddress = new Uri(o.ControlPlaneUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(5) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", o.Token);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"BI-DE-Agent/{typeof(ControlPlaneClient).Assembly.GetName().Version}");
    }

    /// <summary>A client over a given HttpClient (base address and agent bearer token already set): used to drive the engine in-process in tests and benchmarks.</summary>
    public ControlPlaneClient(HttpClient http) => _http = http;

    public async Task HeartbeatAsync(AgentHello hello, CancellationToken ct) =>
        Check(await _http.PostAsJsonAsync(Rel(AgentApi.Heartbeat), hello, ct));

    public async Task<RunLease?> LeaseAsync(CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, Rel(AgentApi.Lease));
        var have = PackageCache.Shared.Hashes();
        if (have.Count > 0) req.Headers.TryAddWithoutValidation(AgentApi.HavePackagesHeader, string.Join(',', have));
        using var resp = await _http.SendAsync(req, ct);
        if (resp.StatusCode == HttpStatusCode.NoContent) return null;
        Check(resp);
        return await resp.Content.ReadFromJsonAsync<RunLease>(ct);
    }

    public async Task<ProgressAck> ProgressAsync(Guid runId, RunProgress p, CancellationToken ct)
    {
        using var resp = await _http.PostAsJsonAsync(Rel(AgentApi.Progress(runId)), p, ct);
        Check(resp);
        return await resp.Content.ReadFromJsonAsync<ProgressAck>(ct) ?? new(false, false);
    }

    /// <summary>How long a finished run's result is offered to an unreachable control plane (restarting, network down).</summary>
    public static TimeSpan CompletionPatience { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// The result of a run is sent until the control plane takes it: the destination may already have committed, and a
    /// result that never arrives would make the run look lost, so its retry would load the same rows again.
    /// </summary>
    public async Task CompleteAsync(Guid runId, RunCompletion c, CancellationToken ct)
    {
        var until = DateTimeOffset.UtcNow + CompletionPatience;
        var wait = TimeSpan.FromSeconds(1);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Check(await _http.PostAsJsonAsync(Rel(AgentApi.Complete(runId)), c, ct));
                if (attempt > 1) _log?.LogInformation("Result of run {RunId} delivered on attempt {Attempt}", runId, attempt);
                return;
            }
            catch (Exception ex) when (Unreachable(ex) && !ct.IsCancellationRequested && DateTimeOffset.UtcNow + wait < until)
            {
                if (attempt == 1 || attempt % 10 == 0)
                    _log?.LogWarning("Result of run {RunId} not delivered ({Reason}); trying again until {Until:u}", runId, ex.Message, until);
                await Task.Delay(wait, ct);
                wait = TimeSpan.FromSeconds(Math.Min(wait.TotalSeconds * 2, 15));
            }
        }
    }

    /// <summary>No answer, or the server failed (5xx): worth trying again. A refusal (4xx) is final.</summary>
    private static bool Unreachable(Exception ex) =>
        ex is TaskCanceledException || ex is HttpRequestException h && (h.StatusCode is null || (int)h.StatusCode >= 500);

    public async Task DownloadFileAsync(Guid runId, string token, string destination, CancellationToken ct)
    {
        using var resp = await _http.GetAsync(Rel(AgentApi.File(runId, token)), HttpCompletionOption.ResponseHeadersRead, ct);
        Check(resp);
        await using var output = File.Create(destination);
        await resp.Content.CopyToAsync(output, ct);
    }

    // ------------------------------------------------------------------ training (Data IQ)

    public async Task<TrainingLease?> TrainingLeaseAsync(CancellationToken ct)
    {
        using var resp = await _http.PostAsync(Rel(TrainingApi.Lease), null, ct);
        // 404: a web app from before training on agents; it simply has no training to hand out.
        if (resp.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound) return null;
        Check(resp);
        return await resp.Content.ReadFromJsonAsync<TrainingLease>(TrainingApi.Json, ct);
    }

    public async Task<TrainingAck> TrainingProgressAsync(Guid jobId, TrainingProgress p, CancellationToken ct)
    {
        using var resp = await _http.PostAsJsonAsync(Rel(TrainingApi.Progress(jobId)), p, TrainingApi.Json, ct);
        Check(resp);
        return await resp.Content.ReadFromJsonAsync<TrainingAck>(TrainingApi.Json, ct) ?? new(false);
    }

    /// <summary>A 409 means the job is no longer this agent's (it timed out): nothing more to do.</summary>
    public async Task TrainingCompleteAsync(Guid jobId, TrainingOutcome outcome, CancellationToken ct)
    {
        using var resp = await _http.PostAsJsonAsync(Rel(TrainingApi.Complete(jobId)), outcome, TrainingApi.Json, ct);
        if (resp.StatusCode == HttpStatusCode.Conflict) return;
        Check(resp);
    }

    public async Task DownloadTrainingFileAsync(Guid jobId, string token, string destination, CancellationToken ct)
    {
        using var resp = await _http.GetAsync(Rel(TrainingApi.File(jobId, token)), HttpCompletionOption.ResponseHeadersRead, ct);
        Check(resp);
        await using var output = File.Create(destination);
        await resp.Content.CopyToAsync(output, ct);
    }

    private static string Rel(string path) => path.TrimStart('/');

    private static void Check(HttpResponseMessage resp)
    {
        if (resp.StatusCode == HttpStatusCode.Unauthorized)
            throw new UnauthorizedAccessException("The control plane rejected the agent token (revoked or wrong). Register the agent again.");
        resp.EnsureSuccessStatusCode();
    }
}
