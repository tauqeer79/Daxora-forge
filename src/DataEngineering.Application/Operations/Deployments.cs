using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataEngineering.Application.Pipelines;
using DataEngineering.Compiler;
using DataEngineering.Domain;

namespace DataEngineering.Application.Operations;

public static class DesignJson
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
}

public sealed record DeploymentRow(PipelineDefinition Pipeline, PipelineVersion? Latest, PipelineVersion? Deployed, Deployment? LastChange, int? RollbackTo)
{
    public string State => Deployed is null ? "Not deployed" : Latest is not null && Latest.Version > Deployed.Version ? "Newer version available" : "Up to date";
}

/// <summary>A connection referenced by a release, and the local connection it will use.</summary>
public sealed record ReleaseConnection(Guid SourceId, string Name, string ConnectorKey, string Usage, Guid? SuggestedLocalId);

public sealed record ReleasePreview(string PipelineName, int Version, string Sha256, string SourceEnvironment, string ExportedBy, DateTimeOffset ExportedAt,
    bool UpdatesExisting, IReadOnlyList<ReleaseConnection> Connections);

/// <summary>release.json inside a .derelease file.</summary>
public sealed record ReleaseManifest(string Format, string SourceEnvironment, string ExportedBy, DateTimeOffset ExportedAt,
    string PipelineName, int Version, string PackageSha256, PipelineDefinition Design, IReadOnlyList<ReleaseConnection> Connections);

