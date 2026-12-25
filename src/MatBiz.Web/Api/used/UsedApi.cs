using MatBiz.Contracts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Used;
using MatBiz.Used.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Api.Used;

/// <summary>The API of the module used under <c>/api/apps/v1/used</c> (E-01): the same services as the pages. What a piece cost is null without <see cref="UsedRights.Margin"/>.</summary>
public sealed class UsedApi : IModuleApi
{
    public string ModuleId => ModuleIds.Used;

    /// <summary>
    /// Maps <c>GET items</c> (search, filters, sort, page), <c>GET/PUT items/{itemId}</c> (404 for a service), <c>GET margins</c> and <c>GET margins/totals</c> (<c>from</c>,
    /// <c>to</c>, <c>by</c>), <c>PUT margins/gaps/{id}</c> and <c>vouchers</c> (<see cref="DocumentApi.MapDocumentType"/>; actions <c>issue</c>, <c>cancel</c>).
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        DocumentApi.MapDocumentType(module, UsedDocuments.Voucher, sp => sp.GetRequiredService<VoucherDefaults>().Voucher);

        module.MapGet("/items", (HttpRequest request, UsedItemService pieces, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await pieces.ListAsync(ListRequests.Read(request, await pieces.ListDefinitionAsync(ct), pageSize: true), ct))))
            .RequireRight(UsedRights.Read)
            .Produces<PageResult<UsedItemDto>>();

        module.MapGet("/items/{itemId:guid}", (Guid itemId, UsedItemService pieces, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await pieces.GetAsync(itemId, ct) ?? throw new BizException("not_found", "used.Error.ItemNotFound"))))
            .RequireRight(UsedRights.Read)
            .Produces<UsedItemDto>();

        module.MapPut("/items/{itemId:guid}", (Guid itemId, UsedItemInput input, UsedItemService pieces, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await pieces.SaveAsync(itemId, input, ct)), () => pieces.GetAsync(itemId, ct))))
            .RequireRight(UsedRights.Write)
            .Produces<UsedItemDto>();

        module.MapGet("/margins", (DateOnly? from, DateOnly? to, InvoiceDateKind? by, int? page, int? pageSize, MarginService margins, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await margins.ListAsync(new MarginQuery(from, to, by ?? InvoiceDateKind.SupplyDate, page ?? 1, pageSize ?? 50), ct))))
            .RequireRight(UsedRights.Margin)
            .Produces<PageResult<MarginRecordDto>>();

        module.MapGet("/margins/totals", (DateOnly? from, DateOnly? to, InvoiceDateKind? by, MarginService margins, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await margins.TotalsAsync(new MarginQuery(from, to, by ?? InvoiceDateKind.SupplyDate), ct))))
            .RequireRight(UsedRights.Margin)
            .Produces<MarginTotals>();

        module.MapPut("/margins/gaps/{id:guid}", (Guid id, MarginGapInput input, MarginService margins, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await margins.CloseGapAsync(id, input, ct);
            return Results.NoContent();
        }))
            .RequireRight(UsedRights.Margin)
            .Produces(StatusCodes.Status204NoContent);
    }
}
