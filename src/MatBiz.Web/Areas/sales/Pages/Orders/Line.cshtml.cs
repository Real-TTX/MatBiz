using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sales.Pages.Orders;

/// <summary>The page of one line of an order (<c>/sales/Orders/Line?document=</c>).</summary>
[RequireRight(SalesModule.OrdersRead)]
public sealed class LineModel(IServiceProvider services) : DocumentLinePage(services)
{
    protected override string TypeId => SalesDocuments.Order;
}
