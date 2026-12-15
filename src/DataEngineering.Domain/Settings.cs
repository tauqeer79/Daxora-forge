namespace DataEngineering.Domain;

public sealed class PlatformSettings
{
    public LlmSettings Llm { get; set; } = new();
    public List<LlmProfile> LlmProfiles { get; set; } = [];
    public GenAiSettings GenAi { get; set; } = new();
    public SmtpSettings Smtp { get; set; } = new();
    public RuntimeSettings Runtime { get; set; } = new();
    public ApplicationSettings Application { get; set; } = new();
    public OrganizationSettings Organization { get; set; } = new();
    public BiAccessSettings BiAccess { get; set; } = new();
    public PythonSettings Python { get; set; } = new();
    public IdentitySettings Identity { get; set; } = new();
    public LineageExportSettings Lineage { get; set; } = new();
}

/// <summary>Sending run lineage to an OpenLineage endpoint (Marquez, DataHub, OpenMetadata, Collibra or Purview through their OpenLineage bridges).</summary>
public sealed class LineageExportSettings
{
    public bool Enabled { get; set; }
    /// <summary>The OpenLineage HTTP endpoint, e.g. http://marquez:5000/api/v1/lineage.</summary>
    public string Endpoint { get; set; } = "";
    public string? ProtectedApiKey { get; set; }
    /// <summary>The job namespace pipelines appear under.</summary>
    public string Namespace { get; set; } = "dataforge";
    public DateTimeOffset? LastSentAt { get; set; }
    public string LastError { get; set; } = "";
    public DateTimeOffset? LastErrorAt { get; set; }
}

/// <summary>A group (or app role) in the identity provider and the Daxora ETL role its members get.</summary>
public sealed class GroupRoleMapping
{
    /// <summary>Group name, Entra ID group object ID, or app role value, exactly as the identity provider sends it.</summary>
    public string Group { get; set; } = "";
    public AppRole Role { get; set; } = AppRole.Viewer;
}

/// <summary>How people from the organisation's identity provider get their role, and automatic provisioning (SCIM 2.0).</summary>
public sealed class IdentitySettings
{
    public List<GroupRoleMapping> RoleMappings { get; set; } = [];
    /// <summary>Claim that lists the person's groups (Entra ID and Okta: groups). App roles in the "roles" claim are read too.</summary>
    public string GroupsClaim { get; set; } = "groups";
    /// <summary>Refuse single sign-on to people in none of the mapped groups (otherwise they get the default role).</summary>
    public bool RequireMappedGroup { get; set; }
    /// <summary>SHA-256 of the SCIM bearer token (the token itself is shown once and never stored).</summary>
    public string? ScimTokenHash { get; set; }
    public DateTimeOffset? ScimTokenCreatedAt { get; set; }
    public string ScimTokenCreatedBy { get; set; } = "";
    public DateTimeOffset? ScimLastUsedAt { get; set; }
}

public class LlmSettings
{
    /// <summary>OpenAI-compatible base URL, e.g. https://llm.internal/v1 (Azure: https://name.openai.azure.com; Anthropic: https://api.anthropic.com).</summary>
    public string Endpoint { get; set; } = "";
    /// <summary>Model name (Azure OpenAI: the deployment name).</summary>
    public string Model { get; set; } = "";
    public string? ProtectedApiKey { get; set; }
    public int TimeoutSeconds { get; set; } = 120;
    /// <summary>openai (any OpenAI-compatible server), azure, or anthropic.</summary>
    public string Provider { get; set; } = LlmProviders.OpenAi;
    /// <summary>Optional embedding model for knowledge banks (OpenAI-compatible or Azure).</summary>
    public string EmbeddingModel { get; set; } = "";
    /// <summary>Price per million tokens, for the usage page's cost estimate (0 = not priced).</summary>
    public decimal InputPricePer1M { get; set; }
    public decimal OutputPricePer1M { get; set; }
    /// <summary>Tokens per calendar month (UTC) across all callers; 0 = no limit. Calls are refused once it is reached.</summary>
    public long MonthlyTokenBudget { get; set; }
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Endpoint) && !string.IsNullOrWhiteSpace(Model);
}

public static class LlmProviders
{
    public const string OpenAi = "openai", Azure = "azure", Anthropic = "anthropic";
    public static readonly string[] All = [OpenAi, Azure, Anthropic];
    public static string Label(string p) => p switch { Azure => "Azure OpenAI", Anthropic => "Anthropic", _ => "OpenAI-compatible" };
}

