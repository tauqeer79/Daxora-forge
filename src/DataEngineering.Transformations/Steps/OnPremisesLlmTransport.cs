namespace DataEngineering.Transformations.Steps;

/// <summary>All production LLM traffic, including probes and embeddings, stays on the selected enterprise origin.</summary>
public static class OnPremisesLlmTransport
{
    public static bool IsAuthorized(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && uri.Scheme == Uri.UriSchemeHttps &&
        uri.IdnHost.Equals("llmapi.govai.ae", StringComparison.OrdinalIgnoreCase) &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0;

    public static HttpClient Create(TimeSpan timeout) => new(new Guard())
    {
        Timeout = timeout
    };

    private sealed class Guard : DelegatingHandler
    {
        public Guard() : base(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (!IsAuthorized(request.RequestUri))
                throw new InvalidOperationException("AI requests require the authorized HTTPS GovAI endpoint.");
            var bearer = request.Headers.Authorization;
            if (bearer?.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) != true ||
                string.IsNullOrWhiteSpace(bearer.Parameter))
                throw new InvalidOperationException("GovAI credentials are missing. Configure the enterprise API key before analysis. No data was sent.");
            return base.SendAsync(request, cancellationToken);
        }
    }
}