/// <summary>
/// Deployment pins the version a pipeline runs in this environment. Promotion between installations
/// (Development → QA → Production) moves a release file: the design plus its compiled package, re-compiled
/// against the target environment's own connections, which are mapped by the person importing it.
/// </summary>
public sealed class DeploymentAppService(
    IPipelineRepository pipelines,
    IPipelineVersionRepository versions,
    IPackageStore packages,
    IDeploymentRepository deployments,
    IConnectionRepository connections,
    ISettingsStore settings,
    PipelineAppService pipelineService,
    AccessGuard guard,
    AuditWriter audit,
    Platform.ProjectService projectScope)
{
    public const string Format = "bi-de-release/1";
    private static JsonSerializerOptions Json => DesignJson.Options;

    public async Task<IReadOnlyList<DeploymentRow>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var history = await deployments.ListAsync(null, ct);
        var rows = new List<DeploymentRow>();
        var scope = await projectScope.ScopeAsync(ct);
        foreach (var p in (await pipelines.ListAsync(ct)).Where(p => scope.Sees(p.ProjectId)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            var vs = await versions.ListAsync(p.Id, ct);
            var mine = history.Where(d => d.PipelineId == p.Id).ToList();
            rows.Add(new(p, vs.MaxBy(v => v.Version), vs.FirstOrDefault(v => v.Version == p.DeployedVersion), mine.FirstOrDefault(), RollbackTarget(p, mine)));
        }
        return rows;
    }

    public async Task<IReadOnlyList<Deployment>> HistoryAsync(Guid? pipelineId = null, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return await deployments.ListAsync(pipelineId, ct);
    }

    /// <summary>The version that was deployed before the current one, if any.</summary>
    private static int? RollbackTarget(PipelineDefinition p, IReadOnlyList<Deployment> newestFirst) =>
        newestFirst.FirstOrDefault(d => d.Version == p.DeployedVersion)?.PreviousVersion;

    private async Task<AppUser> RequireDeployAsync(CancellationToken ct)
    {
        var env = (await settings.GetAsync(ct)).Application.EnvironmentName;
        // In Development, whoever designs pipelines may deploy them; QA and Production need the Deploy permission.
        return string.Equals(env, "Development", StringComparison.OrdinalIgnoreCase)
            ? await guard.RequireAsync(Permission.ManagePipelines, ct)
            : await guard.RequireAsync(Permission.DeployPipelines, ct);
    }

    /// <summary>
    /// In Development a saved version goes live at once, so Run now and schedules always use what was last saved,
    /// whichever screen saved it. Elsewhere, or without the right to deploy, nothing happens and the Deployments page still works.
    /// </summary>
    public async Task<bool> AutoDeployAsync(SaveResult saved, string note, CancellationToken ct = default)
    {
        if (!saved.NewVersion || !string.Equals((await settings.GetAsync(ct)).Application.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase)) return false;
        try { await DeployAsync(saved.Pipeline.Id, saved.Version, note, ct); return true; }
        catch (AppException) { return false; }
    }

    public async Task<Deployment> DeployAsync(Guid pipelineId, int version, string? note, CancellationToken ct = default)
    {
        var user = await RequireDeployAsync(ct);
        if (await ApprovalRequiredAsync(ct)) throw new ValidationException("Deploys in this environment need a second person's approval. Use Request deploy.");
        return await DeployCoreAsync(user, pipelineId, version, DeploymentKind.Deploy, note, ct);
    }

    public async Task<bool> ApprovalRequiredAsync(CancellationToken ct = default)
    {
        var app = (await settings.GetAsync(ct)).Application;
        return app.RequireDeployApproval && !string.Equals(app.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Deploys now, or (when approval is required) records a request that a different user approves.</summary>
    public async Task<(Deployment? Deployed, DeployRequest? Pending)> RequestDeployAsync(Guid pipelineId, int version, string? note, CancellationToken ct = default)
    {
        var user = await RequireDeployAsync(ct);
        if (!await ApprovalRequiredAsync(ct)) return (await DeployCoreAsync(user, pipelineId, version, DeploymentKind.Deploy, note, ct), null);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireEditAsync(p.ProjectId, ct);
        if (!(await versions.ListAsync(pipelineId, ct)).Any(v => v.Version == version)) throw new ValidationException($"'{p.Name}' has no version {version}.");
        if (p.DeployedVersion == version) throw new ValidationException($"Version {version} is already deployed.");
        p.PendingDeploy = new DeployRequest { Version = version, RequestedBy = user.UserName, Note = Text.Clean(note) };
        await pipelines.SaveAsync(p, ct);
        AttentionService.Invalidate();
        await audit.WriteAsync(user.UserName, "pipeline.deploy-request", p.Name, $"version {version}" + (p.PendingDeploy.Note.Length > 0 ? $": {p.PendingDeploy.Note}" : ""), ct: ct);
        return (null, p.PendingDeploy);
    }

    /// <summary>
    /// For changes proposed by the platform (Project Intelligence): outside Development the version is never deployed here.
    /// It is recorded as a deploy request that a different person approves on the Deployments page, whatever the approval
    /// setting says. In Development (no production data) it deploys as any save there does.
    /// </summary>
    public async Task<(Deployment? Deployed, DeployRequest? Pending)> RequestReviewedDeployAsync(Guid pipelineId, int version, string note, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireEditAsync(p.ProjectId, ct);
        if (!(await versions.ListAsync(pipelineId, ct)).Any(v => v.Version == version)) throw new ValidationException($"'{p.Name}' has no version {version}.");
        if (p.DeployedVersion == version) throw new ValidationException($"Version {version} is already deployed.");
        if (string.Equals((await settings.GetAsync(ct)).Application.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase))
            return (await DeployCoreAsync(user, pipelineId, version, DeploymentKind.Deploy, note, ct), null);
        p.PendingDeploy = new DeployRequest { Version = version, RequestedBy = user.UserName, Note = Text.Clean(note) };
        await pipelines.SaveAsync(p, ct);
        AttentionService.Invalidate();
        await audit.WriteAsync(user.UserName, "pipeline.deploy-request", p.Name, $"version {version}: {p.PendingDeploy.Note}", ct: ct);
        return (null, p.PendingDeploy);
    }

    public async Task<Deployment> ApproveAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var user = await RequireDeployAsync(ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireEditAsync(p.ProjectId, ct);
        var req = p.PendingDeploy ?? throw new ValidationException($"'{p.Name}' has no deploy waiting for approval.");
        if (string.Equals(req.RequestedBy, user.UserName, StringComparison.OrdinalIgnoreCase))
            throw new ValidationException("You requested this deploy, so someone else must approve it.");
        var note = $"requested by {req.RequestedBy}, approved by {user.UserName}" + (req.Note.Length > 0 ? $": {req.Note}" : "");
        var d = await DeployCoreAsync(user, pipelineId, req.Version, DeploymentKind.Deploy, note, ct);
        return d;
    }

    public async Task RejectAsync(Guid pipelineId, string? reason, CancellationToken ct = default)
    {
        var user = await RequireDeployAsync(ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireEditAsync(p.ProjectId, ct);
        var req = p.PendingDeploy ?? throw new ValidationException($"'{p.Name}' has no deploy waiting for approval.");
        p.PendingDeploy = null;
        await pipelines.SaveAsync(p, ct);
        AttentionService.Invalidate();
        await audit.WriteAsync(user.UserName, "pipeline.deploy-reject", p.Name, $"version {req.Version} requested by {req.RequestedBy}" + (string.IsNullOrWhiteSpace(reason) ? "" : $": {Text.Clean(reason)}"), ct: ct);
    }

    public async Task<Deployment> RollbackAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var user = await RequireDeployAsync(ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireEditAsync(p.ProjectId, ct);
        var target = RollbackTarget(p, await deployments.ListAsync(pipelineId, ct))
                     ?? throw new ValidationException($"'{p.Name}' has no earlier deployed version to roll back to.");
        return await DeployCoreAsync(user, pipelineId, target, DeploymentKind.Rollback, $"rolled back from version {p.DeployedVersion}", ct);
    }

    private async Task<Deployment> DeployCoreAsync(AppUser user, Guid pipelineId, int version, DeploymentKind kind, string? note, CancellationToken ct)
    {
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireEditAsync(p.ProjectId, ct);
        var v = (await versions.ListAsync(pipelineId, ct)).FirstOrDefault(x => x.Version == version)
                ?? throw new ValidationException($"'{p.Name}' has no version {version}.");
        var bytes = await packages.LoadAsync(pipelineId, version, ct) ?? throw new ValidationException($"Version {version} has no stored package.");
        if (PackageSerializer.Sha256(bytes) != v.Sha256) throw new ValidationException($"The stored package for version {version} does not match its recorded checksum. It cannot be deployed.");
        PackageSerializer.Read(bytes); // verifies every file hash inside the package
        if (p.DeployedVersion == version && kind != DeploymentKind.Import) throw new ValidationException($"Version {version} is already deployed.");

        var env = (await settings.GetAsync(ct)).Application.EnvironmentName;
        var d = new Deployment
        {
            PipelineId = p.Id, PipelineName = p.Name, Version = version, PreviousVersion = p.DeployedVersion, Sha256 = v.Sha256,
            Kind = kind, Environment = env, By = user.UserName, Note = Text.Clean(note)
        };
        p.DeployedVersion = version;
        if (p.PendingDeploy is { } pending && (kind == DeploymentKind.Deploy || pending.Version == version)) p.PendingDeploy = null;
        await pipelines.SaveAsync(p, ct);
        AttentionService.Invalidate();
        await deployments.AddAsync(d, ct);
        await audit.WriteAsync(user.UserName, $"pipeline.{kind.ToString().ToLowerInvariant()}", p.Name,
            $"version {version} to {env}" + (d.PreviousVersion is { } prev ? $" (was {prev})" : "") + (d.Note.Length > 0 ? $": {d.Note}" : ""), ct: ct);
        return d;
    }

    // ------------------------------------------------------------------ release files

    /// <summary>Release file for the deployed version (or the latest when nothing is deployed).</summary>
    public async Task<(string FileName, byte[] Bytes)> ExportAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines, ct);
        var p = await pipelines.GetAsync(pipelineId, ct) ?? throw new NotFoundException("The pipeline no longer exists.");
        await projectScope.RequireOpenAsync(p.ProjectId, ct);
        var version = p.DeployedVersion ?? p.CurrentVersion;
        if (version == 0) throw new ValidationException($"'{p.Name}' has no compiled version.");
        var package = await packages.LoadAsync(p.Id, version, ct) ?? throw new ValidationException($"Version {version} has no stored package.");
        PackageSerializer.Read(package);
        var snapshot = (await versions.ListAsync(p.Id, ct)).FirstOrDefault(v => v.Version == version)?.DesignJson;
        PipelineDefinition design;
        if (snapshot is not null) design = JsonSerializer.Deserialize<PipelineDefinition>(snapshot, DesignJson.Options)!;
        else if (version == p.CurrentVersion) design = p;
        else throw new ValidationException($"Version {version} was compiled before release files existed. Deploy the latest version, then export.");
        design.AlertRecipients = "";
        design.Notifications = null; // member ids belong to this environment
        var conns = new List<ReleaseConnection>();
        foreach (var (id, usage) in Usages(design))
        {
            var c = await connections.GetAsync(id, ct);
            conns.Add(new(id, c?.Name ?? "(deleted connection)", c?.ConnectorKey ?? "", usage, null));
        }
        var env = (await settings.GetAsync(ct)).Application.EnvironmentName;
        var manifest = new ReleaseManifest(Format, env, user.UserName, DateTimeOffset.UtcNow, p.Name, version, PackageSerializer.Sha256(package), design, conns);
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            await using (var w = zip.CreateEntry("release.json").Open()) await JsonSerializer.SerializeAsync(w, manifest, Json, ct);
            await using (var w = zip.CreateEntry("package.pipeline").Open()) await w.WriteAsync(package, ct);
        }
        await audit.WriteAsync(user.UserName, "pipeline.export-release", p.Name, $"version {version} from {env}", ct: ct);
        return ($"{Safe(p.Name)}_v{version}_{env}.derelease", ms.ToArray());
    }

    private static IEnumerable<(Guid Id, string Usage)> Usages(PipelineDefinition d)
    {
        yield return (d.Source.ConnectionId, "Source");
        yield return (d.Target.ConnectionId, "Destination");
        foreach (var s in d.Steps.Where(s => s.Other is not null))
            yield return (s.Other!.ConnectionId, $"{s.Kind} step '{(string.IsNullOrWhiteSpace(s.Name) ? s.Kind.ToString() : s.Name)}'");
    }

    private static ReleaseManifest ReadRelease(byte[] file)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
            var entry = zip.GetEntry("release.json") ?? throw new ValidationException("This is not a release file (release.json is missing).");
            using var r = entry.Open();
            var m = JsonSerializer.Deserialize<ReleaseManifest>(r, Json) ?? throw new ValidationException("release.json is empty.");
            if (m.Format != Format) throw new ValidationException($"Unsupported release format '{m.Format}'. Expected {Format}.");
            var pe = zip.GetEntry("package.pipeline") ?? throw new ValidationException("The release has no package.");
            using var ps = pe.Open();
            using var buf = new MemoryStream();
            ps.CopyTo(buf);
            var pkg = buf.ToArray();
            if (PackageSerializer.Sha256(pkg) != m.PackageSha256) throw new ValidationException("The package inside the release does not match its checksum. The file was changed or damaged.");
            PackageSerializer.Read(pkg);
            return m;
        }
        catch (InvalidDataException) { throw new ValidationException("This is not a release file (not a valid zip)."); }
        catch (JsonException ex) { throw new ValidationException($"release.json could not be read: {ex.Message}"); }
    }

    public async Task<ReleasePreview> PreviewImportAsync(byte[] file, CancellationToken ct = default)
    {
        await RequireDeployAsync(ct);
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        var m = ReadRelease(file);
        var scope = await projectScope.ScopeAsync(ct);
        var local = (await connections.ListAsync(ct)).Where(c => !c.IsDisabled && scope.Sees(c.ProjectId, sharedAlwaysListed: true)).ToList();
        var exists = (await pipelines.ListAsync(ct)).Any(p => scope.Sees(p.ProjectId) && string.Equals(p.Name, m.PipelineName, StringComparison.OrdinalIgnoreCase));
        var mapped = m.Connections.Select(c => c with
        {
            SuggestedLocalId = local.FirstOrDefault(l => l.Id == c.SourceId && l.ConnectorKey == c.ConnectorKey)?.Id
                               ?? local.FirstOrDefault(l => string.Equals(l.Name, c.Name, StringComparison.OrdinalIgnoreCase) && l.ConnectorKey == c.ConnectorKey)?.Id
        }).ToList();
        return new(m.PipelineName, m.Version, m.PackageSha256, m.SourceEnvironment, m.ExportedBy, m.ExportedAt, exists, mapped);
    }

    /// <summary>Creates or updates the pipeline from the release with connections mapped, compiles it here, and optionally deploys it.</summary>
    public async Task<(PipelineDefinition Pipeline, int Version, Deployment? Deployment)> ImportAsync(byte[] file, IReadOnlyDictionary<Guid, Guid> mapping, bool deploy, CancellationToken ct = default)
    {
        var user = await RequireDeployAsync(ct);
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        var m = ReadRelease(file);
        var scope = await projectScope.ScopeAsync(ct);
        var errors = new List<string>();
        foreach (var c in m.Connections.DistinctBy(c => c.SourceId))
        {
            if (!mapping.TryGetValue(c.SourceId, out var localId)) { errors.Add($"Choose a local connection for '{c.Name}' ({c.Usage})."); continue; }
            var local = await connections.GetAsync(localId, ct);
            if (local is null || local.IsDisabled || !scope.Sees(local.ProjectId, sharedAlwaysListed: true)) errors.Add($"The connection chosen for '{c.Name}' no longer exists.");
            else if (local.ConnectorKey != c.ConnectorKey) errors.Add($"'{c.Name}' is a {c.ConnectorKey} connection; '{local.Name}' is {local.ConnectorKey}.");
        }
        if (errors.Count > 0) throw new ValidationException(errors);

        var design = m.Design;
        var existing = (await pipelines.ListAsync(ct)).FirstOrDefault(p => scope.Sees(p.ProjectId) && string.Equals(p.Name, m.PipelineName, StringComparison.OrdinalIgnoreCase));
        design.ProjectId = existing?.ProjectId ?? scope.Focus;
        design.Id = existing?.Id ?? Guid.NewGuid();
        design.DeployedVersion = existing?.DeployedVersion;
        design.IsDisabled = existing?.IsDisabled ?? false;
        design.Source.ConnectionId = mapping[design.Source.ConnectionId];
        design.Target.ConnectionId = mapping[design.Target.ConnectionId];
        foreach (var s in design.Steps.Where(s => s.Other is not null)) s.Other!.ConnectionId = mapping[s.Other.ConnectionId];

        var saved = await pipelineService.SaveAsync(design, ct);
        await audit.WriteAsync(user.UserName, "pipeline.import-release", saved.Pipeline.Name,
            $"{m.SourceEnvironment} version {m.Version} (sha {m.PackageSha256[..12]}) compiled here as version {saved.Version}", ct: ct);
        Deployment? d = null;
        if (deploy && saved.Pipeline.DeployedVersion != saved.Version)
        {
            var note = $"from {m.SourceEnvironment} version {m.Version}, exported by {m.ExportedBy} on {m.ExportedAt:yyyy-MM-dd}";
            if (await ApprovalRequiredAsync(ct))
                (d, _) = await RequestDeployAsync(saved.Pipeline.Id, saved.Version, note, ct);
            else
                d = await DeployCoreAsync(user, saved.Pipeline.Id, saved.Version, DeploymentKind.Import, note, ct);
        }
        return ((await pipelines.GetAsync(saved.Pipeline.Id, ct))!, saved.Version, d);
    }

    private static string Safe(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name) sb.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        return sb.ToString().Trim('_');
    }
}
