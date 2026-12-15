using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Collaboration;

/// <summary>
/// Plugins: a zip with plugin.json (id, name, version, step templates with typed parameters) and optional python/lib_*.py modules.
/// Installing validates everything (every template must expand into steps the platform knows); templates are inserted into the
/// designer as ordinary steps, which are then checked like hand-made ones; Python modules join the shared code library and run
/// only inside guarded Python steps. A plugin can never run code in the server.
/// </summary>
public sealed class PluginService(IPluginRepository repo, AccessGuard guard, AuditWriter audit)
{
    public const long MaxZipBytes = 5 * 1024 * 1024;
    private static readonly Regex IdRx = new("^[a-z][a-z0-9-]{2,40}$");
    private static readonly Regex ParamRx = new("^[A-Za-z_][A-Za-z0-9_]{0,40}$");
    private static readonly Regex ModuleRx = new("^lib_[a-z][a-z0-9_]{0,40}$");
    private static readonly Regex PlaceholderRx = new(@"\$\{([A-Za-z_][A-Za-z0-9_]*)\}");
    public static readonly string[] ParamTypes = ["column", "columns", "text", "number", "choice"];
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private sealed class Manifest
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string Author { get; set; } = "";
        public string Description { get; set; } = "";
        public List<ManifestTemplate> Steps { get; set; } = [];
    }

    private sealed class ManifestTemplate
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public List<PluginParam> Params { get; set; } = [];
        public JsonElement Steps { get; set; }
    }

    public async Task<IReadOnlyList<Plugin>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        return await repo.ListAsync(ct);
    }

    public async Task<IReadOnlyList<(Plugin Plugin, PluginStepTemplate Template)>> TemplatesAsync(CancellationToken ct = default) =>
        (await ListAsync(ct)).Where(p => p.Enabled).SelectMany(p => p.Steps.Select(t => (p, t))).OrderBy(x => x.p.Name).ThenBy(x => x.t.Name).ToList();

    public async Task<Plugin> InstallAsync(byte[] zipBytes, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageSettings, ct);
        if (zipBytes.LongLength > MaxZipBytes) throw new ValidationException("A plugin is at most 5 MB.");
        var plugin = Read(zipBytes);
        var existing = (await repo.ListAsync(ct)).FirstOrDefault(p => p.PluginId == plugin.PluginId);
        if (existing is not null) { plugin.Id = existing.Id; plugin.Enabled = existing.Enabled; }
        plugin.InstalledBy = user.UserName;
        await repo.SaveAsync(plugin, ct);
        await audit.WriteAsync(user.UserName, existing is null ? "plugin.install" : "plugin.upgrade", plugin.Name,
            $"{plugin.PluginId} {(existing is null ? "" : existing.Version + " → ")}{plugin.Version}: {plugin.Steps.Count} step template(s), {plugin.PythonModules.Count} Python module(s), sha256 {plugin.Sha256[..12]}", ct: ct);
        return plugin;
    }

    /// <summary>Parses and validates a plugin zip (no side effects).</summary>
    public static Plugin Read(byte[] zipBytes)
    {
        var errors = new List<string>();
        Manifest? m = null;
        var modules = new Dictionary<string, string>();
        try
        {
            using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
            var entry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/').TrimStart('/') is "plugin.json") ?? throw new ValidationException("The zip has no plugin.json at its root.");
            using (var r = new StreamReader(entry.Open())) m = JsonSerializer.Deserialize<Manifest>(r.ReadToEnd(), Json);
            foreach (var e in zip.Entries.Where(e => e.FullName.Replace('\\', '/').StartsWith("python/") && e.FullName.EndsWith(".py")))
            {
                var name = Path.GetFileNameWithoutExtension(e.Name);
                if (!ModuleRx.IsMatch(name)) { errors.Add($"python/{e.Name}: module names start with lib_ (lower-case letters, digits, _)."); continue; }
                if (e.Length > 200_000) { errors.Add($"python/{e.Name} is larger than 200 KB."); continue; }
                using var r = new StreamReader(e.Open());
                modules[name] = r.ReadToEnd();
            }
        }
        catch (InvalidDataException) { throw new ValidationException("The file is not a zip archive."); }
        catch (JsonException ex) { throw new ValidationException($"plugin.json is not valid JSON: {ex.Message}"); }
        if (m is null) throw new ValidationException("plugin.json is empty.");
        if (!IdRx.IsMatch(m.Id)) errors.Add("id must be 3–41 lower-case letters, digits or - (e.g. uae-data-kit).");
        if (string.IsNullOrWhiteSpace(m.Name) || m.Name.Length > 80) errors.Add("Give the plugin a name (up to 80 characters).");
        if (!Regex.IsMatch(m.Version ?? "", @"^\d+\.\d+(\.\d+)?$")) errors.Add("version must look like 1.0 or 1.2.3.");
        if (m.Steps.Count == 0 && modules.Count == 0) errors.Add("The plugin contains no step templates and no Python modules.");
        var templates = new List<PluginStepTemplate>();
        foreach (var t in m.Steps)
        {
            var where = $"Step template '{(t.Name.Length > 0 ? t.Name : t.Id)}'";
            if (!Regex.IsMatch(t.Id, "^[a-z][a-z0-9-]{1,40}$")) errors.Add($"{where}: id must be lower-case letters, digits or -.");
            if (string.IsNullOrWhiteSpace(t.Name)) errors.Add($"{where}: give it a name.");
            foreach (var p in t.Params)
            {
                if (!ParamRx.IsMatch(p.Name)) errors.Add($"{where}: parameter '{p.Name}' must be letters, digits or _.");
                if (!ParamTypes.Contains(p.Type)) errors.Add($"{where}: parameter '{p.Name}' has type '{p.Type}'; use {string.Join(", ", ParamTypes)}.");
                if (p.Type == "choice" && p.Choices.Count == 0) errors.Add($"{where}: choice parameter '{p.Name}' needs choices.");
                if (string.IsNullOrWhiteSpace(p.Label)) p.Label = p.Name;
            }
            if (t.Params.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) errors.Add($"{where}: parameter names repeat.");
            if (t.Steps.ValueKind != JsonValueKind.Array || t.Steps.GetArrayLength() is 0 or > 30) { errors.Add($"{where}: steps must be an array of 1 to 30 steps."); continue; }
            var tpl = new PluginStepTemplate { Id = t.Id, Name = t.Name.Trim(), Description = t.Description.Trim(), Params = t.Params, StepsJson = t.Steps.GetRawText() };
            var unknown = PlaceholderRx.Matches(tpl.StepsJson).Select(x => x.Groups[1].Value).Distinct().Where(n => !t.Params.Any(p => p.Name == n)).ToList();
            if (unknown.Count > 0) errors.Add($"{where}: ${{{string.Join("}, ${", unknown)}}} is not a declared parameter.");
            else
                try
                {
                    var sample = t.Params.ToDictionary(p => p.Name, p => p.Type switch { "columns" => "a,b", "number" => "1", "choice" => p.Choices.First(), "column" => "a", _ => p.Default ?? "x" });
                    var steps = Expand(tpl, sample);
                    if (steps.Any(s => s.Kind == StepKind.Score)) errors.Add($"{where}: Score steps carry a registered model and cannot be templated.");
                }
                catch (Exception ex) when (ex is JsonException or ValidationException or InvalidOperationException or NotSupportedException) { errors.Add($"{where}: {ex.Message}"); }
            templates.Add(tpl);
        }
        if (templates.GroupBy(t => t.Id).Any(g => g.Count() > 1)) errors.Add("Two step templates share an id.");
        if (errors.Count > 0) throw new ValidationException(errors);
        return new Plugin { PluginId = m.Id, Name = m.Name.Trim(), Version = m.Version!, Author = m.Author.Trim(), Description = m.Description.Trim(), Steps = templates, PythonModules = modules,
            Sha256 = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant() };
    }

    /// <summary>
    /// The template's steps with parameter values filled in: "${p}" alone in a JSON array becomes one element per column for a
    /// columns parameter, a number for a number parameter; inside longer text it is replaced by the value (columns comma-separated).
    /// </summary>
    public static List<StepDefinition> Expand(PluginStepTemplate t, IReadOnlyDictionary<string, string> values)
    {
        var missing = t.Params.Where(p => p.Required && string.IsNullOrWhiteSpace(values.GetValueOrDefault(p.Name) ?? p.Default)).Select(p => p.Label).ToList();
        if (missing.Count > 0) throw new ValidationException($"Fill in: {string.Join(", ", missing)}.");
        string Value(PluginParam p) => (values.GetValueOrDefault(p.Name) is { Length: > 0 } v ? v : p.Default ?? "").Trim();
        foreach (var p in t.Params.Where(p => p.Type == "number" && Value(p).Length > 0))
            if (!decimal.TryParse(Value(p), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)) throw new ValidationException($"{p.Label} must be a number.");
        foreach (var p in t.Params.Where(p => p.Type == "choice" && Value(p).Length > 0))
            if (!p.Choices.Contains(Value(p))) throw new ValidationException($"{p.Label} must be one of {string.Join(", ", p.Choices)}.");
        var byName = t.Params.ToDictionary(p => p.Name);
        JsonNode? Walk(JsonNode? n)
        {
            switch (n)
            {
                case JsonArray arr:
                {
                    var res = new JsonArray();
                    foreach (var item in arr.ToList())
                    {
                        if (item is JsonValue v && v.TryGetValue<string>(out var s) && PlaceholderRx.Match(s) is { Success: true } m && m.Value == s && byName[m.Groups[1].Value].Type == "columns")
                        {
                            foreach (var c in Value(byName[m.Groups[1].Value]).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) res.Add(c);
                            continue;
                        }
                        res.Add(Walk(item?.DeepClone()));
                    }
                    return res;
                }
                case JsonObject obj:
                {
                    var res = new JsonObject();
                    foreach (var (k, v) in obj.ToList()) res[k] = Walk(v?.DeepClone());
                    return res;
                }
                case JsonValue val when val.TryGetValue<string>(out var s) && PlaceholderRx.IsMatch(s):
                {
                    var whole = PlaceholderRx.Match(s);
                    if (whole.Value == s && byName[whole.Groups[1].Value].Type == "number")
                        return JsonValue.Create(decimal.Parse(Value(byName[whole.Groups[1].Value]), System.Globalization.CultureInfo.InvariantCulture));
                    return JsonValue.Create(PlaceholderRx.Replace(s, x => Value(byName[x.Groups[1].Value])));
                }
                default:
                    return n?.DeepClone();
            }
        }
        var expanded = Walk(JsonNode.Parse(t.StepsJson))!.ToJsonString();
        var steps = JsonSerializer.Deserialize<List<StepDefinition>>(expanded, Json) ?? throw new ValidationException("The template has no steps.");
        foreach (var s in steps) { s.Id = Guid.NewGuid(); if (string.IsNullOrWhiteSpace(s.Name)) s.Name = t.Name; }
        return steps;
    }

    public async Task SetEnabledAsync(Guid id, bool enabled, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageSettings, ct);
        var p = (await repo.ListAsync(ct)).FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("The plugin is not installed.");
        p.Enabled = enabled;
        await repo.SaveAsync(p, ct);
        await audit.WriteAsync(user.UserName, enabled ? "plugin.enable" : "plugin.disable", p.Name, ct: ct);
    }

    public async Task UninstallAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageSettings, ct);
        var p = (await repo.ListAsync(ct)).FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("The plugin is not installed.");
        await repo.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "plugin.uninstall", p.Name, "pipelines keep the steps and modules they were saved with", ct: ct);
    }
}
