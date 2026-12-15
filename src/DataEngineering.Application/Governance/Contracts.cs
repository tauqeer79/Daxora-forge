using DataEngineering.Application.Pipelines;
using DataEngineering.Compiler;
using DataEngineering.Domain;
using DataEngineering.Transformations.Steps;

namespace DataEngineering.Application.Governance;

/// <summary>One difference between a contract and a design's output. Breaking: a consumer reading the promised columns could fail or get wrong data.</summary>
public sealed record ContractDifference(string Column, string Change, bool Breaking)
{
    public override string ToString() => Change;
}

/// <summary>A pipeline's contract with how its saved design and its runs measure up to it.</summary>
public sealed record ContractView(DataContract? Contract, IReadOnlyList<ContractDifference> Differences, string? DesignError,
    DateTimeOffset? LastSuccessAt, bool? Fresh, bool CanEdit);

/// <summary>Compares the columns a contract promises with the columns a design produces. Pure and deterministic.</summary>
public static class ContractCheck
{
    public static List<ContractDifference> Compare(IReadOnlyList<ContractColumn> promised, IReadOnlyList<FlowColumn> output)
    {
        var diffs = new List<ContractDifference>();
        var outBy = output.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var p in promised)
        {
            if (!outBy.TryGetValue(p.Name, out var o)) { diffs.Add(new(p.Name, $"{p.Name} is no longer produced", true)); continue; }
            if (o.Type != p.Type)
            {
                var wider = Widens(p.Type, o.Type);
                diffs.Add(new(p.Name, wider ? $"{p.Name} widened from {p.Type} to {o.Type}" : $"{p.Name} changed type from {p.Type} to {o.Type}", !wider));
            }
            if (!p.Nullable && o.Nullable) diffs.Add(new(p.Name, $"{p.Name} was promised never empty but can now be empty", true));
            if (!string.Equals(p.Name, o.Name, StringComparison.Ordinal)) diffs.Add(new(p.Name, $"{p.Name} is now spelled {o.Name}", false));
        }
        var promisedNames = promised.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var o in output.Where(o => !promisedNames.Contains(o.Name)))
            diffs.Add(new(o.Name, $"new column {o.Name} ({o.Type})", false));
        return diffs;
    }

    /// <summary>True when every value of <paramref name="from"/> fits <paramref name="to"/> unchanged.</summary>
    public static bool Widens(ColumnType from, ColumnType to)
    {
        static int Digits(ColumnType t) => (t.Precision ?? 18) - (t.Scale ?? 2);
        if (from.Type == to.Type)
            return from.Type switch
            {
                CanonicalType.String => to.Length is null or <= 0 || from.Length is > 0 && to.Length >= from.Length,
                CanonicalType.Decimal => Digits(to) >= Digits(from) && (to.Scale ?? 2) >= (from.Scale ?? 2),
                _ => true,
            };
        return (from.Type, to.Type) switch
        {
            (CanonicalType.Int32, CanonicalType.Int64) => true,
            (CanonicalType.Int32, CanonicalType.Double) => true,
            (CanonicalType.Int32, CanonicalType.Decimal) => Digits(to) >= 10,
            (CanonicalType.Int64, CanonicalType.Decimal) => Digits(to) >= 19,
            (CanonicalType.Date, CanonicalType.DateTime) => true,
            _ => false,
        };
    }

    /// <summary>Contract columns for an output, keeping the descriptions (and never-empty promises still kept) of an earlier version.</summary>
    public static List<ContractColumn> From(IReadOnlyList<FlowColumn> output, IReadOnlyList<ContractColumn>? earlier = null)
    {
        var before = (earlier ?? []).GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        return output.Select(o =>
        {
            before.TryGetValue(o.Name, out var b);
            return new ContractColumn { Name = o.Name, Type = o.Type, Nullable = o.Nullable || b is { Nullable: true }, Description = b?.Description ?? "" };
        }).ToList();
    }

    /// <summary>The save-time message for a design that breaks an active contract, or null.</summary>
    public static string? Refusal(DataContract contract, IReadOnlyList<FlowColumn> output)
    {
        if (contract.Status != ContractStatus.Active) return null;
        var breaking = Compare(contract.Columns, output).Where(d => d.Breaking).ToList();
        if (breaking.Count == 0) return null;
        var readers = contract.Consumers.Count == 0 ? "" : $", read by {string.Join(", ", contract.Consumers)}";
        return $"This change breaks data contract version {contract.Version} (owner {(contract.Owner.Length > 0 ? contract.Owner : "not set")}{readers}): "
               + string.Join("; ", breaking) + ". Undo the change, or publish a new contract version in the Data contract section first.";
    }
}

