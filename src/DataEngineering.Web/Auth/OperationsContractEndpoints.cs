using DataEngineering.Application;
using DataEngineering.Application.Governance;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

internal static partial class OperationsScreenEndpoints
{
    internal sealed record RevisionInput(PipelineDefinition Design, string Note);
    internal sealed record ContractNote(string Note);
    internal sealed record ContractEdit(string Owner, string Description, List<string> Consumers, double? FreshnessHours, List<ContractColumn> Columns);

    private static void MapPipelineContracts(RouteGroupBuilder ops)
    {
        var contracts = ops.MapGroup("/contracts/{id:guid}");
        contracts.MapGet("", async (Guid id, ContractService service, CancellationToken ct) =>
        {
            var v = await service.GetAsync(id, ct);
            var c = v.Contract;
            return new { v.CanEdit, v.Differences, v.DesignError, v.Fresh, v.LastSuccessAt,
                Contract = c is null ? null : new { c.Owner, c.Description, c.Consumers, c.FreshnessHours,
                    Status = c.Status.ToString(), c.Version, c.UpdatedAt, c.ChangeLog,
                    Columns = c.Columns.Select(col => new { col.Name, col.Description, col.Nullable, Type = col.Type.ToString() }) } };
        });
        contracts.MapPost("/draft", async (Guid id, ContractService service, CancellationToken ct) =>
        {
            await service.CreateAsync(id, ct);
            return Results.NoContent();
        });
        contracts.MapPut("", async (Guid id, ContractEdit input, ContractService service, CancellationToken ct) =>
        {
            await service.SaveDetailsAsync(new DataContract
            {
                PipelineId = id, Owner = input.Owner, Description = input.Description,
                Consumers = input.Consumers, FreshnessHours = input.FreshnessHours, Columns = input.Columns
            }, ct);
            return Results.NoContent();
        });
        contracts.MapPost("/activate", async (Guid id, ContractService service, CancellationToken ct) =>
        {
            await service.ActivateAsync(id, ct);
            return Results.NoContent();
        });
        contracts.MapPost("/retire", async (Guid id, ContractNote input, ContractService service, CancellationToken ct) =>
        {
            await service.RetireAsync(id, input.Note, ct);
            return Results.NoContent();
        });
        contracts.MapDelete("", async (Guid id, ContractService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            return Results.NoContent();
        });
        contracts.MapPost("/compare", async (Guid id, PipelineDefinition design, ContractService service, CancellationToken ct) =>
            design.Id != id ? Results.BadRequest("Pipeline identifier mismatch.") : Results.Ok(await service.CompareAsync(id, design, ct)));
        contracts.MapPost("/revise", async (Guid id, RevisionInput input, ContractService service, CancellationToken ct) =>
        {
            if (input.Design.Id != id) return Results.BadRequest("Pipeline identifier mismatch.");
            await service.ReviseAsync(id, input.Design, input.Note, ct);
            return Results.NoContent();
        });
    }
}
