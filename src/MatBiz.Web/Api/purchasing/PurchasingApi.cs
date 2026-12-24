using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Purchasing;

/// <summary>
/// The API of the module purchasing under <c>/api/apps/v1/purchasing</c> (W-03, W-04): the same services as the pages. Purchase orders have the endpoints of
/// every document type; goods receipts have a view of their own without any price, so whoever only books goods in never meets one.
/// </summary>
public sealed class PurchasingApi : IModuleApi
{
    public string ModuleId => ModuleIds.Purchasing;

    /// <summary>
    /// Maps <c>orders</c> (<see cref="DocumentApi.MapDocumentType"/>; actions <c>place</c>, <c>cancel</c>), <c>GET/POST orders/{id}/receipts</c> (body
    /// <see cref="ReceiptInput"/>: booked in one call; asked again with the same <c>id</c>, <c>200</c> with the one that exists), <c>GET receipts/expected</c>,
    /// <c>GET receipts/{id}</c>, <c>POST receipts/{id}/reverse</c>, <c>GET/POST conditions</c>, <c>GET/PUT/DELETE conditions/{id}</c>,
    /// <c>GET/PUT suppliers/{id}</c>, <c>GET reorder-proposal</c> and <c>POST reorder-proposal/orders</c>; the invoices of suppliers in
    /// <see cref="SupplierInvoiceApi"/>.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        DocumentApi.MapDocumentType(module, PurchasingDocuments.Order, sp => sp.GetRequiredService<PurchasingDefaults>().Order, openFor: PurchasingDocuments.Receipt);
        MapReceipts(module);
        MapConditions(module);
        SupplierInvoiceApi.Map(module);

        // ------------------------------------------------------------------------------------------------- what should be ordered
        module.MapGet("/reorder-proposal", (ReorderService reorder, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await reorder.ProposeAsync(ct))))
            .RequireRight(PurchasingModule.Read)
            .Produces<ReorderProposalDto>();

        module.MapPost("/reorder-proposal/orders", (ReorderOrdersInput? input, ReorderService reorder, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await reorder.CreateOrdersAsync(input, ct))))
            .RequireRight(PurchasingModule.Write)
            .Produces<ReorderResultDto>();
    }

    private static void MapReceipts(RouteGroupBuilder module)
    {
        module.MapGet("/orders/{id:guid}/receipts", (Guid id, ReceiptService receipts, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await receipts.ListAsync(id, ct))))
            .RequireRight(PurchasingRights.Receive)
            .Produces<List<ReceiptDto>>();

        module.MapPost("/orders/{id:guid}/receipts", (Guid id, ReceiptInput? input, ReceiptService receipts, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(
                input?.Id,
                async receipt => await receipts.GetAsync(receipt, ct) is { State: not ReceiptStates.Draft } booked && booked.OrderId == id ? booked : null,
                () => receipts.ReceiveAsync(id, input, ct),
                receipt => "purchasing/receipts/" + receipt.Id)))
            .RequireRight(PurchasingRights.Receive)
            .Produces<ReceiptDto>(StatusCodes.Status201Created);

        module.MapGet("/receipts/expected", (ReceiptService receipts, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await receipts.ExpectedAsync(ct))))
            .RequireRight(PurchasingRights.Receive)
            .Produces<List<ExpectedOrderDto>>();

        module.MapGet("/receipts/{id:guid}", (Guid id, ReceiptService receipts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await receipts.GetAsync(id, ct) ?? throw new BizException("not_found", "purchasing.Error.ReceiptNotFound"))))
            .RequireRight(PurchasingRights.Receive)
            .Produces<ReceiptDto>();

        module.MapPost("/receipts/{id:guid}/reverse", (Guid id, ReceiptReverseInput input, ReceiptService receipts, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await receipts.ReverseAsync(id, input.Reason, input.Revision, ct)), () => receipts.GetAsync(id, ct))))
            .RequireRight(PurchasingRights.Receive)
            .Produces<ReceiptDto>();
    }

    private static void MapConditions(RouteGroupBuilder module)
    {
        module.MapGet("/conditions", (HttpRequest request, ConditionService conditions, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await conditions.ListAsync(ListRequests.Read(request, await conditions.ListDefinitionAsync(ct), pageSize: true), ct))))
            .RequireRight(PurchasingModule.Read)
            .Produces<PageResult<SupplierConditionDto>>();

        module.MapPost("/conditions", (SupplierConditionInput input, ConditionService conditions, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(input.Id, id => conditions.GetAsync(id, ct), () => conditions.SaveAsync(input, create: true, ct), c => "purchasing/conditions/" + c.Id)))
            .RequireRight(PurchasingModule.Conditions)
            .Produces<SupplierConditionDto>(StatusCodes.Status201Created);

        module.MapGet("/conditions/{id:guid}", (Guid id, ConditionService conditions, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await conditions.GetAsync(id, ct) ?? throw new BizException("not_found", "purchasing.Error.ConditionNotFound"))))
            .RequireRight(PurchasingModule.Read)
            .Produces<SupplierConditionDto>();

        module.MapPut("/conditions/{id:guid}", (Guid id, SupplierConditionInput input, ConditionService conditions, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await conditions.SaveAsync(input with { Id = id }, ct: ct)), () => conditions.GetAsync(id, ct))))
            .RequireRight(PurchasingModule.Conditions)
            .Produces<SupplierConditionDto>();

        module.MapDelete("/conditions/{id:guid}", (Guid id, [FromBody] PurchasingRevisionInput? input, ConditionService conditions, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await conditions.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => conditions.GetAsync(id, ct))))
            .RequireRight(PurchasingModule.Conditions);

        module.MapGet("/suppliers/{id:guid}", (Guid id, ConditionService conditions, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await conditions.ProfileAsync(id, ct))))
            .RequireRight(PurchasingModule.Read)
            .Produces<SupplierProfileDto>();

        module.MapPut("/suppliers/{id:guid}", (Guid id, SupplierProfileInput input, ConditionService conditions, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await conditions.SaveProfileAsync(id, input, ct)), async () => (SupplierProfileDto?)await conditions.ProfileAsync(id, ct))))
            .RequireRight(PurchasingModule.Conditions)
            .Produces<SupplierProfileDto>();
    }
}
