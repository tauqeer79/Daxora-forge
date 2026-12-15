using System.Diagnostics;
using System.Runtime.CompilerServices;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Files;
using DataEngineering.Domain;

namespace DataEngineering.Connectors.Cloud;

/// <summary>
/// Files in SharePoint/OneDrive, Azure Blob Storage, Amazon S3 (or S3-compatible) or at an HTTPS link, read as CSV,
/// Excel, JSON or Parquet by the same readers as uploaded files, and written as CSV or Excel. A file name may contain
/// * and ? to read every matching file as one table (same columns); for Excel, "file.xlsx!Sheet" picks a worksheet.
/// Files are downloaded to a temporary folder on the agent and deleted when the read ends.
/// </summary>
public sealed class CloudFileConnector : IConnector, ISourceConnector, ITargetConnector
{
    public const string Key = "cloudfile";
    public const string SharePoint = "SharePoint / OneDrive", Blob = "Azure Blob Storage", S3 = "Amazon S3", Https = "HTTPS link", Sftp = "SFTP server";
    /// <summary>Internal overrides (tests and sovereign clouds); not settable from the connection form.</summary>
    public const string GraphBaseSetting = "__graphBase", LoginBaseSetting = "__loginBase";

    private static readonly string Folders = $"location={SharePoint}|{Blob}|{S3}|{Sftp}";
    /// <summary>Tests only: replaces the SSH.NET session with an in-memory server.</summary>
    public static Func<SftpOptions, ISftpSession>? SftpOverride;

