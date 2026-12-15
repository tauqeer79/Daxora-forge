using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace DataEngineering.Connectors.Cloud;

public sealed record CloudFile(string Path, string Name, long? Size, DateTimeOffset? Modified);

/// <summary>A place files live: list a folder, download a file, upload a file. Paths are relative to the configured folder/container.</summary>
public interface ICloudStore
{
    string Describe { get; }
    Task<IReadOnlyList<CloudFile>> ListAsync(string folder, CancellationToken ct);
    Task DownloadAsync(string path, Stream destination, CancellationToken ct);
    Task UploadAsync(string path, Stream content, long length, CancellationToken ct);
}

internal static class CloudHttp
{
    public static readonly HttpClient Client = new(new SocketsHttpHandler { AllowAutoRedirect = true, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Credentials only travel over HTTPS; plain HTTP is accepted for this machine only (tests, local emulators).</summary>
    public static Uri RequireSecure(string url, string what)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http"))
            throw new ArgumentException($"{what} must be a full https:// address.");
        if (u.Scheme == "http" && !u.IsLoopback) throw new ArgumentException($"{what} must use https:// (credentials are never sent over plain HTTP).");
        return u;
    }

    public static string EscapePath(string path) => string.Join("/", path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));

    public static async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct, string what)
    {
        var res = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (res.IsSuccessStatusCode) return res;
        var body = await res.Content.ReadAsStringAsync(ct);
        res.Dispose();
        var detail = body.Length > 300 ? body[..300] + "…" : body;
        throw new InvalidOperationException($"{what} failed: HTTP {(int)res.StatusCode} {res.ReasonPhrase}. {detail}".Trim());
    }

    public static bool Matches(string name, string pattern)
    {
        var rx = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(name, rx, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}

// ------------------------------------------------------------------------------------------------ HTTPS link

/// <summary>One file at a URL (optionally with a bearer token). Read only.</summary>
public sealed class HttpsFileStore(string url, string? bearer) : ICloudStore
{
    private readonly Uri _uri = CloudHttp.RequireSecure(url, "The file link");
    public string Describe => _uri.GetLeftPart(UriPartial.Path);
    public string FileName => Uri.UnescapeDataString(_uri.AbsolutePath.Split('/').LastOrDefault(s => s.Length > 0) ?? "file");

    public Task<IReadOnlyList<CloudFile>> ListAsync(string folder, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CloudFile>>([new CloudFile(FileName, FileName, null, null)]);

    public async Task DownloadAsync(string path, Stream destination, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, _uri);
        if (!string.IsNullOrEmpty(bearer)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        using var res = await CloudHttp.SendAsync(req, ct, $"Downloading {FileName}");
        await res.Content.CopyToAsync(destination, ct);
    }

    public Task UploadAsync(string path, Stream content, long length, CancellationToken ct) =>
        throw new InvalidOperationException("A file link is read only; choose SharePoint/OneDrive, Azure Blob or Amazon S3 to write files.");
}

// ------------------------------------------------------------------------------------------------ Azure Blob (SAS)

/// <summary>Azure Blob Storage container reached with a SAS token (list, read and, with write permission, upload).</summary>
public sealed class AzureBlobStore(string containerUrl, string sasToken) : ICloudStore
{
    private readonly Uri _container = CloudHttp.RequireSecure(containerUrl.TrimEnd('/'), "The container URL");
    private readonly string _sas = (sasToken ?? "").Trim().TrimStart('?');
    public string Describe => _container.GetLeftPart(UriPartial.Path);

    private Uri Url(string blobPath, string? query = null) =>
        new($"{_container.GetLeftPart(UriPartial.Path).TrimEnd('/')}{(blobPath.Length > 0 ? "/" + CloudHttp.EscapePath(blobPath) : "")}?{(query is null ? "" : query + "&")}{_sas}");

    public async Task<IReadOnlyList<CloudFile>> ListAsync(string folder, CancellationToken ct)
    {
        if (_sas.Length == 0) throw new ArgumentException("Enter the SAS token (it needs List and Read permission; Write to upload).");
        var prefix = folder.Trim('/') is { Length: > 0 } f ? f + "/" : "";
        var list = new List<CloudFile>();
        string? marker = null;
        do
        {
            var q = $"restype=container&comp=list&prefix={Uri.EscapeDataString(prefix)}&delimiter=%2F" + (marker is null ? "" : $"&marker={Uri.EscapeDataString(marker)}");
            using var req = new HttpRequestMessage(HttpMethod.Get, Url("", q));
            req.Headers.Add("x-ms-version", "2021-08-06");
            using var res = await CloudHttp.SendAsync(req, ct, "Listing the container");
            var xml = XDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            foreach (var b in xml.Descendants("Blob"))
            {
                var name = b.Element("Name")?.Value ?? "";
                var props = b.Element("Properties");
                list.Add(new CloudFile(name[prefix.Length..], name.Split('/')[^1],
                    long.TryParse(props?.Element("Content-Length")?.Value, out var len) ? len : null,
                    DateTimeOffset.TryParse(props?.Element("Last-Modified")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var lm) ? lm : null));
            }
            marker = xml.Root?.Element("NextMarker")?.Value is { Length: > 0 } m ? m : null;
        } while (marker is not null && list.Count < 10_000);
        return list;
    }

    public async Task DownloadAsync(string path, Stream destination, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Url(path));
        req.Headers.Add("x-ms-version", "2021-08-06");
        using var res = await CloudHttp.SendAsync(req, ct, $"Downloading {path}");
        await res.Content.CopyToAsync(destination, ct);
    }

    public async Task UploadAsync(string path, Stream content, long length, CancellationToken ct)
    {
        if (length > 5000L * 1024 * 1024) throw new InvalidOperationException("Files over 5,000 MB are not supported for a single Azure Blob upload.");
        using var req = new HttpRequestMessage(HttpMethod.Put, Url(path)) { Content = new StreamContent(content) };
        req.Headers.Add("x-ms-version", "2021-08-06");
        req.Headers.Add("x-ms-blob-type", "BlockBlob");
        req.Content.Headers.ContentLength = length;
        using var res = await CloudHttp.SendAsync(req, ct, $"Uploading {path}");
    }
}

// ------------------------------------------------------------------------------------------------ Amazon S3 (SigV4)

/// <summary>Amazon S3 or an S3-compatible store (MinIO, Wasabi, Ceph…) with an access key; requests are signed with AWS Signature Version 4.</summary>
public sealed class S3Store : ICloudStore
{
    private readonly string _bucket, _region, _accessKey, _secret;
    private readonly Uri _base;
    private readonly bool _pathStyle;

    public S3Store(string bucket, string region, string? endpoint, string accessKey, string secret)
    {
        if (string.IsNullOrWhiteSpace(bucket) || string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secret))
            throw new ArgumentException("Enter the bucket, the access key ID and the secret access key.");
        _bucket = bucket.Trim(); _region = string.IsNullOrWhiteSpace(region) ? "us-east-1" : region.Trim(); _accessKey = accessKey.Trim(); _secret = secret;
        _pathStyle = !string.IsNullOrWhiteSpace(endpoint);
        _base = _pathStyle ? CloudHttp.RequireSecure(endpoint!.TrimEnd('/'), "The S3 endpoint") : new Uri($"https://{_bucket}.s3.{_region}.amazonaws.com");
    }

    public string Describe => _pathStyle ? $"{_base}/{_bucket}" : $"s3://{_bucket}";

    private Uri Url(string key, string query = "") =>
        new($"{_base.GetLeftPart(UriPartial.Authority)}{(_pathStyle ? "/" + Uri.EscapeDataString(_bucket) : "")}/{CloudHttp.EscapePath(key)}{(query.Length > 0 ? "?" + query : "")}");

    public async Task<IReadOnlyList<CloudFile>> ListAsync(string folder, CancellationToken ct)
    {
        var prefix = folder.Trim('/') is { Length: > 0 } f ? f + "/" : "";
        var list = new List<CloudFile>();
        string? token = null;
        do
        {
            var q = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["delimiter"] = "/", ["list-type"] = "2", ["prefix"] = prefix };
            if (token is not null) q["continuation-token"] = token;
            var query = string.Join("&", q.Select(kv => $"{Enc(kv.Key)}={Enc(kv.Value)}"));
            using var req = Sign(new HttpRequestMessage(HttpMethod.Get, Url("", query)), EmptyHash);
            using var res = await CloudHttp.SendAsync(req, ct, "Listing the bucket");
            var xml = XDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            XNamespace ns = xml.Root?.Name.Namespace ?? XNamespace.None;
            foreach (var c in xml.Descendants(ns + "Contents"))
            {
                var key = c.Element(ns + "Key")?.Value ?? "";
                if (key.EndsWith('/')) continue;
                list.Add(new CloudFile(key[prefix.Length..], key.Split('/')[^1],
                    long.TryParse(c.Element(ns + "Size")?.Value, out var size) ? size : null,
                    DateTimeOffset.TryParse(c.Element(ns + "LastModified")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var lm) ? lm : null));
            }
            token = xml.Root?.Element(ns + "IsTruncated")?.Value == "true" ? xml.Root?.Element(ns + "NextContinuationToken")?.Value : null;
        } while (token is not null && list.Count < 10_000);
        return list;
    }

    public async Task DownloadAsync(string path, Stream destination, CancellationToken ct)
    {
        using var req = Sign(new HttpRequestMessage(HttpMethod.Get, Url(path)), EmptyHash);
        using var res = await CloudHttp.SendAsync(req, ct, $"Downloading {path}");
        await res.Content.CopyToAsync(destination, ct);
    }

    public async Task UploadAsync(string path, Stream content, long length, CancellationToken ct)
    {
        if (length > 5L * 1024 * 1024 * 1024) throw new InvalidOperationException("Files over 5 GB need a multipart upload, which is not supported yet.");
        if (!content.CanSeek) throw new ArgumentException("Upload content must be seekable.");
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(content, ct)).ToLowerInvariant();
        content.Position = 0;
        using var req = new HttpRequestMessage(HttpMethod.Put, Url(path)) { Content = new StreamContent(content) };
        req.Content.Headers.ContentLength = length;
        using var res = await CloudHttp.SendAsync(Sign(req, hash), ct, $"Uploading {path}");
    }

    private const string EmptyHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    private HttpRequestMessage Sign(HttpRequestMessage req, string payloadHash)
    {
        var now = DateTime.UtcNow;
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = req.RequestUri!.IsDefaultPort ? req.RequestUri.Host : $"{req.RequestUri.Host}:{req.RequestUri.Port}",
            ["x-amz-content-sha256"] = payloadHash,
            ["x-amz-date"] = now.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture),
        };
        var auth = SigV4.Authorization(req.Method.Method, req.RequestUri.AbsolutePath, req.RequestUri.Query.TrimStart('?'), headers, payloadHash,
            _accessKey, _secret, _region, "s3", now);
        req.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        req.Headers.TryAddWithoutValidation("x-amz-date", headers["x-amz-date"]);
        req.Headers.TryAddWithoutValidation("Authorization", auth);
        return req;
    }

    /// <summary>RFC 3986 encoding as SigV4 requires (unreserved characters kept).</summary>
    internal static string Enc(string s)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            var c = (char)b;
            if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_' or '.' or '~') sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }
}

