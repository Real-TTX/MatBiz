using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sales.Pages.Orders;

/// <summary>The view of an order (<c>/sales/Orders/Details?id=</c>): its actions, what it was made from and what was made from it.</summary>
[RequireRight(SalesModule.OrdersRead)]
public sealed class DetailsModel(IServiceProvider services) : DocumentViewPage(services)
{
    protected override string TypeId => SalesDocuments.Order;

    protected override string Icon => SalesModule.OrderIcon;
}
