using System.Text.Json;
using DataEngineering.Application;
using DataEngineering.Domain;

namespace DataEngineering.Infrastructure.Storage;

public sealed record UpgradeCheck(bool CanStart, string Message, string? BackupPath, string? From, string To);

/// <summary>
/// Runs once at start-up. The version that last used this data is kept in the metadata. A newer version takes a
/// backup first (data folder backups/pre-upgrade-…zip, the latest five kept) and records the upgrade; an older version
/// refuses to start on data a newer one has used, because a downgrade can leave data the old code misreads.
/// </summary>
public static class UpgradeGuard
{
    public const string Key = "platform:version";
    public const int KeepBackups = 5;

    sealed record Stamp(string Version, DateTimeOffset At);

    public static async Task<UpgradeCheck> CheckAsync(MetadataOptions options, ISharedState state, IAuditLog audit, Version current,
        bool allowDowngrade, bool skipBackup, CancellationToken ct, bool existingData = false)
    {
        // Competing service roles share both the version stamp and the backup path.
        // Acquire before reading the stamp and retain the session through the final audit.
        await using var upgrade = options.Sql is null ? null : new Microsoft.Data.SqlClient.SqlConnection(
            new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(options.Sql.ConnectionString) { Pooling=false }.ConnectionString);
        if (upgrade is not null)
        {
            await upgrade.OpenAsync(ct);
            await using var command = upgrade.CreateCommand();
            command.CommandTimeout = 310;
            command.CommandText = """
                DECLARE @rc int;
                EXEC @rc = sp_getapplock @Resource=N'Daxora.Metadata.Upgrade', @LockMode='Exclusive',
                    @LockOwner='Session', @LockTimeout=300000;
                IF @rc < 0 THROW 51001, 'Metadata upgrade is still in progress.', 1;
                """;
            await command.ExecuteNonQueryAsync(ct);
        }
        var to = current.ToString(3);
        var stored = await state.GetAsync(Key, ct) is { } json ? JsonSerializer.Deserialize<Stamp>(json) : null;
        if (stored is null || !Version.TryParse(stored.Version, out var last))
        {
            // Data from a version before this check existed (1.41 or older): back it up as an upgrade from "earlier".
            if (!existingData) { await SaveAsync(state, to, ct); return new(true, $"First start of version {to} on this data.", null, null, to); }
            last = new Version(0, 0, 0);
        }
        var from = last == new Version(0, 0, 0) ? "earlier" : last.ToString(3);
        if (last == new Version(current.Major, current.Minor, current.Build)) return new(true, $"Version {to}.", null, from, to);
        if (last > current)
        {
            if (!allowDowngrade)
                return new(false, $"This data was last used by Daxora ETL {from}; this is {to}. Starting an older version on newer data can damage it. " +
                                  "Install the newer version again, or restore the backup taken before that upgrade (data folder › backups). " +
                                  "To start anyway, set DataEngineering:AllowDowngrade to true.", null, from, to);
            await SaveAsync(state, to, ct);
            await audit.WriteAsync(new AuditEntry { Actor = "system", Action = "platform.downgrade", Target = "Daxora ETL", Details = $"{from} → {to} (AllowDowngrade)" }, ct);
            return new(true, $"Started {to} on data last used by {from} (AllowDowngrade is on).", null, from, to);
        }
        string? path = null;
        if (!skipBackup)
        {
            var dir = Path.Combine(options.DataPath, "backups");
            path = Path.Combine(dir, $"pre-upgrade-{from}-to-{to}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip");
            try { await PlatformBackup.CreateAsync(options, path, uploads: false, ct); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return new(false, $"Upgrading from {from} to {to} needs a backup first, and it could not be written ({ex.Message}). Free space or fix permissions on {dir}, " +
                                  "or take a backup yourself and set DataEngineering:SkipUpgradeBackup to true.", null, from, to);
            }
            foreach (var old in Directory.EnumerateFiles(dir, "pre-upgrade-*.zip").OrderByDescending(File.GetCreationTimeUtc).Skip(KeepBackups))
                try { File.Delete(old); } catch (IOException) { }
        }
        await SaveAsync(state, to, ct);
        await audit.WriteAsync(new AuditEntry { Actor = "system", Action = "platform.upgrade", Target = "Daxora ETL", Details = $"{from} → {to}" + (path is null ? "; no backup (SkipUpgradeBackup)" : $"; backup {Path.GetFileName(path)}") }, ct);
        return new(true, $"Upgraded from {from} to {to}." + (path is null ? "" : $" Backup taken first: {path}."), path, from, to);
    }

    private static Task SaveAsync(ISharedState state, string version, CancellationToken ct) =>
        state.SetAsync(Key, JsonSerializer.Serialize(new Stamp(version, DateTimeOffset.UtcNow)), null, ct);
}
