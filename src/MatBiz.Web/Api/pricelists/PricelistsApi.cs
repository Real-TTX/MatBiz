using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pricelists;
using MatBiz.Domain;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Api.Pricelists;

/// <summary>
/// The API of the module pricelists under <c>/api/apps/v1/pricelists</c> (E-15): the same services as the pages. Credits need <see cref="PricelistRights.Credit"/> also to
/// read; the bins answer <c>module_off</c> while the module stock is off.
/// </summary>
public sealed class PricelistsApi : IModuleApi
{
    public string ModuleId => ModuleIds.Pricelists;

    /// <summary>
    /// Maps <c>lists</c> with <c>lists/{id}/copy</c>, <c>lists/{id}/lines</c> and <c>lists/{id}/assignments</c>, <c>GET contacts/{contactId}/lists</c>,
    /// <c>GET quote</c>, <c>credit</c>, <c>bins</c> and <c>items/{itemId}/bins</c>.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        MapLists(module);
        MapLines(module);
        MapAssignments(module);
        MapPrices(module);
        MapCredit(module);
        MapBins(module);
    }

    private static void MapLists(RouteGroupBuilder module)
    {
        module.MapGet("/lists", (HttpRequest request, PriceListService lists, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await lists.ListAsync(ListRequests.Read(request, await lists.ListDefinitionAsync(ct), pageSize: true), ct))))
            .RequireRight(PricelistRights.Read)
            .Produces<PageResult<PriceListDto>>();

        module.MapPost("/lists", (PriceListInput input, PriceListService lists, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(input.Id, id => lists.FindAsync(id, ct), () => lists.SaveAsync(input, create: true, ct), l => $"/api/apps/v1/pricelists/lists/{l.Id}")))
            .RequireRight(PricelistRights.Write)
            .Produces<PriceListDto>(StatusCodes.Status201Created)
            .Produces<PriceListDto>();

        module.MapGet("/lists/{id:guid}", (Guid id, PriceListService lists, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await lists.FindAsync(id, ct) ?? throw NoList())))
            .RequireRight(PricelistRights.Read)
            .Produces<PriceListDto>();

        module.MapPut("/lists/{id:guid}", (Guid id, PriceListInput input, PriceListService lists, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await lists.SaveAsync(input with { Id = id }, ct: ct)), () => lists.FindAsync(id, ct))))
            .RequireRight(PricelistRights.Write)
            .Produces<PriceListDto>();

        module.MapDelete("/lists/{id:guid}", (Guid id, long? revision, PriceListService lists, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await lists.DeleteAsync(id, revision, ct);
                    return Results.NoContent();
                },
                () => lists.FindAsync(id, ct))))
            .RequireRight(PricelistRights.Write)
            .Produces(StatusCodes.Status204NoContent);

        module.MapPost("/lists/{id:guid}/copy", (Guid id, PriceListCopyInput input, PriceListService lists, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(input.Id, copy => lists.FindAsync(copy, ct), () => lists.CopyAsync(id, input, ct), l => $"/api/apps/v1/pricelists/lists/{l.Id}")))
            .RequireRight(PricelistRights.Write)
            .Produces<PriceListDto>(StatusCodes.Status201Created)
            .Produces<PriceListDto>();
    }

    private static void MapLines(RouteGroupBuilder module)
    {
        module.MapGet("/lists/{id:guid}/lines", (Guid id, HttpRequest request, PriceListService lists, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await lists.LinesAsync(id, ListRequests.Read(request, await lists.LineDefinitionAsync(ct), pageSize: true), ct))))
            .RequireRight(PricelistRights.Read)
            .Produces<PageResult<PriceListLineDto>>();

        // with the id of a stored price it changes that one
        module.MapPost("/lists/{id:guid}/lines", (Guid id, PriceListLineInput input, PriceListService lists, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await lists.SaveLineAsync(id, input, ct)), () => LineAsync(lists, id, input.Id, ct))))
            .RequireRight(PricelistRights.Write)
            .Produces<PriceListLineDto>();

        module.MapDelete("/lists/{id:guid}/lines/{lineId:guid}", (Guid id, Guid lineId, long? revision, PriceListService lists, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await lists.RemoveLineAsync(id, lineId, revision, ct);
                    return Results.NoContent();
                },
                () => LineAsync(lists, id, lineId, ct))))
            .RequireRight(PricelistRights.Write)
            .Produces(StatusCodes.Status204NoContent);
    }

    private static void MapAssignments(RouteGroupBuilder module)
    {
        module.MapGet("/lists/{id:guid}/assignments", (Guid id, PriceListService lists, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await lists.AssignmentsAsync(id, ct))))
            .RequireRight(PricelistRights.Read)
            .Produces<IReadOnlyList<PriceListAssignmentDto>>();

        module.MapPost("/lists/{id:guid}/assignments", (Guid id, PriceListAssignmentInput input, PriceListService lists, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await lists.AssignAsync(id, input, ct)), () => AssignmentAsync(lists, id, input.Id, ct))))
            .RequireRight(PricelistRights.Write)
            .Produces<PriceListAssignmentDto>();

        module.MapDelete("/lists/{id:guid}/assignments/{assignmentId:guid}", (Guid id, Guid assignmentId, long? revision, PriceListService lists, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await lists.UnassignAsync(id, assignmentId, revision, ct);
                    return Results.NoContent();
                },
                () => AssignmentAsync(lists, id, assignmentId, ct))))
            .RequireRight(PricelistRights.Write)
            .Produces(StatusCodes.Status204NoContent);
    }

    private static void MapPrices(RouteGroupBuilder module)
    {
        module.MapGet("/contacts/{contactId:guid}/lists", (Guid contactId, PriceListService lists, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await lists.ForContactAsync(contactId, ct))))
            .RequireRight(PricelistRights.Read)
            .Produces<IReadOnlyList<ContactPriceListDto>>();

        module.MapGet("/quote", (Guid contactId, Guid itemId, decimal? quantity, DateOnly? day, PriceMode? priceMode, PriceQuoteService quotes, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await quotes.QuoteAsync(contactId, itemId, quantity ?? 1m, day, priceMode ?? PriceMode.Net, ct))))
            .RequireRight(PricelistRights.Read)
            .Produces<PriceQuoteDto>();
    }

    private static void MapCredit(RouteGroupBuilder module)
    {
        module.MapGet("/credit", (HttpRequest request, CreditService credits, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await credits.ListAsync(ListRequests.Read(request, await credits.ListDefinitionAsync(ct), pageSize: true), ct))))
            .RequireRight(PricelistRights.Credit)
            .Produces<PageResult<CreditStateDto>>();

        module.MapGet("/credit/{contactId:guid}", (Guid contactId, CreditService credits, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await credits.FindAsync(contactId, ct) ?? throw new BizException("not_found", "pricelists.Error.ContactNotFound"))))
            .RequireRight(PricelistRights.Credit)
            .Produces<CreditStateDto>();

        module.MapPut("/credit/{contactId:guid}", (Guid contactId, CreditInput input, CreditService credits, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await credits.SaveAsync(contactId, input, ct)), () => credits.FindAsync(contactId, ct))))
            .RequireRight(PricelistRights.Credit)
            .Produces<CreditStateDto>();
    }

    private static void MapBins(RouteGroupBuilder module)
    {
        module.MapGet("/bins", (HttpRequest request, BinService bins, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await bins.ListAsync(ListRequests.Read(request, await bins.ListDefinitionAsync(ct), pageSize: true), ct))))
            .RequireRight(PricelistRights.Read)
            .Produces<PageResult<BinDto>>();

        module.MapGet("/bins/{id:guid}", (Guid id, BinService bins, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await bins.FindAsync(id, ct) ?? throw new BizException("not_found", "pricelists.Error.BinNotFound"))))
            .RequireRight(PricelistRights.Read)
            .Produces<BinDto>();

        // with the id of a stored bin it changes that one
        module.MapPost("/bins", (BinInput input, BinService bins, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await bins.SaveAsync(input, ct)), async () => input.Id is { } id ? await bins.FindAsync(id, ct) : null)))
            .RequireRight(PricelistRights.Bins)
            .Produces<BinDto>();

        module.MapDelete("/bins/{id:guid}", (Guid id, long? revision, BinService bins, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await bins.RemoveAsync(id, revision, ct);
                    return Results.NoContent();
                },
                () => bins.FindAsync(id, ct))))
            .RequireRight(PricelistRights.Bins)
            .Produces(StatusCodes.Status204NoContent);

        module.MapGet("/items/{itemId:guid}/bins", (Guid itemId, BinService bins, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await bins.ForItemAsync(itemId, ct))))
            .RequireRight(PricelistRights.Read)
            .Produces<IReadOnlyList<ItemBinDto>>();

        module.MapPut("/items/{itemId:guid}/bins/{locationId:guid}", (Guid itemId, Guid locationId, ItemBinInput input, BinService bins, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () => Results.Ok(await bins.AssignAsync(itemId, locationId, input.BinId, input.Revision, ct)),
                async () => (await bins.ForItemAsync(itemId, ct)).FirstOrDefault(p => p.LocationId == locationId))))
            .RequireRight(PricelistRights.Bins)
            .Produces<ItemBinDto>();
    }

    private static async Task<PriceListLineDto?> LineAsync(PriceListService lists, Guid list, Guid? line, CancellationToken ct) => line is { } id ? await lists.FindLineAsync(list, id, ct) : null;

    private static async Task<PriceListAssignmentDto?> AssignmentAsync(PriceListService lists, Guid list, Guid? assignment, CancellationToken ct) =>
        assignment is { } id ? (await lists.AssignmentsAsync(list, ct)).FirstOrDefault(a => a.Id == id) : null;

    private static BizException NoList() => new("not_found", "pricelists.Error.ListNotFound");
}
