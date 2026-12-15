using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Files;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Rest;

/// <summary>
/// Any HTTP API as a source. Each endpoint is an object. Responses may be JSON, JSON Lines, XML or CSV (detected from the
/// content type or the body); records are found at a JSON path or detected automatically; nested objects become dotted
/// columns and an optional nested array becomes one row per item. Pagination: page number, offset/limit, next link in the
/// body, Link header, or cursor, with "has more" / total-pages stop fields and protection against APIs that ignore paging.
/// Authentication: bearer, API key (header or query), basic, OAuth 2.0 client credentials or a login request.
/// An optional parameter carries the incremental watermark (the agent still re-checks every row).
/// </summary>
public sealed class RestConnector : IConnector, ISourceConnector
{
    public const string Key = "rest";
    public const string None = "None", Bearer = "Bearer token", ApiKey = "API key header", ApiKeyQuery = "API key in query string",
        Basic = "Basic (user and password)", OAuthClient = "OAuth 2.0 client credentials", Login = "Token from a login request";
    public const string NoPaging = "None", PageNumber = "Page number", OffsetLimit = "Offset and limit", NextLink = "Next link in the response",
        LinkHeader = "Link header (rel=next)", Cursor = "Cursor";
    // Used by the business-app connectors (their secrets are assembled in memory on the agent, never stored as settings).
    public const string OAuth1 = "OAuth 1.0 token-based", RefreshToken = "OAuth 2.0 refresh token", GoogleServiceAccount = "Google service account";
    public const string AutoFormat = "Auto-detect", Json = "JSON", JsonLines = "JSON Lines", Xml = "XML", Csv = "CSV";
    public const int MaxPages = 100_000;
    public const int SchemaSampleRecords = 200;

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "REST API", "API", ConnectionRole.Source,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.IncrementalRead,
        [
            new("baseUrl", "Base URL", FieldKind.Url, Required: true, Placeholder: "https://api.example.com/v1/"),
            new("endpoints", "Endpoints (name=path, separated by ; or new lines)", FieldKind.Text, Required: true, Placeholder: "orders=orders; customers=customers?status=active",
                Help: "Each endpoint becomes an object you can preview, profile and load. Paths may use {today}, {yesterday} and {now}."),
            new("format", "Response format", FieldKind.Choice, Default: AutoFormat, Choices: [AutoFormat, Json, JsonLines, Xml, Csv],
                Help: "Auto-detect reads the content type and the body. XML and CSV are converted to records like JSON."),
            new("recordsPath", "Records at path", FieldKind.Text, Placeholder: "blank = find automatically",
                Help: "Dotted path to the list of records, e.g. data, result.items or orders.order. Blank: the largest list in the response is used."),
            new("explodePath", "One row per item of (optional)", FieldKind.Text, Placeholder: "lines",
                Help: "A list inside each record (e.g. order lines). Each item becomes a row that keeps the parent's fields."),
            new("flattenDepth", "Nested levels to flatten", FieldKind.Number, Default: "3", Help: "Deeper objects and lists are kept as JSON text."),
            new("method", "HTTP method", FieldKind.Choice, Default: "GET", Choices: ["GET", "POST"]),
            new("body", "POST body (JSON)", FieldKind.Text, VisibleWhen: "method=POST", Placeholder: "{\"page\": {page}, \"size\": {size}, \"since\": \"{since}\"}",
                Help: "Placeholders: {page}, {offset}, {size}, {cursor}, {since}, {today}, {yesterday}, {now}."),
            new("headers", "Extra headers (Name: value; …)", FieldKind.Text, Placeholder: "Accept-Language: en; X-Tenant: 42",
                Help: "Sent with every request. Put secrets in the secret field, not here."),
            new("queryParams", "Extra query parameters", FieldKind.Text, Placeholder: "status=active&expand=lines"),
            new("auth", "Authentication", FieldKind.Choice, Default: None, Choices: [None, Bearer, ApiKey, ApiKeyQuery, Basic, OAuthClient, Login]),
            new("tokenUrl", "OAuth token URL", FieldKind.Url, VisibleWhen: "auth=" + OAuthClient),
            new("clientId", "OAuth client ID", FieldKind.Text, VisibleWhen: "auth=" + OAuthClient),
            new("scope", "OAuth scope", FieldKind.Text, VisibleWhen: "auth=" + OAuthClient),
            new("headerName", "API key header", FieldKind.Text, Default: "X-API-Key", VisibleWhen: "auth=" + ApiKey),
            new("keyParam", "API key query parameter", FieldKind.Text, Default: "api_key", VisibleWhen: "auth=" + ApiKeyQuery),
            new("loginUrl", "Login URL", FieldKind.Url, VisibleWhen: "auth=" + Login, Placeholder: "https://api.example.com/auth/login"),
            new("loginBody", "Login body (JSON)", FieldKind.Text, VisibleWhen: "auth=" + Login, Default: "{\"username\": \"{username}\", \"password\": \"{password}\"}",
                Help: "{password} is the secret below."),
            new("tokenPath", "Token at path in the login response", FieldKind.Text, VisibleWhen: "auth=" + Login, Placeholder: "access_token"),
            new("username", "Username", FieldKind.Text, VisibleWhen: "auth=" + Basic + "|" + Login),
            new("secret", "Token, key, password or client secret", FieldKind.Secret),
            new("rateLimit", "Max requests per second", FieldKind.Number, Placeholder: "unlimited", Help: "Requests are spaced so the API's rate limit is respected."),
            new("maxRetries", "Retries on 429 / 5xx", FieldKind.Number, Default: "3", Help: "Waits as the API's Retry-After header says, otherwise backs off exponentially."),
            new("paging", "Pagination", FieldKind.Choice, Default: NoPaging, Choices: [NoPaging, PageNumber, OffsetLimit, NextLink, LinkHeader, Cursor]),
            new("pageParam", "Page / offset / cursor parameter", FieldKind.Text, Placeholder: "page, offset or cursor"),
            new("sizeParam", "Page size parameter", FieldKind.Text, Placeholder: "per_page or limit"),
            new("pageSize", "Page size", FieldKind.Number, Default: "100"),
            new("nextPath", "Next link / next cursor at path", FieldKind.Text, Placeholder: "links.next or meta.next_cursor"),
            new("firstPage", "First page number", FieldKind.Number, Default: "1", VisibleWhen: "paging=" + PageNumber),
            new("hasMorePath", "Stop when this field is false (optional)", FieldKind.Text, Placeholder: "has_more"),
            new("totalPagesPath", "Total pages at path (optional)", FieldKind.Text, Placeholder: "meta.total_pages", VisibleWhen: "paging=" + PageNumber),
            new("sinceParam", "Incremental parameter (optional)", FieldKind.Text, Placeholder: "updated_since",
                Help: "Sent as ?updated_since=<last watermark> on incremental loads. The agent still filters every row."),
            new("sinceFormat", "Incremental value format", FieldKind.Text, Placeholder: "yyyy-MM-ddTHH:mm:ss", Help: ".NET date format, or 'unix' for epoch seconds."),
        ],
        [],
        "Any HTTP API: JSON, XML or CSV responses; endpoints become objects, nested fields become columns.");

    // ------------------------------------------------------------------ settings

    internal sealed record Settings(Uri Base, IReadOnlyDictionary<string, string> Endpoints, string RecordsPath, string Paging, string PageParam,
        string SizeParam, int PageSize, string NextPath, int FirstPage, string SinceParam)
    {
        public ConnectorContext Context { get; init; } = null!;
        public string Method { get; init; } = "GET";
        public string Body { get; init; } = "";
        public string Format { get; init; } = AutoFormat;
        public string ExplodePath { get; init; } = "";
        public int FlattenDepth { get; init; } = 3;
        public string HasMorePath { get; init; } = "";
        public string TotalPagesPath { get; init; } = "";
        public string QueryParams { get; init; } = "";
        public string SinceFormat { get; init; } = "";
    }

    internal static Settings Read(ConnectorContext c)
    {
        var url = c.Get("baseUrl");
        if (!Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var b) || b.Scheme is not ("http" or "https"))
            throw new ArgumentException("Base URL must be an absolute http or https address.");
        var endpoints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in c.Get("endpoints").Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            // "name=path" unless the '=' belongs to the query string (path?x=1).
            var q = part.IndexOf('?');
            var named = eq > 0 && (q < 0 || eq < q);
            var name = named ? part[..eq].Trim() : part.Trim('/').Split('?')[0].Split('/').Last();
            var path = named ? part[(eq + 1)..].Trim() : part;
            if (name.Length == 0 || path.Length == 0) continue;
            if (Uri.TryCreate(path, UriKind.Absolute, out var abs) && abs.Scheme is "http" or "https") throw new ArgumentException($"Endpoint '{name}' must be a path relative to the base URL.");
            endpoints[name] = path.TrimStart('/');
        }
        if (endpoints.Count == 0) throw new ArgumentException("List at least one endpoint as name=path.");
        var size = int.TryParse(c.Get("pageSize", "100"), out var s) ? Math.Clamp(s, 1, 10_000) : 100;
        var first = int.TryParse(c.Get("firstPage", "1"), out var f) ? f : 1;
        var depth = int.TryParse(c.Get("flattenDepth", "3"), out var d) ? Math.Clamp(d, 1, 8) : 3;
        return new(b, endpoints, c.Get("recordsPath").Trim(), c.Get("paging", NoPaging), c.Get("pageParam"), c.Get("sizeParam"), size, c.Get("nextPath").Trim(), first, c.Get("sinceParam"))
        {
            Context = c, Method = c.Get("method", "GET").ToUpperInvariant() == "POST" ? "POST" : "GET", Body = c.Get("body"),
            Format = c.Get("format", AutoFormat), ExplodePath = c.Get("explodePath").Trim(), FlattenDepth = depth,
            HasMorePath = c.Get("hasMorePath").Trim(), TotalPagesPath = c.Get("totalPagesPath").Trim(), QueryParams = c.Get("queryParams").Trim().TrimStart('?'),
            SinceFormat = c.Get("sinceFormat").Trim(),
        };
    }

    /// <summary>"Name: value; Name2: value2" (or one per line).</summary>
    internal static IEnumerable<(string Name, string Value)> ParseHeaders(string text)
    {
        foreach (var part in text.Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = part.IndexOf(':');
            if (i <= 0) continue;
            var name = part[..i].Trim();
            if (!Regex.IsMatch(name, "^[A-Za-z0-9-]+$")) throw new ArgumentException($"'{name}' is not a valid header name.");
            if (name.Equals("Host", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("The Host header cannot be overridden.");
            yield return (name, part[(i + 1)..].Trim());
        }
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SocketsHttpHandler> Handlers = new();

    /// <summary>
    /// One connection pool per API and credentials, kept for the life of the process, so stream cycles and paged reads
    /// reuse open TCP/TLS connections instead of a new handshake every run. Cookies stay within the same API and
    /// credentials; connections are recycled every few minutes so DNS changes are picked up.
    /// </summary>
    public static SocketsHttpHandler SharedHandler(ConnectorContext c, Uri baseUri)
    {
        var who = string.Join("\u0001", c.Settings.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key + "=" + kv.Value)) + "\u0001" + c.Secret;
        var key = baseUri.GetLeftPart(UriPartial.Authority) + "|" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(who)));
        if (Handlers.Count > 256) Handlers.Clear(); // handlers in use keep working; idle ones close their connections on their own
        return Handlers.GetOrAdd(key, _ => new SocketsHttpHandler
        {
            AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All,
            UseCookies = true, CookieContainer = new CookieContainer(),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5), PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            ConnectCallback = ConnectGuardedAsync,
        });
    }

    /// <summary>
    /// Cloud instance metadata services (169.254.0.0/16, fe80::/10, fd00:ec2::254) hold machine credentials. The address is
    /// checked when the connection is made, after DNS, so a name that resolves there (or is re-pointed there) is refused too.
    /// Private and on-premises addresses stay reachable: internal APIs are a normal source.
    /// </summary>
    public static bool IsMetadataAddress(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (b.Length == 4) return b[0] == 169 && b[1] == 254;
        return ip.IsIPv6LinkLocal || ip.Equals(IPAddress.Parse("fd00:ec2::254"));
    }

    private static async ValueTask<Stream> ConnectGuardedAsync(SocketsHttpConnectionContext ctx, CancellationToken ct)
    {
        var addresses = IPAddress.TryParse(ctx.DnsEndPoint.Host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
        var allowed = addresses.Where(a => !IsMetadataAddress(a)).ToArray();
        if (allowed.Length == 0 && addresses.Length > 0)
            throw new HttpRequestException($"{ctx.DnsEndPoint.Host} resolves to a cloud metadata address; connections there are refused.");
        var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, ctx.DnsEndPoint.Port, ct);
            return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }

    internal static async Task<HttpClient> CreateClientAsync(ConnectorContext c, Uri baseUri, CancellationToken ct)
    {
        GuardHost(baseUri);
        HttpMessageHandler handler = SharedHandler(c, baseUri);
        if (c.Get("auth") == OAuth1) handler = new OAuth1Handler(c) { InnerHandler = handler };   // signs every request
        var http = new HttpClient(handler, disposeHandler: false) { BaseAddress = baseUri, Timeout = c.Timeout };
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json, application/xml;q=0.9, text/csv;q=0.8, */*;q=0.5");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Daxora ETL/1.15");
        try
        {
            foreach (var (n, v) in ParseHeaders(c.Get("headers"))) http.DefaultRequestHeaders.TryAddWithoutValidation(n, v);
            switch (c.Get("auth", None))
            {
                case Bearer: http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", c.Secret ?? ""); break;
                case ApiKey: http.DefaultRequestHeaders.TryAddWithoutValidation(c.Get("headerName", "X-API-Key"), c.Secret ?? ""); break;
                case Basic: http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{c.Get("username")}:{c.Secret}"))); break;
                case OAuthClient: http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await ClientCredentialsTokenAsync(c, ct)); break;
                case Login: http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await LoginTokenAsync(c, baseUri, ct)); break;
                case RefreshToken: http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await RefreshTokenAsync(c, ct)); break;
                case GoogleServiceAccount: http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await GoogleTokenAsync(c.Secret ?? "", c.Get("scope"), ct)); break;
            }
        }
        catch { http.Dispose(); throw; }
        return http;
    }

    /// <summary>OAuth 2.0 client-credentials grant (RFC 6749 §4.4). The token is fetched per run and never stored.</summary>
    internal static async Task<string> ClientCredentialsTokenAsync(ConnectorContext c, CancellationToken ct)
    {
        if (!Uri.TryCreate(c.Get("tokenUrl"), UriKind.Absolute, out var tokenUri) || tokenUri.Scheme is not ("http" or "https"))
            throw new ArgumentException("Set the OAuth token URL.");
        GuardHost(tokenUri);
        using var http = new HttpClient { Timeout = c.Timeout };
        // client_secret_post by default; "tokenAuth=basic" sends the client ID and secret as HTTP Basic (Xero, some others).
        var basic = c.Get("tokenAuth").Equals("basic", StringComparison.OrdinalIgnoreCase);
        var form = new List<KeyValuePair<string, string>> { new("grant_type", "client_credentials") };
        if (!basic) { form.Add(new("client_id", c.Get("clientId"))); form.Add(new("client_secret", c.Secret ?? "")); }
        if (c.Get("scope").Length > 0) form.Add(new("scope", c.Get("scope")));
        using var tokenReq = new HttpRequestMessage(HttpMethod.Post, tokenUri) { Content = new FormUrlEncodedContent(form) };
        if (basic) tokenReq.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{c.Get("clientId")}:{c.Secret}")));
        using var resp = await http.SendAsync(tokenReq, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"The OAuth token endpoint returned {(int)resp.StatusCode}: {Clip(text)}");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.TryGetProperty("access_token", out var t) && t.GetString() is { Length: > 0 } token
            ? token : throw new InvalidOperationException("The OAuth token response has no access_token.");
    }

    /// <summary>OAuth 2.0 refresh-token grant (RFC 6749 §6): a long-lived refresh token from a one-time consent gives a fresh access token per run.</summary>
    internal static async Task<string> RefreshTokenAsync(ConnectorContext c, CancellationToken ct)
    {
        if (!Uri.TryCreate(c.Get("tokenUrl"), UriKind.Absolute, out var tokenUri) || !(tokenUri.Scheme == "https" || tokenUri.Scheme == "http" && tokenUri.IsLoopback))
            throw new ArgumentException("The OAuth token URL must be https (the refresh token and client secret are sent to it).");
        GuardHost(tokenUri);
        using var http = new HttpClient { Timeout = c.Timeout };
        var form = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = c.Get("refreshToken"), ["client_id"] = c.Get("clientId"), ["client_secret"] = c.Secret ?? "" };
        using var resp = await http.PostAsync(tokenUri, new FormUrlEncodedContent(form), ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"The token endpoint refused the refresh token ({(int)resp.StatusCode}): {Clip(text)}. If it was revoked or expired, create a new one.");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.TryGetProperty("access_token", out var t) && t.GetString() is { Length: > 0 } token ? token : throw new InvalidOperationException("The token response has no access_token.");
    }

    /// <summary>Google service account (JSON key): an RS256-signed JWT exchanged for an access token (RFC 7523). The key never leaves the agent.</summary>
    public static async Task<string> GoogleTokenAsync(string keyJson, string scope, CancellationToken ct)
    {
        string email, pem, tokenUrl;
        try
        {
            using var key = JsonDocument.Parse(keyJson);
            email = key.RootElement.GetProperty("client_email").GetString()!;
            pem = key.RootElement.GetProperty("private_key").GetString()!;
            tokenUrl = key.RootElement.TryGetProperty("token_uri", out var tu) ? tu.GetString()! : "https://oauth2.googleapis.com/token";
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        { throw new ArgumentException("Paste the service account's JSON key (it has client_email and private_key)."); }
        if (!Uri.TryCreate(tokenUrl, UriKind.Absolute, out var tokenUri) || !(tokenUri.Scheme == "https" || tokenUri.IsLoopback)) throw new ArgumentException("The key's token_uri is not an https address.");
        GuardHost(tokenUri);
        static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var header = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        var claims = B64(JsonSerializer.SerializeToUtf8Bytes(new { iss = email, scope, aud = tokenUrl, iat = now, exp = now + 3600 }));
        using var rsa = System.Security.Cryptography.RSA.Create();
        rsa.ImportFromPem(pem);
        var sig = B64(rsa.SignData(Encoding.ASCII.GetBytes(header + "." + claims), System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1));
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var resp = await http.PostAsync(tokenUri, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = header + "." + claims + "." + sig,
        }), ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"Google refused the service account ({(int)resp.StatusCode}): {Clip(text)}");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.GetProperty("access_token").GetString()!;
    }

    /// <summary>POSTs the login body (credentials JSON-escaped) and reads the token. Same-host only; the token is never stored.</summary>
    internal static async Task<string> LoginTokenAsync(ConnectorContext c, Uri baseUri, CancellationToken ct)
    {
        if (!Uri.TryCreate(c.Get("loginUrl"), UriKind.Absolute, out var loginUri) || loginUri.Scheme is not ("http" or "https"))
            throw new ArgumentException("Set the login URL.");
        GuardHost(loginUri);
        string J(string v) => JsonSerializer.Serialize(v)[1..^1];
        var body = c.Get("loginBody", "{\"username\": \"{username}\", \"password\": \"{password}\"}")
            .Replace("{username}", J(c.Get("username"))).Replace("{password}", J(c.Secret ?? ""));
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = c.Timeout };
        using var resp = await http.PostAsync(loginUri, new StringContent(body, Encoding.UTF8, "application/json"), ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"The login request returned {(int)resp.StatusCode}: {Clip(text)}");
        using var doc = JsonDocument.Parse(text);
        var path = c.Get("tokenPath");
        var candidates = path.Length > 0 ? [path] : new[] { "access_token", "token", "accessToken", "data.token", "data.access_token", "jwt", "id_token" };
        foreach (var p in candidates)
            if (At(doc.RootElement, p) is { ValueKind: JsonValueKind.String } t && t.GetString() is { Length: > 0 } token) return token;
        throw new InvalidOperationException($"No token found in the login response{(path.Length > 0 ? $" at '{path}'" : "")}; set 'Token at path'.");
    }

    private static readonly ConditionalWeakTable<HttpClient, StrongBox<DateTime>> LastCall = new();

    internal sealed record ApiResponse(JsonElement Root, string? LinkNext, string Format);

    /// <summary>JSON-only call kept for the OData connector.</summary>
    internal static async Task<JsonElement> GetJsonAsync(HttpClient http, string url, ConnectorContext c, CancellationToken ct, string method = "GET", string? body = null) =>
        (await SendAsync(http, url, c, ct, method, body, Json)).Root;

    /// <summary>
    /// One API call with rate limiting and retries: 429 and 5xx are retried (Retry-After honoured, otherwise 1, 2, 4… s),
    /// other errors fail at once. The body is parsed as JSON, JSON Lines, XML or CSV and returned as a JSON element.
    /// </summary>
    internal static async Task<ApiResponse> SendAsync(HttpClient http, string url, ConnectorContext c, CancellationToken ct, string method, string? body, string format)
    {
        var perSecond = double.TryParse(c.Get("rateLimit"), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) && r > 0 ? r : 0;
        var maxRetries = Math.Clamp(c.GetInt("maxRetries") ?? 3, 0, 10);
        if (c.Get("auth", None) == ApiKeyQuery)
            url += (url.Contains('?') ? "&" : "?") + Esc(c.Get("keyParam", "api_key")) + "=" + Esc(c.Secret ?? "");
        for (var attempt = 0; ; attempt++)
        {
            if (perSecond > 0)
            {
                var last = LastCall.GetOrCreateValue(http);
                var gap = TimeSpan.FromSeconds(1 / perSecond) - (DateTime.UtcNow - last.Value);
                if (gap > TimeSpan.Zero) await Task.Delay(gap, ct);
                last.Value = DateTime.UtcNow;
            }
            using var req = new HttpRequestMessage(method == "POST" ? HttpMethod.Post : HttpMethod.Get, url);
            if (method == "POST") req.Content = new StringContent(body ?? "{}", Encoding.UTF8, "application/json");
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            var status = (int)resp.StatusCode;
            if ((status == 429 || status >= 500) && attempt < maxRetries)
            {
                var wait = resp.Headers.RetryAfter?.Delta ?? (resp.Headers.RetryAfter?.Date is { } at ? at - DateTimeOffset.UtcNow : TimeSpan.FromSeconds(Math.Pow(2, attempt)));
                await Task.Delay(wait < TimeSpan.Zero ? TimeSpan.Zero : wait > TimeSpan.FromMinutes(2) ? TimeSpan.FromMinutes(2) : wait, ct);
                continue;
            }
            var shown = Redact(url, c);
            if (status is >= 300 and < 400) throw new InvalidOperationException($"The API redirected ({status}); use the final URL as the base URL.");
            if (!resp.IsSuccessStatusCode)
            {
                var text = await resp.Content.ReadAsStringAsync(ct);
                throw new InvalidOperationException($"{method} {shown} returned {status} {resp.ReasonPhrase}{(attempt > 0 ? $" after {attempt} retr{(attempt == 1 ? "y" : "ies")}" : "")}: {Clip(text)}");
            }
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            var contentType = resp.Content.Headers.ContentType?.MediaType ?? "";
            var fmt = format == AutoFormat ? DetectFormat(contentType, bytes) : format;
            JsonElement root;
            try { root = Parse(bytes, fmt); }
            catch (Exception ex) when (ex is JsonException or System.Xml.XmlException or FormatException)
            {
                throw new InvalidOperationException($"{shown} did not return valid {fmt}: {ex.Message}" + (format == AutoFormat ? " Set 'Response format' if the content type is wrong." : ""));
            }
            return new(root, LinkNextFrom(resp), fmt);
        }
    }

    /// <summary>Refuses cloud metadata addresses (169.254.0.0/16), the usual server-side request forgery target.</summary>
    internal static void GuardHost(Uri uri)
    {
        if (IPAddress.TryParse(uri.Host, out var ip) && ip.GetAddressBytes() is [169, 254, ..])
            throw new ArgumentException("Link-local addresses (169.254.x.x) are not allowed.");
        if (uri.Host.Equals("metadata.google.internal", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Cloud metadata endpoints are not allowed.");
    }

    internal static string Redact(string url, ConnectorContext c) =>
        string.IsNullOrEmpty(c.Secret) ? url : url.Replace(Esc(c.Secret), "***").Replace(c.Secret, "***");

    private static string Clip(string t) => t.Length > 200 ? t[..200] + "…" : t;

    /// <summary>RFC 8288: Link: &lt;url&gt;; rel="next".</summary>
    internal static string? LinkNextFrom(HttpResponseMessage resp)
    {
        if (!resp.Headers.TryGetValues("Link", out var values)) return null;
        foreach (var part in string.Join(",", values).Split(','))
        {
            var m = Regex.Match(part, "<([^>]+)>\\s*;.*rel\\s*=\\s*\"?next\"?", RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups[1].Value;
        }
        return null;
    }

    // ------------------------------------------------------------------ parsing

    internal static string DetectFormat(string contentType, byte[] bytes)
    {
        var ct = contentType.ToLowerInvariant();
        if (ct.Contains("ndjson") || ct.Contains("jsonl") || ct.Contains("json-seq")) return JsonLines;
        if (ct.Contains("json")) return Json;
        if (ct.Contains("xml")) return Xml;
        if (ct.Contains("csv") || ct.Contains("tab-separated")) return Csv;
        var text = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 4096)).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        if (text.StartsWith('<')) return Xml;
        if (text.StartsWith('[')) return Json;
        if (text.StartsWith('{'))
        {
            // Several top-level objects, one per line: JSON Lines.
            var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return lines.Length > 1 && lines.Take(3).All(l => l.TrimStart().StartsWith('{') && l.TrimEnd().EndsWith('}')) ? JsonLines : Json;
        }
        return Csv;
    }

    internal static JsonElement Parse(byte[] bytes, string format)
    {
        var text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        switch (format)
        {
            case JsonLines:
            {
                var arr = new JsonArray();
                foreach (var line in text.Split('\n'))
                    if (line.Trim() is { Length: > 0 } l) arr.Add(JsonNode.Parse(l));
                return JsonSerializer.SerializeToElement(arr);
            }
            case Xml:
                return JsonSerializer.SerializeToElement(XmlToJson(XDocument.Parse(text).Root!));
            case Csv:
                return JsonSerializer.SerializeToElement(CsvToJson(text));
            default:
            {
                using var doc = JsonDocument.Parse(text);
                return doc.RootElement.Clone();
            }
        }
    }

    /// <summary>Element → object: attributes as @name, repeated children as arrays, text-only elements as strings.</summary>
    internal static JsonNode? XmlToJson(XElement e)
    {
        if (!e.HasAttributes && !e.HasElements) return JsonValue.Create(e.Value);
        var obj = new JsonObject();
        foreach (var a in e.Attributes().Where(a => !a.IsNamespaceDeclaration)) obj["@" + a.Name.LocalName] = a.Value;
        foreach (var g in e.Elements().GroupBy(x => x.Name.LocalName))
        {
            var items = g.ToList();
            // Lists repeat a child; a container element whose children all share one name is also a list.
            if (items.Count > 1) obj[g.Key] = new JsonArray(items.Select(XmlToJson).ToArray());
            else obj[g.Key] = XmlToJson(items[0]);
        }
        var text = string.Concat(e.Nodes().OfType<XText>().Select(t => t.Value)).Trim();
        if (text.Length > 0) obj["#text"] = text;
        return obj;
    }

    internal static JsonArray CsvToJson(string text)
    {
        var first = text.Split('\n', 2)[0];
        var delimiter = new[] { ',', ';', '\t', '|' }.MaxBy(d => first.Count(ch => ch == d));
        using var csv = new CsvRecordReader(new StringReader(text), delimiter);
        var header = csv.Read() ?? [];
        var names = header.Select((h, i) => h.Trim() is { Length: > 0 } n ? n : $"column{i + 1}").ToList();
        var arr = new JsonArray();
        while (csv.Read() is { } row)
        {
            if (row.Count == 1 && row[0].Length == 0) continue;
            var o = new JsonObject();
            for (var i = 0; i < names.Count; i++) o[names[i]] = i < row.Count ? row[i] : null;
            arr.Add(o);
        }
        return arr;
    }

    // ------------------------------------------------------------------ contract

    public async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var s = Read(context);
        using var http = await CreateClientAsync(context, s.Base, ct);
        var (name, path) = s.Endpoints.First();
        var page = await FetchAsync(http, s, Url(s, path, 0, null, null), Body(s, 0, null, null), ct);
        return new(true, $"Connected. Endpoint '{name}' returned {page.Records.Count} record(s) on its first page ({page.Format}" +
                         (s.RecordsPath.Length == 0 ? $", records found at '{(page.RecordsPath.Length == 0 ? "(the response itself)" : page.RecordsPath)}'" : "") + ").", null, sw.Elapsed);
    }

    public Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct)
    {
        var s = Read(context);
        return Task.FromResult(new DiscoveryResult(s.Endpoints.Select(e => new CatalogObject(e.Key, e.Key, "Endpoint", null, null, null)).ToList(), false,
            "Endpoints come from the connection settings; columns are read from the first records."));
    }

    public async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (options.Query is not null) throw new NotSupportedException("REST sources do not accept SQL queries.");
        var s = Read(context);
        if (!s.Endpoints.TryGetValue(objectPath, out var path)) throw new ArgumentException($"'{objectPath}' is not an endpoint of this connection.");
        var http = await CreateClientAsync(context, s.Base, ct);
        try
        {
            var since = options.HasFilter && (s.SinceParam.Length > 0 || s.Body.Contains("{since}") || path.Contains("{since}")) ? options.FilterAfter : null;
            var pages = Pages(http, s, path, since, ct).GetAsyncEnumerator(ct);
            // Read ahead enough records to decide the columns; they are replayed first.
            var buffered = new List<JsonElement>();
            while (buffered.Count < SchemaSampleRecords && await pages.MoveNextAsync()) buffered.AddRange(pages.Current);
            var columns = InferColumns(buffered, s.FlattenDepth);
            return new RestRowReader(http, pages, buffered, columns, since is not null, options.MaxRows, s.FlattenDepth);
        }
        catch
        {
            http.Dispose();
            throw;
        }
    }

    // ------------------------------------------------------------------ paging

    internal static string Placeholders(string text, object? since = null, string sinceFormat = "")
    {
        var now = DateTime.UtcNow;
        return text.Replace("{today}", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                   .Replace("{yesterday}", now.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                   .Replace("{now}", now.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))
                   .Replace("{since}", since is null ? "" : Format(since, sinceFormat));
    }

    internal static string Url(Settings s, string path, int pageIndex, string? cursor, object? since, long? offset = null)
    {
        var q = new List<string>();
        switch (s.Paging)
        {
            case PageNumber:
                if (s.PageParam.Length > 0) q.Add($"{Esc(s.PageParam)}={s.FirstPage + pageIndex}");
                if (s.SizeParam.Length > 0) q.Add($"{Esc(s.SizeParam)}={s.PageSize}");
                break;
            case OffsetLimit:
                if (s.PageParam.Length > 0) q.Add($"{Esc(s.PageParam)}={offset ?? (long)pageIndex * s.PageSize}");
                if (s.SizeParam.Length > 0) q.Add($"{Esc(s.SizeParam)}={s.PageSize}");
                break;
            case Cursor:
                if (cursor is not null && s.PageParam.Length > 0) q.Add($"{Esc(s.PageParam)}={Esc(cursor)}");
                if (s.SizeParam.Length > 0) q.Add($"{Esc(s.SizeParam)}={s.PageSize}");
                break;
            case NextLink or LinkHeader:
                if (s.SizeParam.Length > 0 && pageIndex == 0) q.Add($"{Esc(s.SizeParam)}={s.PageSize}");
                break;
        }
        if (since is not null && s.SinceParam.Length > 0) q.Add($"{Esc(s.SinceParam)}={Esc(Format(since, s.SinceFormat))}");
        if (s.QueryParams.Length > 0 && pageIndex == 0 || s.QueryParams.Length > 0 && s.Paging is not (NextLink or LinkHeader)) q.Add(Placeholders(s.QueryParams));
        path = PathTemplate(path, since, s.SinceFormat);
        if (q.Count == 0) return path;
        return path + (path.Contains('?') ? "&" : "?") + string.Join("&", q);
    }

    private static string Esc(string v) => Uri.EscapeDataString(v);

    /// <summary>
    /// Endpoint path with the incremental value: "[[when loading changes||otherwise]]" picks a part (the "||otherwise" part is
    /// optional), and {since} inside the path is URL-encoded. Lets an API filter in its own query language (SOQL, OData, JQL…).
    /// </summary>
    public static string PathTemplate(string path, object? since, string sinceFormat = "")
    {
        path = System.Text.RegularExpressions.Regex.Replace(path, @"\[\[(.*?)(?:\|\|(.*?))?\]\]", m => since is null ? m.Groups[2].Value : m.Groups[1].Value);
        if (since is not null) path = path.Replace("{since}", Esc(Format(since, sinceFormat)));
        return Placeholders(path);
    }

    private static string Format(object v, string format = "") => v switch
    {
        DateTime d when format.Equals("unix", StringComparison.OrdinalIgnoreCase) => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        DateTimeOffset o when format.Equals("unix", StringComparison.OrdinalIgnoreCase) => o.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        DateTime d => d.ToString(format.Length > 0 ? format : "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.ToString(format.Length > 0 ? format : "yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };

    private static bool? Bool(JsonElement root, string path) => At(root, path) switch
    {
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        { ValueKind: JsonValueKind.String } v when bool.TryParse(v.GetString(), out var b) => b,
        { ValueKind: JsonValueKind.Number } v => v.GetDouble() != 0,
        _ => null,
    };

    internal static async IAsyncEnumerable<List<JsonElement>> Pages(HttpClient http, Settings s, string path, object? since, [EnumeratorCancellation] CancellationToken ct)
    {
        string? next = Url(s, path, 0, null, since);
        string? cursor = null;
        string? previousFirst = null;
        var learned = 0;      // largest page the API actually returned (it may cap the requested size)
        long offset = 0;      // records received so far (offset paging advances by what arrived)
        for (var page = 0; next is not null && page < MaxPages; page++)
        {
            var resp = await FetchAsync(http, s, next, Body(s, page, cursor, since, offset), ct);
            var records = resp.Records;
            // An API that ignores the paging parameters returns the same page again: stop instead of looping.
            var first = records.Count > 0 ? records[0].GetRawText() : null;
            if (page > 0 && first is not null && first == previousFirst) yield break;
            previousFirst = first;
            if (records.Count == 0) yield break;
            yield return records;
            offset += resp.RawCount;
            if (s.HasMorePath.Length > 0 && Bool(resp.Root, s.HasMorePath) == false) yield break;
            switch (s.Paging)
            {
                case NoPaging: next = null; break;
                case PageNumber or OffsetLimit:
                {
                    if (s.Paging == PageNumber && s.TotalPagesPath.Length > 0 && At(resp.Root, s.TotalPagesPath) is { ValueKind: JsonValueKind.Number } tp
                        && page + 1 >= tp.GetDouble()) { next = null; break; }
                    // A page shorter than the largest seen is the last one. The first page sets the size: when it is shorter than
                    // requested (the API may cap page size), one more request settles it, as an empty page ends the loop.
                    if (page > 0 && resp.RawCount < learned) { next = null; break; }
                    if (s.HasMorePath.Length > 0 && Bool(resp.Root, s.HasMorePath) is null && resp.RawCount < s.PageSize) { next = null; break; }
                    learned = Math.Max(learned, Math.Min(resp.RawCount, s.PageSize));
                    if (page == 0 && resp.RawCount >= s.PageSize) learned = s.PageSize;
                    next = Url(s, path, page + 1, null, since, offset);
                    break;
                }
                case NextLink or LinkHeader:
                {
                    var link = s.Paging == LinkHeader ? resp.LinkNext
                        : s.NextPath.Length == 0 ? null : At(resp.Root, s.NextPath) is { ValueKind: JsonValueKind.String } l ? l.GetString() : null;
                    if (string.IsNullOrWhiteSpace(link)) { next = null; break; }
                    var abs = new Uri(http.BaseAddress!, link);
                    // A next link must stay on the same host, so credentials are never sent elsewhere.
                    if (!string.Equals(abs.Host, http.BaseAddress!.Host, StringComparison.OrdinalIgnoreCase) || abs.Scheme != http.BaseAddress.Scheme)
                        throw new InvalidOperationException($"The API's next link points to another host ({abs.Host}); refusing to follow it.");
                    next = abs.ToString();
                    break;
                }
                case Cursor:
                {
                    // "$last.id": the cursor is a field of the page's last record (Stripe's starting_after).
                    var from = s.NextPath.StartsWith("$last.", StringComparison.Ordinal) ? (JsonElement?)records[^1] : resp.Root;
                    var cpath = s.NextPath.StartsWith("$last.", StringComparison.Ordinal) ? s.NextPath[6..] : s.NextPath;
                    var c = cpath.Length == 0 || from is null ? null : At(from.Value, cpath) is { ValueKind: JsonValueKind.String or JsonValueKind.Number } cv ? cv.ToString() : null;
                    if (string.IsNullOrEmpty(c) || c == cursor) { next = null; break; }
                    cursor = c;
                    next = Url(s, path, page + 1, c, since);
                    break;
                }
            }
        }
    }

    /// <summary>POST body from the template; values are JSON-escaped.</summary>
    internal static string? Body(Settings s, int pageIndex, string? cursor, object? since, long? offset = null)
    {
        if (s.Method != "POST") return null;
        string J(string v) => JsonSerializer.Serialize(v)[1..^1];
        var template = Regex.Replace(s.Body.Length == 0 ? "{}" : s.Body, @"\[\[(.*?)(?:\|\|(.*?))?\]\]", m => since is null ? m.Groups[2].Value : m.Groups[1].Value, RegexOptions.Singleline);
        return Placeholders(template
            .Replace("{page}", (s.FirstPage + pageIndex).ToString(CultureInfo.InvariantCulture))
            .Replace("{offset}", (offset ?? (long)pageIndex * s.PageSize).ToString(CultureInfo.InvariantCulture))
            .Replace("{size}", s.PageSize.ToString(CultureInfo.InvariantCulture))
            .Replace("{cursor}", J(cursor ?? ""))
            .Replace("{since}", J(since is null ? "" : Format(since, s.SinceFormat))));
    }

    /// <summary>RawCount: records before exploding nested lists (what paging counts).</summary>
    internal sealed record Page(List<JsonElement> Records, JsonElement Root, string? LinkNext, string Format, string RecordsPath, int RawCount);

    internal static async Task<Page> FetchAsync(HttpClient http, Settings s, string url, string? body, CancellationToken ct)
    {
        var resp = await SendAsync(http, url, s.Context, ct, s.Method, body, s.Format);
        var (records, path) = Records(resp.Root, s.RecordsPath);
        var raw = records.Count;
        if (s.ExplodePath.Length > 0) records = Explode(records, s.ExplodePath);
        return new(records, resp.Root, resp.LinkNext, resp.Format, path, raw);
    }

    /// <summary>
    /// Records at the configured path, or found automatically: the response itself when it is a list, otherwise the
    /// largest list of objects within four levels (an object where a list is expected counts as one record).
    /// </summary>
    internal static (List<JsonElement> Records, string Path) Records(JsonElement root, string recordsPath)
    {
        if (recordsPath.Length > 0)
        {
            return At(root, recordsPath) switch
            {
                { ValueKind: JsonValueKind.Array } a => (a.EnumerateArray().ToList(), recordsPath),
                { ValueKind: JsonValueKind.Object } o => ([o], recordsPath),
                { ValueKind: JsonValueKind.Null } => ([], recordsPath),
                _ => throw new InvalidOperationException($"No list of records at '{recordsPath}' in the response. Leave 'Records at path' blank to find it automatically."),
            };
        }
        if (root.ValueKind == JsonValueKind.Array) return (root.EnumerateArray().ToList(), "");
        var best = FindLists(root, "", 0).OrderByDescending(x => x.Objects).ThenByDescending(x => x.Count).ThenBy(x => x.Path.Length).FirstOrDefault();
        if (best.Path is not null && best.Count > 0) return (At(root, best.Path)!.Value.EnumerateArray().ToList(), best.Path);
        return root.ValueKind == JsonValueKind.Object ? ([root], "") : ([], "");
    }

    private static IEnumerable<(string Path, int Count, int Objects)> FindLists(JsonElement e, string prefix, int depth)
    {
        if (e.ValueKind != JsonValueKind.Object || depth > 4) yield break;
        foreach (var p in e.EnumerateObject())
        {
            var path = prefix.Length == 0 ? p.Name : $"{prefix}.{p.Name}";
            if (p.Value.ValueKind == JsonValueKind.Array)
            {
                var n = p.Value.GetArrayLength();
                yield return (path, n, p.Value.EnumerateArray().Count(x => x.ValueKind == JsonValueKind.Object) > 0 ? 1 : 0);
            }
            else if (p.Value.ValueKind == JsonValueKind.Object)
                foreach (var x in FindLists(p.Value, path, depth + 1)) yield return x;
        }
    }

    /// <summary>One record per item of the nested list; the parent's other fields are repeated, the item's fields go under the list's name.</summary>
    internal static List<JsonElement> Explode(List<JsonElement> records, string path)
    {
        var name = path.Split('.').Last();
        var output = new List<JsonElement>(records.Count);
        foreach (var r in records)
        {
            if (r.ValueKind != JsonValueKind.Object || At(r, path) is not { ValueKind: JsonValueKind.Array } items || items.GetArrayLength() == 0)
            {
                output.Add(r);
                continue;
            }
            foreach (var item in items.EnumerateArray())
            {
                var o = JsonNode.Parse(r.GetRawText())!.AsObject();
                Remove(o, path);
                o[name] = JsonNode.Parse(item.GetRawText());
                output.Add(JsonSerializer.SerializeToElement(o));
            }
        }
        return output;
    }

    private static void Remove(JsonObject o, string path)
    {
        var parts = path.Split('.');
        JsonObject? cur = o;
        for (var i = 0; i < parts.Length - 1 && cur is not null; i++) cur = cur[parts[i]] as JsonObject;
        cur?.Remove(parts[^1]);
    }

    /// <summary>Dotted path with optional [n] indexes, e.g. data.items, result[0].rows, $.data.</summary>
    internal static JsonElement? At(JsonElement root, string path)
    {
        var cur = root;
        foreach (var raw in path.Trim().TrimStart('$').Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var m = Regex.Match(raw, @"^([^\[]*)((\[\d+\])*)$");
            var name = m.Success ? m.Groups[1].Value : raw;
            if (name.Length > 0)
            {
                if (cur.ValueKind != JsonValueKind.Object || !cur.TryGetProperty(name, out var next)) return null;
                cur = next;
            }
            if (m.Success)
                foreach (Match ix in Regex.Matches(m.Groups[2].Value, @"\[(\d+)\]"))
                {
                    var i = int.Parse(ix.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (cur.ValueKind != JsonValueKind.Array || i >= cur.GetArrayLength()) return null;
                    cur = cur[i];
                }
        }
        return cur;
    }

    // ------------------------------------------------------------------ columns

    /// <summary>Flattens nested objects to dotted names (to <paramref name="levels"/> levels); lists become JSON text.</summary>
    internal static void Flatten(JsonElement e, string prefix, Dictionary<string, JsonElement> into, int depth = 0, int levels = 3)
    {
        foreach (var p in e.EnumerateObject())
        {
            var name = prefix.Length == 0 ? p.Name : $"{prefix}.{p.Name}";
            if (p.Value.ValueKind == JsonValueKind.Object && depth < levels - 1) Flatten(p.Value, name, into, depth + 1, levels);
            else into[name] = p.Value;
        }
    }

    internal static List<SourceColumn> InferColumns(IReadOnlyList<JsonElement> records, int levels = 3)
    {
        var order = new List<string>();
        var kinds = new Dictionary<string, HashSet<JsonValueKind>>();
        var integral = new Dictionary<string, bool>();
        foreach (var r in records)
        {
            var flat = new Dictionary<string, JsonElement>();
            if (r.ValueKind == JsonValueKind.Object) Flatten(r, "", flat, 0, levels);
            else flat["value"] = r; // a list of plain values: one column
            foreach (var (k, v) in flat)
            {
                if (!kinds.ContainsKey(k)) { order.Add(k); kinds[k] = []; integral[k] = true; }
                if (v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) continue;
                kinds[k].Add(v.ValueKind is JsonValueKind.True or JsonValueKind.False ? JsonValueKind.True : v.ValueKind);
                if (v.ValueKind == JsonValueKind.Number && !v.TryGetInt64(out _)) integral[k] = false;
            }
        }
        // A key that was null in some records but an object in others is represented by its dotted children.
        order.RemoveAll(k => kinds[k].Count == 0 && order.Any(o => o.StartsWith(k + ".", StringComparison.Ordinal)));
        return order.Select(k =>
        {
            var set = kinds[k];
            if (set.Count == 1 && set.Contains(JsonValueKind.Number))
                return integral[k] ? new SourceColumn(k, new(CanonicalType.Int64), true, "json number", true) : new SourceColumn(k, new(CanonicalType.Double), true, "json number", true);
            if (set.Count == 1 && set.Contains(JsonValueKind.True)) return new SourceColumn(k, new(CanonicalType.Boolean), true, "json boolean", true);
            // Strings (dates included) are left untyped so the designer infers and converts them, as for CSV.
            return new SourceColumn(k, ColumnType.Text(), true, set.Contains(JsonValueKind.Array) ? "json array" : set.Contains(JsonValueKind.Object) ? "json object" : "json string", false);
        }).ToList();
    }

    internal static object? Value(JsonElement v, SourceColumn c) => v.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => c.IsTyped ? true : "true",
        JsonValueKind.False => c.IsTyped ? false : "false",
        JsonValueKind.Number => c.Type.Type switch
        {
            CanonicalType.Int64 when v.TryGetInt64(out var l) => l,
            CanonicalType.Double => v.GetDouble(),
            _ => v.GetRawText(),
        },
        JsonValueKind.String => v.GetString(),
        _ => v.GetRawText(),
    };
}

internal sealed class RestRowReader(HttpClient http, IAsyncEnumerator<List<JsonElement>> pages, List<JsonElement> buffered,
    IReadOnlyList<SourceColumn> columns, bool filtered, long? maxRows, int levels = 3) : IRowReader
{
    public IReadOnlyList<SourceColumn> Columns { get; } = columns;
    public bool FilterPushedDown { get; } = filtered;

    public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        long n = 0;
        var index = Columns.Select((c, i) => (c.Name, i)).ToDictionary(x => x.Name, x => x.i);
        object?[] Row(JsonElement r)
        {
            var values = new object?[Columns.Count];
            var flat = new Dictionary<string, JsonElement>();
            if (r.ValueKind == JsonValueKind.Object) RestConnector.Flatten(r, "", flat, 0, levels);
            else flat["value"] = r;
            foreach (var (k, v) in flat) if (index.TryGetValue(k, out var i)) values[i] = RestConnector.Value(v, Columns[i]);
            return values;
        }
        foreach (var r in buffered)
        {
            if (maxRows is { } m && n >= m) yield break;
            n++; yield return Row(r);
        }
        while (await pages.MoveNextAsync())
            foreach (var r in pages.Current)
            {
                if (maxRows is { } m && n >= m) yield break;
                n++; yield return Row(r);
            }
    }

    public async ValueTask DisposeAsync()
    {
        await pages.DisposeAsync();
        http.Dispose();
    }
}

/// <summary>
/// OAuth 1.0a request signing with HMAC-SHA256 (RFC 5849; NetSuite token-based authentication). The signature covers the
/// method, the address and its query parameters; the consumer secret and token secret sign it and are never sent.
/// </summary>
public sealed class OAuth1Handler(ConnectorContext c) : DelegatingHandler
{
    static string E(string s) => Uri.EscapeDataString(s);

    public static string Header(string method, Uri uri, string consumerKey, string consumerSecret, string token, string tokenSecret, string realm, string nonce, long timestamp)
    {
        var oauth = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["oauth_consumer_key"] = consumerKey, ["oauth_nonce"] = nonce, ["oauth_signature_method"] = "HMAC-SHA256",
            ["oauth_timestamp"] = timestamp.ToString(CultureInfo.InvariantCulture), ["oauth_token"] = token, ["oauth_version"] = "1.0",
        };
        var all = oauth.Select(kv => (E(kv.Key), E(kv.Value))).ToList();
        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = part.IndexOf('=');
            var k = Uri.UnescapeDataString((i < 0 ? part : part[..i]).Replace('+', ' '));
            var v = i < 0 ? "" : Uri.UnescapeDataString(part[(i + 1)..].Replace('+', ' '));
            all.Add((E(k), E(v)));
        }
        var normalized = string.Join("&", all.OrderBy(x => x.Item1, StringComparer.Ordinal).ThenBy(x => x.Item2, StringComparer.Ordinal).Select(x => x.Item1 + "=" + x.Item2));
        var baseUrl = $"{uri.Scheme.ToLowerInvariant()}://{uri.Host.ToLowerInvariant()}{(uri.IsDefaultPort ? "" : ":" + uri.Port)}{uri.AbsolutePath}";
        var signatureBase = $"{method.ToUpperInvariant()}&{E(baseUrl)}&{E(normalized)}";
        using var hmac = new System.Security.Cryptography.HMACSHA256(Encoding.UTF8.GetBytes(E(consumerSecret) + "&" + E(tokenSecret)));
        var signature = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(signatureBase)));
        return $"realm=\"{E(realm)}\", " + string.Join(", ", oauth.Select(kv => $"{kv.Key}=\"{E(kv.Value)}\"")) + $", oauth_signature=\"{E(signature)}\"";
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var nonce = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        request.Headers.Authorization = new AuthenticationHeaderValue("OAuth", Header(request.Method.Method, request.RequestUri!, c.Get("consumerKey"), c.Secret ?? "",
            c.Get("tokenId"), c.Get("tokenSecret"), c.Get("realm"), nonce, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        return base.SendAsync(request, ct);
    }
}
