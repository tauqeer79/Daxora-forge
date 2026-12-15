using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DataEngineering.Application;

namespace DataEngineering.AI;

/// <summary>
/// Checks an OpenAI-compatible endpoint (vLLM, Ollama, LM Studio, TGI, Azure-style gateways):
/// GET {endpoint}/models must answer and list the configured model. No prompt is sent.
/// </summary>
public sealed class OpenAiCompatibleHealthCheck : ILlmHealthCheck
{
    public async Task<HealthResult> CheckAsync(LlmEndpoint endpoint, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (endpoint.Provider != DataEngineering.Domain.LlmProviders.OpenAi)
        {
            // Azure and Anthropic: prove the model answers a one-token request.
            try
            {
                using var http0 = DataEngineering.Transformations.Steps.OnPremisesLlmTransport.Create(endpoint.Timeout);
                await DataEngineering.Transformations.Steps.LlmWire.SendChatAsync(http0, endpoint.Provider, endpoint.Endpoint, endpoint.Model, endpoint.ApiKey, "Reply with OK.", "ping", ct, maxTokens: 5);
                return new(true, $"Reachable; {DataEngineering.Domain.LlmProviders.Label(endpoint.Provider)} model '{endpoint.Model}' answered a test request.", sw.Elapsed);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return new(false, $"No response within {endpoint.Timeout.TotalSeconds:0} seconds.", sw.Elapsed); }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or UriFormatException) { return new(false, ex.Message, sw.Elapsed); }
        }
        try
        {
            using var http = DataEngineering.Transformations.Steps.OnPremisesLlmTransport.Create(endpoint.Timeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, LlmUrls.Base(endpoint.Endpoint) + "/models");
            if (!string.IsNullOrEmpty(endpoint.ApiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.ApiKey);
            using var resp = await http.SendAsync(req, ct);
            if (resp.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.MethodNotAllowed)
            {
                // Some gateways do not publish /models: prove the model answers with a one-token chat request instead.
                using var ping = new HttpRequestMessage(HttpMethod.Post, LlmUrls.Base(endpoint.Endpoint) + "/chat/completions")
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { model = endpoint.Model, max_tokens = 1, temperature = 0, messages = new[] { new { role = "user", content = "ping" } } }),
                        System.Text.Encoding.UTF8, "application/json"),
                };
                if (!string.IsNullOrEmpty(endpoint.ApiKey)) ping.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.ApiKey);
                using var pr = await http.SendAsync(ping, ct);
                if (pr.IsSuccessStatusCode) return new(true, $"Reachable; model '{endpoint.Model}' answered a test request (this endpoint does not list /models).", sw.Elapsed);
                var detail = await pr.Content.ReadAsStringAsync(ct);
                return new(false, $"/models answered {(int)resp.StatusCode} and /chat/completions answered {(int)pr.StatusCode}: {(detail.Length > 200 ? detail[..200] : detail)}", sw.Elapsed);
            }
            if (!resp.IsSuccessStatusCode)
                return new(false, $"The endpoint answered {(int)resp.StatusCode} {resp.ReasonPhrase} for /models.", sw.Elapsed);

            var body = await resp.Content.ReadFromJsonAsync<JsonElement>(ct);
            var ids = body.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
                ? data.EnumerateArray().Select(m => m.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "").Where(s => s.Length > 0).ToList()
                : [];
            if (ids.Count == 0)
                return new(true, "The endpoint is reachable but did not list any models.", sw.Elapsed);
            if (ids.Any(i => string.Equals(i, endpoint.Model, StringComparison.OrdinalIgnoreCase)))
                return new(true, $"Reachable; model '{endpoint.Model}' is available ({ids.Count} models listed).", sw.Elapsed);
            return new(false, $"Reachable, but model '{endpoint.Model}' is not listed. Available: {string.Join(", ", ids.Take(8))}{(ids.Count > 8 ? ", …" : "")}.", sw.Elapsed);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(false, $"No response within {endpoint.Timeout.TotalSeconds:0} seconds.", sw.Elapsed);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or UriFormatException)
        {
            return new(false, ex.Message, sw.Elapsed);
        }
    }
}
