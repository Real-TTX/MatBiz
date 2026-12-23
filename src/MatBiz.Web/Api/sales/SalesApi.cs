using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Kernel.Documents;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Api.Sales;

/// <summary>The API of quotes and orders under <c>/api/apps/v1/sales</c>: the endpoints of every document type and the way from a quote to an order.</summary>
public sealed class SalesApi : IModuleApi
{
    public string ModuleId => ModuleIds.Sales;

    /// <summary>
    /// Maps <c>quotes</c> and <c>orders</c> (<see cref="DocumentApi.MapDocumentType"/>) and <c>POST quotes/{id}/order</c>
    /// (<see cref="SalesService.ToOrderAsync"/>, body <see cref="QuoteToOrderInput"/>): <c>201</c> with the order; asked again with the same
    /// <c>id</c>, <c>200</c> with the order that exists.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        DocumentApi.MapDocumentType(module, SalesDocuments.Quote, sp => sp.GetRequiredService<SalesDefaults>().For(SalesDocuments.Quote));
        DocumentApi.MapDocumentType(module, SalesDocuments.Order, sp => sp.GetRequiredService<SalesDefaults>().For(SalesDocuments.Order));
        module.MapPost("/quotes/{id:guid}/order", (Guid id, QuoteToOrderInput? input, SalesService sales, IDocuments documents, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(
                input?.Id,
                async order => await documents.GetAsync(order, ct) is { TypeId: SalesDocuments.Order } found ? found : null,
                () => sales.ToOrderAsync(id, input?.Lines, input?.Id, ct),
                order => "sales/orders/" + order.Id)))
            .RequireRight(SalesModule.OrdersWrite)
            .Produces<DocumentDto>(StatusCodes.Status201Created);
    }
}
