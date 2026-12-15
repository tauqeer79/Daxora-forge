using DataEngineering.Application;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.AI;

/// <summary>HTTP client for the supported providers (OpenAI-compatible, Azure OpenAI, Anthropic). Only the gateway calls it.</summary>
public sealed class ProviderLlmClient : ILlmClient
{
    public async Task<LlmReply> ChatAsync(LlmEndpoint endpoint, string system, string user, CancellationToken ct = default)
    {
        using var http = DataEngineering.Transformations.Steps.OnPremisesLlmTransport.Create(endpoint.Timeout);
        var r = await LlmWire.SendChatAsync(http, endpoint.Provider, endpoint.Endpoint, endpoint.Model, endpoint.ApiKey, system, user, ct, enableThinking: endpoint.EnableThinking);
        return new(r.Text, r.InputTokens, r.OutputTokens);
    }

    public async Task<IReadOnlyList<float[]>> EmbedAsync(LlmEndpoint endpoint, IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(endpoint.EmbeddingModel)) throw new InvalidOperationException("No embedding model is set for this LLM connection.");
        using var http = DataEngineering.Transformations.Steps.OnPremisesLlmTransport.Create(endpoint.Timeout);
        using var req = LlmWire.Embed(endpoint.Provider, endpoint.Endpoint, endpoint.EmbeddingModel, endpoint.ApiKey, texts);
        using var resp = await http.SendAsync(req, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"The embedding endpoint returned {(int)resp.StatusCode}: {(text.Length > 300 ? text[..300] : text)}");
        return LlmWire.ParseEmbed(text, texts.Count);
    }
}