/// <summary>
/// Data contracts on pipeline outputs: create one from the saved design, describe it, activate it (a pipeline save that
/// breaks an active contract is refused in <see cref="PipelineAppService.SaveAsync"/>), and publish new versions with a
/// note when the output has to change. Every change is audited.
/// </summary>
public sealed class ContractService(IDataContractRepository contracts, IPipelineRepository pipelineStore, IRunRepository runs,
    PipelineAppService pipelines, AccessGuard guard, AuditWriter audit)
{
    public async Task<ContractView> GetAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var p = await pipelines.GetAsync(pipelineId, ct);   // view permission and project scope
        var canEdit = await pipelines.CanEditAsync(pipelineId, ct) && (await guard.CurrentAsync(ct)) is { } u && RolePermissions.Has(u.Role, Permission.ManageCatalog);
        var c = await contracts.ForPipelineAsync(pipelineId, ct);
        if (c is null) return new(null, [], null, null, null, canEdit);
        var flow = PipelineCompiler.Flow(p, "source", o => o.ObjectPath);
        var diffs = flow.Ok ? ContractCheck.Compare(c.Columns, flow.Final) : [];
        var last = (await runs.QueryAsync(new RunQuery { PipelineId = pipelineId, Statuses = [RunStatus.Succeeded], Take = 1 }, ct)).FirstOrDefault();
        bool? fresh = c.FreshnessHours is { } h && h > 0 ? last?.EndedAt is { } end && DateTimeOffset.UtcNow - end <= TimeSpan.FromHours(h) : null;
        return new(c, diffs, flow.Ok ? null : string.Join(" ", flow.Errors), last?.EndedAt, fresh, canEdit);
    }

    /// <summary>How a design (for example the unsaved one on screen) compares with the pipeline's contract.</summary>
    public async Task<IReadOnlyList<ContractDifference>> CompareAsync(Guid pipelineId, PipelineDefinition design, CancellationToken ct = default)
    {
        await pipelines.GetAsync(pipelineId, ct);
        var c = await contracts.ForPipelineAsync(pipelineId, ct) ?? throw new NotFoundException("This pipeline has no data contract.");
        var flow = PipelineCompiler.Flow(design, "source", o => o.ObjectPath);
        if (!flow.Ok) throw new ValidationException(flow.Errors);
        return ContractCheck.Compare(c.Columns, flow.Final);
    }

    /// <summary>A draft contract describing the saved design's output as it is today.</summary>
    public async Task<DataContract> CreateAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var (user, p) = await RequireEditAsync(pipelineId, ct);
        if (await contracts.ForPipelineAsync(pipelineId, ct) is not null) throw new ValidationException("This pipeline already has a data contract.");
        var flow = PipelineCompiler.Flow(p, "source", o => o.ObjectPath);
        if (!flow.Ok) throw new ValidationException(flow.Errors);
        var c = new DataContract
        {
            PipelineId = p.Id, PipelineName = p.Name, ProjectId = p.ProjectId, Owner = user.UserName, Columns = ContractCheck.From(flow.Final),
            UpdatedBy = user.UserName,
            ChangeLog = [new ContractChange { Version = 1, By = user.UserName, Note = "Drafted from the saved design.", Changes = [$"{flow.Final.Count} column(s)"] }],
        };
        await contracts.SaveAsync(c, ct);
        await audit.WriteAsync(user.UserName, "contract.create", p.Name, $"version 1, {c.Columns.Count} columns", ct: ct);
        return c;
    }

    /// <summary>Owner, description, consumers, freshness and column descriptions. Columns, types and promises change only through <see cref="ReviseAsync"/>.</summary>
    public async Task<DataContract> SaveDetailsAsync(DataContract edited, CancellationToken ct = default)
    {
        var (user, _) = await RequireEditAsync(edited.PipelineId, ct);
        var c = await contracts.ForPipelineAsync(edited.PipelineId, ct) ?? throw new NotFoundException("This pipeline has no data contract.");
        if (edited.FreshnessHours is < 0) throw new ValidationException("Freshness must be a positive number of hours, or blank.");
        c.Owner = edited.Owner.Trim();
        c.Description = edited.Description.Trim();
        c.Consumers = edited.Consumers.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        c.FreshnessHours = edited.FreshnessHours is > 0 ? edited.FreshnessHours : null;
        foreach (var col in c.Columns)
            if (edited.Columns.FirstOrDefault(e => string.Equals(e.Name, col.Name, StringComparison.OrdinalIgnoreCase)) is { } e) col.Description = e.Description.Trim();
        // A draft can also tighten a promise (never empty) before it is enforced.
        if (c.Status == ContractStatus.Draft)
            foreach (var col in c.Columns)
                if (edited.Columns.FirstOrDefault(e => string.Equals(e.Name, col.Name, StringComparison.OrdinalIgnoreCase)) is { } e) col.Nullable = e.Nullable;
        c.UpdatedBy = user.UserName; c.UpdatedAt = DateTimeOffset.UtcNow;
        await contracts.SaveAsync(c, ct);
        await audit.WriteAsync(user.UserName, "contract.update", c.PipelineName, $"owner {c.Owner}; consumers {string.Join(", ", c.Consumers)}", ct: ct);
        return c;
    }

    /// <summary>Starts enforcing a draft. The saved design must already satisfy it.</summary>
    public async Task<DataContract> ActivateAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var (user, p) = await RequireEditAsync(pipelineId, ct);
        var c = await contracts.ForPipelineAsync(pipelineId, ct) ?? throw new NotFoundException("This pipeline has no data contract.");
        if (c.Status == ContractStatus.Active) return c;
        if (c.Owner.Length == 0) throw new ValidationException("Name an owner before activating the contract.");
        var flow = PipelineCompiler.Flow(p, "source", o => o.ObjectPath);
        if (!flow.Ok) throw new ValidationException(flow.Errors);
        var breaking = ContractCheck.Compare(c.Columns, flow.Final).Where(d => d.Breaking).ToList();
        if (breaking.Count > 0) throw new ValidationException($"The saved design does not meet the contract: {string.Join("; ", breaking)}.");
        c.Status = ContractStatus.Active;
        c.ChangeLog.Add(new ContractChange { Version = c.Version, By = user.UserName, Note = "Activated: saves that break it are refused." });
        c.UpdatedBy = user.UserName; c.UpdatedAt = DateTimeOffset.UtcNow;
        await contracts.SaveAsync(c, ct);
        await audit.WriteAsync(user.UserName, "contract.activate", p.Name, $"version {c.Version}", ct: ct);
        return c;
    }

    public async Task<DataContract> RetireAsync(Guid pipelineId, string note, CancellationToken ct = default)
    {
        var (user, p) = await RequireEditAsync(pipelineId, ct);
        if (string.IsNullOrWhiteSpace(note)) throw new ValidationException("Say why the contract is retired; consumers read the change log.");
        var c = await contracts.ForPipelineAsync(pipelineId, ct) ?? throw new NotFoundException("This pipeline has no data contract.");
        c.Status = ContractStatus.Retired;
        c.ChangeLog.Add(new ContractChange { Version = c.Version, By = user.UserName, Note = "Retired: " + note.Trim() });
        c.UpdatedBy = user.UserName; c.UpdatedAt = DateTimeOffset.UtcNow;
        await contracts.SaveAsync(c, ct);
        await audit.WriteAsync(user.UserName, "contract.retire", p.Name, note.Trim(), ct: ct);
        return c;
    }

    /// <summary>A draft or retired contract can be deleted; an active one is retired first, so its consumers see why.</summary>
    public async Task DeleteAsync(Guid pipelineId, CancellationToken ct = default)
    {
        var (user, p) = await RequireEditAsync(pipelineId, ct);
        var c = await contracts.ForPipelineAsync(pipelineId, ct) ?? throw new NotFoundException("This pipeline has no data contract.");
        if (c.Status == ContractStatus.Active) throw new ValidationException("Retire the contract before deleting it.");
        await contracts.DeleteAsync(c.Id, ct);
        await audit.WriteAsync(user.UserName, "contract.delete", p.Name, $"version {c.Version}", ct: ct);
    }

    /// <summary>
    /// Publishes the next contract version matching <paramref name="design"/> (normally the unsaved design on screen), with a
    /// note for the consumers. Breaking changes are recorded as such. The pipeline itself is not saved here.
    /// </summary>
    public async Task<DataContract> ReviseAsync(Guid pipelineId, PipelineDefinition design, string note, CancellationToken ct = default)
    {
        var (user, p) = await RequireEditAsync(pipelineId, ct);
        if (string.IsNullOrWhiteSpace(note)) throw new ValidationException("Describe the change for the consumers; it goes into the change log.");
        if (design.Id != pipelineId) throw new ValidationException("The design belongs to another pipeline.");
        var c = await contracts.ForPipelineAsync(pipelineId, ct) ?? throw new NotFoundException("This pipeline has no data contract.");
        if (c.Status == ContractStatus.Retired) throw new ValidationException("The contract is retired.");
        var flow = PipelineCompiler.Flow(design, "source", o => o.ObjectPath);
        if (!flow.Ok) throw new ValidationException(flow.Errors);
        var diffs = ContractCheck.Compare(c.Columns, flow.Final);
        if (diffs.Count == 0) throw new ValidationException("The design produces exactly the promised columns; there is nothing to publish.");
        c.Version++;
        c.Columns = ContractCheck.From(flow.Final, c.Columns);
        c.ChangeLog.Add(new ContractChange { Version = c.Version, By = user.UserName, Note = note.Trim(), Breaking = diffs.Any(d => d.Breaking), Changes = diffs.Select(d => d.Change).ToList() });
        c.PipelineName = p.Name;
        c.UpdatedBy = user.UserName; c.UpdatedAt = DateTimeOffset.UtcNow;
        await contracts.SaveAsync(c, ct);
        await audit.WriteAsync(user.UserName, "contract.revise", p.Name, $"version {c.Version}{(diffs.Any(d => d.Breaking) ? " (breaking)" : "")}: {string.Join("; ", diffs)}", ct: ct);
        return c;
    }

    private async Task<(AppUser User, PipelineDefinition Pipeline)> RequireEditAsync(Guid pipelineId, CancellationToken ct)
    {
        var user = await guard.RequireAsync(Permission.ManageCatalog, ct);
        var p = await pipelines.GetAsync(pipelineId, ct);
        if (!await pipelines.CanEditAsync(pipelineId, ct))
            throw new AccessDeniedException($"Only the owner ({p.OwnerName}), an editor of its project or an administrator can change the contract of '{p.Name}'.");
        return (user, p);
    }
}