    public ConnectorDescriptor Descriptor { get; } = new(
        Key, "Cloud files (SharePoint, OneDrive, Azure Blob, S3, SFTP)", "File", ConnectionRole.Both,
        ConnectorCapabilities.ConnectionTest | ConnectorCapabilities.SchemaDiscovery | ConnectorCapabilities.Read | ConnectorCapabilities.BulkRead
        | ConnectorCapabilities.Write | ConnectorCapabilities.BulkWrite,
        [
            new("location", "Where the files are", FieldKind.Choice, Required: true, Default: SharePoint, Choices: [SharePoint, Blob, S3, Sftp, Https]),
            new("siteUrl", "SharePoint site URL", FieldKind.Url, Placeholder: "https://contoso.sharepoint.com/sites/Finance", VisibleWhen: $"location={SharePoint}",
                Help: "Leave blank to use a user's OneDrive instead."),
            new("library", "Document library", FieldKind.Text, Default: "Documents", VisibleWhen: $"location={SharePoint}"),
            new("oneDriveUser", "OneDrive user (instead of a site)", FieldKind.Text, Placeholder: "name@company.ae", VisibleWhen: $"location={SharePoint}"),
            new("tenantId", "Directory (tenant) ID", FieldKind.Text, VisibleWhen: $"location={SharePoint}"),
            new("clientId", "Application (client) ID", FieldKind.Text, VisibleWhen: $"location={SharePoint}",
                Help: "An Entra ID app with Graph application permission Sites.Selected or Sites.Read.All (Files.ReadWrite.All or Sites.ReadWrite.All to upload)."),
            new("containerUrl", "Container URL", FieldKind.Url, Placeholder: "https://account.blob.core.windows.net/raw", VisibleWhen: $"location={Blob}"),
            new("bucket", "Bucket", FieldKind.Text, VisibleWhen: $"location={S3}"),
            new("region", "Region", FieldKind.Text, Default: "me-central-1", VisibleWhen: $"location={S3}"),
            new("endpoint", "Endpoint (S3-compatible stores only)", FieldKind.Url, Placeholder: "https://minio.corp.local:9000", VisibleWhen: $"location={S3}",
                Help: "Blank for Amazon S3. For MinIO, Wasabi, Ceph and others, the service address (path-style requests)."),
            new("accessKeyId", "Access key ID", FieldKind.Text, VisibleWhen: $"location={S3}"),
            new("host", "Server", FieldKind.Text, Placeholder: "sftp.partner.ae", VisibleWhen: $"location={Sftp}"),
            new("port", "Port", FieldKind.Number, Default: "22", VisibleWhen: $"location={Sftp}"),
            new("userName", "User name", FieldKind.Text, VisibleWhen: $"location={Sftp}"),
            new("authMethod", "Sign in with", FieldKind.Choice, Default: SftpOptions.PasswordAuth, Choices: [SftpOptions.PasswordAuth, SftpOptions.KeyAuth], VisibleWhen: $"location={Sftp}"),
            new("keyFile", "Private key file (on the server running the load)", FieldKind.Text, Placeholder: @"C:\keys\dataforge_ed25519", VisibleWhen: $"location={Sftp}&authMethod={SftpOptions.KeyAuth}",
                Help: "OpenSSH or PEM key (RSA, ECDSA, Ed25519). Agents need the same file at the same path. The key's passphrase, if any, goes in Secret."),
            new("hostKey", "Host key fingerprint", FieldKind.Text, Placeholder: "SHA256:…", VisibleWhen: $"location={Sftp}",
                Help: "Pins the server's identity. Leave blank and test: the server's fingerprint is shown so you can confirm it with the server owner and paste it here."),
            new("url", "File link", FieldKind.Url, Placeholder: "https://data.gov.ae/files/population.csv", VisibleWhen: $"location={Https}"),
            new("folder", "Folder or prefix", FieldKind.Text, Placeholder: "exports/daily", VisibleWhen: Folders),
            new("secret", "Secret", FieldKind.Secret,
                Help: "SharePoint/OneDrive: the client secret. Azure Blob: the SAS token. S3: the secret access key. SFTP: the password, or the key's passphrase. HTTPS link: an optional bearer token. Stored encrypted."),
            new("fileNameColumn", "Add the file name as a column (_source_file) — useful with * to read many files", FieldKind.Boolean, Default: "false", VisibleWhen: Folders),
            new("format", "File format", FieldKind.Choice, Default: "CSV", Choices: ["CSV", "Excel", "JSON", "Parquet"]),
            new("delimiter", "Delimiter", FieldKind.Choice, Default: "Comma", Choices: ["Comma", "Semicolon", "Tab", "Pipe"], VisibleWhen: "format=CSV"),
            new("hasHeader", "First row is a header", FieldKind.Boolean, Default: "true", VisibleWhen: "format=CSV"),
            new("encoding", "Encoding", FieldKind.Choice, Default: "UTF-8", Choices: ["UTF-8", "UTF-16", "Windows-1252", "ISO-8859-1"], VisibleWhen: "format=CSV"),
            new("headerRow", "Header row", FieldKind.Number, Default: "1", VisibleWhen: "format=Excel"),
            new("recordsPath", "Records at JSON path", FieldKind.Text, Placeholder: "data.items", VisibleWhen: "format=JSON"),
        ],
        [],
        "CSV, Excel, JSON and Parquet files in SharePoint/OneDrive, Azure Blob Storage, Amazon S3 (or S3-compatible), on an SFTP server or at an HTTPS link. Use * in a file name to read many files as one table. Writes CSV or Excel.");

    public static ICloudStore Store(ConnectorContext c) => c.Get("location", SharePoint) switch
    {
        Blob => new AzureBlobStore(Require(c, "containerUrl", "the container URL"), c.Secret ?? ""),
        S3 => new S3Store(c.Get("bucket"), c.Get("region"), c.Get("endpoint") is { Length: > 0 } e ? e : null, c.Get("accessKeyId"), c.Secret ?? ""),
        Sftp => new SftpStore(SftpFrom(c), SftpOverride),
        Https => new HttpsFileStore(Require(c, "url", "the file link"), c.Secret),
        _ => new GraphDriveStore(c.Get("tenantId"), c.Get("clientId"), c.Secret ?? "", c.Get("siteUrl"), c.Get("library"), c.Get("oneDriveUser"),
            c.Get(GraphBaseSetting, "https://graph.microsoft.com"), c.Get(LoginBaseSetting, "https://login.microsoftonline.com")),
    };

