using System.Security.Cryptography;
using System.Text;
using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

public sealed record BiColumn(string Name, string Role);

/// <summary>One summary table a BI tool can read. Where it lives, never how to log in: the BI tool uses its own database account.</summary>
public sealed record BiDataset(string Id, string Name, string Description, string Grain, string ConnectorType, string Server, string Database, string Schema, string Table,
    IReadOnlyList<BiColumn> Columns, DateTime? FinalThrough, DateTimeOffset? LastRefreshedAt, int RefreshMinutes, string? DataForgeLink);

/// <summary>
/// The Daxora ETL side of the BI bridge: published rolling aggregates, listed for NxtBI (or any BI tool) with their
/// location, columns and freshness, through a read-only key. No secrets and no data rows leave through this API.
/// </summary>
public sealed class BiCatalogService(ISettingsStore settings, IAggregateRepository aggregates, IConnectionRepository connections, AccessGuard guard, AuditWriter audit)
{
    public const string Prefix = "dfbi_";

    public async Task<string> CreateKeyAsync(CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var key = Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var s = await settings.GetAsync(ct);
        s.BiAccess = new BiAccessSettings { KeyHash = Hash(key), Hint = key[^4..], CreatedBy = admin.UserName, CreatedAt = DateTimeOffset.UtcNow };
        await settings.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "bi.key.create", "BI catalog", $"…{key[^4..]}", ct: ct);
        return key;
    }

    public async Task RevokeKeyAsync(CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var s = await settings.GetAsync(ct);
        s.BiAccess = new BiAccessSettings();
        await settings.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "bi.key.revoke", "BI catalog", ct: ct);
    }

    public async Task<BiAccessSettings> StatusAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManageSettings, ct);
        return (await settings.GetAsync(ct)).BiAccess;
    }

    /// <summary>Null when the key is missing or wrong.</summary>
    public async Task<IReadOnlyList<BiDataset>?> DatasetsAsync(string? key, CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        if (!s.BiAccess.IsSet || key is null || !key.StartsWith(Prefix)
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(key)), Encoding.ASCII.GetBytes(s.BiAccess.KeyHash))) return null;
        if (s.BiAccess.LastUsedAt is null || DateTimeOffset.UtcNow - s.BiAccess.LastUsedAt > TimeSpan.FromMinutes(10))
        { s.BiAccess.LastUsedAt = DateTimeOffset.UtcNow; await settings.SaveAsync(s, ct); }
        var baseUrl = s.Application.PublicUrl.Trim().TrimEnd('/');
        var conns = (await connections.ListAsync(ct)).ToDictionary(c => c.Id);
        var list = new List<BiDataset>();
        foreach (var a in (await aggregates.ListAsync(ct)).Where(a => a.PublishToBi && a.Enabled))
        {
            conns.TryGetValue(a.TargetConnectionId, out var target);
            var cols = new List<BiColumn> { new("PeriodStart", "period") };
            cols.AddRange(a.GroupBy.Select(g => new BiColumn(g, "dimension")));
            cols.AddRange(a.Measures.Select(m => new BiColumn(m.Name, "measure")));
            cols.Add(new("PeriodEnd", "period"));
            cols.Add(new("Grain", "attribute"));
            foreach (var g in a.State.OrderBy(x => x.Grain))
            {
                var gc = new List<BiColumn>(cols);
                if (a.GulfCalendar && g.Grain == AggGrain.Day) gc.AddRange(AggregateLayerService.GulfColumns().Select(x => new BiColumn(x.Column, "calendar")));
                gc.Add(new("Status", "status: Open (current period, refreshing) or Final"));
                gc.Add(new("RefreshedAt", "attribute"));
                list.Add(new($"{a.Id:N}-{g.Grain.ToString().ToLowerInvariant()}", $"{a.Name} ({AggPeriods.TableSuffix(g.Grain).ToLowerInvariant()})", a.Description, g.Grain.ToString(),
                    target?.ConnectorKey ?? "", Setting(target, "host", "server"), Setting(target, "database", "service"),
                    string.IsNullOrWhiteSpace(a.TargetSchema) ? "dbo" : a.TargetSchema.Trim(), AggregateLayerService.TableName(a, g.Grain), gc,
                    g.FinalThrough, g.LastSucceededAt, a.RefreshMinutes, baseUrl.Length > 0 ? $"{baseUrl}/rolling-aggregates/{a.Id}" : null));
            }
        }
        return list;
    }

    private static string Setting(Connection? c, params string[] keys) =>
        c is null ? "" : keys.Select(k => c.Settings.TryGetValue(k, out var v) ? v : "").FirstOrDefault(v => v.Length > 0) ?? "";

    private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
