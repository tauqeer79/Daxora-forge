using System.Text.Json;
using DataEngineering.Application;
using DataEngineering.Connectors.Files;
using DataEngineering.Domain;
using DataEngineering.Infrastructure.Security;
using DataEngineering.Infrastructure.Storage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Infrastructure;

public static class InfrastructureRegistration
{
    public static IServiceCollection AddDataEngineeringInfrastructure(this IServiceCollection services, MetadataOptions options)
    {
        Directory.CreateDirectory(options.MetadataPath);
        Directory.CreateDirectory(options.KeysPath);
        Directory.CreateDirectory(options.UploadsPath);

        var dp = services.AddDataProtection().SetApplicationName("BI.NextGen.DataEngineering");
        // SQL metadata: the key ring lives in the database too, so every web server reads the same keys (existing key files are imported).
        if (options.Sql is not null && !options.KeysInFolder)
            services.Configure<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>(o => o.XmlRepository = new Security.SqlKeyRing(options.SqlConnectionString!, options.KeysPath));
        else dp.PersistKeysToFileSystem(new DirectoryInfo(options.KeysPath));
        // Machine DPAPI ties keys to one server. Several web servers sharing KeysPath need a certificate (or "none" on an ACL'd share).
        if (!string.IsNullOrWhiteSpace(options.KeyCertificateThumbprint))
        {
            using var store = new System.Security.Cryptography.X509Certificates.X509Store(System.Security.Cryptography.X509Certificates.StoreName.My, System.Security.Cryptography.X509Certificates.StoreLocation.LocalMachine);
            store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
            var cert = store.Certificates.Find(System.Security.Cryptography.X509Certificates.X509FindType.FindByThumbprint, options.KeyCertificateThumbprint.Replace(" ", ""), false)
                .OfType<System.Security.Cryptography.X509Certificates.X509Certificate2>().FirstOrDefault()
                ?? throw new InvalidOperationException($"Key-protection certificate {options.KeyCertificateThumbprint} was not found in LocalMachine\\My.");
            dp.ProtectKeysWithCertificate(cert);
        }
        else if (OperatingSystem.IsWindows() && options.Sql is null) dp.ProtectKeysWithDpapi(protectToLocalMachine: true);

        services.AddSingleton(options);
        services.AddSingleton<IConnectionRepository, JsonConnectionRepository>();
        services.AddSingleton<IUserRepository, JsonUserRepository>();
        if (options.Sql is { } sql)
        {
            services.AddSingleton(sql);
            services.AddSingleton<ISettingsStore, SqlSettingsStore>();
            services.AddSingleton<IAuditLog, SqlAuditLog>();
            services.AddSingleton<IMetadataHealth, SqlMetadataHealth>();
            services.AddSingleton<ILeaderLock, SqlLeaderLock>();
            services.AddSingleton<ITenantDirectory, SqlTenantDirectory>();
        }
        else
        {
            services.AddSingleton<ISettingsStore, JsonSettingsStore>();
            services.AddSingleton<IAuditLog, JsonLinesAuditLog>();
                services.AddSingleton<ILeaderLock, LocalLeaderLock>();
            services.AddSingleton<ITenantDirectory, SingleTenantDirectory>();
        }
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<ISharedState, StoreSharedState>();
        // SQL mode registered SqlMetadataHealth above; the file check only applies to the file store.
        if (options.Sql is null) services.AddSingleton<IMetadataHealth, FileMetadataHealth>();
        services.AddSingleton<IPipelineRepository, JsonPipelineRepository>();
        services.AddSingleton<IPipelineVersionRepository, JsonPipelineVersionRepository>();
        services.AddSingleton<IPackageStore, FilePackageStore>();
        services.AddSingleton<JsonRunRepository>();
        services.AddSingleton<IRunRepository>(sp => sp.GetRequiredService<JsonRunRepository>());
        services.AddSingleton<FileRunLogStore>();
        services.AddSingleton<IRunLogStore>(sp => sp.GetRequiredService<FileRunLogStore>());
        services.AddSingleton<IAgentRepository, JsonAgentRepository>();
        services.AddSingleton<IWatermarkRepository, JsonWatermarkRepository>();
        services.AddSingleton<DataEngineering.Application.Modeling.IProfileJobStore, ProfileJobStore>();
        services.AddSingleton<IProfileStore, FileProfileStore>();
        services.AddSingleton<IModelRepository, JsonModelRepository>();
        services.AddSingleton<IScheduleRepository, JsonScheduleRepository>();
        services.AddSingleton<DataEngineering.Application.Platform.IGuidedDraftRepository, JsonGuidedDraftRepository>();
        services.AddSingleton<DataEngineering.Application.Platform.IGuidedTermRepository, JsonGuidedTermRepository>();
        services.AddSingleton<DataEngineering.Application.Governance.IFlowPrefsRepository, JsonFlowPrefsRepository>();
        services.AddSingleton<IScenarioRepository, JsonScenarioRepository>();
        services.AddSingleton<IIntelligenceRepository, JsonIntelligenceRepository>();
        services.AddSingleton<IApprovedQueryRepository, JsonApprovedQueryRepository>();
        services.AddSingleton<IProjectRepository, JsonProjectRepository>();
        services.AddSingleton<IBackfillRepository, JsonBackfillRepository>();
        services.AddSingleton<ICodeLibraryRepository, JsonCodeLibraryRepository>();
        services.AddSingleton<ILlmUsageRepository, JsonLlmUsageRepository>();
        services.AddSingleton<IAggregateRepository, JsonAggregateRepository>();
        services.AddSingleton<IGitLinkRepository, JsonGitLinkRepository>();
        services.AddSingleton<ICommentRepository, JsonCommentRepository>();
        services.AddSingleton<IInboxRepository, JsonInboxRepository>();
        services.AddSingleton<IPluginRepository, JsonPluginRepository>();
        services.AddSingleton<IPromptRepository, JsonPromptRepository>();
        services.AddSingleton<IKnowledgeRepository, JsonKnowledgeRepository>();
        services.AddSingleton<INotebookRepository, JsonNotebookRepository>();
        services.AddSingleton<IStepGroupRepository, JsonStepGroupRepository>();
        services.AddSingleton<IChartRepository, JsonChartRepository>();
        services.AddSingleton<IDashboardRepository, JsonDashboardRepository>();
        services.AddSingleton<IDeploymentRepository, JsonDeploymentRepository>();
        services.AddSingleton<INotificationLog, JsonNotificationLog>();
        services.AddSingleton<ISchemaDriftRepository, JsonSchemaDriftRepository>();
        services.AddSingleton<ICatalogRepository, JsonCatalogRepository>();
        services.AddSingleton<IDataContractRepository, JsonDataContractRepository>();
        services.AddSingleton<IDataProductRepository, JsonDataProductRepository>();
        services.AddSingleton<IFeatureSetRepository, JsonFeatureSetRepository>();
        services.AddSingleton<ITriggerTokenRepository, JsonTriggerTokenRepository>();
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddSingleton<Application.IPasswordHasher, IdentityPasswordHasher>();
        services.AddHostedService<LegacyConnectionImporter>();
        services.AddHostedService<RetentionService>();
        return services;
    }
}

