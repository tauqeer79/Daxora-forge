using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

/// <summary>A pipeline design as stored in Git: no ids of this installation, connections by name, no secrets, no run state.</summary>
public sealed class DesignFile
{
    public string Format { get; set; } = DesignRepoService.Format;
    public string SourceConnection { get; set; } = "";
    public string TargetConnection { get; set; } = "";
    /// <summary>Lookup/union step id → connection name.</summary>
    public Dictionary<string, string> StepConnections { get; set; } = [];
    public PipelineDefinition Pipeline { get; set; } = new();
}

public sealed record DesignImportItem(string File, string Pipeline, string Change, IReadOnlyList<string> Problems);

/// <summary>
/// Git-friendly export of every pipeline design and scenario as readable, stably formatted JSON (one file each),
/// and import of such a folder back (matched by pipeline name). Import saves a new compiled version; deploying stays a separate, audited step.
/// </summary>
public sealed class DesignRepoService(IPipelineRepository pipelines, IConnectionRepository connections, IScenarioRepository scenarios,
    PipelineAppService pipelineService, AccessGuard guard, AuditWriter audit, Platform.ProjectService projects)
{
    public const string Format = "bi-de-design/1";

    public static string Slug(string name)
    {
        var s = Regex.Replace(name.Trim().ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return s.Length == 0 ? "pipeline" : s.Length > 80 ? s[..80] : s;
    }

    /// <summary>Strips installation-specific state so the same design produces the same file everywhere.</summary>
    public static DesignFile ToFile(PipelineDefinition p, IReadOnlyDictionary<Guid, string> connectionNames)
    {
        var copy = JsonSerializer.Deserialize<PipelineDefinition>(JsonSerializer.Serialize(p, DesignJson.Options), DesignJson.Options)!;
        var f = new DesignFile
        {
            SourceConnection = connectionNames.GetValueOrDefault(p.Source.ConnectionId, ""),
            TargetConnection = connectionNames.GetValueOrDefault(p.Target.ConnectionId, ""),
        };
        foreach (var s in copy.Steps.Where(s => s.Other is not null))
        {
            f.StepConnections[s.Id.ToString()] = connectionNames.GetValueOrDefault(s.Other!.ConnectionId, s.Other.ConnectionName);
            s.Other!.ConnectionId = Guid.Empty;
        }
        copy.Id = Guid.Empty; copy.OwnerId = Guid.Empty; copy.OwnerName = "";
        copy.Source.ConnectionId = Guid.Empty; copy.Target.ConnectionId = Guid.Empty;
        copy.ProjectId = null;
        copy.CurrentVersion = 0; copy.DeployedVersion = null; copy.PendingDeploy = null; copy.StaleAlertedAt = null;
        copy.CreatedAt = default; copy.UpdatedAt = default;
        f.Pipeline = copy;
        return f;
    }

    /// <summary>The design files (path → text) of every pipeline and scenario, or of one project's.</summary>
    public async Task<SortedDictionary<string, string>> ExportFilesAsync(Guid? projectId, bool onlyProject, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        if (onlyProject) await projects.RequireOpenAsync(projectId, ct);
        bool Visible(Guid? id) => onlyProject ? id == projectId && scope.CanOpen(id) : scope.Sees(id);
        var names = (await connections.ListAsync(ct)).Where(c => scope.CanOpen(c.ProjectId)).ToDictionary(c => c.Id, c => c.Name);
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<string>();
        foreach (var p in (await pipelines.ListAsync(ct)).Where(p => Visible(p.ProjectId)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            var slug = Slug(p.Name); var name = slug; var i = 2;
            while (!used.Add(name)) name = $"{slug}-{i++}";
            files[$"pipelines/{name}.json"] = JsonSerializer.Serialize(ToFile(p, names), DesignJson.Options).Replace("\r\n", "\n") + "\n";
        }
        foreach (var sc in (await scenarios.ListAsync(ct)).Where(x => Visible(x.ProjectId)).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
        {
            var steps = sc.Steps.Select(x => new { Pipeline = x.PipelineName, Condition = x.Condition.ToString() });
            files[$"scenarios/{Slug(sc.Name)}.json"] = JsonSerializer.Serialize(new { Format, sc.Name, sc.Description, Steps = steps, sc.Cron, sc.TimeZone, sc.Alert, sc.AlertRecipients }, DesignJson.Options).Replace("\r\n", "\n") + "\n";
        }
        files["README.md"] = "# Daxora ETL designs\n\nOne JSON file per pipeline (`pipelines/`) and scenario (`scenarios/`). Connections are referenced by name; no secrets or run state are included.\n" +
                             "Commit this folder to Git to review changes. Import it on Deployments › Import designs (or pull it from a project's Git page): pipelines are matched by name and saved as new versions; deploying stays a separate step.\n";
        return files;
    }

    public async Task<(string FileName, byte[] Bytes)> ExportAsync(CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var files = await ExportFilesAsync(null, false, ct);
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (path, text) in files)
            {
                var e = zip.CreateEntry(path, CompressionLevel.Optimal);
                e.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero); // stable archives
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                w.Write(text);
            }
        await audit.WriteAsync(user.UserName, "designs.export", "all pipelines", ct: ct);
        return ($"designs_{DateTime.UtcNow:yyyyMMdd_HHmm}.zip", ms.ToArray());
    }

    private static Dictionary<string, string> Unzip(byte[] zipBytes, List<DesignImportItem> bad)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
            foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
            {
                if (e.Length > 5_000_000) { bad.Add(new(e.FullName, "", "Skipped", ["file larger than 5 MB"])); continue; }
                using var r = new StreamReader(e.Open());
                files[e.FullName.Replace('\\', '/')] = r.ReadToEnd();
            }
        }
        catch (InvalidDataException) { throw new ValidationException("The file is not a zip archive."); }
        return files;
    }

    private static List<(string Path, DesignFile File)> Parse(IReadOnlyDictionary<string, string> files, List<DesignImportItem> bad)
    {
        var list = new List<(string, DesignFile)>();
        foreach (var (path, text) in files.Where(f => f.Key.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && f.Key.Replace('\\', '/').Contains("pipelines/")).OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            try
            {
                var f = JsonSerializer.Deserialize<DesignFile>(text, DesignJson.Options);
                if (f is null || f.Format != Format || string.IsNullOrWhiteSpace(f.Pipeline.Name)) { bad.Add(new(path, "", "Skipped", ["not a design file"])); continue; }
                list.Add((path, f));
            }
            catch (JsonException ex) { bad.Add(new(path, "", "Skipped", [$"invalid JSON: {ex.Message}"])); }
        }
        return list;
    }

    /// <summary>What an import would do, without changing anything.</summary>
    public async Task<IReadOnlyList<DesignImportItem>> PreviewImportAsync(byte[] zipBytes, CancellationToken ct = default)
    {
        var bad = new List<DesignImportItem>();
        var files = Unzip(zipBytes, bad);
        return [.. bad, .. await ImportFilesAsync(files, null, apply: false, ct)];
    }

    public async Task<IReadOnlyList<DesignImportItem>> ImportAsync(byte[] zipBytes, CancellationToken ct = default)
    {
        var bad = new List<DesignImportItem>();
        var files = Unzip(zipBytes, bad);
        return [.. bad, .. await ImportFilesAsync(files, null, apply: true, ct)];
    }

    /// <summary>Imports design files (path → text). New pipelines land in the given project; existing ones (matched by name) keep theirs.</summary>
    public async Task<IReadOnlyList<DesignImportItem>> ImportFilesAsync(IReadOnlyDictionary<string, string> texts, Guid? projectId, bool apply, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var results = new List<DesignImportItem>();
        var files = Parse(texts, results);
        var scope = await projects.ScopeAsync(ct);
        projectId ??= scope.Focus;
        await projects.RequireEditAsync(projectId, ct);
        var conns = (await connections.ListAsync(ct)).Where(c => scope.Sees(c.ProjectId, sharedAlwaysListed: true)).ToList();
        var names = conns.ToDictionary(c => c.Id, c => c.Name);
        var existing = (await pipelines.ListAsync(ct)).Where(p => scope.CanOpen(p.ProjectId) && (projectId == null ? scope.Sees(p.ProjectId) : p.ProjectId == projectId)).ToList();
        foreach (var (path, f) in files)
        {
            var problems = new List<string>();
            Connection? Conn(string name, string what)
            {
                var c = conns.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                if (c is null) problems.Add($"{what} connection '{name}' does not exist here; create it with the same name first");
                return c;
            }
            var d = f.Pipeline;
            var src = Conn(f.SourceConnection, "source");
            var dst = Conn(f.TargetConnection, "destination");
            foreach (var s in d.Steps.Where(s => s.Other is not null))
                if (f.StepConnections.TryGetValue(s.Id.ToString(), out var n) && Conn(n, $"step '{s.Name}'") is { } oc) { s.Other!.ConnectionId = oc.Id; s.Other.ConnectionName = oc.Name; }
            var current = existing.FirstOrDefault(p => string.Equals(p.Name, d.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            string change;
            if (current is null) change = "New";
            else
            {
                var same = JsonSerializer.Serialize(ToFile(current, names).Pipeline, DesignJson.Options) == JsonSerializer.Serialize(ToFile(Bind(d, current, src, dst, projectId), names).Pipeline, DesignJson.Options);
                change = same ? "Unchanged" : "Changed";
            }
            if (problems.Count > 0) { results.Add(new(path, d.Name, "Skipped", problems)); continue; }
            if (apply && change != "Unchanged")
            {
                try
                {
                    var saved = await pipelineService.SaveAsync(Bind(d, current, src, dst, projectId), ct);
                    change += $" → saved as version {saved.Version}";
                }
                catch (AppException ex) { results.Add(new(path, d.Name, "Failed", [ex.Message])); continue; }
            }
            results.Add(new(path, d.Name, change, []));
        }
        if (apply) await audit.WriteAsync(user.UserName, "designs.import", $"{results.Count} file(s)", string.Join("; ", results.Select(r => $"{r.Pipeline}: {r.Change}")), ct: ct);
        return results;
    }

    private static PipelineDefinition Bind(PipelineDefinition d, PipelineDefinition? current, Connection? src, Connection? dst, Guid? projectId)
    {
        var copy = JsonSerializer.Deserialize<PipelineDefinition>(JsonSerializer.Serialize(d, DesignJson.Options), DesignJson.Options)!;
        copy.Id = current?.Id ?? Guid.NewGuid();
        copy.Source.ConnectionId = src?.Id ?? Guid.Empty;
        copy.Target.ConnectionId = dst?.Id ?? Guid.Empty;
        copy.ProjectId = current is not null ? current.ProjectId : projectId;
        if (current is not null) { copy.OwnerId = current.OwnerId; copy.OwnerName = current.OwnerName; copy.CreatedAt = current.CreatedAt; }
        return copy;
    }
}
