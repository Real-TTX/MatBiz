using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;

namespace MatBiz.Web.Areas.Purchasing.Pages.Receipts;

/// <summary>The view of a goods receipt (<c>/purchasing/Receipts/Details?id=</c>): what came, its order, and "Wareneingang stornieren".</summary>
[RequireRight(PurchasingModule.Receive)]
public sealed class DetailsModel(IServiceProvider services, ReceiptService receipts) : DocumentViewPage(services)
{
    protected override string TypeId => PurchasingDocuments.Receipt;

    protected override string Icon => PurchasingModule.ReceiptIcon;

    protected override Task<IReadOnlyDictionary<string, IReadOnlyList<Choice>>> FieldChoicesAsync(CancellationToken ct) => LocationChoices.ForFieldAsync(receipts, ct);
}
