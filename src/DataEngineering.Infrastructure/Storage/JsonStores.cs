using System.Text.Json;
using System.Text.Json.Serialization;
using DataEngineering.Application;
using DataEngineering.Domain;

namespace DataEngineering.Infrastructure.Storage;

public sealed class MetadataOptions
{
    /// <summary>Root folder for metadata, keys and uploads. Defaults to App_Data under the content root.</summary>
    public string DataPath { get; set; } = "App_Data";
    public long MaxUploadBytes { get; set; } = 250L * 1024 * 1024;

    public string MetadataPath => Path.Combine(DataPath, "metadata");
    public string KeysPath => Path.Combine(DataPath, "keys");
    /// <summary>Per-tenant file root: DataPath for the default tenant, DataPath/tenants/{id} for others (SQL metadata only).</summary>
    public string TenantRoot => Sql is null || TenantContext.Current == TenantContext.Default ? DataPath : Path.Combine(DataPath, "tenants", TenantContext.Current);
    public string UploadsPath => Path.Combine(TenantRoot, "uploads");
    public string PackagesPath => Path.Combine(TenantRoot, "packages");
    public string RunLogsPath => Path.Combine(TenantRoot, "runs");
    public string ProfilesPath => Path.Combine(TenantRoot, "profiles");

    /// <summary>Thumbprint of a LocalMachine\\My certificate that protects the shared key ring (multi-server).</summary>
    public string? KeyCertificateThumbprint { get; set; }

    /// <summary>SQL metadata only: keep the key ring in the keys folder (shared folder) instead of the database.</summary>
    public bool KeysInFolder { get; set; }

