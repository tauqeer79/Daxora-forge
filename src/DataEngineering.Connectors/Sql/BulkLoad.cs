using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Sql;

/// <summary>
/// Moves a load file to where the warehouse's COPY can read it, and builds that COPY. Used for large loads: rows go to a
/// compressed CSV on the agent instead of multi-row INSERTs, then the warehouse reads the file in one statement inside
/// the load transaction.
/// </summary>
public interface IBulkTransport
{
    string Name { get; }
    /// <summary>Uploads the file (outside the load transaction); returns the location COPY reads.</summary>
    Task<string> UploadAsync(string file, CancellationToken ct);
    string CopySql(string table, IReadOnlyList<string> quotedColumns, string location);
    /// <summary>Removes the uploaded file (best effort, after commit or rollback).</summary>
    Task CleanupAsync(string location);
}

public enum BulkMode { Auto, Always, Never }

/// <summary>
/// The load file: UTF-8 CSV, gzip-compressed, no header. NULL is an empty unquoted field; text is always quoted (so an empty
/// string is ""), quotes doubled; numbers invariant; booleans 1/0; dates ISO; binary as hex. PostgreSQL, Snowflake and
/// Fabric read this convention the same way.
/// </summary>
public sealed class BulkCsvFile : IAsyncDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"dataforge-load-{Guid.NewGuid():N}.csv.gz");
    private readonly FileStream _file;
    private readonly GZipStream _gzip;
    private readonly StreamWriter _w;
    public long Rows { get; private set; }

    public BulkCsvFile()
    {
        _file = new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 16, FileOptions.Asynchronous);
        _gzip = new GZipStream(_file, CompressionLevel.Fastest);
        _w = new StreamWriter(_gzip, new UTF8Encoding(false), 1 << 16) { NewLine = "\n" };
    }

    public static string Field(object? v) => v switch
    {
        null or DBNull => "",
        string s => "\"" + s.Replace("\"", "\"\"") + "\"",
        bool b => b ? "1" : "0",
        DateTime d when d.TimeOfDay == TimeSpan.Zero && d.Kind == DateTimeKind.Unspecified => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.ToString("yyyy-MM-dd HH:mm:ss.fffffff zzz", CultureInfo.InvariantCulture),
        byte[] bytes => Convert.ToHexString(bytes),
        Guid g => g.ToString(),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        double x => x.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => "\"" + v.ToString()!.Replace("\"", "\"\"") + "\"",
    };

    /// <summary>Appends rows; with a sequence start, each row gets the next number in an extra last field. Returns the last number.</summary>
    public async Task<long?> WriteAsync(IEnumerable<object?[]> rows, long? sequenceFrom = null)
    {
        var seq = sequenceFrom;
        foreach (var row in rows)
        {
            for (var i = 0; i < row.Length; i++)
            {
                if (i > 0) await _w.WriteAsync(',');
                await _w.WriteAsync(Field(row[i]));
            }
            if (seq is { } s) { seq = s + 1; await _w.WriteAsync(','); await _w.WriteAsync(seq.Value.ToString(CultureInfo.InvariantCulture)); }
            await _w.WriteAsync('\n');
            Rows++;
        }
        return seq;
    }

    public async Task CloseAsync()
    {
        await _w.FlushAsync();
        await _w.DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        try { await _w.DisposeAsync(); } catch (ObjectDisposedException) { }
        try { File.Delete(Path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Snowflake: PUT to the user's stage from a second session, then COPY INTO inside the load transaction (PURGE removes the file).</summary>
public sealed class SnowflakeStageTransport(Func<DbConnection> connect, int timeout) : IBulkTransport
{
    private readonly string _folder = "dataforge/" + Guid.NewGuid().ToString("N");
    public string Name => "Snowflake stage (PUT + COPY INTO)";

    public static string PutSql(string file, string folder) =>
        $"PUT 'file://{file.Replace('\\', '/').Replace("'", "\\'")}' @~/{folder}/ AUTO_COMPRESS = FALSE OVERWRITE = TRUE";

    public async Task<string> UploadAsync(string file, CancellationToken ct)
    {
        await using var db = connect();
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = PutSql(file, _folder);
        cmd.CommandTimeout = Math.Max(timeout, 600);
        await cmd.ExecuteNonQueryAsync(ct);
        return $"@~/{_folder}/";
    }

    public string CopySql(string table, IReadOnlyList<string> cols, string location) =>
        $"COPY INTO {table} ({string.Join(", ", cols)}) FROM {location} " +
        "FILE_FORMAT = (TYPE = CSV FIELD_OPTIONALLY_ENCLOSED_BY = '\"' EMPTY_FIELD_AS_NULL = TRUE NULL_IF = () COMPRESSION = GZIP BINARY_FORMAT = HEX ENCODING = 'UTF8' TIMESTAMP_FORMAT = AUTO) " +
        "ON_ERROR = ABORT_STATEMENT PURGE = TRUE";

    public async Task CleanupAsync(string location)
    {
        try
        {
            await using var db = connect();
            await db.OpenAsync();
            await using var cmd = db.CreateCommand();
            cmd.CommandText = $"REMOVE {location}";
            await cmd.ExecuteNonQueryAsync();
        }
        catch (DbException) { /* PURGE already removed it after a successful COPY */ }
    }
}

/// <summary>
/// Fabric Warehouse: the file goes to an Azure Storage (Blob or ADLS Gen2) folder with the connection's service principal,
/// and COPY INTO reads it with the same identity (grant it Storage Blob Data Contributor on the container).
/// </summary>
public sealed class FabricStorageTransport(string folderUrl, string tenantId, string clientId, string clientSecret, TimeSpan timeout, string? tokenUrl = null) : IBulkTransport
{
    public string Name => "Azure Storage + COPY INTO";
    private string? _token;

    public static Uri Folder(string url)
    {
        if (!Uri.TryCreate(url.TrimEnd('/'), UriKind.Absolute, out var u) || !(u.Scheme == "https" || u.Scheme == "http" && u.IsLoopback) || u.AbsolutePath.Trim('/').Length == 0 || u.Query.Length > 0)
            throw new ArgumentException("The staging folder is an https address of a storage container (and optional folder), without a SAS token, such as https://account.blob.core.windows.net/staging/dataforge.");
        return u;
    }

    private async Task<string> TokenAsync(HttpClient http, CancellationToken ct)
    {
        if (_token is not null) return _token;
        var url = tokenUrl ?? $"https://login.microsoftonline.com/{Uri.EscapeDataString(tenantId)}/oauth2/v2.0/token";
        using var resp = await http.PostAsync(url, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials", ["client_id"] = clientId, ["client_secret"] = clientSecret, ["scope"] = "https://storage.azure.com/.default",
        }), ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"Entra ID refused a storage token for the service principal ({(int)resp.StatusCode}): {text[..Math.Min(200, text.Length)]}");
        using var doc = JsonDocument.Parse(text);
        return _token = doc.RootElement.GetProperty("access_token").GetString()!;
    }

    private HttpRequestMessage Request(HttpMethod m, string url, string token)
    {
        var req = new HttpRequestMessage(m, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("x-ms-version", "2023-11-03");
        return req;
    }

    public async Task<string> UploadAsync(string file, CancellationToken ct)
    {
        var folder = Folder(folderUrl);
        // ADLS Gen2 "dfs" addresses accept the Blob API on the "blob" host.
        var blobHost = folder.Host.Replace(".dfs.core.windows.net", ".blob.core.windows.net", StringComparison.OrdinalIgnoreCase);
        var location = $"{folder.Scheme}://{blobHost}{(folder.IsDefaultPort ? "" : ":" + folder.Port)}{folder.AbsolutePath.TrimEnd('/')}/{Guid.NewGuid():N}.csv.gz";
        using var http = new HttpClient { Timeout = timeout < TimeSpan.FromMinutes(30) ? TimeSpan.FromMinutes(30) : timeout };
        var token = await TokenAsync(http, ct);
        await using var stream = File.OpenRead(file);
        using var req = Request(HttpMethod.Put, location, token);
        req.Headers.Add("x-ms-blob-type", "BlockBlob");
        req.Content = new StreamContent(stream);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/gzip");
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Uploading the load file to {location} failed ({(int)resp.StatusCode}). The service principal needs Storage Blob Data Contributor on the container. {await resp.Content.ReadAsStringAsync(ct)}");
        return location;
    }

    public string CopySql(string table, IReadOnlyList<string> cols, string location) =>
        $"COPY INTO {table} ({string.Join(", ", cols)}) FROM '{location.Replace("'", "''")}' WITH (FILE_TYPE = 'CSV', COMPRESSION = 'GZIP', FIELDQUOTE = '\"', FIELDTERMINATOR = ',', ROWTERMINATOR = '0x0A', ENCODING = 'UTF8')";

    public async Task CleanupAsync(string location)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(1) };
            var token = await TokenAsync(http, CancellationToken.None);
            using var req = Request(HttpMethod.Delete, location, token);
            using var _ = await http.SendAsync(req);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException) { /* a leftover file is named dataforge…csv.gz and harmless */ }
    }
}