/// <summary>AWS Signature Version 4 (header form).</summary>
public static class SigV4
{
    /// <param name="path">The request path as sent (already percent-encoded once).</param>
    /// <param name="query">The query string as sent (keys and values encoded, any order).</param>
    public static string Authorization(string method, string path, string query, IReadOnlyDictionary<string, string> headers, string payloadHash,
        string accessKey, string secret, string region, string service, DateTime utcNow)
    {
        var date = utcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var amzDate = utcNow.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture);
        var canonicalQuery = string.Join("&", query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => { var i = p.IndexOf('='); return i < 0 ? (K: p, V: "") : (K: p[..i], V: p[(i + 1)..]); })
            .Select(kv => (K: S3Store.Enc(Uri.UnescapeDataString(kv.K)), V: S3Store.Enc(Uri.UnescapeDataString(kv.V))))
            .OrderBy(kv => kv.K, StringComparer.Ordinal).ThenBy(kv => kv.V, StringComparer.Ordinal).Select(kv => $"{kv.K}={kv.V}"));
        var sorted = headers.Select(kv => (K: kv.Key.ToLowerInvariant(), V: kv.Value.Trim())).OrderBy(h => h.K, StringComparer.Ordinal).ToList();
        var canonicalHeaders = string.Concat(sorted.Select(h => $"{h.K}:{h.V}\n"));
        var signedHeaders = string.Join(";", sorted.Select(h => h.K));
        var canonicalRequest = $"{method}\n{(path.Length == 0 ? "/" : path)}\n{canonicalQuery}\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var scope = $"{date}/{region}/{service}/aws4_request";
        var toSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest)))}";
        var key = Hmac(Hmac(Hmac(Hmac(Encoding.UTF8.GetBytes("AWS4" + secret), date), region), service), "aws4_request");
        var signature = Hex(Hmac(key, toSign));
        return $"AWS4-HMAC-SHA256 Credential={accessKey}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}";
    }

    private static byte[] Hmac(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));
    private static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
}

