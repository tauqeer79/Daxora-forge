using System.Text.Json;
using System.Text.Json.Nodes;

namespace DataEngineering.Web;

/// <summary>
/// Makes upgrades seamless. Settings that identify "your" installation (data folder, metadata provider, metadata
/// connection string) are kept once per machine in the shared settings file, outside any install folder. On the first
/// start of a copy without that file, the most recent earlier installation next to it is found and adopted:
/// its SQL Server settings are reused, or its file data is copied to the machine-wide data folder.
/// </summary>
public static class InstallSettings
{
    public sealed record Outcome(string Message, bool Changed);

    public static Outcome Ensure(string contentRoot, string sharedConfigPath, IConfiguration local)
    {
        if (File.Exists(sharedConfigPath)) return new("Using shared settings " + sharedConfigPath, false);
        var machineData = Path.Combine(Path.GetDirectoryName(sharedConfigPath)!, "Data");

        string provider = local["DataEngineering:MetadataProvider"] ?? "Files";
        string? metadataCs = local.GetConnectionString("Metadata");
        string? dataPath = local["DataEngineering:DataPath"];
        var note = "";

        bool LocalIsDefault() => !string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase)
                                 && (string.IsNullOrWhiteSpace(dataPath) || dataPath == "App_Data");
        var localAppData = Path.Combine(contentRoot, "App_Data");

        if (LocalIsDefault() && !HasUsers(localAppData) && FindPrevious(contentRoot) is { } prev)
        {
            // Adopt the earlier installation's settings or data.
            var prevSettings = ReadJson(Path.Combine(prev, "appsettings.json"));
            var prevProvider = prevSettings?["DataEngineering"]?["MetadataProvider"]?.GetValue<string>() ?? "Files";
            var prevPath = prevSettings?["DataEngineering"]?["DataPath"]?.GetValue<string>();
            var prevData = string.IsNullOrWhiteSpace(prevPath) || !Path.IsPathRooted(prevPath) ? Path.Combine(prev, prevPath ?? "App_Data") : prevPath;
            if (string.Equals(prevProvider, "SqlServer", StringComparison.OrdinalIgnoreCase))
            {
                provider = "SqlServer";
                metadataCs = prevSettings?["ConnectionStrings"]?["Metadata"]?.GetValue<string>();
                note = $"Adopted SQL Server settings from {prev}. ";
            }
            if (Directory.Exists(prevData) && !string.Equals(Path.GetFullPath(prevData), Path.GetFullPath(machineData), StringComparison.OrdinalIgnoreCase))
            {
                CopyDirectory(prevData, machineData);
                note += $"Copied data from {prevData} to {machineData}. ";
            }
            dataPath = machineData;
        }
        else if (LocalIsDefault())
        {
            // First installation on this machine: keep data outside the install folder from the start.
            if (HasUsers(localAppData)) { CopyDirectory(localAppData, machineData); note = $"Copied data from {localAppData} to {machineData}. "; }
            dataPath = machineData;
        }
        else if (!Path.IsPathRooted(dataPath!)) dataPath = Path.GetFullPath(Path.Combine(contentRoot, dataPath!));

        var shared = new JsonObject
        {
            ["DataEngineering"] = new JsonObject { ["DataPath"] = dataPath, ["MetadataProvider"] = provider },
        };
        if (!string.IsNullOrWhiteSpace(metadataCs)) shared["ConnectionStrings"] = new JsonObject { ["Metadata"] = metadataCs };
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(sharedConfigPath)!);
            File.WriteAllText(sharedConfigPath, shared.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return new(note + $"Saved installation settings to {sharedConfigPath}; later versions will use them.", true);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return new(note + $"Could not write {sharedConfigPath} ({ex.Message}); run once as administrator to keep settings across upgrades.", false);
        }
    }

    private static bool HasUsers(string dataPath)
    {
        var users = Path.Combine(dataPath, "metadata", "users.json");
        try { return File.Exists(users) && JsonNode.Parse(File.ReadAllText(users)) is JsonArray { Count: > 0 }; } catch { return false; }
    }

    private static JsonNode? ReadJson(string path)
    {
        try { return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) : null; }
        catch { return null; }
    }

    /// <summary>
    /// Other copies sit next to this one: …\{release}\BI_NextGen\src\DataEngineering.Web. The newest one (by its settings or
    /// metadata date) that uses SQL Server or holds users wins.
    /// </summary>
    public static string? FindPrevious(string contentRoot)
    {
        var self = Path.GetFullPath(contentRoot).TrimEnd(Path.DirectorySeparatorChar);
        var releases = Directory.GetParent(self)?.Parent?.Parent?.Parent?.FullName; // …\{release}\BI_NextGen\src\DataEngineering.Web → parent of {release}
        if (releases is null || !Directory.Exists(releases)) return null;
        var candidates = new List<(string Dir, DateTime When)>();
        try
        {
            foreach (var release in Directory.EnumerateDirectories(releases))
            {
                var web = Path.Combine(release, "BI_NextGen", "src", "DataEngineering.Web");
                if (!Directory.Exists(web) || string.Equals(Path.GetFullPath(web).TrimEnd(Path.DirectorySeparatorChar), self, StringComparison.OrdinalIgnoreCase)) continue;
                var settings = ReadJson(Path.Combine(web, "appsettings.json"));
                var usesSql = string.Equals(settings?["DataEngineering"]?["MetadataProvider"]?.GetValue<string>(), "SqlServer", StringComparison.OrdinalIgnoreCase);
                var users = Path.Combine(web, "App_Data", "metadata", "users.json");
                if (usesSql) candidates.Add((web, File.GetLastWriteTimeUtc(Path.Combine(web, "appsettings.json"))));
                else if (HasUsers(Path.Combine(web, "App_Data"))) candidates.Add((web, File.GetLastWriteTimeUtc(users)));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return null; }
        return candidates.OrderByDescending(c => c.When).Select(c => c.Dir).FirstOrDefault();
    }

    private static void CopyDirectory(string from, string to)
    {
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            if (!File.Exists(target)) File.Copy(file, target);
        }
    }
}