    public static SftpOptions SftpFrom(ConnectorContext c)
    {
        var key = c.Get("authMethod", SftpOptions.PasswordAuth) == SftpOptions.KeyAuth;
        var o = new SftpOptions(c.Get("host"), c.GetInt("port") ?? 22, c.Get("userName"), key ? SftpOptions.KeyAuth : SftpOptions.PasswordAuth,
            key ? null : c.Secret, key ? c.Get("keyFile") : null, key ? c.Secret : null, c.Get("hostKey"),
            c.Timeout > TimeSpan.Zero ? c.Timeout : TimeSpan.FromSeconds(30));
        SftpStore.Validate(o);
        return o;
    }

    private static string Require(ConnectorContext c, string key, string what) =>
        c.Get(key) is { Length: > 0 } v ? v : throw new ArgumentException($"Enter {what}.");

    /// <summary>SFTP keeps a leading "/" (an absolute path on the server); without it, paths start in the user's home folder.</summary>
    private static string Folder(ConnectorContext c) => c.Get("location") switch
    {
        Https => "",
        Sftp => c.Get("folder") is { Length: > 0 } f && f.StartsWith('/') ? "/" + f.Trim('/') : c.Get("folder").Trim('/'),
        _ => c.Get("folder").Trim('/'),
    };
    private static string Join(string folder, string path) => folder == "/" ? "/" + path : string.Join("/", new[] { folder, path }.Where(x => x.Length > 0));
    private static string Format(ConnectorContext c) => c.Get("format", "CSV");
    private static string[] Extensions(string format) => format switch
    {
        "Excel" => [".xlsx", ".xlsm"], "JSON" => [".json", ".jsonl", ".ndjson"], "Parquet" => [".parquet"], _ => [".csv", ".txt", ".tsv"],
    };

    private static ISourceConnector Reader(string format) => format switch
    {
        "Excel" => new ExcelConnector(), "JSON" => new JsonFileConnector(), "Parquet" => new ParquetConnector(), _ => new CsvConnector(),
    };

    public async Task<ConnectionTestResult> TestAsync(ConnectorContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var store = Store(context);
        var files = await store.ListAsync(Folder(context), ct);
        var ext = Extensions(Format(context));
        var matching = files.Count(f => ext.Any(e => f.Name.EndsWith(e, StringComparison.OrdinalIgnoreCase)));
        return new(true, context.Get("location") == Https ? $"Link set: {store.Describe}." : $"Connected to {store.Describe}: {files.Count} file(s) in '{Folder(context)}', {matching} {Format(context)} file(s).", null, sw.Elapsed);
    }

