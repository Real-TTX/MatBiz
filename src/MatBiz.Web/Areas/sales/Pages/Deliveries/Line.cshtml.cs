using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sales.Pages.Deliveries;

/// <summary>The page of one line of a delivery note (<c>/sales/Deliveries/Line?id=</c>).</summary>
[RequireRight(SalesModule.DeliveriesRead)]
public sealed class LineModel(IServiceProvider services) : DocumentLinePage(services)
{
    protected override string TypeId => SalesDocuments.Delivery;
}
