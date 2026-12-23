using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Kernel.Documents;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Sales;

/// <summary>
/// The API of quotes, orders and delivery notes under <c>/api/apps/v1/sales</c>: the endpoints of every document type for quotes and orders, the way from a
/// quote to an order, and the delivery notes with a view of their own (W-02: no prices, tax or terms).
/// </summary>
public sealed class SalesApi : IModuleApi
{
    public string ModuleId => ModuleIds.Sales;

    /// <summary>
    /// Maps <c>quotes</c> and <c>orders</c> (<see cref="DocumentApi.MapDocumentType"/>) and <c>POST quotes/{id}/order</c>
    /// (<see cref="SalesService.ToOrderAsync"/>, body <see cref="QuoteToOrderInput"/>): <c>201</c> with the order; asked again with the same
    /// <c>id</c>, <c>200</c> with the order that exists. Delivery notes: <c>GET deliveries</c> (<c>q</c>, <c>state</c>, <c>contact</c>, <c>from</c>,
    /// <c>to</c>, <c>openFor</c>, <c>page</c>, <c>pageSize</c>), <c>POST orders/{id}/deliveries</c> (body <see cref="OrderToDeliveryInput"/>),
    /// <c>GET/PUT/DELETE deliveries/{id}</c>, <c>POST deliveries/{id}/actions/{action}</c> (<c>issue</c>, <c>cancel</c>) and
    /// <c>GET deliveries/{id}/pdf</c>; <c>GET orders/{id}/open-quantities</c> without a <c>target</c> tells what is still to deliver.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        DocumentApi.MapDocumentType(module, SalesDocuments.Quote, sp => sp.GetRequiredService<SalesDefaults>().For(SalesDocuments.Quote));
        DocumentApi.MapDocumentType(module, SalesDocuments.Order, sp => sp.GetRequiredService<SalesDefaults>().For(SalesDocuments.Order), openFor: SalesDocuments.Delivery);
        module.MapPost("/quotes/{id:guid}/order", (Guid id, QuoteToOrderInput? input, SalesService sales, IDocuments documents, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(
                input?.Id,
                async order => await documents.GetAsync(order, ct) is { TypeId: SalesDocuments.Order } found ? found : null,
                () => sales.ToOrderAsync(id, input?.Lines, input?.Id, ct),
                order => "sales/orders/" + order.Id)))
            .RequireRight(SalesModule.OrdersWrite)
            .Produces<DocumentDto>(StatusCodes.Status201Created);
        MapDeliveries(module);
    }

    private static void MapDeliveries(RouteGroupBuilder module)
    {
        module.MapGet("/deliveries", (string? q, string? state, Guid? contact, DateOnly? from, DateOnly? to, string? openFor, int? page, int? pageSize, DeliveryService deliveries, CancellationToken ct) =>
            CompanyApi.Run(async () => Results.Ok(await deliveries.ListAsync(
                new DeliveryQuery(q, state, contact, from, to, openFor, new PageQuery(page ?? 1, Math.Min(pageSize ?? PageQuery.DefaultPageSize, 200))), ct))))
            .RequireRight(SalesModule.DeliveriesRead)
            .Produces<DocumentPage>();

        module.MapPost("/orders/{id:guid}/deliveries", (Guid id, OrderToDeliveryInput? input, DeliveryService deliveries, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(
                input?.Id,
                delivery => deliveries.GetAsync(delivery, ct),
                () => deliveries.CreateFromOrderAsync(id, input?.Lines, input?.Id, ct),
                delivery => "sales/deliveries/" + delivery.Id)))
            .RequireRight(SalesModule.DeliveriesWrite)
            .Produces<DeliveryDto>(StatusCodes.Status201Created);

        module.MapGet("/deliveries/{id:guid}", (Guid id, DeliveryService deliveries, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await deliveries.GetAsync(id, ct) ?? throw new BizException("not_found", "sales.Error.DeliveryNotFound"))))
            .RequireRight(SalesModule.DeliveriesRead)
            .Produces<DeliveryDto>();

        module.MapPut("/deliveries/{id:guid}", (Guid id, DeliveryInput input, DeliveryService deliveries, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await deliveries.UpdateAsync(id, input, input.Revision, ct)), () => deliveries.GetAsync(id, ct))))
            .RequireRight(SalesModule.DeliveriesWrite)
            .Produces<DeliveryDto>();

        module.MapDelete("/deliveries/{id:guid}", (Guid id, [FromBody] DocumentActionInput input, DeliveryService deliveries, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await deliveries.DeleteDraftAsync(id, input.Revision, ct);
                    return Results.NoContent();
                },
                () => deliveries.GetAsync(id, ct))))
            .RequireRight(SalesModule.DeliveriesWrite);

        module.MapPost("/deliveries/{id:guid}/actions/{action}", (Guid id, string action, DocumentActionInput input, DeliveryService deliveries, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () => Results.Ok(await (action switch
                {
                    DeliveryActions.Issue => deliveries.IssueAsync(id, input.Revision, ct),
                    DeliveryActions.Cancel => deliveries.CancelAsync(id, input.Reason, input.Revision, ct),
                    _ => throw new BizException("action_not_allowed", "doc.Error.ActionNotAllowed", action),
                })),
                () => deliveries.GetAsync(id, ct))))
            .RequireRight(SalesModule.DeliveriesRead)
            .Produces<DeliveryDto>();

        module.MapGet("/deliveries/{id:guid}/pdf", (Guid id, DeliveryService deliveries, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var file = await deliveries.PdfAsync(id, ct);
            return Results.File(file.Content, file.ContentType, file.FileName);
        }))
            .RequireRight(SalesModule.DeliveriesRead)
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf");

        // V-11: sending and sharing, the same as for every document
        DispatchApi.Map(module, SalesDocuments.Delivery);
    }
}
