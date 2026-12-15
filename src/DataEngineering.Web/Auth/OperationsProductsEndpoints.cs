using DataEngineering.Application;
using DataEngineering.Application.Governance;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record ProductNote(string Note);

    private static void MapProducts(RouteGroupBuilder ops)
    {
        ops.MapGet("/products", async (DataProductService service, PipelineAppService pipelines, HttpContext http, CancellationToken ct) =>
        {
            var all = await service.ListAsync(ct);
            return new { CanCreate = http.User.Can(Permission.ManageCatalog),
                Pipelines = (await pipelines.ListAsync(ct)).Select(v => new { v.Pipeline.Id, v.Pipeline.Name }),
                Items = all.Select(v => new { v.Product.Id, v.Product.Name, v.Product.Owner, v.Product.Domain, v.Product.Description, v.Product.Version,
                    Status = v.Product.Status.ToString(), Health = v.Health.ToString(), Outputs = v.Outputs.Count }) };
        });
        ops.MapGet("/products/{id:guid}", async (Guid id, DataProductService service, CancellationToken ct) =>
        {
            var v = await service.GetAsync(id, ct);
            var p = v.Product;
            return new { p.Id, p.Name, p.Description, p.Domain, p.Owner, p.Consumers, p.Tags, p.Version, Status = p.Status.ToString(),
                PipelineIds = v.Outputs.Select(o => o.PipelineId), p.ChangeLog, v.CanEdit,
                Outputs = v.Outputs.Select(o => new { o.PipelineId, o.Pipeline, o.Destination, Contract = o.Contract?.ToString(),
                    o.ContractVersion, LastStatus = o.LastStatus?.ToString(), o.LastRunAt, o.LastSuccessAt, o.RowsWritten, Health = o.Health.ToString(), o.Reasons }) };
        });
        ops.MapPost("/products", async (DataProduct p, DataProductService service, CancellationToken ct) => new { (await service.SaveAsync(p, ct)).Id });
        ops.MapDelete("/products/{id:guid}", async (Guid id, DataProductService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            return Results.NoContent();
        });
        ops.MapPost("/products/{id:guid}/publish", async (Guid id, ProductNote n, DataProductService service, CancellationToken ct) => new { (await service.PublishAsync(id, n.Note, ct)).Version });
        ops.MapPost("/products/{id:guid}/retire", async (Guid id, ProductNote n, DataProductService service, CancellationToken ct) => new { (await service.RetireAsync(id, n.Note, ct)).Id });
        ops.MapPost("/products/{id:guid}/live/{pipeline:guid}", async (Guid id, Guid pipeline, DataProductService service, VirtualViewService views, CancellationToken ct) =>
        {
            var product = await service.GetAsync(id, ct);
            if (!product.Outputs.Any(o => o.PipelineId == pipeline)) return Results.NotFound();
            var v = await views.ReadAsync(pipeline, 100, ct);
            return Results.Ok(new { v.Pipeline, v.Version, Columns = v.Columns.Select(c => c.Name), v.Rows, v.Masked, v.SourceRowsRead, v.Complete, v.PushedWhere, v.Seconds });
        });
    }
}
