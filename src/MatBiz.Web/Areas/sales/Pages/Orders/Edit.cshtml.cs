using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sales.Pages.Orders;

/// <summary>The editor of an order (<c>/sales/Orders/Edit</c>); a new one starts with the settings of the module (<see cref="SalesDefaults"/>).</summary>
[RequireRight(SalesModule.OrdersRead)]
public sealed class EditModel(IServiceProvider services, SalesDefaults defaults) : DocumentEditPage(services)
{
    protected override string TypeId => SalesDocuments.Order;

    protected override DocumentDefaults Defaults => defaults.For(TypeId);
}