/// <summary>Daily purge of audit entries older than the configured retention.</summary>
public sealed class RetentionService(ISettingsStore settings, IAuditLog audit, JsonRunRepository runs, FileRunLogStore runLogs, ITenantDirectory tenants, ILogger<RetentionService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            IReadOnlyList<Tenant> all;
            try { all = await tenants.ListAsync(stoppingToken); } catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Could not list tenants"); all = [new(TenantContext.Default, "", "", true)]; }
            foreach (var tenant in all.Where(t => t.IsActive))
            using (TenantContext.Use(tenant.Id))
            try
            {
                var runtime = (await settings.GetAsync(stoppingToken)).Runtime;
                var runCutoff = DateTimeOffset.UtcNow.AddDays(-runtime.RunHistoryRetentionDays);
                var expired = (await runs.ListAsync(stoppingToken)).Where(r => r.IsFinished && (r.EndedAt ?? r.QueuedAt) < runCutoff).ToList();
                foreach (var r in expired) runLogs.Delete(r.Id);
                var purgedRuns = await runs.PurgeFinishedBeforeAsync(runCutoff, stoppingToken);
                if (purgedRuns > 0)
                    await audit.WriteAsync(new AuditEntry { Actor = "system", Action = "runs.purge", Target = "run history", Details = $"{purgedRuns} runs older than {runtime.RunHistoryRetentionDays} days" }, stoppingToken);
                var days = runtime.AuditRetentionDays;
                var removed = await audit.PurgeOlderThanAsync(DateTimeOffset.UtcNow.AddDays(-days), stoppingToken);
                if (removed > 0)
                {
                    log.LogInformation("Audit retention removed {Count} entries older than {Days} days", removed, days);
                    await audit.WriteAsync(new AuditEntry { Actor = "system", Action = "audit.purge", Target = "audit", Details = $"{removed} entries older than {days} days" }, stoppingToken);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Audit retention failed");
            }
            await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
        }
    }
}