    /// <summary>When set, metadata collections, settings and audit live in this SQL Server database (multi-instance).</summary>
    public string? SqlConnectionString { get; set; }
    private SqlMetadataStore? _sql;
    public SqlMetadataStore? Sql => string.IsNullOrWhiteSpace(SqlConnectionString) ? null : _sql ??= new SqlMetadataStore(SqlConnectionString);
}

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Write to a temp file then replace, so a crash never leaves a half-written file.</summary>
    public static async Task WriteAtomicAsync(string path, string content, CancellationToken ct, string? rollback = null)
    {
        var tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, content, ct);
        // ReplaceFile preserves the target ACL and supports readers sharing DELETE on Windows.
        if (OperatingSystem.IsWindows() && File.Exists(path)) File.Replace(tmp, path, rollback);
        else File.Move(tmp, path, overwrite: true);
        // After activation the main snapshot always wins. Cleanup cannot turn a
        // committed write into a reported failure.
        if (rollback is not null)
            try { File.Delete(rollback); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>
/// A whole collection kept in memory and persisted as one JSON file. Single web instance only;
/// the SQL Server metadata provider replaces this for multi-instance deployments.
/// Readers get copies (so an unsaved edit on one page never leaks into another); the copy is made from a cached
/// compact JSON image of each item, and filters run on the originals first, so a page that wants 50 of 5,000 runs
/// copies 50, not 5,000.
/// </summary>
public sealed class JsonCollection<T> where T : class
{
    private sealed class Entry(T item) { public T Item = item; public byte[]? Json; }

    private readonly string _path;
    private readonly Func<T, Guid> _key;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<Guid, Entry>? _items;
    private readonly SqlMetadataStore? _sql;
    private readonly string _collection;
    private static readonly JsonSerializerOptions Compact = new() { Converters = { new JsonStringEnumConverter() } };

    public JsonCollection(string path, Func<T, Guid> key, MetadataOptions? options = null)
    {
        _path = path;
        _key = key;
        _sql = options?.Sql;
        _collection = Path.GetFileNameWithoutExtension(path);
        if (_sql is null) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    }

    private static T Parse(string json) => JsonSerializer.Deserialize<T>(json, Json.Options)!;
    private static string Text(T item) => JsonSerializer.Serialize(item, Json.Options);

    // A Windows host can be killed between ReplaceFile moving the prior image
    // and installing the new one. Recover only a committed image, never the incoming temp file. Agent heartbeats
    // rewrite the registration list too. Losing it rejects every outstanding completion.
    private string? SnapshotRollback => OperatingSystem.IsWindows() && (typeof(T) == typeof(RunRecord) || typeof(T) == typeof(RuntimeAgent))
        ? _path + ".replacing" : null;

    private async Task<FileStream> OpenSnapshotAsync(CancellationToken ct)
    {
        // Windows ReplaceFile briefly holds the incoming file for writing. Never read a
        // partially written image or suppress permanent ACL, missing-file or parse errors.
        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // ReplaceFile can temporarily lock either name. Prefer the live
                // snapshot on every retry, including when the backup disappears.
                var candidate = attempt >= 2 && !File.Exists(_path) &&
                    SnapshotRollback is { } backup && File.Exists(backup) ? backup : _path;
                return new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                    4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            }
            // LoadAsync already observed the snapshot. A concurrent ReplaceFile can
            // briefly remove its directory entry between Exists and Open. Retry the
            // open, never cache an empty store or suppress a permanent failure.
            catch (IOException ex) when (OperatingSystem.IsWindows() && attempt < 5 &&
                (ex is FileNotFoundException || ex.HResult == unchecked((int)0x80070020)))
            {
                await Task.Delay(20 << attempt, ct);
            }
        }
    }

    private async Task<Dictionary<Guid, Entry>> LoadAsync(CancellationToken ct)
    {
        if (_items is not null) return _items;
        List<T> list = [];
        if (File.Exists(_path) || (SnapshotRollback is { } backup && File.Exists(backup)))
        {
            // Readers hold the old snapshot. Allow the writer to atomically replace the path on Windows.
            await using var stream = await OpenSnapshotAsync(ct);
            using var reader = new StreamReader(stream);
            list = JsonSerializer.Deserialize<List<T>>(await reader.ReadToEndAsync(ct), Json.Options)
                ?? (SnapshotRollback is null ? [] : throw new JsonException("Invalid metadata snapshot."));
        }
        _items = list.ToDictionary(_key, x => new Entry(x));
        return _items;
    }

    // A copy from the cached compact image: one deserialize per read instead of a serialize and a deserialize.
    private static T Copy(Entry e)
    {
        e.Json ??= JsonSerializer.SerializeToUtf8Bytes(e.Item, Compact);
        return JsonSerializer.Deserialize<T>(e.Json, Compact)!;
    }
    private static T Copy(T item) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(item, Compact), Compact)!;

    public Task<IReadOnlyList<T>> ListAsync(CancellationToken ct) => ListAsync(null, ct);

    /// <summary>Items matching the filter (run on the stored originals, so only the matches are copied).</summary>
    public async Task<IReadOnlyList<T>> ListAsync(Func<T, bool>? where, CancellationToken ct)
    {
        if (_sql is not null)
        {
            var all = (await _sql.ListAsync(_collection, ct)).Select(Parse);
            return (where is null ? all : all.Where(where)).ToList();
        }
        await _gate.WaitAsync(ct);
        try
        {
            var values = (await LoadAsync(ct)).Values;
            var picked = where is null ? values : values.Where(e => where(e.Item));
            return picked.Select(Copy).ToList();
        }
        finally { _gate.Release(); }
    }

    /// <summary>Runs a selection (filter, sort, page, group…) over the stored originals and copies only what it returns.</summary>
    public async Task<IReadOnlyList<T>> PickAsync(Func<IEnumerable<T>, IEnumerable<T>> pick, CancellationToken ct)
    {
        if (_sql is not null) return pick((await _sql.ListAsync(_collection, ct)).Select(Parse)).ToList();
        await _gate.WaitAsync(ct);
        try
        {
            var items = await LoadAsync(ct);
            var byRef = new Dictionary<Guid, Entry>(items);
            return pick(items.Values.Select(e => e.Item)).Select(x => byRef.TryGetValue(_key(x), out var e) && ReferenceEquals(e.Item, x) ? Copy(e) : Copy(x)).ToList();
        }
        finally { _gate.Release(); }
    }

    /// <summary>How many items match, without copying any.</summary>
    public async Task<int> CountAsync(Func<T, bool> where, CancellationToken ct)
    {
        if (_sql is not null) return (await _sql.ListAsync(_collection, ct)).Select(Parse).Count(where);
        await _gate.WaitAsync(ct);
        try { return (await LoadAsync(ct)).Values.Count(e => where(e.Item)); }
        finally { _gate.Release(); }
    }

    public async Task<T?> GetAsync(Guid id, CancellationToken ct)
    {
        if (_sql is not null) return await _sql.GetAsync(_collection, id, ct) is { } json ? Parse(json) : null;
        await _gate.WaitAsync(ct);
        try { return (await LoadAsync(ct)).TryGetValue(id, out var v) ? Copy(v) : null; }
        finally { _gate.Release(); }
    }

    public async Task UpsertAsync(T item, CancellationToken ct)
    {
        if (_sql is not null) { await _sql.UpsertAsync(_collection, _key(item), Text(item), ct); return; }
        await _gate.WaitAsync(ct);
        try
        {
            var items = await LoadAsync(ct);
            items[_key(item)] = new Entry(Copy(item));
            await FlushAsync(items, ct);
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        if (_sql is not null) return await _sql.DeleteAsync(_collection, id, ct);
        await _gate.WaitAsync(ct);
        try
        {
            var items = await LoadAsync(ct);
            if (!items.Remove(id)) return false;
            await FlushAsync(items, ct);
            return true;
        }
        finally { _gate.Release(); }
    }

    /// <summary>The SQL store when this collection lives in SQL Server (for repositories that query it directly).</summary>
    public SqlMetadataStore? Sql => _sql;
    public string Collection => _collection;
    public static T FromJson(string json) => Parse(json);

    /// <summary>Read-modify-write under the collection lock. Return the item to save, or null to change nothing.</summary>
    public Task<T?> MutateAsync(Func<IReadOnlyCollection<T>, T?> change, CancellationToken ct) => MutateAsync(change, null, null, ct);

    /// <summary>
    /// As above; with SQL, only rows matching <paramref name="sqlLock"/> are read and locked, and the change sees the
    /// same subset in file mode through <paramref name="fileFilter"/>.
    /// </summary>
    public async Task<T?> MutateAsync(Func<IReadOnlyCollection<T>, T?> change, string? sqlLock, Func<T, bool>? fileFilter, CancellationToken ct)
    {
        if (_sql is not null)
            return await _sql.InTransactionAsync<T?>(_collection, sqlLock, rows =>
            {
                var picked = change(rows.Select(r => Parse(r.Json)).ToList());
                return picked is null ? ([], [], null) : ([(_key(picked), Text(picked))], [], picked);
            }, ct);
        await _gate.WaitAsync(ct);
        try
        {
            var items = await LoadAsync(ct);
            var originals = items.Values.Select(e => e.Item);
            var picked = change((fileFilter is null ? originals : originals.Where(fileFilter)).ToList());
            if (picked is null) return null;
            items[_key(picked)] = new Entry(picked);
            await FlushAsync(items, ct);
            return Copy(picked);
        }
        catch
        {
            // A mutation callback may throw after editing a cached record.
            _items = null;
            throw;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Removes every item matching the predicate in one write.</summary>
    public async Task<int> RemoveWhereAsync(Func<T, bool> predicate, CancellationToken ct)
    {
        if (_sql is not null)
            return await _sql.InTransactionAsync(_collection, rows =>
            {
                var ids = rows.Where(r => predicate(Parse(r.Json))).Select(r => r.Id).ToList();
                return ((IReadOnlyList<(Guid, string)>)[], (IReadOnlyList<Guid>)ids, ids.Count);
            }, ct);
        await _gate.WaitAsync(ct);
        try
        {
            var items = await LoadAsync(ct);
            var ids = items.Where(kv => predicate(kv.Value.Item)).Select(kv => kv.Key).ToList();
            foreach (var id in ids) items.Remove(id);
            if (ids.Count > 0) await FlushAsync(items, ct);
            return ids.Count;
        }
        finally { _gate.Release(); }
    }

    // Compact on disk: a 5,000-run history is a third of the indented size and writes in a fraction of the time.
    private async Task FlushAsync(Dictionary<Guid, Entry> items, CancellationToken ct)
    {
        try
        {
            await Json.WriteAtomicAsync(_path, JsonSerializer.Serialize(items.Values.Select(e => e.Item).ToList(), Compact), ct, SnapshotRollback);
        }
        catch
        {
            // The caller holds _gate. Discard in-memory changes that never reached the file,
            // otherwise a later unrelated write could persist an unacknowledged worker lease.
            _items = null;
            throw;
        }
    }
}

public sealed class JsonConnectionRepository(MetadataOptions options) : IConnectionRepository
{
    private readonly JsonCollection<Connection> _store = new(Path.Combine(options.MetadataPath, "connections.json"), c => c.Id, options);

    public Task<IReadOnlyList<Connection>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task<Connection?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(Connection connection, CancellationToken ct = default) => _store.UpsertAsync(connection, ct);
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}

public sealed class JsonUserRepository(MetadataOptions options) : IUserRepository
{
    private readonly JsonCollection<AppUser> _store = new(Path.Combine(options.MetadataPath, "users.json"), u => u.Id, options);

    public Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task<AppUser?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(AppUser user, CancellationToken ct = default) => _store.UpsertAsync(user, ct);

    public async Task<AppUser?> FindByUserNameAsync(string userName, CancellationToken ct = default) =>
        (await _store.ListAsync(u => string.Equals(u.UserName, userName, StringComparison.OrdinalIgnoreCase), ct)).FirstOrDefault();
}

public sealed class JsonSettingsStore(MetadataOptions options) : ISettingsStore
{
    private readonly string _path = Path.Combine(options.MetadataPath, "settings.json");
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string? _cachedJson;
    private (DateTime Written, long Length) _cachedStamp;

    public async Task<PlatformSettings> GetAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            // Settings are read on nearly every request: the file is parsed again only when it changed on disk.
            if (!File.Exists(_path)) return new();
            var info = new FileInfo(_path);
            var stamp = (info.LastWriteTimeUtc, info.Length);
            if (_cachedJson is null || stamp != _cachedStamp) { _cachedJson = await File.ReadAllTextAsync(_path, ct); _cachedStamp = stamp; }
            return JsonSerializer.Deserialize<PlatformSettings>(_cachedJson, Json.Options) ?? new();
        }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(PlatformSettings settings, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            await Json.WriteAtomicAsync(_path, JsonSerializer.Serialize(settings, Json.Options), ct);
        }
        finally { _gate.Release(); }
    }
}