// ------------------------------------------------------------------------------------------------ SharePoint / OneDrive (Microsoft Graph)

/// <summary>
/// A SharePoint document library or a user's OneDrive through Microsoft Graph, signed in as an Entra ID (Azure AD) app
/// with client credentials (application permission Sites.Selected / Sites.Read.All, or Files.ReadWrite.All to upload).
/// </summary>
public sealed class GraphDriveStore(string tenantId, string clientId, string clientSecret, string? siteUrl, string? library, string? oneDriveUser,
    string graphBase = "https://graph.microsoft.com", string loginBase = "https://login.microsoftonline.com") : ICloudStore
{
    private string? _token;
    private DateTimeOffset _tokenUntil;
    private string? _driveId;
    private readonly string _graph = CloudHttp.RequireSecure(graphBase, "The Graph address").GetLeftPart(UriPartial.Authority);
    private readonly string _login = CloudHttp.RequireSecure(loginBase, "The sign-in address").GetLeftPart(UriPartial.Authority);

    public string Describe => !string.IsNullOrWhiteSpace(siteUrl) ? $"{siteUrl} · {(string.IsNullOrWhiteSpace(library) ? "Documents" : library)}" : $"OneDrive of {oneDriveUser}";

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        if (_token is not null && DateTimeOffset.UtcNow < _tokenUntil) return _token;
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            throw new ArgumentException("Enter the tenant ID, the app (client) ID and the client secret.");
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_login}/{Uri.EscapeDataString(tenantId.Trim())}/oauth2/v2.0/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId.Trim(), ["client_secret"] = clientSecret, ["grant_type"] = "client_credentials",
                ["scope"] = $"{_graph}/.default",
            }),
        };
        using var res = await CloudHttp.SendAsync(req, ct, "Signing in to Microsoft Entra ID");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        _token = doc.RootElement.GetProperty("access_token").GetString();
        var seconds = doc.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
        _tokenUntil = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, seconds - 120));
        return _token!;
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct, string what)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
        using var res = await CloudHttp.SendAsync(req, ct, what);
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
    }

    private async Task<string> DriveAsync(CancellationToken ct)
    {
        if (_driveId is not null) return _driveId;
        if (!string.IsNullOrWhiteSpace(siteUrl))
        {
            var u = CloudHttp.RequireSecure(siteUrl, "The SharePoint site URL");
            using var site = await GetJsonAsync($"{_graph}/v1.0/sites/{u.Host}:{u.AbsolutePath.TrimEnd('/')}", ct, "Finding the SharePoint site");
            var siteId = site.RootElement.GetProperty("id").GetString();
            using var drives = await GetJsonAsync($"{_graph}/v1.0/sites/{siteId}/drives", ct, "Listing the document libraries");
            var want = string.IsNullOrWhiteSpace(library) ? "Documents" : library.Trim();
            foreach (var d in drives.RootElement.GetProperty("value").EnumerateArray())
                if (string.Equals(d.GetProperty("name").GetString(), want, StringComparison.OrdinalIgnoreCase)) return _driveId = d.GetProperty("id").GetString()!;
            throw new InvalidOperationException($"The site has no document library called '{want}'.");
        }
        if (string.IsNullOrWhiteSpace(oneDriveUser)) throw new ArgumentException("Enter a SharePoint site URL, or the OneDrive user (e.g. name@company.ae).");
        using var drive = await GetJsonAsync($"{_graph}/v1.0/users/{Uri.EscapeDataString(oneDriveUser.Trim())}/drive", ct, "Finding the OneDrive");
        return _driveId = drive.RootElement.GetProperty("id").GetString()!;
    }

    private async Task<string> ItemUrlAsync(string path, CancellationToken ct)
    {
        var p = CloudHttp.EscapePath(path);
        return p.Length == 0 ? $"{_graph}/v1.0/drives/{await DriveAsync(ct)}/root" : $"{_graph}/v1.0/drives/{await DriveAsync(ct)}/root:/{p}:";
    }

    public async Task<IReadOnlyList<CloudFile>> ListAsync(string folder, CancellationToken ct)
    {
        var list = new List<CloudFile>();
        string? next = $"{await ItemUrlAsync(folder.Trim('/'), ct)}/children?$top=999";
        while (next is not null && list.Count < 10_000)
        {
            using var doc = await GetJsonAsync(next, ct, "Listing the folder");
            foreach (var it in doc.RootElement.GetProperty("value").EnumerateArray())
            {
                if (!it.TryGetProperty("file", out _)) continue;
                var name = it.GetProperty("name").GetString() ?? "";
                list.Add(new CloudFile(name, name, it.TryGetProperty("size", out var s) && s.TryGetInt64(out var sz) ? sz : null,
                    it.TryGetProperty("lastModifiedDateTime", out var m) && m.TryGetDateTimeOffset(out var lm) ? lm : null));
            }
            next = doc.RootElement.TryGetProperty("@odata.nextLink", out var nl) ? nl.GetString() : null;
        }
        return list;
    }

    public async Task DownloadAsync(string path, Stream destination, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{await ItemUrlAsync(path, ct)}/content");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
        using var res = await CloudHttp.SendAsync(req, ct, $"Downloading {path}");
        await res.Content.CopyToAsync(destination, ct);
    }

    public async Task UploadAsync(string path, Stream content, long length, CancellationToken ct)
    {
        var item = await ItemUrlAsync(path, ct);
        if (length <= 4L * 1024 * 1024)
        {
            using var req = new HttpRequestMessage(HttpMethod.Put, $"{item}/content") { Content = new StreamContent(content) };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
            req.Content.Headers.ContentLength = length;
            using var res = await CloudHttp.SendAsync(req, ct, $"Uploading {path}");
            return;
        }
        // Larger files: an upload session, in 10 MiB chunks (a multiple of 320 KiB as Graph requires).
        string uploadUrl;
        using (var req = new HttpRequestMessage(HttpMethod.Post, $"{item}/createUploadSession")
        {
            Content = new StringContent("""{"item":{"@microsoft.graph.conflictBehavior":"replace"}}""", Encoding.UTF8, "application/json"),
        })
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
            using var res = await CloudHttp.SendAsync(req, ct, $"Starting the upload of {path}");
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            uploadUrl = doc.RootElement.GetProperty("uploadUrl").GetString()!;
        }
        const int chunk = 10 * 1024 * 1024;
        var buffer = new byte[chunk];
        long sent = 0;
        while (sent < length)
        {
            var n = 0;
            while (n < chunk && sent + n < length)
            {
                var r = await content.ReadAsync(buffer.AsMemory(n, (int)Math.Min(chunk - n, length - sent - n)), ct);
                if (r == 0) break;
                n += r;
            }
            using var part = new HttpRequestMessage(HttpMethod.Put, uploadUrl) { Content = new ByteArrayContent(buffer, 0, n) };
            part.Content.Headers.ContentRange = new ContentRangeHeaderValue(sent, sent + n - 1, length);
            using var res = await CloudHttp.SendAsync(part, ct, $"Uploading {path}");
            sent += n;
        }
    }
}