/// <summary>An additional named model connection (the main LLM setting is the "Default" one).</summary>
public sealed class LlmProfile : LlmSettings
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
}

public sealed class GenAiSettings
{
    /// <summary>Replace e-mail addresses, phone numbers, Emirates IDs, IBANs and card numbers with placeholders before text leaves the server (restored in answers).</summary>
    public bool RedactPii { get; set; } = true;
}

public sealed class SmtpSettings
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool UseTls { get; set; } = true;
    public string UserName { get; set; } = "";
    public string? ProtectedPassword { get; set; }
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "Daxora ETL";

    /// <summary>Comma or semicolon separated list of alert recipients.</summary>
    public string Recipients { get; set; } = "";

    public bool NotifyOnFailure { get; set; } = true;
    public int NotifyAfterRetries { get; set; } = 0;
    public bool NotifyOnSchemaDrift { get; set; } = true;
    public bool NotifyOnSuccess { get; set; }
    public bool NotifyOnQualityThreshold { get; set; } = true;
    public bool NotifyOnRuntimeOffline { get; set; } = true;
    /// <summary>One morning email: what loaded, what failed (with the suggested fix), stale tables, items waiting for someone.</summary>
    public bool DailySummary { get; set; } = true;
    /// <summary>Local hour (display time zone) the daily summary goes out.</summary>
    public int DailySummaryHour { get; set; } = 7;
    public DateOnly? DailySummaryLastSent { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(FromAddress);
}

/// <summary>
/// Python steps and notebooks. Off until an administrator turns them on. Code runs in a separate Python process on the
/// agent (and on the web server for previews and notebooks) with an import allowlist, no network, files only in its work
/// folder, a time limit and (Linux) a memory limit. These guards reduce mistakes and misuse; they are not a security
/// boundary, so agents should run under a low-privilege account.
/// </summary>
public sealed class PythonSettings
{
    public static readonly IReadOnlyList<string> DefaultModules =
        ["pandas", "numpy", "math", "statistics", "re", "datetime", "decimal", "json", "collections", "itertools", "functools", "string", "unicodedata", "hashlib", "random", "difflib", "textwrap", "calendar", "zoneinfo"];

    public bool Enabled { get; set; }
    /// <summary>
    /// Only administrators may add or change Python code (steps, library modules, notebook cells). Others can still
    /// run and preview code an administrator saved. Python code runs with the service account's rights, so this is on by default.
    /// </summary>
    public bool AdministratorsOnly { get; set; } = true;
    /// <summary>Python executable on the web server (previews, notebooks). Agents use their own Agent:PythonPath. Blank: "python" on Windows, "python3" elsewhere.</summary>
    public string Executable { get; set; } = "";
    public List<string> AllowedModules { get; set; } = [.. DefaultModules];
    public int TimeoutSeconds { get; set; } = 600;
    public int MaxMemoryMb { get; set; } = 4096;
}

public sealed class RuntimeSettings
{
    public int DefaultBatchSize { get; set; } = 10_000;
    public int MaxConcurrency { get; set; } = 4;
    public int CommandTimeoutSeconds { get; set; } = 300;
    public int MaxRetries { get; set; } = 2;
    public int RetryDelaySeconds { get; set; } = 30;
    public int RunHistoryRetentionDays { get; set; } = 90;
    public int AuditRetentionDays { get; set; } = 365;
}

public sealed class ApplicationSettings
{
    public string EnvironmentName { get; set; } = "Development";
    public string TimeZone { get; set; } = "Asia/Dubai";
    /// <summary>Address users open the web app at (e.g. https://de.corp.local); used for links in alerts. Blank: no links.</summary>
    public string PublicUrl { get; set; } = "";
    /// <summary>QA and Production: a deploy is a request that a different user must approve (four eyes). Rollbacks stay immediate.</summary>
    public bool RequireDeployApproval { get; set; }

    public static readonly string[] Environments = ["Development", "QA", "Production"];
}