/// <summary>Append-only JSON Lines audit trail. Entries are never edited; retention purges whole old entries.</summary>
public sealed class JsonLinesAuditLog(MetadataOptions options) : IAuditLog
{
    private readonly string _path = Path.Combine(options.MetadataPath, "audit.jsonl");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions Compact = new() { Converters = { new JsonStringEnumConverter() } };

    public async Task WriteAsync(AuditEntry entry, CancellationToken ct = default)
    {
        await _gate.WaitAsync(CancellationToken.None);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            await File.AppendAllTextAsync(_path, JsonSerializer.Serialize(entry, Compact) + "\n", CancellationToken.None);
        }
        finally { _gate.Release(); }
    }

    public async Task<AuditPage> QueryAsync(AuditQuery q, CancellationToken ct = default)
    {
        var all = await ReadAllAsync(ct);
        IEnumerable<AuditEntry> e = all;
        if (q.OnlyFailures) e = e.Where(x => !x.Success);
        if (q.From is { } f) e = e.Where(x => x.At >= f);
        if (q.To is { } t) e = e.Where(x => x.At <= t);
        if (!string.IsNullOrWhiteSpace(q.Text))
        {
            var s = q.Text.Trim();
            e = e.Where(x => x.Actor.Contains(s, StringComparison.OrdinalIgnoreCase)
                          || x.Action.Contains(s, StringComparison.OrdinalIgnoreCase)
                          || x.Target.Contains(s, StringComparison.OrdinalIgnoreCase)
                          || x.Details.Contains(s, StringComparison.OrdinalIgnoreCase)
                          || x.CorrelationId.Equals(s, StringComparison.OrdinalIgnoreCase));
        }
        var filtered = e.OrderByDescending(x => x.At).ToList();
        return new(filtered.Skip(q.Skip).Take(q.Take).ToList(), filtered.Count);
    }

    public async Task<int> PurgeOlderThanAsync(DateTimeOffset cutoff, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!File.Exists(_path)) return 0;
            var all = ParseLines(await File.ReadAllLinesAsync(_path, ct));
            var keep = all.Where(x => x.At >= cutoff).ToList();
            var removed = all.Count - keep.Count;
            if (removed > 0)
            {
                await Json.WriteAtomicAsync(_path, string.Concat(keep.Select(x => JsonSerializer.Serialize(x, Compact) + "\n")), ct);
                _cache = []; _cachedLength = -1;
            }
            return removed;
        }
        finally { _gate.Release(); }
    }

    // The parsed log stays in memory; only the bytes appended since the last read are parsed (a purge or an outside
    // edit shrinks the file, which drops the cache and re-reads it).
    private List<AuditEntry> _cache = [];
    private long _cachedLength = -1;
    private string _cachedPath = "";

    private async Task<List<AuditEntry>> ReadAllAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!File.Exists(_path)) { _cache = []; _cachedLength = -1; return []; }
            var length = new FileInfo(_path).Length;
            if (_cachedPath != _path || length < _cachedLength) { _cache = []; _cachedLength = 0; _cachedPath = _path; }
            if (_cachedLength < 0) _cachedLength = 0;
            if (length > _cachedLength)
            {
                using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                fs.Seek(_cachedLength, SeekOrigin.Begin);
                using var reader = new StreamReader(fs);
                var text = await reader.ReadToEndAsync(ct);
                _cache.AddRange(ParseLines(text.Split('\n')));
                _cachedLength = length;
            }
            return _cache;
        }
        finally { _gate.Release(); }
    }

    private static List<AuditEntry> ParseLines(IEnumerable<string> lines)
    {
        var list = new List<AuditEntry>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try { if (JsonSerializer.Deserialize<AuditEntry>(line, Compact) is { } e) list.Add(e); }
            catch (JsonException) { /* a torn final line after a crash is skipped, never fatal */ }
        }
        return list;
    }
}

