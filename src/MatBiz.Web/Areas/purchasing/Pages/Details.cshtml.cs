using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>
/// The view of an order (<c>/purchasing/Details?id=</c>): its actions, its paper, "Wareneingang buchen" while goods are expected and "Rechnung erfassen" while
/// something came that no invoice has.
/// </summary>
[RequireRight(PurchasingModule.Read)]
public sealed class DetailsModel(IServiceProvider services, IncomingInvoiceService invoices) : DocumentViewPage(services)
{
    protected override string TypeId => PurchasingDocuments.Order;

    protected override string Icon => PurchasingModule.OrderIcon;

    /// <summary>
    /// The way to a goods receipt is the page that books one with a click (<see cref="ReceiveModel"/>), the way to an invoice the one that asks for the number of
    /// the supplier (<see cref="Invoices.FromOrderModel"/>).
    /// </summary>
    protected override bool OffersSuccessor(DocumentDto document, DocumentTypeDto type, DocumentTypeDto target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Id != PurchasingDocuments.Receipt && !SupplierInvoiceTypes.Is(target.Id);
    }

    protected override async Task<IReadOnlyList<RecordActionDto>> OwnActionsAsync(DocumentDto document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        var actions = new List<RecordActionDto>();
        if (document.State is PurchaseOrderStates.Ordered or PurchaseOrderStates.PartiallyReceived && Actor.Has(PurchasingModule.Receive))
        {
            actions.Add(new RecordActionDto("purchasing.receive", T("purchasing.Action.Receive"), PurchasingModule.ReceiptIcon, PurchasingModule.ReceivePage + "?id=" + document.Id.ToString("D")));
        }

        if (document.IssuedAt is not null && Actor.Has(PurchasingRights.InvoicesWrite) && await invoices.ToBillAsync(document.Id, ct) is { Receipts.Count: > 0 })
        {
            actions.Add(new RecordActionDto("purchasing.bill", T("purchasing.FromOrder.Title"), PurchasingModule.InvoiceIcon, SupplierInvoiceView.FromOrderHref(document.Id)));
        }

        return actions;
    }
}
