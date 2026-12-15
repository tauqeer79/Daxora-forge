using Renci.SshNet;
using Renci.SshNet.Common;

namespace DataEngineering.Connectors.Cloud;

/// <summary>Opens SFTP sessions. A seam so tests (and the sandbox) can supply an in-memory server.</summary>
public interface ISftpSession : IDisposable
{
    IReadOnlyList<CloudFile> List(string folder);
    void Download(string path, Stream destination);
    void Upload(Stream content, string path);
    bool Exists(string path);
    void Delete(string path);
    void Rename(string from, string to);
}

public sealed record SftpOptions(string Host, int Port, string UserName, string AuthMethod, string? Password, string? KeyFile, string? KeyPassphrase,
    string HostKey, TimeSpan Timeout)
{
    public const string PasswordAuth = "Password", KeyAuth = "Private key file";
}

/// <summary>
/// Files on an SFTP server (SSH File Transfer Protocol). The server's host key must match the pinned SHA-256
/// fingerprint: without one the connection is refused and the server's fingerprint is shown, so it can be checked
/// with the server owner and pasted in (never trusted silently). Uploads go to a temporary ".part" name first and are
/// renamed into place, so readers never see a half-written file.
/// </summary>
public sealed class SftpStore(SftpOptions options, Func<SftpOptions, ISftpSession>? connect = null) : ICloudStore
{
    private readonly Func<SftpOptions, ISftpSession> _connect = connect ?? SshNetSession.Open;

    public string Describe => $"sftp://{options.UserName}@{options.Host}{(options.Port == 22 ? "" : ":" + options.Port)}";

    public Task<IReadOnlyList<CloudFile>> ListAsync(string folder, CancellationToken ct) =>
        Task.Run(() => { using var s = _connect(options); return s.List(folder.Length == 0 ? "." : folder); }, ct);

    public Task DownloadAsync(string path, Stream destination, CancellationToken ct) =>
        Task.Run(() => { using var s = _connect(options); s.Download(path, destination); }, ct);

    public Task UploadAsync(string path, Stream content, long length, CancellationToken ct) => Task.Run(() =>
    {
        using var s = _connect(options);
        var part = path + ".part";
        if (s.Exists(part)) s.Delete(part);
        s.Upload(content, part);
        ct.ThrowIfCancellationRequested();
        if (s.Exists(path)) s.Delete(path);
        s.Rename(part, path);
    }, ct);

    /// <summary>"SHA256:abc=" / "abc" → "abc" (OpenSSH prints base64 without padding).</summary>
    public static string NormalizeFingerprint(string? f)
    {
        var v = (f ?? "").Trim();
        if (v.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase)) v = v[7..];
        return v.TrimEnd('=');
    }

    public static void Validate(SftpOptions o)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(o.Host)) errors.Add("Enter the server name.");
        if (o.Port is < 1 or > 65535) errors.Add("The port must be between 1 and 65535.");
        if (string.IsNullOrWhiteSpace(o.UserName)) errors.Add("Enter the user name.");
        if (o.AuthMethod == SftpOptions.KeyAuth)
        {
            if (string.IsNullOrWhiteSpace(o.KeyFile)) errors.Add("Enter the private key file path on the server that runs the load (e.g. C:\\keys\\dataforge_ed25519).");
        }
        else if (string.IsNullOrEmpty(o.Password)) errors.Add("Enter the password.");
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors));
    }
}

/// <summary>The real session over SSH.NET.</summary>
internal sealed class SshNetSession : ISftpSession
{
    private readonly SftpClient _client;
    private SshNetSession(SftpClient c) => _client = c;

    public static ISftpSession Open(SftpOptions o)
    {
        SftpStore.Validate(o);
        AuthenticationMethod auth;
        if (o.AuthMethod == SftpOptions.KeyAuth)
        {
            if (!File.Exists(o.KeyFile)) throw new FileNotFoundException($"The private key file '{o.KeyFile}' was not found on this server.");
            var key = string.IsNullOrEmpty(o.KeyPassphrase) ? new PrivateKeyFile(o.KeyFile) : new PrivateKeyFile(o.KeyFile, o.KeyPassphrase);
            auth = new PrivateKeyAuthenticationMethod(o.UserName, key);
        }
        else auth = new PasswordAuthenticationMethod(o.UserName, o.Password);

        var info = new ConnectionInfo(o.Host.Trim(), o.Port, o.UserName.Trim(), auth) { Timeout = o.Timeout };
        var client = new SftpClient(info) { OperationTimeout = o.Timeout };
        var pinned = SftpStore.NormalizeFingerprint(o.HostKey);
        string? seen = null;
        client.HostKeyReceived += (_, e) =>
        {
            seen = SftpStore.NormalizeFingerprint(e.FingerPrintSHA256);
            e.CanTrust = pinned.Length > 0 && string.Equals(seen, pinned, StringComparison.Ordinal);
        };
        try { client.Connect(); }
        catch (SshConnectionException) when (seen is not null && pinned.Length == 0)
        {
            client.Dispose();
            throw new InvalidOperationException($"Check this server's host key before trusting it: SHA256:{seen}. If the server owner confirms it, paste it into 'Host key fingerprint' and test again.");
        }
        catch (SshConnectionException) when (seen is not null && seen != pinned)
        {
            client.Dispose();
            throw new InvalidOperationException($"The server's host key (SHA256:{seen}) does not match the pinned fingerprint. The server may have been replaced or someone may be intercepting the connection; confirm with the server owner before changing it.");
        }
        catch (SshAuthenticationException)
        {
            client.Dispose();
            throw new InvalidOperationException($"The server refused the {(o.AuthMethod == SftpOptions.KeyAuth ? "key" : "user name or password")} for '{o.UserName}'.");
        }
        catch { client.Dispose(); throw; }
        return new SshNetSession(client);
    }

    public IReadOnlyList<CloudFile> List(string folder) =>
        _client.ListDirectory(folder).Where(f => f.IsRegularFile)
            .Select(f => new CloudFile(f.Name, f.Name, f.Length, new DateTimeOffset(DateTime.SpecifyKind(f.LastWriteTimeUtc, DateTimeKind.Utc))))
            .Take(10_000).ToList();

    public void Download(string path, Stream destination) => _client.DownloadFile(path, destination);
    public void Upload(Stream content, string path) => _client.UploadFile(content, path, true);
    public bool Exists(string path) => _client.Exists(path);
    public void Delete(string path) => _client.DeleteFile(path);
    public void Rename(string from, string to) => _client.RenameFile(from, to);
    public void Dispose() { try { if (_client.IsConnected) _client.Disconnect(); } catch { } _client.Dispose(); }
}
