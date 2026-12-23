using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>The page of one line of an order (<c>/purchasing/Line?document=</c>).</summary>
[RequireRight(PurchasingModule.Read)]
public sealed class LineModel(IServiceProvider services) : DocumentLinePage(services)
{
    protected override string TypeId => PurchasingDocuments.Order;
}
