using DataEngineering.Application.Connections;
using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Modeling;

public sealed class WarehouseVersionService(IProfileJobStore jobs, ProfileJobs publicationJobs, ModelAppService models,
    ConnectionAppService connections, IConnectionRepository destinations, IConnectorRegistry connectors, AccessGuard access,
    IAuditLog audit)
{
    private async Task<(ProfileJob Job, IWarehouseVersionCatalog Catalog, ConnectorContext Context)> ResolveAsync(Guid id, CancellationToken ct)
    {
        var receipt = await publicationJobs.PublicationAsync(id, ct);
        await models.GetAsync(receipt.ModelId, ct);
        var job = await jobs.GetAsync(id, ct) ?? throw new NotFoundException("Publication unavailable.");
        var view = await connections.GetAsync(job.TargetConnectionId, ct);
        var destination = await destinations.GetAsync(job.TargetConnectionId, ct) ?? throw new NotFoundException("Destination unavailable.");
        if (!view.CanWrite || destination.IsDisabled || receipt.ReleaseSchema is null || connectors.Get(destination.ConnectorKey) is not IWarehouseVersionCatalog catalog)
            throw new ValidationException("A versioned publication on an enabled warehouse destination is required.");
        return (job, catalog, connections.BuildContext(destination, TimeSpan.FromMinutes(2)));
    }

    public async Task<IReadOnlyList<WarehouseVersionInfo>> ListAsync(Guid id, CancellationToken ct)
    {
        var (job, catalog, context) = await ResolveAsync(id, ct);
        return await catalog.VersionsAsync(context, job.TargetSchema, job.Publication!.ModelId, ct);
    }

    public async Task<WarehouseRetentionPolicy> RetentionAsync(Guid id, CancellationToken ct)
    {
        var (job, catalog, context) = await ResolveAsync(id, ct);
        return await catalog.RetentionAsync(context, job.TargetSchema, job.Publication!.ModelId, ct);
    }

    public async Task SetRetentionAsync(Guid id, WarehouseRetentionPolicy policy, CancellationToken ct)
    {
        var user = await access.RequireAsync(Permission.ManageSettings, ct);
        await access.RequireAsync(Permission.DeployPipelines, ct);
        var (job, catalog, context) = await ResolveAsync(id, ct);
        if (job.OwnerId != user.Id) throw new AccessDeniedException("Only the publication owner may change retention.");
        await catalog.SetRetentionAsync(context, job.TargetSchema, job.Publication!.ModelId, policy, ct);
        await audit.WriteAsync(new AuditEntry { Actor=user.UserName, Action="warehouse.retention", Target=job.TargetSchema,
            Details=$"Enabled={policy.Enabled}; keep {policy.KeepVersions} versions for at least {policy.MinimumAgeDays} days." }, ct);
    }

    public async Task RetireAsync(Guid target, Guid expectedActive, CancellationToken ct)
    {
        var user = await access.RequireAsync(Permission.ManageSettings, ct);
        await access.RequireAsync(Permission.DeployPipelines, ct);
        var (job, catalog, context) = await ResolveAsync(target, ct);
        if (job.OwnerId != user.Id) throw new AccessDeniedException("Only the publication owner may retire a retained snapshot.");
        await catalog.RetireAsync(context, job.TargetSchema, job.Publication!.ModelId, target, expectedActive, ct);
        await audit.WriteAsync(new AuditEntry { Actor=user.UserName, Action="warehouse.retire", Target=job.TargetSchema,
            Details=$"Retired the physical snapshot {target}. The receipt and staging data were retained.", CorrelationId=target.ToString("N") }, ct);
    }

    public async Task RestoreAsync(Guid target, Guid expectedActive, CancellationToken ct)
    {
        var user = await access.RequireAsync(Permission.DeployPipelines, ct);
        await access.RequireAsync(Permission.ManagePipelines, ct);
        var (job, catalog, context) = await ResolveAsync(target, ct);
        if (job.OwnerId != user.Id) throw new AccessDeniedException("Only the publication owner may restore this warehouse.");
        await catalog.RestoreAsync(context, job.TargetSchema, job.Publication!.ModelId, target, expectedActive, ct);
        await audit.WriteAsync(new AuditEntry { Actor = user.UserName, Action = "warehouse.restore", Target = job.TargetSchema,
            Details = $"Restored publication {target} from {expectedActive}.", CorrelationId = target.ToString("N") }, ct);
    }
}
