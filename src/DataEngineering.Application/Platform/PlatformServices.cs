using System.Diagnostics;
using DataEngineering.Application.Connections;
using DataEngineering.Domain;

namespace DataEngineering.Application.Platform;

// ---------------------------------------------------------------- Settings

public sealed record SettingsView(PlatformSettings Settings, bool HasLlmApiKey, bool HasSmtpPassword, IReadOnlyCollection<Guid>? ProfilesWithKey = null);

/// <summary>A model connection a user can choose (Id null = Default).</summary>
public sealed record ModelConnection(Guid? Id, string Name, string Label, bool HasEmbeddings);

public sealed class SettingsAppService(
    ISettingsStore store,
    ISecretProtector secrets,
    ILlmHealthCheck llm,
    IEmailSender email,
    AccessGuard guard,
    AuditWriter audit,
    IMailLocalizer? mail = null)
{
    /// <summary>Settings for administrators; secret values are replaced by flags.</summary>
    public async Task<SettingsView> GetAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManageSettings, ct);
        var s = Clone(await store.GetAsync(ct));
        var view = new SettingsView(s, s.Llm.ProtectedApiKey is not null, s.Smtp.ProtectedPassword is not null, s.LlmProfiles.Where(p => p.ProtectedApiKey is not null).Select(p => p.Id).ToList());
        s.Llm.ProtectedApiKey = null;
        foreach (var p in s.LlmProfiles) p.ProtectedApiKey = null;
        s.Smtp.ProtectedPassword = null;
        return view;
    }

    /// <summary>Configured model connections, for pickers in Prompt Studio, knowledge banks and AI steps (no secrets).</summary>
    public async Task<IReadOnlyList<ModelConnection>> ModelConnectionsAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var s = await store.GetAsync(ct);
        var list = new List<ModelConnection>();
        if (s.Llm.IsConfigured) list.Add(new(null, "Default", $"Default · {s.Llm.Model}", s.Llm.EmbeddingModel.Length > 0));
        list.AddRange(s.LlmProfiles.Where(p => p.IsConfigured).OrderBy(p => p.Name).Select(p => new ModelConnection(p.Id, p.Name, $"{p.Name} · {p.Model} ({LlmProviders.Label(p.Provider)})", p.EmbeddingModel.Length > 0)));
        return list;
    }

    /// <summary>Environment name for the header; visible to every signed-in user.</summary>
    public async Task<string> GetEnvironmentNameAsync(CancellationToken ct = default) =>
        (await store.GetAsync(ct)).Application.EnvironmentName;

    /// <summary>Alert switches and recipients for display to any signed-in user; the SMTP password is never included.</summary>
    public async Task<SmtpSettings> GetAlertPolicyAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var s = Clone(await store.GetAsync(ct)).Smtp;
        s.ProtectedPassword = null;
        s.UserName = "";
        return s;
    }

    public async Task SaveLlmAsync(LlmSettings input, string? newApiKey, bool clearApiKey, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var errors = new List<string>();
        var endpoint = Text.Clean(input.Endpoint);
        if (endpoint.Length > 0 && (!Uri.TryCreate(endpoint, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")))
            errors.Add("Endpoint must be an http or https address.");
        errors.AddRange(Check(input));
        if (errors.Count > 0) throw new ValidationException(errors);

        var s = await store.GetAsync(ct);
        Apply(s.Llm, input, endpoint, newApiKey, clearApiKey);
        await store.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "settings.llm", "LLM", $"endpoint={endpoint}; model={s.Llm.Model}{(newApiKey is { Length: > 0 } ? "; key replaced" : "")}", ct: ct);
    }

    private static List<string> Check(LlmSettings input)
    {
        var errors = new List<string>();
        if (input.TimeoutSeconds is < 5 or > 900) errors.Add("Timeout must be between 5 and 900 seconds.");
        if (!LlmProviders.All.Contains(input.Provider)) errors.Add("Choose OpenAI-compatible, Azure OpenAI or Anthropic.");
        if (input.InputPricePer1M < 0 || input.OutputPricePer1M < 0) errors.Add("Prices cannot be negative.");
        if (input.MonthlyTokenBudget < 0) errors.Add("The monthly budget cannot be negative (0 = no limit).");
        if (input.Provider == LlmProviders.Anthropic && !string.IsNullOrWhiteSpace(input.EmbeddingModel)) errors.Add("Anthropic has no embeddings API; leave the embedding model empty.");
        return errors;
    }

    private void Apply(LlmSettings target, LlmSettings input, string endpoint, string? newApiKey, bool clearApiKey)
    {
        target.Endpoint = endpoint;
        target.Model = Text.Clean(input.Model);
        target.TimeoutSeconds = input.TimeoutSeconds;
        target.Provider = input.Provider;
        target.EmbeddingModel = Text.Clean(input.EmbeddingModel);
        target.InputPricePer1M = input.InputPricePer1M;
        target.OutputPricePer1M = input.OutputPricePer1M;
        target.MonthlyTokenBudget = input.MonthlyTokenBudget;
        if (clearApiKey) target.ProtectedApiKey = null;
        else if (!string.IsNullOrEmpty(newApiKey)) target.ProtectedApiKey = secrets.Protect(newApiKey);
    }

    /// <summary>Adds or updates an additional named model connection (id empty = new).</summary>
    public async Task<LlmProfile> SaveLlmProfileAsync(LlmProfile input, string? newApiKey, bool clearApiKey, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var errors = Check(input);
        var name = Text.Clean(input.Name);
        if (name.Length is 0 or > 60) errors.Add("Give the model connection a name (up to 60 characters).");
        if (string.Equals(name, "Default", StringComparison.OrdinalIgnoreCase)) errors.Add("'Default' is the main LLM setting; use another name.");
        var endpoint = Text.Clean(input.Endpoint);
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) errors.Add("Endpoint must be an http or https address.");
        if (string.IsNullOrWhiteSpace(input.Model)) errors.Add("Enter the model (Azure: the deployment name).");
        var s = await store.GetAsync(ct);
        if (s.LlmProfiles.Any(p => p.Id != input.Id && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) errors.Add($"A model connection named '{name}' already exists.");
        if (errors.Count > 0) throw new ValidationException(errors);
        var target = s.LlmProfiles.FirstOrDefault(p => p.Id == input.Id);
        if (target is null) { target = new LlmProfile { Id = input.Id == Guid.Empty ? Guid.NewGuid() : input.Id }; s.LlmProfiles.Add(target); }
        target.Name = name;
        Apply(target, input, endpoint, newApiKey, clearApiKey);
        await store.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "settings.llm-profile", name, $"{LlmProviders.Label(target.Provider)}; model={target.Model}{(newApiKey is { Length: > 0 } ? "; key replaced" : "")}", ct: ct);
        return target;
    }

    public async Task SetWarehouseProfileAsync(Guid? id, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var s = await store.GetAsync(ct);
        if (id.HasValue && !s.LlmProfiles.Any(p => p.Id == id && p.IsConfigured))
            throw new ValidationException("Select a configured model connection.");
        s.WarehouseProfileId = id;
        await store.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "settings.warehouse-model", id?.ToString() ?? "Default", "Warehouse recommendation connection selected.", ct: ct);
    }

    public async Task DeleteLlmProfileAsync(Guid id, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var s = await store.GetAsync(ct);
        var p = s.LlmProfiles.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("The model connection no longer exists.");
        if (s.WarehouseProfileId == id) throw new ValidationException("Select another warehouse model connection before deleting this one.");
        s.LlmProfiles.Remove(p);
        await store.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "settings.llm-profile-delete", p.Name, "prompts and knowledge banks that used it fall back to an error until another is chosen", ct: ct);
    }

    public async Task<HealthResult> TestLlmProfileAsync(Guid id, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var s = await store.GetAsync(ct);
        var result = await llm.CheckAsync(EndpointFor(s, id), ct);
        await audit.WriteAsync(admin.UserName, "settings.llm-test", s.LlmProfiles.First(p => p.Id == id).Name, result.Message, result.Success, ct);
        return result;
    }

    public async Task SaveGenAiAsync(GenAiSettings input, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var s = await store.GetAsync(ct);
        s.GenAi.RedactPii = input.RedactPii;
        await store.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "settings.genai", "GenAI", $"redact personal data = {input.RedactPii}", ct: ct);
    }

    /// <summary>The endpoint of the Default connection (null id) or a named one; refuses when it is not configured.</summary>
    public LlmEndpoint EndpointFor(PlatformSettings s, Guid? profileId) => GenAi.LlmEndpoints.For(s, profileId, secrets);

    public async Task SaveSmtpAsync(SmtpSettings input, string? newPassword, bool clearPassword, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var errors = new List<string>();
        if (input.Port is < 1 or > 65535) errors.Add("Port must be between 1 and 65535.");
        if (Text.Clean(input.FromAddress) is { Length: > 0 } from && !System.Net.Mail.MailAddress.TryCreate(from, out _))
            errors.Add("Sender address is not valid.");
        foreach (var r in Text.SplitList(input.Recipients))
            if (!System.Net.Mail.MailAddress.TryCreate(r, out _)) errors.Add($"Recipient '{r}' is not a valid address.");
        if (input.NotifyAfterRetries is < 0 or > 20) errors.Add("Alert-after-retries must be between 0 and 20.");
        if (errors.Count > 0) throw new ValidationException(errors);

        var s = await store.GetAsync(ct);
        var keep = s.Smtp.ProtectedPassword;
        if (input.DailySummaryHour is < 0 or > 23) throw new ValidationException("The daily summary hour must be 0 to 23.");
        input.DailySummaryLastSent = s.Smtp.DailySummaryLastSent;
        s.Smtp = input;
        s.Smtp.Host = Text.Clean(input.Host);
        s.Smtp.FromAddress = Text.Clean(input.FromAddress);
        s.Smtp.UserName = Text.Clean(input.UserName);
        s.Smtp.ProtectedPassword = clearPassword ? null : !string.IsNullOrEmpty(newPassword) ? secrets.Protect(newPassword) : keep;
        await store.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "settings.smtp", "SMTP", $"host={s.Smtp.Host}:{s.Smtp.Port}", ct: ct);
    }

    public async Task SaveRuntimeAsync(RuntimeSettings input, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var errors = new List<string>();
        if (input.DefaultBatchSize is < 100 or > 1_000_000) errors.Add("Batch size must be between 100 and 1,000,000 rows.");
        if (input.MaxConcurrency is < 1 or > 64) errors.Add("Max concurrency must be between 1 and 64.");
        if (input.CommandTimeoutSeconds is < 10 or > 86_400) errors.Add("Command timeout must be between 10 and 86,400 seconds.");
        if (input.MaxRetries is < 0 or > 10) errors.Add("Retries must be between 0 and 10.");
        if (input.RetryDelaySeconds is < 0 or > 3_600) errors.Add("Retry delay must be between 0 and 3,600 seconds.");
        if (input.RunHistoryRetentionDays is < 1 or > 3_650) errors.Add("Run history retention must be between 1 and 3,650 days.");
        if (input.AuditRetentionDays is < 30 or > 3_650) errors.Add("Audit retention must be between 30 and 3,650 days.");
        if (errors.Count > 0) throw new ValidationException(errors);
        var s = await store.GetAsync(ct);
        s.Runtime = input;
        await store.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "settings.runtime", "Runtime",
            $"batch={input.DefaultBatchSize}; concurrency={input.MaxConcurrency}; retries={input.MaxRetries}; auditDays={input.AuditRetentionDays}", ct: ct);
    }

    public async Task SavePythonAsync(PythonSettings input, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var errors = new List<string>();
        input.Executable = Text.Clean(input.Executable);
        input.AllowedModules = input.AllowedModules.Select(m => m.Trim()).Where(m => m.Length > 0).Distinct().ToList();
        var blocked = new[] { "os", "sys", "subprocess", "socket", "shutil", "ctypes", "importlib", "pathlib", "io", "builtins", "multiprocessing", "threading", "requests", "urllib", "http", "pickle", "marshal", "inspect", "gc", "signal" };
        if (input.AllowedModules.FirstOrDefault(m => blocked.Contains(m.Split('.')[0])) is { } bad)
            errors.Add($"'{bad}' gives access to the system, files or network and cannot be allowed.");
        if (input.AllowedModules.Any(m => !System.Text.RegularExpressions.Regex.IsMatch(m, "^[A-Za-z_][A-Za-z0-9_]*$"))) errors.Add("List top-level module names only (letters, digits and _).");
        if (input.TimeoutSeconds is < 10 or > 21_600) errors.Add("The time limit must be between 10 seconds and 6 hours.");
        if (input.MaxMemoryMb is < 0 or > 262_144) errors.Add("The memory limit must be between 0 (no limit) and 262,144 MB.");
        if (errors.Count > 0) throw new ValidationException(errors);
        var s = await store.GetAsync(ct);
        s.Python = input;
        await store.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "settings.python", "Python", $"enabled={input.Enabled}; administrators only={input.AdministratorsOnly}; modules={string.Join(",", input.AllowedModules)}; timeout={input.TimeoutSeconds}s; memory={input.MaxMemoryMb}MB", ct: ct);
    }

    /// <summary>Runs a tiny Python step on this server to show whether Python and pandas are ready.</summary>
    public async Task<HealthResult> TestPythonAsync(PythonSettings input, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManageSettings, ct);
        try
        {
            var runner = new Transformations.Steps.PythonProcessRunner(new(input.Executable, input.AllowedModules, 60, input.MaxMemoryMb));
            var cols = new List<Transformations.Steps.FlowColumn> { new("n", new ColumnType(CanonicalType.Int64), true, [], []) };
            var step = new StepDefinition { Kind = StepKind.Python, Code = "import pandas as pd\ndef transform(df):\n    df['v'] = pd.Timestamp('2025-12-31').strftime('%Y-%m-%d')\n    return df\n" };
            var rows = await runner.RunStepAsync(step, cols, [new object?[] { 1L }], [cols[0], new("v", ColumnType.Text(), true, [], [])], ct);
            return new HealthResult(rows.Count == 1 && rows[0][1] as string == "2025-12-31", $"Python and pandas work on this server ({new Transformations.Steps.PythonOptions(input.Executable, [], 0, 0).Exe}).");
        }
        catch (Transformations.Steps.PythonException ex) { return new HealthResult(false, ex.Message); }
    }

    public async Task SaveApplicationAsync(ApplicationSettings input, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        if (!ApplicationSettings.Environments.Contains(input.EnvironmentName))
            throw new ValidationException("Unknown environment.");
        try { TimeZoneInfo.FindSystemTimeZoneById(input.TimeZone); }
        catch { throw new ValidationException($"Time zone '{input.TimeZone}' is not known on this server."); }
        input.PublicUrl = (input.PublicUrl ?? "").Trim().TrimEnd('/');
        if (input.PublicUrl.Length > 0 && (!Uri.TryCreate(input.PublicUrl, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")))
            throw new ValidationException("Public address must be an absolute http or https URL.");
        var s = await store.GetAsync(ct);
        s.Application = input;
        await store.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "settings.application", "Application", $"env={input.EnvironmentName}; tz={input.TimeZone}; deploy approval={(input.RequireDeployApproval ? "on" : "off")}", ct: ct);
    }

    /// <summary>Name, logo and sign-in notice for public pages (sign-in, landing). No permission needed; holds nothing secret.</summary>
    public async Task<OrganizationSettings> BrandingAsync(CancellationToken ct = default)
    {
        var o = (await store.GetAsync(ct)).Organization;
        return new OrganizationSettings { Name = o.Name, ShortName = o.ShortName, LogoDataUrl = o.LogoDataUrl, LoginMessage = o.LoginMessage, SupportText = o.SupportText, DefaultLanguage = o.DefaultLanguage, WeekStart = o.WeekStart, ClassificationScheme = o.ClassificationScheme };
    }

    public async Task SaveOrganizationAsync(OrganizationSettings input, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        input.Name = (input.Name ?? "").Trim();
        input.ShortName = (input.ShortName ?? "").Trim();
        input.ContactEmail = (input.ContactEmail ?? "").Trim();
        var errors = new List<string>();
        if (input.Name.Length > 120) errors.Add("Organisation name: at most 120 characters.");
        if (input.ShortName.Length > 3) errors.Add("Initials: at most 3 characters.");
        if (input.ContactEmail.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(input.ContactEmail, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) errors.Add("Contact e-mail is not a valid address.");
        if ((input.LoginMessage ?? "").Length > 300) errors.Add("Sign-in notice: at most 300 characters.");
        if ((input.SupportText ?? "").Length > 300) errors.Add("Help text: at most 300 characters.");
        if (!OrganizationSettings.DateFormats.Contains(input.DateFormat)) errors.Add("Unknown date format.");
        if (!UiLanguages.All.Any(l => l.Available && l.Code == input.DefaultLanguage)) errors.Add("That language is not available yet.");
        input.HolidayOverrides = input.HolidayOverrides.Where(h => h.Date.Year > 1900).OrderBy(h => h.Date).ToList();
        foreach (var h in input.HolidayOverrides) { h.Date = h.Date.Date; h.Name = (h.Name ?? "").Trim(); }
        if (!ClassificationLabels.Schemes.Contains(input.ClassificationScheme)) errors.Add("Unknown classification scheme.");
        if (input.HolidayOverrides.Count > 500) errors.Add("At most 500 official holiday dates.");
        if (input.HolidayOverrides.Any(h => h.IsHoliday && h.Name.Length is 0 or > 60)) errors.Add("Give each official holiday a name (up to 60 characters).");
        if (input.HolidayOverrides.GroupBy(h => h.Date).Any(g => g.Count() > 1)) errors.Add("Each date can appear only once in the official holiday list.");
        if (input.LogoDataUrl.Length > 0)
        {
            var m = System.Text.RegularExpressions.Regex.Match(input.LogoDataUrl, @"^data:image/(png|jpeg|svg\+xml);base64,([A-Za-z0-9+/=]+)$");
            if (!m.Success) errors.Add("Logo must be a PNG, JPEG or SVG image.");
            else
            {
                var bytes = Convert.FromBase64String(m.Groups[2].Value);
                if (bytes.Length > OrganizationSettings.MaxLogoBytes) errors.Add("Logo: at most 200 KB.");
                if (m.Groups[1].Value == "svg+xml")
                {
                    var svg = System.Text.Encoding.UTF8.GetString(bytes);
                    if (System.Text.RegularExpressions.Regex.IsMatch(svg, @"<script|\son\w+\s*=|javascript:|<foreignObject", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        errors.Add("The SVG logo contains scripts or event handlers; export it as a plain image.");
                }
            }
        }
        if (errors.Count > 0) throw new ValidationException(errors);
        var s = await store.GetAsync(ct);
        s.Organization = input;
        await store.SaveAsync(s, ct);
        await audit.WriteAsync(admin.UserName, "settings.organization", "Organization", $"name={input.Name}; language={input.DefaultLanguage}; week starts {input.WeekStart}; logo={(input.LogoDataUrl.Length > 0 ? "set" : "none")}", ct: ct);
    }

    public async Task<HealthResult> TestLlmAsync(CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var s = await store.GetAsync(ct);
        if (!s.Llm.IsConfigured) return new(false, "Save an endpoint and model first.");
        var result = await llm.CheckAsync(LlmEndpointFrom(s.Llm), ct);
        await audit.WriteAsync(admin.UserName, "settings.llm-test", "LLM", result.Message, result.Success, ct);
        return result;
    }

    public async Task<HealthResult> SendTestEmailAsync(string to, CancellationToken ct = default)
    {
        var admin = await guard.RequireAsync(Permission.ManageSettings, ct);
        var s = await store.GetAsync(ct);
        if (!s.Smtp.IsConfigured) return new(false, "Save an SMTP host and sender first.");
        if (!System.Net.Mail.MailAddress.TryCreate(Text.Clean(to), out _)) return new(false, "Enter a valid recipient address.");
        var sw = Stopwatch.StartNew();
        HealthResult result;
        try
        {
            var m = mail ?? new EnglishMail();
            using (m.Use(s.Organization.DefaultLanguage))
                await email.SendAsync(SmtpEndpointFrom(s.Smtp), [Text.Clean(to)], m.T("Daxora ETL test message"),
                    m.F("This is a test message from the {0} environment, sent by {1} at {2}.", s.Application.EnvironmentName, admin.UserName, DateTimeOffset.UtcNow.ToString("u")), ct);
            result = new(true, $"Test message accepted by {s.Smtp.Host} for {to}.", sw.Elapsed);
        }
        catch (Exception ex) when (ex is not AppException)
        {
            result = new(false, ex.Message, sw.Elapsed);
        }
        await audit.WriteAsync(admin.UserName, "settings.smtp-test", to, result.Message, result.Success, ct);
        return result;
    }

    public LlmEndpoint LlmEndpointFrom(LlmSettings l) =>
        new(l.Endpoint, l.Model, l.ProtectedApiKey is null ? null : secrets.Unprotect(l.ProtectedApiKey), TimeSpan.FromSeconds(Math.Min(l.TimeoutSeconds, 30)), l.Provider, l is LlmProfile p ? p.Name : "Default", l.EmbeddingModel);

    internal SmtpEndpoint SmtpEndpointFrom(SmtpSettings m) =>
        new(m.Host, m.Port, m.UseTls, m.UserName, m.ProtectedPassword is null ? null : secrets.Unprotect(m.ProtectedPassword), m.FromAddress, m.FromName);

    private static PlatformSettings Clone(PlatformSettings s) =>
        System.Text.Json.JsonSerializer.Deserialize<PlatformSettings>(System.Text.Json.JsonSerializer.Serialize(s))!;
}

// ---------------------------------------------------------------- Audit

public sealed class AuditAppService(IAuditLog log, AccessGuard guard)
{
    public async Task<AuditPage> QueryAsync(AuditQuery query, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewAudit, ct);
        return await log.QueryAsync(query with { Take = Math.Clamp(query.Take, 1, 500) }, ct);
    }
}

// ---------------------------------------------------------------- Overview

public sealed record OverviewView(
    int Connections,
    int EnabledConnections,
    int Sources,
    int Destinations,
    int FailingConnections,
    int UntestedConnections,
    IReadOnlyList<(string Connector, int Count)> ByConnector,
    bool LlmConfigured,
    bool SmtpConfigured,
    string Environment,
    IReadOnlyList<AuditEntry>? RecentActivity,
    int Pipelines,
    int RunsToday,
    int FailedToday,
    int AgentsOnline,
    int AgentsRegistered)
{
    public int Models { get; init; }
    public IReadOnlyList<RunRecord> RecentRuns { get; init; } = [];
    /// <summary>Last 14 UTC days, oldest first.</summary>
    public IReadOnlyList<DayRuns> Trend { get; init; } = [];
    public long RowsWritten7d { get; init; }
    public int Succeeded7d { get; init; }
    public int Finished7d { get; init; }
    public int Running { get; init; }
}

public sealed record DayRuns(DateOnly Day, int Succeeded, int Failed, int Other);

public sealed class OverviewService(ConnectionAppService connections, ISettingsStore settings, IAuditLog audit, IPipelineRepository pipelines, IRunRepository runs, IAgentRepository agents, IModelRepository models, AccessGuard guard, ProjectService projectScope)
{
    public async Task<OverviewView> GetAsync(CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPlatform, ct);
        var all = await connections.ListAsync(true, ct);
        var enabled = all.Where(c => !c.IsDisabled).ToList();
        var s = await settings.GetAsync(ct);
        var visible = await projectScope.PipelineFilterAsync(ct);
        var allRuns = (await runs.QueryAsync(new RunQuery { QueuedSince = DateTimeOffset.UtcNow.AddDays(-15) }, ct)).Concat(await runs.QueryAsync(RunQuery.Active, ct))
            .DistinctBy(r => r.Id).Where(r => visible(r.PipelineId)).ToList();
        var today = allRuns.Where(r => r.QueuedAt > DateTimeOffset.UtcNow.AddHours(-24)).ToList();
        var agentList = await agents.ListAsync(ct);
        var week = allRuns.Where(r => r.QueuedAt > DateTimeOffset.UtcNow.AddDays(-7)).ToList();
        IReadOnlyList<AuditEntry>? recent = null;
        if (RolePermissions.Has(user.Role, Permission.ViewAudit))
            recent = (await audit.QueryAsync(new AuditQuery(Take: 8), ct)).Items;
        return new(all.Count, enabled.Count, enabled.Count(c => c.CanRead), enabled.Count(c => c.CanWrite),
            enabled.Count(c => c.LastTestSucceeded == false), enabled.Count(c => c.LastTestedAt is null),
            enabled.GroupBy(c => c.ConnectorName).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ToList(),
            s.Llm.IsConfigured, s.Smtp.IsConfigured, s.Application.EnvironmentName, recent,
            (await pipelines.ListAsync(ct)).Count(p => visible(p.Id)), today.Count, today.Count(r => r.Status == RunStatus.Failed),
            agentList.Count(a => a.IsOnline), agentList.Count(a => !a.IsRevoked))
        {
            Models = (await models.ListAsync(ct)).Count,
            RecentRuns = allRuns.OrderByDescending(r => r.QueuedAt).Take(6).ToList(),
            Trend = Enumerable.Range(0, 14).Select(i => DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(i - 13))).Select(d =>
            {
                var day = allRuns.Where(r => DateOnly.FromDateTime(r.QueuedAt.UtcDateTime) == d).ToList();
                return new DayRuns(d, day.Count(r => r.Status == RunStatus.Succeeded), day.Count(r => r.Status == RunStatus.Failed),
                    day.Count(r => r.Status is not (RunStatus.Succeeded or RunStatus.Failed)));
            }).ToList(),
            RowsWritten7d = week.Sum(r => r.RowsWritten),
            Succeeded7d = week.Count(r => r.Status == RunStatus.Succeeded),
            Finished7d = week.Count(r => r.Status is RunStatus.Succeeded or RunStatus.Failed),
            Running = allRuns.Count(r => r.Status is RunStatus.Running or RunStatus.Queued),
        };
    }
}

// ---------------------------------------------------------------- Diagnostics

public enum CheckStatus { Healthy, Warning, Failed, NotConfigured, NotAvailable }

public sealed record CheckResult(string Category, string Name, CheckStatus Status, string Message, double ElapsedMs = 0);

public sealed record DiagnosticReport(
    DateTimeOffset GeneratedAt,
    string GeneratedBy,
    string CorrelationId,
    string Environment,
    string Version,
    string Host,
    IReadOnlyList<CheckResult> Checks,
    IReadOnlyList<AuditEntry> RecentFailures);

public sealed class DiagnosticsService(
    ConnectionAppService connections,
    IConnectionRepository connectionStore,
    ISettingsStore settings,
    SettingsAppService settingsService,
    ILlmHealthCheck llm,
    IEmailSender email,
    IMetadataHealth metadata,
    ISecretProtector secrets,
    IAuditLog auditLog,
    IAgentRepository agents,
    IRunRepository runs,
    Operations.SchedulerStatus scheduler,
    IScheduleRepository schedules,
    INotificationLog notifications,
    AccessGuard guard,
    AuditWriter audit)
{
    public async Task<DiagnosticReport> RunAsync(CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.RunDiagnostics, ct);
        var checks = new List<CheckResult>();
        var s = await settings.GetAsync(ct);

        var sw = Stopwatch.StartNew();
        var (ok, msg) = await metadata.ProbeAsync(ct);
        checks.Add(new("Application", "Metadata store", ok ? CheckStatus.Healthy : CheckStatus.Failed, msg, sw.Elapsed.TotalMilliseconds));

        sw.Restart();
        try
        {
            var probe = Guid.NewGuid().ToString("N");
            var round = secrets.Unprotect(secrets.Protect(probe)) == probe;
            checks.Add(new("Application", "Secret encryption", round ? CheckStatus.Healthy : CheckStatus.Failed,
                round ? "Encrypt and decrypt round-trip succeeded." : "Round-trip returned a different value.", sw.Elapsed.TotalMilliseconds));
        }
        catch (Exception ex)
        {
            checks.Add(new("Application", "Secret encryption", CheckStatus.Failed, ex.Message, sw.Elapsed.TotalMilliseconds));
        }

        var all = await connectionStore.ListAsync(ct);
        var enabled = all.Where(c => !c.IsDisabled).ToList();
        if (enabled.Count == 0)
            checks.Add(new("Connections", "Saved connections", CheckStatus.NotConfigured, "No enabled connections."));
        using (var gate = new SemaphoreSlim(4))
        {
            var tasks = enabled.Select(async c =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    var t = Stopwatch.StartNew();
                    var r = await connections.TestAsync(c.Id, ct);
                    return new CheckResult("Connections", c.Name, r.Success ? CheckStatus.Healthy : CheckStatus.Failed, r.Message, t.Elapsed.TotalMilliseconds);
                }
                finally { gate.Release(); }
            });
            checks.AddRange(await Task.WhenAll(tasks));
        }
        foreach (var c in all.Where(c => c.IsDisabled))
            checks.Add(new("Connections", c.Name, CheckStatus.NotAvailable, "Disabled; not tested."));

        if (!s.Llm.IsConfigured)
            checks.Add(new("Services", "Local LLM", CheckStatus.NotConfigured, "Set an endpoint and model in LLM Settings."));
        else
        {
            var r = await llm.CheckAsync(settingsService.LlmEndpointFrom(s.Llm), ct);
            checks.Add(new("Services", "Local LLM", r.Success ? CheckStatus.Healthy : CheckStatus.Failed, r.Message, r.Elapsed.TotalMilliseconds));
        }

        if (!s.Smtp.IsConfigured)
            checks.Add(new("Services", "SMTP", CheckStatus.NotConfigured, "Set a host and sender in Email Settings."));
        else
        {
            var r = await email.ProbeAsync(settingsService.SmtpEndpointFrom(s.Smtp), ct);
            checks.Add(new("Services", "SMTP", r.Success ? CheckStatus.Healthy : CheckStatus.Failed, r.Message, r.Elapsed.TotalMilliseconds));
        }

        var agentList = (await agents.ListAsync(ct)).Where(a => !a.IsRevoked).ToList();
        if (agentList.Count == 0)
            checks.Add(new("Runtime", "Runtime agents", CheckStatus.NotConfigured, "No agent registered. Register one in Runtime Settings; runs stay queued until an agent is online."));
        foreach (var a in agentList)
            checks.Add(new("Runtime", $"Agent {a.Name}", a.IsOnline ? CheckStatus.Healthy : CheckStatus.Failed,
                a.IsOnline ? $"Online on {a.Host} ({a.Os}), v{a.Version}." : a.LastSeenAt is null ? "Registered but has never connected." : $"Offline; last seen {a.LastSeenAt:u}."));
        var runList = (await runs.QueryAsync(new RunQuery { QueuedSince = DateTimeOffset.UtcNow.AddDays(-8) }, ct)).Concat(await runs.QueryAsync(RunQuery.Active, ct)).DistinctBy(r => r.Id).ToList();
        var waiting = runList.Where(r => r.Status == RunStatus.Queued).ToList();
        if (waiting.Count > 0)
            checks.Add(new("Runtime", "Run queue", agentList.Any(a => a.IsOnline) ? CheckStatus.Warning : CheckStatus.Failed,
                $"{waiting.Count} run(s) queued; oldest since {waiting.Min(r => r.QueuedAt):u}."));
        var failed24 = runList.Count(r => r.Status == RunStatus.Failed && r.EndedAt > DateTimeOffset.UtcNow.AddHours(-24));
        checks.Add(new("Runtime", "Failed runs (24 h)", failed24 == 0 ? CheckStatus.Healthy : CheckStatus.Warning, failed24 == 0 ? "None." : $"{failed24} failed run(s); see Runs."));
        var active = (await schedules.ListAsync(ct)).Count(x => x.Enabled);
        checks.Add(new("Services", "Scheduler", scheduler.IsHealthy ? (scheduler.LastError.Length > 0 ? CheckStatus.Warning : CheckStatus.Healthy) : CheckStatus.Failed,
            scheduler.IsHealthy ? $"Checking every 20 s; last pass {scheduler.LastTickAt:u}; {active} active schedule(s); {scheduler.FiredTotal} run(s) queued since start." + (scheduler.LastError.Length > 0 ? $" Last error: {scheduler.LastError}" : "")
                                : scheduler.LastTickAt is null ? "The scheduler has not completed a pass since the server started." : $"No pass since {scheduler.LastTickAt:u}. {scheduler.LastError}"));
        var recentAlerts = (await notifications.ListAsync(50, ct)).Where(n => n.At > DateTimeOffset.UtcNow.AddDays(-1)).ToList();
        if (recentAlerts.Count > 0)
        {
            var unsent = recentAlerts.Count(n => !n.Sent);
            checks.Add(new("Services", "Alert delivery (24 h)", unsent == 0 ? CheckStatus.Healthy : CheckStatus.Warning,
                unsent == 0 ? $"{recentAlerts.Count} alert(s) sent." : $"{unsent} of {recentAlerts.Count} alert(s) not sent; see Notifications."));
        }

        var failures = (await auditLog.QueryAsync(new AuditQuery(OnlyFailures: true, Take: 15), ct)).Items;
        var report = new DiagnosticReport(DateTimeOffset.UtcNow, user.UserName, guard.CorrelationId, s.Application.EnvironmentName,
            typeof(DiagnosticsService).Assembly.GetName().Version?.ToString() ?? "", Environment.MachineName, checks, failures);

        var failed = checks.Count(c => c.Status == CheckStatus.Failed);
        await audit.WriteAsync(user.UserName, "diagnostics.run", "environment", $"{checks.Count} checks, {failed} failed", failed == 0, ct);
        return report;
    }
}
