using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DataEngineering.Application.Security;

/// <summary>Pure pieces of the OIDC code flow, kept here so they are unit-tested.</summary>
public static class OidcProtocol
{
    /// <summary>PKCE S256 code challenge (RFC 7636).</summary>
    public static string Challenge(string verifier) => Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Null when the id_token's issuer, audience, expiry and nonce are right; otherwise the problem.</summary>
    public static string? CheckIdToken(string idToken, string issuer, string clientId, string nonce)
    {
        var parts = idToken.Split('.');
        if (parts.Length < 2) return "malformed token";
        JsonDocument payload;
        try { payload = JsonDocument.Parse(Base64Url(parts[1])); } catch { return "unreadable payload"; }
        using (payload)
        {
            var r = payload.RootElement;
            if (issuer.Length > 0 && (!r.TryGetProperty("iss", out var iss) || iss.GetString() != issuer)) return "wrong issuer";
            var aud = r.TryGetProperty("aud", out var a) ? a : default;
            var audOk = aud.ValueKind == JsonValueKind.String ? aud.GetString() == clientId
                : aud.ValueKind == JsonValueKind.Array && aud.EnumerateArray().Any(x => x.GetString() == clientId);
            if (!audOk) return "issued for another client";
            if (!r.TryGetProperty("exp", out var exp) || DateTimeOffset.FromUnixTimeSeconds(exp.GetInt64()) < DateTimeOffset.UtcNow.AddMinutes(-2)) return "expired";
            if (!r.TryGetProperty("nonce", out var n) || n.GetString() != nonce) return "nonce mismatch";
            return null;
        }
    }

    /// <summary>
    /// Entra ID leaves the groups out of the token when a person is in more than 200 (the "groups overage") and says so
    /// with _claim_names.groups (or hasgroups = true).
    /// </summary>
    public static bool GroupsOverage(JsonElement claims) =>
        claims.ValueKind == JsonValueKind.Object
        && (claims.TryGetProperty("_claim_names", out var names) && names.ValueKind == JsonValueKind.Object && names.TryGetProperty("groups", out _)
            || claims.TryGetProperty("hasgroups", out var hg) && hg.ValueKind == JsonValueKind.True);

    /// <summary>
    /// The person's group IDs from Microsoft Graph (POST /me/getMemberObjects) with the sign-in's access token. Needs the
    /// GroupMember.Read.All delegated permission (admin consent) on the app registration, and that scope at sign-in.
    /// </summary>
    public static async Task<IReadOnlyList<string>> GraphGroupsAsync(HttpClient http, string graphBase, string accessToken, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, graphBase.TrimEnd('/') + "/v1.0/me/getMemberObjects")
        {
            Content = new StringContent("{\"securityEnabledOnly\": false}", Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        using var resp = await http.SendAsync(req, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Microsoft Graph did not return your groups ({(int)resp.StatusCode}). The app registration needs the GroupMember.Read.All permission with admin consent, and the sign-in scopes must include it.");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.GetProperty("value").EnumerateArray().Select(v => v.GetString()!).ToList();
    }

    /// <summary>The id_token's claims (already checked by CheckIdToken), or null when unreadable.</summary>
    public static JsonDocument? Payload(string idToken)
    {
        var parts = idToken.Split('.');
        try { return parts.Length >= 2 ? JsonDocument.Parse(Base64Url(parts[1])) : null; } catch (Exception ex) when (ex is FormatException or JsonException) { return null; }
    }

    private static byte[] Base64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

}
