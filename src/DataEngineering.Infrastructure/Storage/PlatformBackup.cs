using System.IO.Compression;
using System.Text;
using DataEngineering.Application;

namespace DataEngineering.Infrastructure.Storage;

public sealed record BackupResult(string Path, long Files, long Records, bool FromDatabase);

/// <summary>
/// One backup for Admin › Backup, the --backup command and the automatic pre-upgrade backup. The zip always has the
/// file-store layout (metadata/*.json, keys/*.xml, packages, run logs…): with the SQL Server store, every metadata
/// table, the audit trail and the key ring are exported into it, so it restores into either store (an empty
/// metadata database imports metadata/*.json on first start).
/// </summary>
public static class PlatformBackup
{
    public static readonly string[] Folders = ["metadata", "keys", "packages", "runs", "profiles", "dataiq"];

    public static async Task<BackupResult> CreateAsync(MetadataOptions options, string zipPath, bool uploads, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath))!);
        long files = 0, records = 0;
        var sql = options.Sql;
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var folders = uploads ? Folders.Append("uploads").ToArray() : Folders;
            foreach (var folder in folders)
            {
                // With SQL, metadata and keys come from the database, not from leftover files.
                if (sql is not null && folder is "metadata" or "keys") continue;
                var dir = Path.Combine(options.DataPath, folder);
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    var rel = Path.GetRelativePath(options.DataPath, file).Replace('\\', '/');
                    // A shared read, so files being written (logs) do not block the backup.
                    await using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    await using var dst = zip.CreateEntry(rel, CompressionLevel.Optimal).Open();
                    await src.CopyToAsync(dst, ct);
                    files++;
                }
            }
            if (sql is not null)
            {
                foreach (var table in SqlMetadataSchema.Tables.Where(t => t != "shared_state"))
                {
                    var collection = table == "settings" ? "settings" : table.Replace('_', '-');
                    var rows = await sql.ListAsync(collection, ct);
                    if (rows.Count == 0) continue;
                    var text = table == "settings" ? rows[0] : "[" + string.Join(",\n", rows) + "]";
                    await Write(zip, $"metadata/{collection}.json", text, ct);
                    records += rows.Count; files++;
                }
                var audit = await sql.ExportAuditAsync(ct);
                if (audit.Count > 0) { await Write(zip, "metadata/audit.jsonl", string.Join("\n", audit) + "\n", ct); records += audit.Count; files++; }
                foreach (var (name, xml) in await sql.ExportKeysAsync(ct)) { await Write(zip, $"keys/{name}.xml", xml, ct); files++; }
            }
            await Write(zip, "BACKUP-INFO.txt",
                $"Daxora ETL backup\nCreated (UTC): {DateTime.UtcNow:u}\nVersion: {typeof(PlatformBackup).Assembly.GetName().Version?.ToString(3)}\n" +
                $"Metadata store: {(sql is null ? "files" : "SQL Server (exported into metadata/ and keys/)")}\nTenant: {TenantContext.Current}\n" +
                "Contains the keys that decrypt stored connection secrets: keep it like a password vault export.\n" +
                "Restore: see docs/UPGRADE.md.\n", ct);
        }
        return new(zipPath, files, records, sql is not null);
    }

    private static async Task Write(ZipArchive zip, string name, string text, CancellationToken ct)
    {
        await using var s = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        await s.WriteAsync(Encoding.UTF8.GetBytes(text), ct);
    }
}
