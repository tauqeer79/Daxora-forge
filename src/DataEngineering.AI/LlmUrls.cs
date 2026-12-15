namespace DataEngineering.AI;

/// <summary>Accepts the base URL, or a pasted full URL ending in /chat/completions or /models, and returns the base.</summary>
public static class LlmUrls
{
    public static string Base(string endpoint)
    {
        var e = endpoint.Trim().TrimEnd('/');
        foreach (var suffix in new[] { "/chat/completions", "/completions", "/models" })
            if (e.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return e[..^suffix.Length];
        return e;
    }
}