    public async Task<DiscoveryResult> DiscoverAsync(ConnectorContext context, CancellationToken ct)
    {
        var store = Store(context);
        var ext = Extensions(Format(context));
        var files = (await store.ListAsync(Folder(context), ct))
            .Where(f => context.Get("location") == Https || ext.Any(e => f.Name.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var objs = files.Take(ConnectorLimits.MaxDiscoveredObjects).Select(f => new CatalogObject(f.Path, f.Name, "File", Folder(context) is { Length: > 0 } fo ? fo : null, null, null)).ToList();
        return new(objs, files.Count > objs.Count, files.Count > 1 ? "Tip: a name with * (for example sales_*.csv) reads every matching file as one table." : null);
    }

    public async Task<IRowReader> OpenReaderAsync(ConnectorContext context, string objectPath, ReadOptions options, CancellationToken ct)
    {
        if (options.Query is not null) throw new NotSupportedException("Files do not take SQL queries.");
        var format = Format(context);
        var store = Store(context);
        var (pattern, sheet) = format == "Excel" && objectPath.Contains('!') ? (objectPath[..objectPath.LastIndexOf('!')], objectPath[(objectPath.LastIndexOf('!') + 1)..]) : (objectPath, null);
        List<CloudFile> files;
        if (context.Get("location") == Https) files = [.. await store.ListAsync("", ct)];
        else if (pattern.Contains('*') || pattern.Contains('?'))
        {
            var dir = pattern.Contains('/') ? pattern[..pattern.LastIndexOf('/')] : "";
            var namePattern = pattern[(pattern.LastIndexOf('/') + 1)..];
            var folder = Join(Folder(context), dir);
            files = (await store.ListAsync(folder, ct)).Where(f => CloudHttp.Matches(f.Name, namePattern))
                .Select(f => f with { Path = dir.Length > 0 ? $"{dir}/{f.Path}" : f.Path }).OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
            if (files.Count == 0) throw new FileNotFoundException($"No file matches '{pattern}' in {store.Describe}/{folder}.");
        }
        else files = [new CloudFile(pattern, pattern.Split('/')[^1], null, null)];

        var temp = Path.Combine(Path.GetTempPath(), "dataforge-cloud", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        return await MultiFileReader.OpenAsync(files, async (f, token) =>
        {
            var local = Path.Combine(temp, $"{Guid.NewGuid():N}{Path.GetExtension(f.Name)}");
            await using (var fs = File.Create(local))
                await store.DownloadAsync(Join(Folder(context), f.Path), fs, token);
            var settings = context.Settings.ToDictionary(kv => kv.Key, kv => kv.Value);
            settings[FileSettings.ResolvedPath] = local;
            settings[FileSettings.OriginalName] = f.Name;
            var inner = new ConnectorContext(settings, null, context.Timeout);
            var reader = Reader(format);
            var objectName = f.Name;
            if (format == "Excel")
                objectName = sheet ?? (await ((IConnector)reader).DiscoverAsync(inner, token)).Objects.FirstOrDefault()?.Path
                             ?? throw new InvalidOperationException($"{f.Name} has no worksheet with data.");
            return await reader.OpenReaderAsync(inner, objectName, options with { FilterColumn = null, FilterAfter = null }, token);
        }, temp, options.MaxRows, ct, string.Equals(context.Get("fileNameColumn"), "true", StringComparison.OrdinalIgnoreCase));
    }

    // ---------------------------------------------------------------- writing

    public string NativeTypeFor(ColumnType type) => type.Type switch
    {
        CanonicalType.Date or CanonicalType.DateTime or CanonicalType.DateTimeOffset => "date (Excel) / ISO text (CSV)",
        CanonicalType.String => "text",
        _ => "number (Excel) / text (CSV)",
    };

    public Task<ITableWriter> OpenWriterAsync(ConnectorContext context, TargetTableSpec spec, CancellationToken ct)
    {
        var format = Format(context);
        if (format is not ("CSV" or "Excel")) throw new InvalidOperationException($"Writing {format} files is not supported; choose CSV or Excel as the file format.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(spec.Table, "^[A-Za-z0-9 _.-]{1,100}$") || spec.Table.Contains(".."))
            throw new ArgumentException("The file name (target table) may contain letters, digits, space, dot, dash and underscore only.");
        if (spec.WriteMode is not (WriteMode.Replace or WriteMode.Recreate))
            throw new InvalidOperationException($"Cloud files are replaced whole on each load: use write mode Replace, not {spec.WriteMode}.");
        var store = Store(context);
        var ext = format == "Excel" ? ".xlsx" : ".csv";
        var name = spec.Table.EndsWith(ext, StringComparison.OrdinalIgnoreCase) ? spec.Table : spec.Table + ext;
        var temp = Path.Combine(Path.GetTempPath(), "dataforge-cloud", Guid.NewGuid().ToString("N"), name);
        ITableWriter inner = format == "Excel" ? new XlsxFileWriter(temp, spec, Path.GetFileNameWithoutExtension(name)) : new CsvFileWriter(temp, spec);
        return Task.FromResult<ITableWriter>(new UploadingWriter(inner, temp, store, Join(Folder(context), name)));
    }

    /// <summary>Writes locally, then uploads on completion; a failed load uploads nothing, so the old file stays.</summary>
    private sealed class UploadingWriter(ITableWriter inner, string localPath, ICloudStore store, string remotePath) : ITableWriter
    {
        public async Task<IReadOnlyList<string>> PrepareAsync(CancellationToken ct) =>
            [.. await inner.PrepareAsync(ct), $"The file is uploaded to {store.Describe}/{remotePath} when the load completes; a failed load leaves the old file."];
        public Task WriteBatchAsync(IReadOnlyList<object?[]> rows, CancellationToken ct) => inner.WriteBatchAsync(rows, ct);
        public async Task<WriteSummary> CompleteAsync(CancellationToken ct)
        {
            var summary = await inner.CompleteAsync(ct);
            await using var fs = File.OpenRead(localPath);
            await store.UploadAsync(remotePath, fs, fs.Length, ct);
            return summary;
        }
        public async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            try { Directory.Delete(Path.GetDirectoryName(localPath)!, true); } catch { /* temp folder */ }
        }
    }
}

/// <summary>Reads several files one after another as one table; every file must have the same columns as the first.
/// Optionally adds _source_file (the file's path within the folder) as the last column.</summary>
internal sealed class MultiFileReader : IRowReader
{
    private readonly IReadOnlyList<CloudFile> _files;
    private readonly Func<CloudFile, CancellationToken, Task<IRowReader>> _open;
    private readonly string _temp;
    private readonly long? _max;
    private IRowReader _current;
    private readonly bool _addName;
    private readonly IReadOnlyList<SourceColumn> _fileColumns;
    public const string SourceFileColumn = "_source_file";

    private MultiFileReader(IReadOnlyList<CloudFile> files, Func<CloudFile, CancellationToken, Task<IRowReader>> open, string temp, long? max, IRowReader first, bool addName)
    {
        _files = files; _open = open; _temp = temp; _max = max; _current = first; _addName = addName;
        _fileColumns = first.Columns;
        Columns = addName && !first.Columns.Any(c => string.Equals(c.Name, SourceFileColumn, StringComparison.OrdinalIgnoreCase))
            ? [.. first.Columns, new SourceColumn(SourceFileColumn, ColumnType.Text(400), false, "text", true)]
            : first.Columns;
        if (Columns.Count == _fileColumns.Count) _addName = false;
    }

    public static async Task<IRowReader> OpenAsync(IReadOnlyList<CloudFile> files, Func<CloudFile, CancellationToken, Task<IRowReader>> open, string temp, long? max, CancellationToken ct, bool addName = false)
    {
        try { return new MultiFileReader(files, open, temp, max, await open(files[0], ct), addName); }
        catch { try { Directory.Delete(temp, true); } catch { } throw; }
    }

    public IReadOnlyList<SourceColumn> Columns { get; }
    public bool FilterPushedDown => false;

    public async IAsyncEnumerable<object?[]> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        long n = 0;
        for (var i = 0; i < _files.Count; i++)
        {
            if (i > 0)
            {
                await _current.DisposeAsync();
                _current = await _open(_files[i], ct);
                var names = _current.Columns.Select(c => c.Name).ToList();
                if (!names.SequenceEqual(_fileColumns.Select(c => c.Name), StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"{_files[i].Name} has different columns ({string.Join(", ", names)}) from {_files[0].Name}; files read together must match.");
            }
            await foreach (var r in _current.ReadAsync(ct))
            {
                if (_addName) { var o = new object?[r.Length + 1]; Array.Copy(r, o, r.Length); o[^1] = _files[i].Path; yield return o; }
                else yield return r;
                if (_max is > 0 && ++n >= _max) yield break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _current.DisposeAsync();
        try { Directory.Delete(_temp, true); } catch { /* temp folder */ }
    }
}
