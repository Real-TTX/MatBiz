using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;

namespace MatBiz.Web.Areas.Purchasing.Pages.Receipts;

/// <summary>The view of a goods receipt (<c>/purchasing/Receipts/Details?id=</c>): what came, its order, "Rechnung erfassen" and "Wareneingang stornieren".</summary>
[RequireRight(PurchasingModule.Receive)]
public sealed class DetailsModel(IServiceProvider services, ReceiptService receipts, IncomingInvoiceService invoices) : DocumentViewPage(services)
{
    protected override string TypeId => PurchasingDocuments.Receipt;

    protected override string Icon => PurchasingModule.ReceiptIcon;

    /// <summary>The way to an invoice is the page that asks for the number of the supplier (<see cref="Invoices.FromOrderModel"/>).</summary>
    protected override bool OffersSuccessor(DocumentDto document, DocumentTypeDto type, DocumentTypeDto target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return !SupplierInvoiceTypes.Is(target.Id);
    }

    protected override async Task<IReadOnlyList<RecordActionDto>> OwnActionsAsync(DocumentDto document, CancellationToken ct) =>
        Actor.Has(PurchasingRights.InvoicesWrite) && await invoices.OrderToBillAsync(Id, ct) is { } order
            ? [new RecordActionDto("purchasing.bill", T("purchasing.FromOrder.Title"), PurchasingModule.InvoiceIcon, SupplierInvoiceView.FromOrderHref(order, Id))]
            : [];

    protected override Task<IReadOnlyDictionary<string, IReadOnlyList<Choice>>> FieldChoicesAsync(CancellationToken ct) => LocationChoices.ForFieldAsync(receipts, ct);
}
