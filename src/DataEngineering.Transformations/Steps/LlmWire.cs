using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DataEngineering.Domain;

namespace DataEngineering.Transformations.Steps;

public sealed record LlmWireReply(string Text, int? InputTokens, int? OutputTokens);

/// <summary>
/// Request and response shapes for the supported providers, shared by the web app and the agents:
/// OpenAI-compatible (/chat/completions, Bearer key), Azure OpenAI (deployment URL, api-key header) and Anthropic (/v1/messages).
/// </summary>
public static class LlmWire
{
    public const string AzureApiVersion = "2024-10-21";

    public static string Base(string endpoint)
    {
        var e = endpoint.Trim().TrimEnd('/');
        foreach (var suffix in new[] { "/chat/completions", "/completions", "/models", "/embeddings", "/v1/messages", "/messages" })
            if (e.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return e[..^suffix.Length];
        return e;
    }

    private static string AzureRoot(string endpoint)
    {
        var b = Base(endpoint);
        var i = b.IndexOf("/openai", StringComparison.OrdinalIgnoreCase);
        return i >= 0 ? b[..i] : b;
    }

    public static HttpRequestMessage Chat(string provider, string endpoint, string model, string? key, string system, string user, int? maxTokens = null, bool? enableThinking = null)
    {
        HttpRequestMessage req;
        switch (provider)
        {
            case LlmProviders.Anthropic:
            {
                var b = Base(endpoint);
                var url = b.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? b + "/messages" : b + "/v1/messages";
                var body = new { model, max_tokens = maxTokens ?? 4096, temperature = 0, system, messages = new[] { new { role = "user", content = user } } };
                req = new HttpRequestMessage(HttpMethod.Post, url) { Content = Json(body) };
                if (!string.IsNullOrEmpty(key)) req.Headers.Add("x-api-key", key);
                req.Headers.Add("anthropic-version", "2023-06-01");
                return req;
            }
            case LlmProviders.Azure:
            {
                var url = $"{AzureRoot(endpoint)}/openai/deployments/{Uri.EscapeDataString(model)}/chat/completions?api-version={AzureApiVersion}";
                req = new HttpRequestMessage(HttpMethod.Post, url) { Content = Json(OpenAiBody(null, system, user, maxTokens)) };
                if (!string.IsNullOrEmpty(key)) req.Headers.Add("api-key", key);
                return req;
            }
            default:
                req = new HttpRequestMessage(HttpMethod.Post, Base(endpoint) + "/chat/completions") { Content = Json(OpenAiBody(model, system, user, maxTokens, enableThinking)) };
                if (!string.IsNullOrEmpty(key)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                return req;
        }
    }

    private static object OpenAiBody(string? model, string system, string user, int? maxTokens, bool? enableThinking = null)
    {
        var messages = new object[] { new { role = "system", content = system }, new { role = "user", content = user } };
        if (enableThinking is bool thinking)
        {
            var body = new Dictionary<string, object> { ["messages"] = messages, ["temperature"] = 0,
                ["chat_template_kwargs"] = new { enable_thinking = thinking } };
            if (model is not null) body["model"] = model;
            if (maxTokens.HasValue) body["max_tokens"] = maxTokens.Value;
            return body;
        }
        return maxTokens is { } m
            ? model is null ? new { temperature = 0, max_tokens = m, messages } : new { model, temperature = 0, max_tokens = m, messages }
            : model is null ? new { temperature = 0, messages } : (object)new { model, temperature = 0, messages };
    }

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    public static LlmWireReply ParseChat(string provider, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        int? Tok(string obj, string name) => root.TryGetProperty(obj, out var u) && u.ValueKind == JsonValueKind.Object && u.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : null;
        if (provider == LlmProviders.Anthropic)
        {
            var text = string.Concat(root.GetProperty("content").EnumerateArray()
                .Where(c => c.TryGetProperty("type", out var t) && t.GetString() == "text").Select(c => c.GetProperty("text").GetString()));
            return new(text, Tok("usage", "input_tokens"), Tok("usage", "output_tokens"));
        }
        var content = root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
        return new(content, Tok("usage", "prompt_tokens"), Tok("usage", "completion_tokens"));
    }

    public static async Task<LlmWireReply> SendChatAsync(HttpClient http, string provider, string endpoint, string model, string? key, string system, string user, CancellationToken ct, int? maxTokens = null, bool? enableThinking = null)
    {
        using var req = Chat(provider, endpoint, model, key, system, user, maxTokens, enableThinking);
        using var resp = await http.SendAsync(req, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"The LLM endpoint returned {(int)resp.StatusCode}: {(text.Length > 300 ? text[..300] : text)}");
        try { return ParseChat(provider, text); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new InvalidOperationException($"The LLM endpoint answered in an unexpected format: {(text.Length > 200 ? text[..200] : text)}");
        }
    }

    public static HttpRequestMessage Embed(string provider, string endpoint, string model, string? key, IReadOnlyList<string> texts)
    {
        if (provider == LlmProviders.Anthropic) throw new InvalidOperationException("Anthropic has no embeddings API; set an embedding model on an OpenAI-compatible or Azure connection, or use keyword search.");
        HttpRequestMessage req;
        if (provider == LlmProviders.Azure)
        {
            req = new HttpRequestMessage(HttpMethod.Post, $"{AzureRoot(endpoint)}/openai/deployments/{Uri.EscapeDataString(model)}/embeddings?api-version={AzureApiVersion}") { Content = Json(new { input = texts }) };
            if (!string.IsNullOrEmpty(key)) req.Headers.Add("api-key", key);
            return req;
        }
        req = new HttpRequestMessage(HttpMethod.Post, Base(endpoint) + "/embeddings") { Content = Json(new { model, input = texts }) };
        if (!string.IsNullOrEmpty(key)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return req;
    }

    public static List<float[]> ParseEmbed(string json, int expected)
    {
        using var doc = JsonDocument.Parse(json);
        var items = doc.RootElement.GetProperty("data").EnumerateArray()
            .Select(d => (Index: d.TryGetProperty("index", out var i) ? i.GetInt32() : 0, Vector: d.GetProperty("embedding").EnumerateArray().Select(v => v.GetSingle()).ToArray()))
            .OrderBy(x => x.Index).Select(x => x.Vector).ToList();
        if (items.Count != expected) throw new InvalidOperationException($"The embedding endpoint returned {items.Count} vectors for {expected} texts.");
        return items;
    }
}