/// <summary>Who this installation belongs to: name and logo on the sign-in page and header, regional defaults and contacts.</summary>
public sealed class OrganizationSettings
{
    public string Name { get; set; } = "";
    /// <summary>Two or three letters shown when there is no logo.</summary>
    public string ShortName { get; set; } = "";
    /// <summary>A small PNG, SVG or JPEG as a data: URL (up to 200 KB). Blank: initials.</summary>
    public string LogoDataUrl { get; set; } = "";
    public string Industry { get; set; } = "";
    public string Country { get; set; } = "United Arab Emirates";
    public string ContactEmail { get; set; } = "";
    /// <summary>Who users should contact for access or help; shown on the sign-in page.</summary>
    public string SupportText { get; set; } = "";
    /// <summary>Short notice on the sign-in page (e.g. "Authorised staff only").</summary>
    public string LoginMessage { get; set; } = "";
    public string DefaultLanguage { get; set; } = "en";
    /// <summary>Default first day of the week for new rolling aggregates and calendar-style reports.</summary>
    public WeekStart WeekStart { get; set; } = WeekStart.Monday;
    public string DateFormat { get; set; } = "dd MMM yyyy";
    public string Currency { get; set; } = "AED";
    /// <summary>"Standard" (Public/Internal/Confidential/Restricted) or "DubaiData" (Dubai Data Law: Open/Shared/Confidential/Secret).</summary>
    public string ClassificationScheme { get; set; } = "Standard";

    /// <summary>Official dates once announced (Eid after moon sighting, holidays moved by the Cabinet). They override the calculated calendar.</summary>
    public List<HolidayOverride> HolidayOverrides { get; set; } = [];

    /// <summary>yyyy-MM-dd → holiday name, or "" for "not a holiday" (a calculated holiday that did not happen).</summary>
    public Dictionary<string, string> HolidayMap() => HolidayOverrides.GroupBy(h => h.Date.Date).ToDictionary(g => g.Key.ToString("yyyy-MM-dd"), g => g.Last().IsHoliday ? g.Last().Name.Trim() : "");

    public const int MaxLogoBytes = 200 * 1024;
    public static readonly string[] DateFormats = ["dd MMM yyyy", "dd/MM/yyyy", "MM/dd/yyyy", "yyyy-MM-dd"];

    public string Initials => ShortName.Trim().Length > 0 ? ShortName.Trim().ToUpperInvariant()
        : string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
}

/// <summary>Interface languages. Only English is complete; the others are listed so the choice is visible and the plumbing (culture cookie, right-to-left) is ready.</summary>
public static class UiLanguages
{
    /// <param name="Culture">Formatting culture. Arabic uses ar-AE so dates stay Gregorian (plain "ar" formats dates in the Hijri calendar).</param>
    public sealed record Language(string Code, string Name, string NativeName, bool Available, bool RightToLeft = false, string Culture = "")
    {
        public string CultureName => Culture.Length > 0 ? Culture : Code;
    }
    public static readonly Language[] All =
    [
        new("en", "English", "English", true),
        new("ar", "Arabic", "العربية", true, true, "ar-AE"),
        new("fr", "French", "Français", true, false, "fr-FR"),
        new("es", "Spanish", "Español", true, false, "es-ES"),
        new("hi", "Hindi", "हिन्दी", true, false, "hi-IN"),
        new("ru", "Russian", "Русский", true, false, "ru-RU"),
        new("de", "German", "Deutsch", true, false, "de-DE"),
        new("zh", "Chinese", "中文（简体）", true, false, "zh-CN"),
        new("ms", "Malay", "Bahasa Melayu", true, false, "ms-MY"),
        new("tr", "Turkish", "Türkçe", true, false, "tr-TR"),
        new("pt", "Portuguese", "Português", true, false, "pt-PT"),
        new("it", "Italian", "Italiano", true, false, "it-IT"),
        new("ja", "Japanese", "日本語", true, false, "ja-JP"),
        new("ko", "Korean", "한국어", true, false, "ko-KR"),
        new("ur", "Urdu", "اردو", false, true),
    ];
    public static Language Get(string? code) => All.FirstOrDefault(l => l.Available && (l.Code == code || l.CultureName == code)) ?? All[0];
}


/// <summary>Read-only key for BI tools (NxtBI and others) to list published datasets. Only a hash is stored.</summary>
public sealed class BiAccessSettings
{
    public string KeyHash { get; set; } = "";
    public string Hint { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public bool IsSet => KeyHash.Length > 0;
}


public sealed class HolidayOverride
{
    public DateTime Date { get; set; } = DateTime.Today;
    public string Name { get; set; } = "";
    /// <summary>False: the calculated calendar says holiday, but this day is a working day.</summary>
    public bool IsHoliday { get; set; } = true;
}
