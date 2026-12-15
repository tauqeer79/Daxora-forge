using System.Security.Cryptography;
using System.Text;
using DataEngineering.Application;

namespace DataEngineering.Infrastructure.Storage;

public sealed class SharedEntry
{
    public Guid Id { get; set; }
    public string Key { get; set; } = "";
    public string Json { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
}

/// <summary>Shared state in the metadata store (table de.shared_state in SQL mode).</summary>
public sealed class StoreSharedState(MetadataOptions options) : ISharedState
{
    private readonly JsonCollection<SharedEntry> _store = new(Path.Combine(options.MetadataPath, "shared-state.json"), e => e.Id, options);

    public static Guid IdFor(string key) => new(MD5.HashData(Encoding.UTF8.GetBytes(key)));

    private static bool Live(SharedEntry e) => e.ExpiresAt is null || e.ExpiresAt > DateTimeOffset.UtcNow;

    public async Task<string?> GetAsync(string key, CancellationToken ct = default) =>
        await _store.GetAsync(IdFor(key), ct) is { } e && Live(e) ? e.Json : null;

    public async Task SetAsync(string key, string json, TimeSpan? lifetime = null, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        await _store.UpsertAsync(new SharedEntry { Id = IdFor(key), Key = key, Json = json, UpdatedAt = now, ExpiresAt = lifetime is { } l ? now + l : null }, ct);
        // Expired entries are cleared now and then, never on every write.
        if (Random.Shared.Next(50) == 0) await _store.RemoveWhereAsync(e => !Live(e), ct);
    }

    public async Task<string?> TakeAsync(string key, CancellationToken ct = default)
    {
        var id = IdFor(key);
        if (await _store.GetAsync(id, ct) is not { } e || !Live(e)) return null;
        // The removal is the claim: under the store's lock only one caller removes it.
        return await _store.RemoveWhereAsync(x => x.Id == id, ct) == 1 ? e.Json : null;
    }

    public async Task<IReadOnlyList<SharedStateEntry>> ListAsync(string prefix, CancellationToken ct = default) =>
        (await _store.ListAsync(e => Live(e) && e.Key.StartsWith(prefix, StringComparison.Ordinal), ct))
            .Select(e => new SharedStateEntry(e.Key, e.Json, e.UpdatedAt)).OrderBy(e => e.Key).ToList();
}
