using System.Text.RegularExpressions;
using DataEngineering.Domain;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.Code;

/// <summary>Reusable Python modules (lib_*) and SQL snippets, shared or per project.</summary>
public sealed class CodeLibraryService(ICodeLibraryRepository repo, IPluginRepository plugins, Platform.ProjectService projects, ISettingsStore settings, AccessGuard guard, AuditWriter audit)
{
    public const int MaxCodeLength = 100_000;
    private static readonly Regex PyName = new("^lib_[a-z][a-z0-9_]{0,40}$");
    private static readonly Regex SqlName = new("^[A-Za-z][A-Za-z0-9 _-]{0,60}$");
    private static readonly Regex ImportRx = new(@"^\s*(?:from\s+(lib_[a-z0-9_]+)\b|import\s+([^\n#]+))", RegexOptions.Multiline);

    public async Task<IReadOnlyList<CodeSnippet>> ListAsync(CodeLanguage? language = null, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        return (await repo.ListAsync(ct)).Where(s => (language is null || s.Language == language) && scope.Sees(s.ProjectId, sharedAlwaysListed: true)).ToList();
    }

    public async Task<CodeSnippet> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var s = await repo.GetAsync(id, ct);
        if (s is null || !(await projects.ScopeAsync(ct)).CanOpen(s.ProjectId)) throw new NotFoundException("The code no longer exists.");
        return s;
    }

    public async Task<CodeSnippet> SaveAsync(CodeSnippet input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        input.Name = Text.Clean(input.Name);
        input.Description = Text.Clean(input.Description);
        if (input.Language == CodeLanguage.Python && !PyName.IsMatch(input.Name))
            throw new ValidationException("Python module names start with lib_ and use lower-case letters, digits and _ (for example lib_cleaning).");
        if (input.Language == CodeLanguage.Sql && !SqlName.IsMatch(input.Name)) throw new ValidationException("Give the snippet a name (letters, digits, space, - and _).");
        if (string.IsNullOrWhiteSpace(input.Code)) throw new ValidationException("The code is empty.");
        if (input.Code.Length > MaxCodeLength) throw new ValidationException($"Keep library code under {MaxCodeLength:N0} characters.");
        var existing = await repo.GetAsync(input.Id, ct);
        if (existing is null && input.ProjectId is null) input.ProjectId = (await projects.ScopeAsync(ct)).Focus;
        await projects.RequireSaveAsync(existing?.ProjectId ?? input.ProjectId, input.ProjectId, ct);
        if ((await repo.ListAsync(ct)).Any(s => s.Id != input.Id && s.Language == input.Language && string.Equals(s.Name, input.Name, StringComparison.OrdinalIgnoreCase) && s.ProjectId == input.ProjectId))
            throw new ValidationException($"'{input.Name}' already exists here.");
        if (input.Language == CodeLanguage.Python && !PythonPolicy.MayAuthor((await settings.GetAsync(ct)).Python, user)
            && (existing is null || (existing.Code ?? "").Replace("\r\n", "\n").TrimEnd() != input.Code.Replace("\r\n", "\n").TrimEnd()))
            throw new ValidationException(PythonPolicy.Refusal);
        if (input.Language == CodeLanguage.Python && (await settings.GetAsync(ct)).Python is { Enabled: true } py)
        {
            var others = await ResolveAsync(string.Join("\n", Imports(input.Code).Where(n => n != input.Name).Select(n => $"import {n}")), input.ProjectId, ct);
            var problems = await TryCheckAsync(py, input.Code, others, ct);
            if (problems.Count > 0) throw new ValidationException(problems);
        }
        input.CreatedBy = existing?.CreatedBy ?? user.UserName;
        input.UpdatedBy = user.UserName;
        input.UpdatedAt = DateTimeOffset.UtcNow;
        await repo.SaveAsync(input, ct);
        await audit.WriteAsync(user.UserName, existing is null ? "code.create" : "code.update", input.Name, $"{input.Language}, {input.Code.Length:N0} characters", ct: ct);
        return input;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var s = await GetAsync(id, ct);
        await projects.RequireEditAsync(s.ProjectId, ct);
        await repo.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "code.delete", s.Name, "pipelines keep the copy they were saved with", ct: ct);
    }

    /// <summary>lib_* modules a piece of Python code imports.</summary>
    public static IReadOnlyList<string> Imports(string code)
    {
        var names = new List<string>();
        foreach (Match m in ImportRx.Matches(code))
        {
            if (m.Groups[1].Success) names.Add(m.Groups[1].Value);
            else foreach (var part in m.Groups[2].Value.Split(','))
                {
                    var n = part.Trim().Split(' ')[0].Split('.')[0];
                    if (n.StartsWith("lib_", StringComparison.Ordinal)) names.Add(n);
                }
        }
        return names.Distinct().ToList();
    }

    /// <summary>The library modules the code needs (and the modules they import), from the project or shared space; a project's module wins over a shared one.</summary>
    public async Task<Dictionary<string, string>> ResolveAsync(string code, Guid? projectId, CancellationToken ct = default)
    {
        var candidates = (await repo.ListAsync(ct)).Where(s => s.Language == CodeLanguage.Python && (s.ProjectId == projectId || s.ProjectId is null))
            .GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.OrderBy(s => s.ProjectId is null ? 1 : 0).First(), StringComparer.OrdinalIgnoreCase);
        // Modules of enabled plugins are shared modules too; a project or library module with the same name wins.
        foreach (var (name, pcode) in (await plugins.ListAsync(ct)).Where(p => p.Enabled).SelectMany(p => p.PythonModules))
            candidates.TryAdd(name, new CodeSnippet { Name = name, Code = pcode, Language = CodeLanguage.Python });
        var result = new Dictionary<string, string>();
        var queue = new Queue<string>(Imports(code));
        while (queue.Count > 0)
        {
            var name = queue.Dequeue();
            if (result.ContainsKey(name)) continue;
            if (!candidates.TryGetValue(name, out var s))
                throw new ValidationException($"Library module '{name}' was not found{(projectId is null ? "" : " in this project or the shared library")}. Add it on the Code library page.");
            result[name] = s.Code;
            foreach (var n in Imports(s.Code)) queue.Enqueue(n);
        }
        return result;
    }

    /// <summary>Checks code with the harness; when Python is not installed on the web server the agent checks it at run time instead.</summary>
    internal static async Task<IReadOnlyList<string>> TryCheckAsync(PythonSettings py, string code, IReadOnlyDictionary<string, string> library, CancellationToken ct)
    {
        try { return await new PythonProcessRunner(new PythonOptions(py.Executable, py.AllowedModules, Math.Min(py.TimeoutSeconds, 60), py.MaxMemoryMb)).CheckAsync(code, library, ct); }
        catch (PythonException ex) when (ex.Message.StartsWith("Python was not found", StringComparison.Ordinal)) { return []; }
    }
}
