using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sales.Pages.Deliveries;

/// <summary>The list of the delivery notes (<c>/sales/Deliveries</c>), with the filter "Nicht berechnet" for whoever may read invoices.</summary>
[RequireRight(SalesModule.DeliveriesRead)]
public sealed class IndexModel(IServiceProvider services) : DocumentListPage(services)
{
    protected override string TypeId => SalesDocuments.Delivery;

    protected override string? EmptyKey => "sales.Delivery.None";

    protected override IReadOnlyList<FilterDefinitionDto> Filters(IReadOnlyList<DocumentTypeDto> types) => SalesModule.DeliveryFilters(types, Language);
}
