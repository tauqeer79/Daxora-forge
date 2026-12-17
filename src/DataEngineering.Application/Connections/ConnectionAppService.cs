using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Files;
using DataEngineering.Domain;

namespace DataEngineering.Application.Connections;

public sealed record ConnectionView(
    Guid Id,
    string Name,
    string Description,
    string ConnectorKey,
    string ConnectorName,
    ConnectionRole Role,
    IReadOnlyDictionary<string, string> Settings,
    bool HasSecret,
    bool IsDisabled,
    Guid OwnerId,
    string OwnerName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastTestedAt,
    bool? LastTestSucceeded,
    string? LastTestMessage,
    bool CanEdit,
    ConnectorCapabilities Capabilities)
{
    public string Display => $"{Name} ({ConnectorName})";
    public bool CanRead => Role.HasFlag(ConnectionRole.Source) || Capabilities.HasFlag(ConnectorCapabilities.Read);
    public bool CanWrite => Role.HasFlag(ConnectionRole.Destination);
}

/// <summary>Form input. The secret travels only one way (browser to server) and only when the user types a new one.</summary>
public sealed class ConnectionInput
{
    public Guid? Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string ConnectorKey { get; set; } = "";
    public ConnectionRole Role { get; set; } = ConnectionRole.Source;
    public Dictionary<string, string> Settings { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? NewSecret { get; set; }
}

public sealed class ConnectionAppService(
    IConnectionRepository repository,
    IConnectorRegistry connectors,
    ISecretProtector secrets,
    IFileStorage files,
    AccessGuard guard,
    AuditWriter audit,
    Platform.ProjectService projectService)
{
    public static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(60);

    public IReadOnlyList<ConnectorDescriptor> Connectors => connectors.Descriptors;

    public async Task<IReadOnlyList<ConnectionView>> ListAsync(bool includeDisabled = true, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewConnections, ct);
        var scope = await projectService.ScopeAsync(ct);
        var all = await repository.ListAsync(ct);
        return all.Where(c => (includeDisabled || !c.IsDisabled) && scope.Sees(c.ProjectId, sharedAlwaysListed: true))
                  .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                  .Select(c => ToView(c, user))
                  .ToList();
    }

    /// <summary>Enabled connections usable as a source (Discovery, pipeline sources).</summary>
    public async Task<IReadOnlyList<ConnectionView>> ListSourcesAsync(CancellationToken ct = default) =>
        (await ListAsync(false, ct)).Where(c => c.CanRead || c.Capabilities.HasFlag(ConnectorCapabilities.Read)).ToList();

