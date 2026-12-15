using DataEngineering.Application;
using DataEngineering.Domain;

namespace DataEngineering.Infrastructure.Storage;

/// <summary>Profiles in profiles.json; value sets as sorted 64-bit hashes in profiles/{id}/{n}.bin.</summary>
public sealed class FileProfileStore(MetadataOptions options) : IProfileStore
{
    private readonly JsonCollection<ObjectProfile> _store = new(Path.Combine(options.MetadataPath, "profiles.json"), p => p.Id, options);
    private string SetsDir(Guid id) => Path.Combine(options.ProfilesPath, id.ToString("N"));

    public Task<IReadOnlyList<ObjectProfile>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task<ObjectProfile?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);

    public async Task<ObjectProfile?> FindAsync(Guid connectionId, string objectPath, CancellationToken ct = default) =>
        (await _store.ListAsync(p => p.ConnectionId == connectionId && p.ObjectPath == objectPath, ct)).MaxBy(p => p.ProfiledAt);

    public async Task SaveAsync(ObjectProfile profile, IReadOnlyDictionary<string, ulong[]> valueSets, CancellationToken ct = default)
    {
        var dir = SetsDir(profile.Id);
        Directory.CreateDirectory(dir);
        foreach (var c in profile.Columns)
        {
            if (!valueSets.TryGetValue(c.Name, out var set)) { c.HasValueSet = false; continue; }
            var bytes = new byte[set.Length * 8];
            Buffer.BlockCopy(set, 0, bytes, 0, bytes.Length);
            await File.WriteAllBytesAsync(Path.Combine(dir, $"{c.Ordinal}.bin"), bytes, ct);
        }
        // Older profiles of the same object are kept (models reference them) but FindAsync returns the newest.
        await _store.UpsertAsync(profile, ct);
    }

    public async Task<ulong[]?> LoadValueSetAsync(Guid profileId, string column, CancellationToken ct = default)
    {
        var p = await _store.GetAsync(profileId, ct);
        var c = p?.Columns.FirstOrDefault(x => x.Name == column);
        if (c is null || !c.HasValueSet) return null;
        var path = Path.Combine(SetsDir(profileId), $"{c.Ordinal}.bin");
        if (!File.Exists(path)) return null;
        var bytes = await File.ReadAllBytesAsync(path, ct);
        var set = new ulong[bytes.Length / 8];
        Buffer.BlockCopy(bytes, 0, set, 0, bytes.Length);
        return set;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await _store.DeleteAsync(id, ct);
        var dir = SetsDir(id);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }
}

public sealed class JsonModelRepository(MetadataOptions options) : IModelRepository
{
    private readonly JsonCollection<DataModel> _store = new(Path.Combine(options.MetadataPath, "models.json"), m => m.Id, options);

    public Task<IReadOnlyList<DataModel>> ListAsync(CancellationToken ct = default) => _store.ListAsync(ct);
    public Task<DataModel?> GetAsync(Guid id, CancellationToken ct = default) => _store.GetAsync(id, ct);
    public Task SaveAsync(DataModel model, CancellationToken ct = default) => _store.UpsertAsync(model, ct);
    public async Task<bool> TrySaveRevisionAsync(DataModel model, DateTimeOffset expected, CancellationToken ct) =>
        await _store.MutateAsync(items => items.Any(m => m.Id == model.Id && m.UpdatedAt == expected) ? model : null, ct) is not null;
    public Task DeleteAsync(Guid id, CancellationToken ct = default) => _store.DeleteAsync(id, ct);
}
