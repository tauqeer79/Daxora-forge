namespace DataEngineering.Runtime;

/// <summary>
/// Verified packages this agent ran, by SHA-256, so a lease for the same version (every stream cycle, every schedule)
/// does not carry the package again. Bounded (least recently used goes first); bytes are re-verified on every use.
/// </summary>
public sealed class PackageCache(int capacity = 50)
{
    public static readonly PackageCache Shared = new();
    private readonly Dictionary<string, (byte[] Bytes, long Used)> _items = new(StringComparer.OrdinalIgnoreCase);
    private long _clock;

    public IReadOnlyList<string> Hashes() { lock (_items) return _items.Keys.ToList(); }

    public byte[]? Get(string sha)
    {
        lock (_items)
        {
            if (!_items.TryGetValue(sha, out var e)) return null;
            _items[sha] = (e.Bytes, ++_clock);
            return e.Bytes;
        }
    }

    public void Put(string sha, byte[] bytes)
    {
        lock (_items)
        {
            _items[sha] = (bytes, ++_clock);
            while (_items.Count > capacity) _items.Remove(_items.MinBy(kv => kv.Value.Used).Key);
        }
    }
}
