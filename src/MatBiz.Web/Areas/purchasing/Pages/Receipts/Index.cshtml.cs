using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages.Receipts;

/// <summary>The list of the goods receipts (<c>/purchasing/Receipts</c>).</summary>
[RequireRight(PurchasingModule.Receive)]
public sealed class IndexModel(IServiceProvider services) : DocumentListPage(services)
{
    protected override string TypeId => PurchasingDocuments.Receipt;

    protected override string? EmptyKey => "purchasing.Receipts.None";
}
