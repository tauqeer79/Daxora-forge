using System.Text.Json;
using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

/// <summary>Who this web server is: an id for this process, its data folder (to check it is shared) and version.</summary>
public sealed record InstanceIdentity(string Id, string Machine, string DataPath, string Version, DateTimeOffset StartedAt)
{
    public static InstanceIdentity Current(string dataPath) => new(
        $"{Environment.MachineName.ToLowerInvariant()}-{Environment.ProcessId}", Environment.MachineName, dataPath,
        typeof(InstanceIdentity).Assembly.GetName().Version?.ToString(3) ?? "", DateTimeOffset.UtcNow);
}

/// <summary>One web server as it last reported itself.</summary>
public sealed record WebInstance(string Id, string Machine, string Version, DateTimeOffset StartedAt, DateTimeOffset LastSeen, bool RunsScheduler)
{
    /// <summary>Set when listed: whether this server's marker file is visible in the listing server's data folder.</summary>
    public bool? SeesSameDataFolder { get; init; }
}

/// <summary>
/// Several web servers behind a load balancer: each reports itself every 30 seconds (shared metadata), and leaves a
/// marker file in its data folder. Listing them shows versions, which one runs the scheduler, and whether they really
/// share the data folder (uploads, run logs and packages live there).
/// </summary>
public sealed class WebInstanceService(ISharedState state, InstanceIdentity me, SchedulerStatus scheduler)
{
    public const string Prefix = "web-instance:";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    static string MarkerFolder(string dataPath) => Path.Combine(dataPath, "instances");

    public async Task HeartbeatAsync(CancellationToken ct)
    {
        var self = new WebInstance(me.Id, me.Machine, me.Version, me.StartedAt, DateTimeOffset.UtcNow, !scheduler.Standby && scheduler.LastTickAt is not null);
        await state.SetAsync(Prefix + me.Id, JsonSerializer.Serialize(self), Lifetime, ct);
        if (me.DataPath.Length > 0)
        {
            try
            {
                Directory.CreateDirectory(MarkerFolder(me.DataPath));
                await File.WriteAllTextAsync(Path.Combine(MarkerFolder(me.DataPath), me.Id + ".txt"), DateTimeOffset.UtcNow.ToString("O"), ct);
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    public async Task<IReadOnlyList<WebInstance>> ListAsync(CancellationToken ct = default)
    {
        var list = new List<WebInstance>();
        foreach (var e in await state.ListAsync(Prefix, ct))
        {
            WebInstance? w;
            try { w = JsonSerializer.Deserialize<WebInstance>(e.Json); } catch (JsonException) { continue; }
            if (w is null) continue;
            bool? shared = w.Id == me.Id || me.DataPath.Length == 0 ? null : File.Exists(Path.Combine(MarkerFolder(me.DataPath), w.Id + ".txt"));
            list.Add(w with { SeesSameDataFolder = shared });
        }
        return list.OrderBy(w => w.Machine).ThenBy(w => w.StartedAt).ToList();
    }

    public string ThisId => me.Id;

    /// <summary>Problems worth a person's attention when there are several servers (none with one).</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<WebInstance> all)
    {
        if (all.Count < 2) return [];
        var problems = new List<string>();
        var versions = all.Select(a => a.Version).Distinct().ToList();
        if (versions.Count > 1) problems.Add("versions:" + string.Join(", ", all.Select(a => $"{a.Machine} {a.Version}")));
        var notShared = all.Where(a => a.SeesSameDataFolder == false).Select(a => a.Machine).ToList();
        if (notShared.Count > 0) problems.Add("folder:" + string.Join(", ", notShared));
        return problems;
    }
}