public sealed class FileMetadataHealth(MetadataOptions options) : IMetadataHealth
{
    public async Task<(bool Ok, string Message)> ProbeAsync(CancellationToken ct = default)
    {
        try
        {
            Directory.CreateDirectory(options.MetadataPath);
            var probe = Path.Combine(options.MetadataPath, $".probe-{Guid.NewGuid():N}");
            await File.WriteAllTextAsync(probe, "ok", ct);
            File.Delete(probe);
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(options.MetadataPath))!);
            var freeGb = drive.AvailableFreeSpace / 1024.0 / 1024 / 1024;
            return (true, $"File store at {Path.GetFullPath(options.MetadataPath)} is writable; {freeGb:0.0} GB free.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}

public sealed class LocalFileStorage(MetadataOptions options) : IFileStorage
{
    public async Task<StoredFile> SaveAsync(Stream content, string originalName, CancellationToken ct = default)
    {
        Directory.CreateDirectory(options.UploadsPath);
        var ext = Path.GetExtension(originalName).ToLowerInvariant();
        if (ext.Length > 10 || ext.Any(ch => !char.IsLetterOrDigit(ch) && ch != '.')) ext = ".bin";
        var token = Guid.NewGuid().ToString("N") + ext;
        var path = Path.Combine(options.UploadsPath, token);
        long size = 0;
        await using (var output = File.Create(path))
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await content.ReadAsync(buffer, ct)) > 0)
            {
                size += read;
                if (size > options.MaxUploadBytes)
                {
                    output.Close();
                    File.Delete(path);
                    throw new ValidationException($"The file is larger than the {options.MaxUploadBytes / 1024 / 1024} MB upload limit.");
                }
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
            }
        }
        await File.WriteAllTextAsync(path + ".name", originalName, ct);
        return new(token, originalName, size);
    }

    /// <summary>Only tokens this store issued resolve; anything resembling a path is rejected.</summary>
    public string? ResolvePath(string token)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(token, @"^[0-9a-f]{32}\.[a-z0-9]{1,9}$")) return null;
        var path = Path.Combine(options.UploadsPath, token);
        return File.Exists(path) ? path : null;
    }

    public Task DeleteAsync(string token, CancellationToken ct = default)
    {
        if (ResolvePath(token) is { } path)
        {
            File.Delete(path);
            if (File.Exists(path + ".name")) File.Delete(path + ".name");
        }
        return Task.CompletedTask;
    }
}
