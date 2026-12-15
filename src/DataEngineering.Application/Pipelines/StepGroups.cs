using System.Text.Json;
using DataEngineering.Domain;

namespace DataEngineering.Application.Pipelines;

/// <summary>Where a step group is used: the pipeline, the group version its copy came from, and whether it can update.</summary>
public sealed record StepGroupUsage(Guid PipelineId, string PipelineName, int UsedVersion, bool Outdated, bool CanEdit);

/// <summary>Result of updating one pipeline to the latest version of a group.</summary>
public sealed record StepGroupUpdate(Guid PipelineId, string PipelineName, bool Ok, string Message);

/// <summary>
/// Reusable step groups (Alteryx-style macros). A group is a named list of steps. Inserting it copies the steps into a
/// pipeline tagged with the group id and version. Saving new steps into a group raises its version; "update pipelines"
/// then swaps each pipeline's copy for the new steps and saves it through the normal pipeline save (validation, compile,
/// versioning), so a pipeline that no longer fits is reported, not broken.
/// </summary>
public sealed class StepGroupService(IStepGroupRepository repo, PipelineAppService pipelines, Operations.DeploymentAppService deployments, Platform.ProjectService projects, AccessGuard guard, AuditWriter audit)
{
    public const int MaxSteps = 100;

    public async Task<IReadOnlyList<StepGroup>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        return (await repo.ListAsync(ct)).Where(g => scope.Sees(g.ProjectId, sharedAlwaysListed: true)).ToList();
    }

    public async Task<StepGroup> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var g = await repo.GetAsync(id, ct);
        if (g is null || !(await projects.ScopeAsync(ct)).CanOpen(g.ProjectId)) throw new NotFoundException("The step group no longer exists.");
        return g;
    }

    /// <summary>Creates a group (id not stored yet) or updates one. Changing the steps raises the version.</summary>
    public async Task<StepGroup> SaveAsync(StepGroup input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        input.Name = Text.Clean(input.Name);
        input.Description = (input.Description ?? "").Trim();
        if (input.Name.Length is 0 or > 120) throw new ValidationException("Give the step group a name (up to 120 characters).");
        if (input.Steps.Count == 0) throw new ValidationException("A step group needs at least one step.");
        if (input.Steps.Count > MaxSteps) throw new ValidationException($"A step group can have at most {MaxSteps} steps.");
        if (input.Steps.Any(s => s.Kind == StepKind.Score)) throw new ValidationException("Model scoring steps are tied to one model version and cannot go in a step group.");
        var existing = await repo.GetAsync(input.Id, ct);
        var all = await repo.ListAsync(ct);
        if (all.Any(g => g.Id != input.Id && string.Equals(g.Name, input.Name, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException($"A step group named '{input.Name}' already exists.");
        if (existing is null && input.ProjectId is null) input.ProjectId = (await projects.ScopeAsync(ct)).Focus;
        await projects.RequireSaveAsync(existing?.ProjectId ?? input.ProjectId, input.ProjectId, ct);
        // Stored steps are clean templates: no group tags of their own, fresh ids.
        input.Steps = Clone(input.Steps).Select(s => { s.Id = Guid.NewGuid(); s.GroupId = null; s.GroupVersion = null; return s; }).ToList();
        var changed = existing is null || Signature(existing.Steps) != Signature(input.Steps);
        input.Version = existing is null ? 1 : existing.Version + (changed ? 1 : 0);
        input.CreatedBy = existing?.CreatedBy ?? user.UserName;
        input.UpdatedBy = user.UserName;
        input.UpdatedAt = DateTimeOffset.UtcNow;
        await repo.SaveAsync(input, ct);
        await audit.WriteAsync(user.UserName, existing is null ? "stepgroup.create" : "stepgroup.update", input.Name, $"v{input.Version}, {input.Steps.Count} step(s)", ct: ct);
        return input;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var g = await GetAsync(id, ct);
        await projects.RequireEditAsync(g.ProjectId, ct);
        await repo.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "stepgroup.delete", g.Name, "pipelines keep their copies of the steps", ct: ct);
    }

    /// <summary>Copies of the group's steps, ready to insert into a pipeline (new ids, tagged with the group and version).</summary>
    public static List<StepDefinition> Instantiate(StepGroup g) =>
        Clone(g.Steps).Select(s => { s.Id = Guid.NewGuid(); s.GroupId = g.Id; s.GroupVersion = g.Version; return s; }).ToList();

    public async Task<IReadOnlyList<StepGroupUsage>> UsagesAsync(Guid groupId, CancellationToken ct = default)
    {
        var g = await GetAsync(groupId, ct);
        return (await pipelines.ListAsync(ct))
            .Where(p => p.Pipeline.Steps.Any(s => s.GroupId == groupId))
            .Select(p =>
            {
                var used = p.Pipeline.Steps.Where(s => s.GroupId == groupId).Min(s => s.GroupVersion ?? 0);
                return new StepGroupUsage(p.Pipeline.Id, p.Pipeline.Name, used, used < g.Version, p.CanEdit);
            })
            .OrderBy(u => u.PipelineName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Replaces every copy of the group in a pipeline's steps (each contiguous run of its steps) with the latest steps.</summary>
    public static List<StepDefinition> Replace(IReadOnlyList<StepDefinition> steps, StepGroup g)
    {
        var result = new List<StepDefinition>();
        for (var i = 0; i < steps.Count; i++)
        {
            if (steps[i].GroupId != g.Id) { result.Add(steps[i]); continue; }
            while (i + 1 < steps.Count && steps[i + 1].GroupId == g.Id) i++;
            result.AddRange(Instantiate(g));
        }
        return result;
    }

    /// <summary>Brings every pipeline (or the chosen ones) that uses an older version of the group up to date.</summary>
    public async Task<IReadOnlyList<StepGroupUpdate>> UpdatePipelinesAsync(Guid groupId, IReadOnlyCollection<Guid>? only = null, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        var g = await GetAsync(groupId, ct);
        var results = new List<StepGroupUpdate>();
        foreach (var u in await UsagesAsync(groupId, ct))
        {
            if (!u.Outdated || (only is not null && !only.Contains(u.PipelineId))) continue;
            if (!u.CanEdit) { results.Add(new(u.PipelineId, u.PipelineName, false, "You cannot edit this pipeline.")); continue; }
            try
            {
                var p = await pipelines.GetAsync(u.PipelineId, ct);
                p.Steps = Replace(p.Steps, g);
                var saved = await pipelines.SaveAsync(p, ct);
                var live = await deployments.AutoDeployAsync(saved, $"step group '{g.Name}' updated to v{g.Version} (Development)", ct);
                results.Add(new(u.PipelineId, u.PipelineName, true, $"Updated to v{g.Version} (pipeline version {saved.Version}{(live ? ", now live" : "")})."));
            }
            catch (Exception ex) when (ex is ValidationException or AccessDeniedException or NotFoundException)
            {
                results.Add(new(u.PipelineId, u.PipelineName, false, ex.Message));
            }
        }
        await audit.WriteAsync(user.UserName, "stepgroup.propagate", g.Name, $"v{g.Version}: {results.Count(r => r.Ok)} updated, {results.Count(r => !r.Ok)} failed", ct: ct);
        return results;
    }

    private static List<StepDefinition> Clone(IEnumerable<StepDefinition> steps) =>
        JsonSerializer.Deserialize<List<StepDefinition>>(JsonSerializer.Serialize(steps.ToList()))!;

    /// <summary>Compares steps by content (ignoring ids and group tags).</summary>
    private static string Signature(IEnumerable<StepDefinition> steps) =>
        JsonSerializer.Serialize(Clone(steps).Select(s => { s.Id = Guid.Empty; s.GroupId = null; s.GroupVersion = null; return s; }).ToList());
}
