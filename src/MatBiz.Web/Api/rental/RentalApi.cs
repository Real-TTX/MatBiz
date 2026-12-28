using MatBiz.Contracts.Client;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rental;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Rental;

/// <summary>
/// The API of the module "Vermietung" under <c>/api/apps/v1/rental</c> (E-12): the same services as the pages. A change with an old <c>revision</c> is <c>409 conflict</c> with
/// <c>current</c>. Days are whole days of the company, both ends included.
/// </summary>
public sealed class RentalApi : IModuleApi
{
    public string ModuleId => ModuleIds.Rental;

    /// <summary>
    /// Maps <c>GET</c>/<c>POST units</c>, <c>GET</c>/<c>PUT</c>/<c>DELETE units/{id}</c>, <c>GET availability?from=&amp;to=</c>, <c>GET</c>/<c>POST contracts</c>,
    /// <c>GET</c>/<c>PUT</c>/<c>DELETE contracts/{id}</c>, <c>POST contracts/{id}/lines</c>, <c>PUT</c>/<c>DELETE contracts/{id}/lines/{lineId}</c>, <c>POST contracts/{id}/</c> with
    /// <c>reserve</c>, <c>hand-out</c>, <c>return</c>, <c>cancel</c>, <c>close</c>, <c>deposits</c>, <c>bill</c> and <c>reopen</c>, <c>DELETE contracts/{id}/deposits/{depositId}</c>, <c>GET due</c> and
    /// <c>GET summary</c>.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        MapUnits(module.MapGroup("/units"));
        MapContracts(module.MapGroup("/contracts"));
        MapSteps(module.MapGroup("/contracts/{id:guid}"));
        module.MapGet("/availability", async (DateOnly from, DateOnly to, string? q, int? page, RentalUnitService units, CancellationToken ct) => Results.Ok(await units.AvailabilityAsync(from, to, q, page ?? 1, ct)))
            .RequireRight(RentalModule.Read).Produces<AvailabilityDto>();
        module.MapGet("/due", async (DateOnly? until, RentalBillingService billing, CancellationToken ct) => Results.Ok(await billing.DueAsync(until, ct)))
            .RequireRight(RentalModule.Bill).Produces<IReadOnlyList<RentalDueDto>>();
        module.MapGet("/summary", async (RentalContractService contracts, CancellationToken ct) => Results.Ok(await contracts.SummaryAsync(ct)))
            .RequireRight(RentalModule.Read).Produces<RentalSummaryDto>();
    }

    private static void MapUnits(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, RentalUnitService units, CancellationToken ct) =>
            Results.Ok(await units.ListAsync(ListRequests.Read(request, await units.ListDefinitionAsync(), pageSize: true), ct)))
            .RequireRight(RentalModule.Read).Produces<PageResult<RentalUnitDto>>();

        group.MapGet("/{id:guid}", async (Guid id, RentalUnitService units, CancellationToken ct) => await units.FindAsync(id, ct) is { } found ? Results.Ok(found) : NotFound())
            .RequireRight(RentalModule.Read).Produces<RentalUnitDto>();

        group.MapPost("/", (RentalUnitInput input, RentalUnitService units, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id, existing => units.FindAsync(existing, ct), () => units.SaveAsync(input, ct: ct), u => $"rental/units/{u.Id}"))
            .RequireRight(RentalModule.Units).Produces<RentalUnitDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}", (Guid id, RentalUnitInput input, RentalUnitService units, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await units.SaveAsync(input, id, ct)), () => units.FindAsync(id, ct)))
            .RequireRight(RentalModule.Units).Produces<RentalUnitDto>();

        group.MapDelete("/{id:guid}", (Guid id, [FromBody] RentalRevisionInput? input, RentalUnitService units, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () =>
                {
                    await units.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => units.FindAsync(id, ct)))
            .RequireRight(RentalModule.Units);
    }

    private static void MapContracts(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, RentalContractService contracts, CancellationToken ct) =>
            Results.Ok(await contracts.ListAsync(ListRequests.Read(request, await contracts.ListDefinitionAsync(null, ct), pageSize: true), ct)))
            .RequireRight(RentalModule.Read).Produces<PageResult<RentalContractDto>>();

        group.MapGet("/{id:guid}", async (Guid id, RentalContractService contracts, CancellationToken ct) => await contracts.FindAsync(id, ct) is { } found ? Results.Ok(found) : NotFound())
            .RequireRight(RentalModule.Read).Produces<RentalContractDto>();

        group.MapPost("/", (RentalContractInput input, RentalContractService contracts, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id, existing => contracts.FindAsync(existing, ct), () => contracts.SaveAsync(input, ct: ct), c => $"rental/contracts/{c.Id}"))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}", (Guid id, RentalContractInput input, RentalContractService contracts, CancellationToken ct) => Change(id, contracts, () => contracts.SaveAsync(input, id, ct), ct))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>();

        group.MapDelete("/{id:guid}", (Guid id, [FromBody] RentalRevisionInput? input, RentalContractService contracts, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () =>
                {
                    await contracts.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => contracts.FindAsync(id, ct)))
            .RequireRight(RentalModule.Write);

        group.MapPost("/{id:guid}/lines", (Guid id, RentalLineInput input, RentalContractService contracts, CancellationToken ct) => Change(id, contracts, () => contracts.AddLineAsync(id, input, ct), ct))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>();

        group.MapPut("/{id:guid}/lines/{lineId:guid}", (Guid id, Guid lineId, RentalLineInput input, RentalContractService contracts, CancellationToken ct) =>
                Change(id, contracts, () => contracts.ChangeLineAsync(id, lineId, input, ct), ct))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>();

        group.MapDelete("/{id:guid}/lines/{lineId:guid}", (Guid id, Guid lineId, [FromBody] RentalRevisionInput? input, RentalContractService contracts, CancellationToken ct) =>
                Change(id, contracts, () => contracts.RemoveLineAsync(id, lineId, input?.Revision, ct), ct))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>();
    }

    private static void MapSteps(RouteGroupBuilder group)
    {
        group.MapPost("/reserve", (Guid id, [FromBody] RentalRevisionInput? input, RentalContractService contracts, CancellationToken ct) =>
                Change(id, contracts, () => contracts.ReserveAsync(id, input?.Revision, ct), ct))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>();

        group.MapPost("/hand-out", (Guid id, [FromBody] HandOutInput? input, RentalContractService contracts, CancellationToken ct) =>
                Change(id, contracts, () => contracts.HandOutAsync(id, input?.LineIds, input?.Revision, ct), ct))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>();

        group.MapPost("/return", (Guid id, [FromBody] ReturnInput? input, RentalContractService contracts, CancellationToken ct) =>
                Change(id, contracts, () => contracts.ReturnAsync(id, input ?? new ReturnInput(), ct), ct))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>();

        group.MapPost("/cancel", (Guid id, [FromBody] RentalCancelInput? input, RentalContractService contracts, CancellationToken ct) =>
                Change(id, contracts, () => contracts.CancelAsync(id, input?.Reason, input?.Revision, ct), ct))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>();

        group.MapPost("/close", (Guid id, [FromBody] RentalCloseInput? input, RentalContractService contracts, CancellationToken ct) =>
                Change(id, contracts, () => contracts.CloseAsync(id, input?.Revision, input?.WaiveRent ?? false, ct), ct))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>();

        group.MapPost("/deposits", (Guid id, DepositInput input, RentalContractService contracts, CancellationToken ct) => Change(id, contracts, () => contracts.AddDepositAsync(id, input, ct), ct))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>();

        group.MapDelete("/deposits/{depositId:guid}", (Guid id, Guid depositId, [FromBody] RentalRevisionInput? input, RentalContractService contracts, CancellationToken ct) =>
                Change(id, contracts, () => contracts.RemoveDepositAsync(id, depositId, input?.Revision, ct), ct))
            .RequireRight(RentalModule.Write).Produces<RentalContractDto>();

        group.MapPost("/bill", (Guid id, [FromBody] RentalBillInput? input, RentalBillingService billing, RentalContractService contracts, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await billing.BillAsync(id, input?.Until, input?.Revision, input?.Again ?? false, ct)), () => contracts.FindAsync(id, ct)))
            .RequireRight(RentalModule.Bill).Produces<RentalBillResultDto>();

        group.MapPost("/reopen", (Guid id, [FromBody] RentalRevisionInput? input, RentalBillingService billing, RentalContractService contracts, CancellationToken ct) =>
                Change(id, contracts, () => billing.ReopenAsync(id, input?.Revision, ct), ct))
            .RequireRight(RentalModule.Bill).Produces<RentalContractDto>();
    }

    /// <summary>One change of a contract; an old revision is answered with the contract as it is now.</summary>
    private static Task<IResult> Change(Guid id, RentalContractService contracts, Func<Task<RentalContractDto>> change, CancellationToken ct) =>
        ApiRevision.ChangeAsync(async () => Results.Ok(await change()), () => contracts.FindAsync(id, ct));

    private static IResult NotFound() => ApiProblems.Result(ApiCodes.NotFound, Text.T("rental.Error.NotFound"));
}