    public async Task<ConnectionView> GetAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewConnections, ct);
        return ToView(await LoadAsync(id, ct), user);
    }

    public async Task<StoredFile> UploadAsync(string connectorKey, Stream content, string fileName, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageOwnConnections, ct);
        var d = Descriptor(connectorKey);
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (!d.IsFileBased || !d.FileExtensions.Contains(ext))
            throw new ValidationException($"{d.DisplayName} accepts {string.Join(", ", d.FileExtensions)} files, not '{ext}'.");
        var stored = await files.SaveAsync(content, Path.GetFileName(fileName), ct);
        await audit.WriteAsync(user.UserName, "file.upload", stored.OriginalName, $"{stored.Size:N0} bytes", ct: ct);
        return stored;
    }

    public async Task<ConnectionView> SaveAsync(ConnectionInput input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageOwnConnections, ct);
        var d = Descriptor(input.ConnectorKey);
        var all = await repository.ListAsync(ct);

        Connection entity;
        var isNew = input.Id is null;
        if (isNew)
        {
            entity = new Connection { ConnectorKey = d.Key, OwnerId = user.Id, OwnerName = user.UserName, ProjectId = (await projectService.ScopeAsync(ct)).Focus };
        }
        else
        {
            entity = all.FirstOrDefault(c => c.Id == input.Id) ?? throw new NotFoundException("The connection no longer exists.");
            await EnsureCanEditAsync(entity, user, ct);
            if (!string.Equals(entity.ConnectorKey, d.Key, StringComparison.OrdinalIgnoreCase))
                throw new ValidationException("The connector type of a saved connection cannot change. Create a new connection instead.");
        }

        var errors = new List<string>();
        var name = Text.Clean(input.Name);
        if (name.Length == 0) errors.Add("Name is required.");
        else if (name.Length > 100) errors.Add("Name must be 100 characters or fewer.");
        else if (all.Any(c => c.Id != entity.Id && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
            errors.Add($"Another connection is already named '{name}'.");

        if (input.Role == ConnectionRole.None) errors.Add("Choose whether the connection is a source, a destination, or both.");
        else if ((input.Role & ~d.SupportedRoles) != 0)
            errors.Add($"{d.DisplayName} can only be used as {Describe(d.SupportedRoles)}.");

        var settings = NormaliseSettings(d, input.Settings, errors);
        var newSecret = string.IsNullOrEmpty(input.NewSecret) ? null : input.NewSecret;
        var secretField = d.SecretField;
        if (secretField is not null && secretField.Required && IsVisible(secretField, settings)
            && newSecret is null && entity.ProtectedSecret is null)
            errors.Add($"{secretField.Label} is required.");

        if (errors.Count > 0) throw new ValidationException(errors);

        var changed = isNew ? [] : ChangedKeys(entity.Settings, settings);
        var previousFile = entity.Settings.GetValueOrDefault(FileSettings.StoredFile);

        entity.Name = name;
        entity.Description = Text.Clean(input.Description);
        entity.Role = input.Role;
        entity.Settings = settings;
        if (newSecret is not null) entity.ProtectedSecret = secrets.Protect(newSecret);
        if (secretField is null || !IsVisible(secretField, settings)) entity.ProtectedSecret = null;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        if (isNew) entity.CreatedAt = entity.UpdatedAt;

        await repository.SaveAsync(entity, ct);
        if (previousFile is not null && previousFile != settings.GetValueOrDefault(FileSettings.StoredFile))
            await DeleteFileIfUnusedAsync(previousFile, ct);

        var detail = isNew ? $"type={d.Key}; role={entity.Role}"
                           : $"changed: {string.Join(", ", changed.DefaultIfEmpty("none"))}{(newSecret is null ? "" : "; secret replaced")}";
        await audit.WriteAsync(user.UserName, isNew ? "connection.create" : "connection.update", entity.Name, detail, ct: ct);
        return ToView(entity, user);
    }

    public async Task<ConnectionView> CloneAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageOwnConnections, ct);
        var source = await LoadAsync(id, ct);
        var all = await repository.ListAsync(ct);
        var baseName = $"{source.Name} (copy)";
        var name = baseName;
        for (var i = 2; all.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)); i++)
            name = $"{source.Name} (copy {i})";

        var clone = new Connection
        {
            Name = name,
            Description = source.Description,
            ConnectorKey = source.ConnectorKey,
            Role = source.Role,
            Settings = new(source.Settings, StringComparer.OrdinalIgnoreCase),
            ProtectedSecret = source.ProtectedSecret,
            OwnerId = user.Id,
            OwnerName = user.UserName,
        };
        await repository.SaveAsync(clone, ct);
        await audit.WriteAsync(user.UserName, "connection.clone", clone.Name, $"from {source.Name}", ct: ct);
        return ToView(clone, user);
    }

    public async Task SetDisabledAsync(Guid id, bool disabled, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageOwnConnections, ct);
        var c = await LoadAsync(id, ct);
        await EnsureCanEditAsync(c, user, ct);
        c.IsDisabled = disabled;
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await repository.SaveAsync(c, ct);
        await audit.WriteAsync(user.UserName, disabled ? "connection.disable" : "connection.enable", c.Name, ct: ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageOwnConnections, ct);
        var c = await LoadAsync(id, ct);
        await EnsureCanEditAsync(c, user, ct);
        await repository.DeleteAsync(id, ct);
        if (c.Settings.TryGetValue(FileSettings.StoredFile, out var token))
            await DeleteFileIfUnusedAsync(token, ct);
        await audit.WriteAsync(user.UserName, "connection.delete", c.Name, ct: ct);
    }

    public async Task TransferOwnershipAsync(Guid id, AppUser newOwner, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageAllConnections, ct);
        var c = await LoadAsync(id, ct);
        var from = c.OwnerName;
        c.OwnerId = newOwner.Id;
        c.OwnerName = newOwner.UserName;
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await repository.SaveAsync(c, ct);
        await audit.WriteAsync(user.UserName, "connection.transfer", c.Name, $"{from} -> {newOwner.UserName}", ct: ct);
    }

    public async Task<ConnectionTestResult> TestAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.TestConnections, ct);
        var c = await LoadAsync(id, ct);
        if (c.IsDisabled) return new(false, "The connection is disabled. Enable it before testing.");
        var result = await RunTestAsync(c, ct);
        c.LastTestedAt = DateTimeOffset.UtcNow;
        c.LastTestSucceeded = result.Success;
        c.LastTestMessage = result.Message;
        await repository.SaveAsync(c, ct);
        await audit.WriteAsync(user.UserName, "connection.test", c.Name, result.Message, result.Success, ct);
        return result;
    }

    public async Task<string[]> AccessibleDatabasesAsync(ConnectionInput input, CancellationToken ct)
    {
        var user = await guard.RequireAsync(Permission.ManageOwnConnections, ct);
        var descriptor = Descriptor(input.ConnectorKey);
        if (descriptor.Key != DataEngineering.Connectors.SqlServer.SqlServerConnector.Key)
            throw new ValidationException("Database selection requires SQL Server.");
        var raw = new Dictionary<string,string>(input.Settings, StringComparer.OrdinalIgnoreCase) { ["database"] = "master" };
        var errors = new List<string>();
        var settings = NormaliseSettings(descriptor, raw, errors);
        if (errors.Count != 0) throw new ValidationException(string.Join(" ", errors));
        var draft = new Connection { ConnectorKey = descriptor.Key, Settings = settings };
        if (input.Id is Guid id)
        {
            var saved = await repository.GetAsync(id, ct) ?? throw new NotFoundException("Connection not found.");
            await EnsureCanEditAsync(saved, user, ct);
            if (saved.ConnectorKey != descriptor.Key) throw new ValidationException("Connector mismatch.");
            if (string.IsNullOrEmpty(input.NewSecret) && settings["auth"] == "SQL Login")
            {
                foreach (var key in new[]{"host","port","auth","username","encrypt","trustServerCertificate"})
                    if (saved.Settings.GetValueOrDefault(key) != settings.GetValueOrDefault(key))
                        throw new ValidationException("Enter the password again for the changed connection.");
                draft.ProtectedSecret = saved.ProtectedSecret;
            }
        }
        if (!string.IsNullOrEmpty(input.NewSecret)) draft.ProtectedSecret = secrets.Protect(input.NewSecret);
        var context = BuildContext(draft, TimeSpan.FromSeconds(15));
        try
        {
            return await DataEngineering.Connectors.SqlServer.SqlServerConnector.AccessibleDatabasesAsync(context, ct);
        }
        catch (System.Data.Common.DbException ex)
        {
            throw new ValidationException(string.IsNullOrEmpty(context.Secret) ? ex.Message :
                ex.Message.Replace(context.Secret, "[redacted]", StringComparison.Ordinal));
        }
    }

    /// <summary>Tests unsaved form values. Uses the newly typed secret, or the stored one when editing.</summary>
    public async Task<ConnectionTestResult> TestDraftAsync(ConnectionInput input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageOwnConnections, ct);
        var d = Descriptor(input.ConnectorKey);
        var errors = new List<string>();
        var settings = NormaliseSettings(d, input.Settings, errors);
        if (errors.Count > 0) return new(false, string.Join(" ", errors));

        string? protectedSecret = null;
        if (!string.IsNullOrEmpty(input.NewSecret)) protectedSecret = secrets.Protect(input.NewSecret);
        else if (input.Id is Guid id)
        {
            var existing = await repository.GetAsync(id, ct);
            if (existing is not null) { await EnsureCanEditAsync(existing, user, ct); protectedSecret = existing.ProtectedSecret; }
        }
        var draft = new Connection { ConnectorKey = d.Key, Settings = settings, ProtectedSecret = protectedSecret, Name = Text.Clean(input.Name) };
        var result = await RunTestAsync(draft, ct);
        await audit.WriteAsync(user.UserName, "connection.test-draft", draft.Name.Length > 0 ? draft.Name : d.DisplayName, result.Message, result.Success, ct);
        return result;
    }

    /// <summary>REST connections: one request with the draft settings, then suggested settings, columns and sample rows.</summary>
    public async Task<DataEngineering.Connectors.Rest.RestProbeResult> ProbeRestDraftAsync(ConnectionInput input, string? endpoint = null, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageOwnConnections, ct);
        var d = Descriptor(input.ConnectorKey);
        if (d.Key != DataEngineering.Connectors.Rest.RestConnector.Key) throw new ValidationException("Detect settings is for REST API connections.");
        var errors = new List<string>();
        var settings = NormaliseSettings(d, input.Settings, errors);
        if (errors.Count > 0) throw new ValidationException(string.Join(" ", errors));
        string? protectedSecret = null;
        if (!string.IsNullOrEmpty(input.NewSecret)) protectedSecret = secrets.Protect(input.NewSecret);
        else if (input.Id is Guid id && await repository.GetAsync(id, ct) is { } existing) { await EnsureCanEditAsync(existing, user, ct); protectedSecret = existing.ProtectedSecret; }
        var draft = new Connection { ConnectorKey = d.Key, Settings = settings, ProtectedSecret = protectedSecret, Name = Text.Clean(input.Name) };
        try
        {
            var result = await DataEngineering.Connectors.Rest.RestProbe.AnalyzeAsync(BuildContext(draft, TimeSpan.FromSeconds(60)), endpoint, ct);
            await audit.WriteAsync(user.UserName, "connection.probe", draft.Name.Length > 0 ? draft.Name : d.DisplayName, $"{result.Url}: {result.Records} record(s), {result.Format}", ct: ct);
            return result;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !ct.IsCancellationRequested)
        {
            throw new ValidationException($"The API call failed: {ex.Message}");
        }
    }

    public async Task<DiscoveryResult> DiscoverAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.TestConnections, ct);
        var c = await LoadAsync(id, ct);
        if (c.IsDisabled) throw new ValidationException("The connection is disabled.");
        if (!c.CanRead) throw new ValidationException("This connection cannot be read.");
        var connector = connectors.Get(c.ConnectorKey);
        if (!connector.Descriptor.Supports(ConnectorCapabilities.SchemaDiscovery))
            throw new ValidationException($"{connector.Descriptor.DisplayName} does not support discovery yet.");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(5));
        try
        {
            var result = await connector.DiscoverAsync(BuildContext(c, TimeSpan.FromMinutes(5)), cts.Token);
            // The commit ledger tables are the platform's own bookkeeping, not data to catalog or load.
            if (result.Objects.Any(IsLedger)) result = result with { Objects = result.Objects.Where(o => !IsLedger(o)).ToList() };
            await audit.WriteAsync(user.UserName, "connection.discover", c.Name, $"{result.Objects.Count} objects", ct: ct);
            return result;
        }
        catch (Exception ex) when (ex is not AppException && !ct.IsCancellationRequested)
        {
            var msg = Describe(ex);
            await audit.WriteAsync(user.UserName, "connection.discover", c.Name, msg, false, ct);
            throw new ValidationException($"Discovery failed: {msg}");
        }
    }

    private static bool IsLedger(CatalogObject o) =>
        o.Name.Equals(global::DataEngineering.Connectors.Sql.CommitLedger.FenceTable, StringComparison.OrdinalIgnoreCase) || o.Name.Equals(global::DataEngineering.Connectors.Sql.CommitLedger.LedgerTable, StringComparison.OrdinalIgnoreCase);

    /// <summary>Builds the call context, decrypting the secret and resolving uploaded files to server paths.</summary>
    public ConnectorContext BuildContext(Connection c, TimeSpan timeout)
    {
        var settings = new Dictionary<string, string>(c.Settings, StringComparer.OrdinalIgnoreCase);
        if (settings.TryGetValue(FileSettings.StoredFile, out var token))
            settings[FileSettings.ResolvedPath] = files.ResolvePath(token) ?? "";
        var secret = c.ProtectedSecret is null ? null : secrets.Unprotect(c.ProtectedSecret);
        return new ConnectorContext(settings, secret, timeout);
    }

    private async Task<ConnectionTestResult> RunTestAsync(Connection c, CancellationToken ct)
    {
        var connector = connectors.Get(c.ConnectorKey);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(CallTimeout);
        try
        {
            return await connector.TestAsync(BuildContext(c, CallTimeout), cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(false, $"No response within {CallTimeout.TotalSeconds:0} seconds.");
        }
        catch (Exception ex) when (ex is not AppException)
        {
            return new(false, Describe(ex));
        }
    }

    private static string Describe(Exception ex)
    {
        var inner = ex;
        while (inner.InnerException is not null && inner is AggregateException or HttpRequestException) inner = inner.InnerException;
        return inner.Message;
    }

    private Dictionary<string, string> NormaliseSettings(ConnectorDescriptor d, IReadOnlyDictionary<string, string> raw, List<string> errors)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in d.Fields.Where(f => f.Kind != FieldKind.Secret))
        {
            var value = raw.TryGetValue(f.Key, out var v) ? Text.Clean(v) : "";
            if (value.Length == 0 && f.Default is not null) value = f.Default;
            if (value.Length > 0) result[f.Key] = value;
        }
        foreach (var f in d.Fields.Where(f => f.Kind != FieldKind.Secret))
        {
            result.TryGetValue(f.Key, out var value);
            if (!IsVisible(f, result)) { result.Remove(f.Key); continue; }
            if (f.Required && string.IsNullOrEmpty(value)) { errors.Add($"{f.Label} is required."); continue; }
            if (string.IsNullOrEmpty(value)) continue;
            switch (f.Kind)
            {
                case FieldKind.Number when !int.TryParse(value, out var n) || n < 0:
                    errors.Add($"{f.Label} must be a whole number."); break;
                case FieldKind.Boolean when !bool.TryParse(value, out _):
                    errors.Add($"{f.Label} must be true or false."); break;
                case FieldKind.Choice when f.Choices is not null && !f.Choices.Contains(value):
                    errors.Add($"{f.Label} must be one of: {string.Join(", ", f.Choices)}."); break;
                case FieldKind.Url when !Uri.TryCreate(value, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"):
                    errors.Add($"{f.Label} must be an http or https address."); break;
                case FieldKind.UploadedFile when files.ResolvePath(value) is null:
                    errors.Add($"{f.Label}: the uploaded file was not found. Upload it again."); break;
            }
        }
        if (raw.TryGetValue(FileSettings.OriginalName, out var original) && result.ContainsKey(FileSettings.StoredFile))
        {
            result[FileSettings.OriginalName] = Path.GetFileName(original);
            // When and how big the uploaded copy is, so people can tell which version Daxora ETL reads.
            if (raw.TryGetValue("uploadedAt", out var at) && DateTimeOffset.TryParse(at, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t)) result["uploadedAt"] = t.ToString("o");
            if (raw.TryGetValue("fileSize", out var sz) && long.TryParse(sz, out var b)) result["fileSize"] = b.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return result;
    }

    public static bool IsVisible(ConnectorField f, IReadOnlyDictionary<string, string> values)
    {
        if (f.VisibleWhen is null) return true;
        // "auth=A|B": visible for any of the listed values; "a=X&b=Y": every condition must hold.
        return f.VisibleWhen.Split('&').All(cond =>
        {
            var parts = cond.Split('=', 2);
            return parts.Length == 2 && values.TryGetValue(parts[0], out var v) && parts[1].Split('|').Contains(v);
        });
    }

    private static List<string> ChangedKeys(Dictionary<string, string> before, Dictionary<string, string> after) =>
        before.Keys.Union(after.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(k => before.GetValueOrDefault(k) != after.GetValueOrDefault(k))
            .ToList();

    private async Task DeleteFileIfUnusedAsync(string token, CancellationToken ct)
    {
        var all = await repository.ListAsync(ct);
        if (!all.Any(c => c.Settings.GetValueOrDefault(FileSettings.StoredFile) == token))
            await files.DeleteAsync(token, ct);
    }

    private async Task<Connection> LoadAsync(Guid id, CancellationToken ct)
    {
        var c = await repository.GetAsync(id, ct);
        if (c is null || !(await projectService.ScopeAsync(ct)).CanOpen(c.ProjectId)) throw new NotFoundException("The connection no longer exists or is in a project you are not a member of.");
        return c;
    }

    private ConnectorDescriptor Descriptor(string key) =>
        connectors.TryGet(key, out var c) ? c.Descriptor : throw new ValidationException($"Unknown connector type '{key}'.");

    private async Task EnsureCanEditAsync(Connection c, AppUser user, CancellationToken ct)
    {
        await projectService.RequireEditAsync(c.ProjectId, ct);
        if (!CanEdit(c, user))
            throw new AccessDeniedException($"Only the owner ({c.OwnerName}) or an administrator can change '{c.Name}'.");
    }

    private static bool CanEdit(Connection c, AppUser user) =>
        RolePermissions.Has(user.Role, Permission.ManageAllConnections)
        || (RolePermissions.Has(user.Role, Permission.ManageOwnConnections) && c.OwnerId == user.Id);

    private static string Describe(ConnectionRole r) => r switch
    {
        ConnectionRole.Source => "a source",
        ConnectionRole.Destination => "a destination",
        _ => "a source or destination"
    };

    private ConnectionView ToView(Connection c, AppUser user)
    {
        var known = connectors.TryGet(c.ConnectorKey, out var connector);
        return new(c.Id, c.Name, c.Description, c.ConnectorKey,
            known ? connector.Descriptor.DisplayName : c.ConnectorKey + " (plugin missing)",
            c.Role, new Dictionary<string, string>(c.Settings, StringComparer.OrdinalIgnoreCase),
            c.ProtectedSecret is not null, c.IsDisabled, c.OwnerId, c.OwnerName, c.CreatedAt, c.UpdatedAt,
            c.LastTestedAt, c.LastTestSucceeded, c.LastTestMessage, CanEdit(c, user),
            known ? connector.Descriptor.Capabilities : ConnectorCapabilities.None);
    }
}
