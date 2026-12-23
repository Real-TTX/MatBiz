using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sales.Pages.Orders;

/// <summary>The list of the orders (<c>/sales/Orders</c>).</summary>
[RequireRight(SalesModule.OrdersRead)]
public sealed class IndexModel(IServiceProvider services) : DocumentListPage(services)
{
    protected override string TypeId => SalesDocuments.Order;
}
