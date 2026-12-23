using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;

namespace MatBiz.Web.Areas.Purchasing.Pages.Receipts;

/// <summary>The editor of a goods receipt (<c>/purchasing/Receipts/Edit?id=</c>); a new one is made from an order.</summary>
[RequireRight(PurchasingModule.Receive)]
public sealed class EditModel(IServiceProvider services, ReceiptService receipts) : DocumentEditPage(services)
{
    protected override string TypeId => PurchasingDocuments.Receipt;

    protected override Task<IReadOnlyDictionary<string, IReadOnlyList<Choice>>> FieldChoicesAsync(CancellationToken ct) =>
        LocationChoices.ForFieldAsync(receipts, ct, Input.Fields.GetValueOrDefault(PurchasingDocuments.Location));
}