/// <summary>
/// One-time import of connections saved by v2.1 (App_Data/connections.json, plaintext secrets).
/// Secrets are encrypted, uploaded files are copied into managed storage, and the old file is renamed so it is not re-imported.
/// </summary>
public sealed class LegacyConnectionImporter(
    MetadataOptions options,
    IConnectionRepository connections,
    IFileStorage files,
    ISecretProtector secrets,
    IAuditLog audit,
    ILogger<LegacyConnectionImporter> log) : IHostedService
{
    private static readonly string[] OldTypes = ["excel", "csv", "sqlserver", "oracle", "dremio"];

    public async Task StartAsync(CancellationToken ct)
    {
        var legacy = Path.Combine(options.DataPath, "connections.json");
        if (!File.Exists(legacy)) return;
        try
        {
            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(legacy, ct));
            var existing = (await connections.ListAsync(ct)).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var imported = 0;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                var key = ReadType(e);
                if (key is null) continue;
                var name = Str(e, "Name");
                if (name.Length == 0) continue;
                while (existing.Contains(name)) name += " (imported)";

                var role = Int(e, "Use") switch { 1 => ConnectionRole.Destination, 2 => ConnectionRole.Both, _ => ConnectionRole.Source };
                if (key is "excel" or "csv") role = ConnectionRole.Source;
                var c = new Connection
                {
                    Name = name,
                    ConnectorKey = key,
                    Role = role,
                    OwnerId = Guid.Empty,
                    OwnerName = "(imported)",
                    Description = "Imported from v2.1",
                };
                if (key is "excel" or "csv")
                {
                    var path = Str(e, "FilePath");
                    if (!File.Exists(path)) { log.LogWarning("Skipped legacy file connection {Name}: file missing", name); continue; }
                    await using var fs = File.OpenRead(path);
                    var original = Path.GetFileName(path);
                    var underscore = original.IndexOf('_');
                    if (underscore == 32) original = original[33..];
                    var stored = await files.SaveAsync(fs, original, ct);
                    c.Settings[FileSettings.StoredFile] = stored.Token;
                    c.Settings[FileSettings.OriginalName] = stored.OriginalName;
                }
                else if (key == "dremio")
                {
                    c.Settings["url"] = Str(e, "Host");
                    c.Settings["auth"] = "Username and password";
                    c.Settings["username"] = Str(e, "Username");
                }
                else
                {
                    c.Settings["host"] = Str(e, "Host");
                    if (Int(e, "Port") is int port and > 0) c.Settings["port"] = port.ToString();
                    c.Settings["database"] = Str(e, "Database");
                    c.Settings["username"] = Str(e, "Username");
                    if (key == "sqlserver") c.Settings["auth"] = "SQL Login";
                }
                var secret = Str(e, "Secret");
                if (secret.Length > 0 && key is not ("excel" or "csv")) c.ProtectedSecret = secrets.Protect(secret);
                await connections.SaveAsync(c, ct);
                existing.Add(name);
                imported++;
            }
            File.Move(legacy, legacy + $".imported-{DateTime.UtcNow:yyyyMMddHHmmss}");
            await audit.WriteAsync(new AuditEntry { Actor = "system", Action = "connection.import-legacy", Target = "connections.json", Details = $"{imported} connections imported; plaintext file renamed" }, ct);
            log.LogInformation("Imported {Count} legacy connections", imported);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Legacy connection import failed; the old file was left in place");
        }
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    private static string? ReadType(JsonElement e)
    {
        if (!e.TryGetProperty("Type", out var t)) return null;
        if (t.ValueKind == JsonValueKind.Number && t.GetInt32() is var i && i >= 0 && i < OldTypes.Length) return OldTypes[i];
        if (t.ValueKind == JsonValueKind.String) return t.GetString()?.ToLowerInvariant() is { } s && OldTypes.Contains(s) ? s : null;
        return null;
    }

    private static string Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static int? Int(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
}
