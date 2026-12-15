using DataEngineering.Domain;

namespace DataEngineering.Application.Governance;

public enum OutputHealth { Healthy, Warning, Problem }

/// <summary>One output of a data product as it stands now: its contract, its last run and whether its promises hold.</summary>
public sealed record ProductOutput(Guid PipelineId, string Pipeline, string Destination, ContractStatus? Contract, int? ContractVersion,
    RunStatus? LastStatus, DateTimeOffset? LastRunAt, DateTimeOffset? LastSuccessAt, long? RowsWritten, int FailedChecks, OutputHealth Health, IReadOnlyList<string> Reasons);

public sealed record ProductView(DataProduct Product, IReadOnlyList<ProductOutput> Outputs, bool CanEdit)
{
    public OutputHealth Health => Outputs.Count == 0 ? OutputHealth.Warning : Outputs.Max(o => o.Health);
}

/// <summary>
/// Data products: an owned, versioned set of pipeline outputs offered to consumers as one unit. Health comes from each
/// output's contract and its recorded runs, never from estimates. Publishing requires an active contract on every output.
/// </summary>
public sealed class DataProductService(IDataProductRepository products, IDataContractRepository contracts, IPipelineRepository pipelines,
    IRunRepository runs, IConnectionRepository connections, Platform.ProjectService projects, AccessGuard guard, AuditWriter audit)
{
    public async Task<IReadOnlyList<ProductView>> ListAsync(CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        var list = new List<ProductView>();
        foreach (var p in (await products.ListAsync(ct)).Where(p => scope.Sees(p.ProjectId)))
            list.Add(await ViewAsync(p, scope, ct));
        return list;
    }

    public async Task<ProductView> GetAsync(Guid id, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        var scope = await projects.ScopeAsync(ct);
        var p = await products.GetAsync(id, ct);
        if (p is null || !scope.CanOpen(p.ProjectId)) throw new NotFoundException("The data product no longer exists or is in a project you are not a member of.");
        return await ViewAsync(p, scope, ct);
    }

    /// <summary>Creates or updates the description, owner, outputs, consumers and tags. Versions change only by publishing.</summary>
    public async Task<DataProduct> SaveAsync(DataProduct input, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManageCatalog, ct);
        var scope = await projects.ScopeAsync(ct);
        var existing = await products.GetAsync(input.Id, ct);
        if (existing is not null && !scope.CanEdit(existing.ProjectId)) throw new AccessDeniedException("Only an editor of the product's project or an administrator can change it.");
        var errors = new List<string>();
        var name = input.Name.Trim();
        if (name.Length == 0) errors.Add("Name the data product.");
        if ((await products.ListAsync(ct)).Any(p => p.Id != input.Id && string.Equals(p.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            errors.Add($"Another data product is already named '{name}'.");
        if (input.Owner.Trim().Length == 0) errors.Add("Name the owner who answers for the product.");
        var ids = input.PipelineIds.Distinct().ToList();
        if (ids.Count == 0) errors.Add("Add at least one pipeline output.");
        foreach (var id in ids)
        {
            var pl = await pipelines.GetAsync(id, ct);
            if (pl is null || !scope.CanOpen(pl.ProjectId)) errors.Add("An output pipeline no longer exists or is in a project you are not a member of.");
        }
        if (errors.Count > 0) throw new ValidationException(errors);
        var p = existing ?? new DataProduct { Id = input.Id, ProjectId = input.ProjectId ?? scope.Focus };
        if (existing is null && !scope.CanEdit(p.ProjectId)) throw new AccessDeniedException("You can create data products only in projects you can edit.");
        p.Name = name; p.Description = input.Description.Trim(); p.Domain = input.Domain.Trim(); p.Owner = input.Owner.Trim();
        p.PipelineIds = ids;
        p.Consumers = Clean(input.Consumers); p.Tags = Clean(input.Tags);
        p.UpdatedBy = user.UserName; p.UpdatedAt = DateTimeOffset.UtcNow;
        await products.SaveAsync(p, ct);
        await audit.WriteAsync(user.UserName, existing is null ? "product.create" : "product.update", p.Name, $"{ids.Count} output(s); owner {p.Owner}", ct: ct);
        return p;
    }

    /// <summary>Publishes the next version. Every output needs an active data contract; the version records each contract version.</summary>
    public async Task<DataProduct> PublishAsync(Guid id, string note, CancellationToken ct = default)
    {
        var (user, p) = await RequireEditAsync(id, ct);
        if (string.IsNullOrWhiteSpace(note)) throw new ValidationException("Describe the version for the consumers; it goes into the change log.");
        if (p.Status == ProductStatus.Retired) throw new ValidationException("The product is retired.");
        var outputs = new List<string>();
        var errors = new List<string>();
        foreach (var pid in p.PipelineIds)
        {
            var pl = await pipelines.GetAsync(pid, ct);
            var c = await contracts.ForPipelineAsync(pid, ct);
            if (pl is null) errors.Add("An output pipeline was deleted; remove it from the product.");
            else if (c is not { Status: ContractStatus.Active }) errors.Add($"'{pl.Name}' has no active data contract. A product's outputs are defined by their contracts.");
            else outputs.Add($"{pl.Name} (contract v{c.Version})");
        }
        if (errors.Count > 0) throw new ValidationException(errors);
        p.Version++;
        p.Status = ProductStatus.Published;
        p.ChangeLog.Add(new ProductChange { Version = p.Version, By = user.UserName, Note = note.Trim(), Outputs = outputs });
        p.UpdatedBy = user.UserName; p.UpdatedAt = DateTimeOffset.UtcNow;
        await products.SaveAsync(p, ct);
        await audit.WriteAsync(user.UserName, "product.publish", p.Name, $"version {p.Version}: {string.Join(", ", outputs)}", ct: ct);
        return p;
    }

    public async Task<DataProduct> RetireAsync(Guid id, string note, CancellationToken ct = default)
    {
        var (user, p) = await RequireEditAsync(id, ct);
        if (string.IsNullOrWhiteSpace(note)) throw new ValidationException("Say why the product is retired; consumers read the change log.");
        p.Status = ProductStatus.Retired;
        p.ChangeLog.Add(new ProductChange { Version = p.Version, By = user.UserName, Note = "Retired: " + note.Trim() });
        p.UpdatedBy = user.UserName; p.UpdatedAt = DateTimeOffset.UtcNow;
        await products.SaveAsync(p, ct);
        await audit.WriteAsync(user.UserName, "product.retire", p.Name, note.Trim(), ct: ct);
        return p;
    }

    /// <summary>Only a draft (never published) or retired product can be deleted.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var (user, p) = await RequireEditAsync(id, ct);
        if (p.Status == ProductStatus.Published) throw new ValidationException("Retire the product before deleting it, so its consumers can see why.");
        await products.DeleteAsync(id, ct);
        await audit.WriteAsync(user.UserName, "product.delete", p.Name, $"version {p.Version}", ct: ct);
    }

    private async Task<(AppUser, DataProduct)> RequireEditAsync(Guid id, CancellationToken ct)
    {
        var user = await guard.RequireAsync(Permission.ManageCatalog, ct);
        var scope = await projects.ScopeAsync(ct);
        var p = await products.GetAsync(id, ct);
        if (p is null || !scope.CanOpen(p.ProjectId)) throw new NotFoundException("The data product no longer exists or is in a project you are not a member of.");
        if (!scope.CanEdit(p.ProjectId)) throw new AccessDeniedException("Only an editor of the product's project or an administrator can change it.");
        return (user, p);
    }

    private async Task<ProductView> ViewAsync(DataProduct p, Platform.ProjectScope scope, CancellationToken ct)
    {
        var outputs = new List<ProductOutput>();
        foreach (var pid in p.PipelineIds)
        {
            var pl = await pipelines.GetAsync(pid, ct);
            if (pl is null || !scope.CanOpen(pl.ProjectId))
            {
                outputs.Add(new(pid, "(deleted or not visible)", "", null, null, null, null, null, null, 0, OutputHealth.Problem, ["The pipeline no longer exists or is in a project you are not a member of."]));
                continue;
            }
            var c = await contracts.ForPipelineAsync(pid, ct);
            var recent = await runs.QueryAsync(new RunQuery { PipelineId = pid, FinishedOnly = true, Take = 1 }, ct);
            var last = recent.FirstOrDefault();
            var success = last?.Status == RunStatus.Succeeded ? last : (await runs.QueryAsync(new RunQuery { PipelineId = pid, Statuses = [RunStatus.Succeeded], Take = 1 }, ct)).FirstOrDefault();
            var failedChecks = last?.Quality.Count(q => !q.Passed) ?? 0;
            var reasons = new List<string>();
            var health = OutputHealth.Healthy;
            void Flag(OutputHealth h, string why) { reasons.Add(why); if (h > health) health = h; }
            if (c is null) Flag(OutputHealth.Warning, "No data contract.");
            else if (c.Status != ContractStatus.Active) Flag(OutputHealth.Warning, $"The data contract is {c.Status.ToString().ToLowerInvariant()}, not active.");
            if (pl.IsDisabled) Flag(OutputHealth.Problem, "The pipeline is disabled.");
            if (last is null) Flag(OutputHealth.Warning, "Never run.");
            else if (last.Status != RunStatus.Succeeded) Flag(OutputHealth.Problem, $"The last run {last.Status.ToString().ToLowerInvariant()}{(last.Error.Length > 0 ? ": " + Short(last.Error) : ".")}");
            if (failedChecks > 0) Flag(OutputHealth.Warning, $"{failedChecks} quality check(s) did not pass in the last run.");
            if (c is { Status: ContractStatus.Active, FreshnessHours: > 0 } && (success?.EndedAt is not { } end || DateTimeOffset.UtcNow - end > TimeSpan.FromHours(c.FreshnessHours!.Value)))
                Flag(OutputHealth.Problem, $"Not refreshed within the promised {c.FreshnessHours:0.##} h.");
            var target = await connections.GetAsync(pl.Target.ConnectionId, ct);
            var destination = $"{target?.Name ?? "?"} · {(string.IsNullOrEmpty(pl.Target.Schema) ? "" : pl.Target.Schema + ".")}{pl.Target.Table}";
            outputs.Add(new(pid, pl.Name, destination, c?.Status, c?.Version, last?.Status, last?.EndedAt, success?.EndedAt, success?.RowsWritten, failedChecks, health, reasons));
        }
        return new(p, outputs, scope.CanEdit(p.ProjectId) && (await guard.CurrentAsync(ct)) is { } u && RolePermissions.Has(u.Role, Permission.ManageCatalog));
    }

    private static string Short(string s) => s.Length > 160 ? s[..160] + "…" : s;
    private static List<string> Clean(IEnumerable<string> xs) => xs.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
