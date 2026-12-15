using System.Diagnostics;
using System.Text.RegularExpressions;
using DataEngineering.Domain;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.GenAi;

public sealed record PromptVariantResult(string Model, IReadOnlyList<IReadOnlyList<string?>> Outputs, IReadOnlyList<bool> Valid, int ValidCount, double Seconds, long ApproxTokens, string? Error);

public sealed record PromptTestResult(IReadOnlyList<string> UsedColumns, IReadOnlyList<IReadOnlyList<string?>> Inputs, IReadOnlyList<string> Rendered,
    IReadOnlyList<string> OutputColumns, PromptVariantResult A, PromptVariantResult? B, int MaskedValues);

/// <summary>
/// Prompt Studio: prompt templates over a dataset's columns. Tests run on a masked sample (sensitive columns stay masked),
/// every answer is validated exactly as the pipeline step validates it, and two model connections can be compared on the
/// same rows. A tested prompt becomes an AI enrich (Prompt) step in a pipeline.
/// </summary>
public sealed class PromptStudioService(IPromptRepository repo, Platform.ProjectService projects, ISettingsStore settings, ISecretProtector secrets,
    ILlmChat chat, Code.NotebookService notebooks, Pipelines.PipelineAppService pipelines, AccessGuard guard, AuditWriter audit)
{
    public const int MaxTestRows = 20;
    private static readonly Regex NameRx = new("^[A-Za-z][A-Za-z0-9_]{0,40}$");

    public async Task<IReadOnlyList<PromptTemplate>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        return (await repo.ListAsync(ct)).Where(p => scope.Sees(p.ProjectId)).ToList();
    }

    public async Task<PromptTemplate> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var p = await repo.GetAsync(id, ct);
        if (p is null || !(await projects.ScopeAsync(ct)).CanOpen(p.ProjectId)) throw new NotFoundException("The prompt no longer exists.");
        return p;
    }

    public static StepDefinition ToStep(PromptTemplate p) => new()
    {
        Kind = StepKind.AiEnrich, AiTask = AiTask.Prompt, Name = $"AI prompt: {p.Name}", PromptTemplate = p.Template, PromptOutput = p.Output,
        AiLabels = p.Labels.ToList(), AiInstructions = string.IsNullOrWhiteSpace(p.Instructions) ? null : p.Instructions.Trim(), OutputColumn = p.OutputName.Trim(),
        AiProfileId = p.ProfileId, Columns = AiEnrichProtocol.Placeholders(p.Template).ToList(),
    };

    public async Task<PromptTemplate> SaveAsync(PromptTemplate input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        input.Name = Text.Clean(input.Name);
        input.OutputName = string.IsNullOrWhiteSpace(input.OutputName) ? "ai" : input.OutputName.Trim();
        input.Labels = input.Labels.Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var errors = new List<string>();
        if (input.Name.Length is 0 or > 100) errors.Add("Give the prompt a name (up to 100 characters).");
        if (input.ConnectionId == Guid.Empty || string.IsNullOrWhiteSpace(input.ObjectPath)) errors.Add("Choose the dataset the prompt reads.");
        if (!NameRx.IsMatch(input.OutputName)) errors.Add("The output name must start with a letter and use letters, digits or _.");
        errors.AddRange(AiEnrichProtocol.Validate(ToStep(input)).Select(Sentence));
        if (input.ProfileId is { } pid && !(await settings.GetAsync(ct)).LlmProfiles.Any(p => p.Id == pid)) errors.Add("The chosen model connection no longer exists.");
        if (errors.Count > 0) throw new ValidationException(errors.Distinct().ToList());
        var existing = await repo.GetAsync(input.Id, ct);
        if (existing is null && input.ProjectId is null) input.ProjectId = (await projects.ScopeAsync(ct)).Focus;
        await projects.RequireSaveAsync(existing?.ProjectId ?? input.ProjectId, input.ProjectId, ct);
        input.CreatedBy = existing?.CreatedBy ?? user.UserName;
        input.UpdatedBy = user.UserName;
        input.UpdatedAt = DateTimeOffset.UtcNow;
        await repo.SaveAsync(input, ct);
        await audit.WriteAsync(user.UserName, existing is null ? "prompt.create" : "prompt.update", input.Name, $"{input.Output} over {string.Join(", ", AiEnrichProtocol.Placeholders(input.Template))}", ct: ct);
        return input;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var p = await GetAsync(id, ct);
        await projects.RequireEditAsync(p.ProjectId, ct);
        await repo.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "prompt.delete", p.Name, "pipeline steps keep their copy", ct: ct);
    }

    /// <summary>Columns of the prompt's dataset (from the masked sample), for the editor's column chips.</summary>
    public async Task<IReadOnlyList<string>> ColumnsAsync(Guid connectionId, string objectPath, CancellationToken ct = default)
    {
        var (cols, _) = await notebooks.SampleAsync(new Notebook { ConnectionId = connectionId, ObjectPath = objectPath, SampleRows = 50 }, false, ct);
        return cols.Select(c => c.Name).ToList();
    }

    /// <summary>Runs the (unsaved) prompt on the first rows of a masked sample with one or two model connections.</summary>
    public async Task<PromptTestResult> TestAsync(PromptTemplate p, int rows, Guid? compareProfileId, bool compare, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var step = ToStep(p);
        var problems = AiEnrichProtocol.Validate(step);
        if (problems.Count > 0) throw new ValidationException(problems.Select(Sentence).ToList());
        rows = Math.Clamp(rows, 1, MaxTestRows);
        var (cols, data) = await notebooks.SampleAsync(new Notebook { ConnectionId = p.ConnectionId, ObjectPath = p.ObjectPath, SampleRows = 50 }, false, ct);
        var used = AiEnrichProtocol.Placeholders(p.Template).ToList();
        var missing = used.Where(u => !cols.Any(c => string.Equals(c.Name, u, StringComparison.OrdinalIgnoreCase))).ToList();
        if (missing.Count > 0) throw new ValidationException($"The prompt uses {string.Join(", ", missing.Select(m => "{{" + m + "}}"))}, which {(missing.Count == 1 ? "is not a column" : "are not columns")} of {p.ObjectPath}.");
        var idx = used.ToDictionary(u => u, u => cols.FindIndex(c => string.Equals(c.Name, u, StringComparison.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase);
        var sample = data.Take(rows).ToList();
        var inputs = sample.Select(r => (IReadOnlyList<string?>)used.Select(u => Show(r[idx[u]])).ToList()).ToList();
        var rendered = sample.Select(r => AiEnrichProtocol.Render(p.Template, c => idx.TryGetValue(c, out var i) ? r[i] : null)).ToList();
        var masked = inputs.Sum(r => r.Count(v => v?.Contains('•') == true));
        var s = await settings.GetAsync(ct);
        var a = await RunVariantAsync(step, LlmEndpoints.For(s, p.ProfileId, secrets), rendered, ct);
        PromptVariantResult? b = null;
        if (compare)
        {
            var stepB = ToStep(p); stepB.AiProfileId = compareProfileId;
            b = await RunVariantAsync(stepB, LlmEndpoints.For(s, compareProfileId, secrets), rendered, ct);
        }
        await audit.WriteAsync(user.UserName, "prompt.test", p.Name.Length > 0 ? p.Name : "(unsaved)", $"{rows} row(s); {a.Model}: {a.ValidCount} valid" + (b is null ? "" : $"; {b.Model}: {b.ValidCount} valid"), ct: ct);
        return new(used, inputs, rendered, AiEnrichProtocol.OutputColumns(step).Select(o => o.Name).SkipLast(1).ToList(), a, b, masked);
    }

    private async Task<PromptVariantResult> RunVariantAsync(StepDefinition step, LlmEndpoint endpoint, IReadOnlyList<string> rendered, CancellationToken ct)
    {
        var label = endpoint.Profile == "Default" ? endpoint.Model : $"{endpoint.Profile} · {endpoint.Model}";
        long approx = 0;
        var enricher = new LlmTextEnricher(async (system, user, token) =>
        {
            Interlocked.Add(ref approx, LlmGateway.Estimate(system) + LlmGateway.Estimate(user));
            string reply;
            using (LlmPurpose.Begin("prompt studio")) reply = await chat.CompleteAsync(endpoint, system, user, token);
            Interlocked.Add(ref approx, LlmGateway.Estimate(reply));
            return reply;
        }, endpoint.Model);
        var sw = Stopwatch.StartNew();
        var answers = new List<AiAnswer?>();
        string? error = null;
        try
        {
            var size = AiEnrichProtocol.BatchFor(step);
            for (var i = 0; i < rendered.Count; i += size)
                answers.AddRange(await enricher.EnrichAsync(step, rendered.Skip(i).Take(size).ToList(), ct));
        }
        catch (Exception ex) when (ex is Transformations.RunFailedException or ValidationException)
        {
            error = ex.Message;
            while (answers.Count < rendered.Count) answers.Add(null);
        }
        var outputs = answers.Select(a => (IReadOnlyList<string?>)AiEnrichProtocol.Values(step, a, endpoint.Model).SkipLast(1).Select(Show).ToList()).ToList();
        return new(label, outputs, answers.Select(a => a is not null).ToList(), answers.Count(a => a is not null), Math.Round(sw.Elapsed.TotalSeconds, 1), approx, error);
    }

    /// <summary>Appends the prompt as an AI enrich (Prompt) step to a pipeline and saves a new version.</summary>
    public async Task<Pipelines.SaveResult> AddToPipelineAsync(Guid promptId, Guid pipelineId, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var p = await GetAsync(promptId, ct);
        var pipeline = await pipelines.GetAsync(pipelineId, ct);
        var step = ToStep(p);
        pipeline.Steps.RemoveAll(s => s.Kind == StepKind.AiEnrich && s.Name == step.Name);
        pipeline.Steps.Add(step);
        var saved = await pipelines.SaveAsync(pipeline, ct);
        await audit.WriteAsync(user.UserName, "prompt.to-pipeline", p.Name, $"{pipeline.Name}, version {saved.Version}", ct: ct);
        return saved;
    }

    private static string? Show(object? v) => v switch
    {
        null => null,
        DateTime d => d.ToString(d.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    private static string Sentence(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..] + (s.EndsWith('.') ? "" : ".");
}
