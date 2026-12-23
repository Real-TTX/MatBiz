using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>The editor of an order (<c>/purchasing/Edit</c>); a new one starts with the settings of the module (<see cref="PurchasingDefaults"/>).</summary>
[RequireRight(PurchasingModule.Read)]
public sealed class EditModel(IServiceProvider services, PurchasingDefaults defaults) : DocumentEditPage(services)
{
    protected override string TypeId => PurchasingDocuments.Order;

    protected override DocumentDefaults Defaults => defaults.Order;
}
