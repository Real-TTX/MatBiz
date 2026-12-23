using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages.Receipts;

/// <summary>The page of one line of a goods receipt (<c>/purchasing/Receipts/Line?id=</c>): how much came.</summary>
[RequireRight(PurchasingModule.Receive)]
public sealed class LineModel(IServiceProvider services) : DocumentLinePage(services)
{
    protected override string TypeId => PurchasingDocuments.Receipt;
}
