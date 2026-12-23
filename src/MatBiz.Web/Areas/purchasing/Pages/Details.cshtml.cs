using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>The view of an order (<c>/purchasing/Details?id=</c>): its actions, its paper and "Wareneingang buchen" while goods are expected.</summary>
[RequireRight(PurchasingModule.Read)]
public sealed class DetailsModel(IServiceProvider services) : DocumentViewPage(services)
{
    protected override string TypeId => PurchasingDocuments.Order;

    protected override string Icon => PurchasingModule.OrderIcon;

    /// <summary>The way to a goods receipt is the page that books one with a click (<see cref="ReceiveModel"/>).</summary>
    protected override bool OffersSuccessor(DocumentDto document, DocumentTypeDto type, DocumentTypeDto target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Id != PurchasingDocuments.Receipt;
    }

    protected override Task<IReadOnlyList<RecordActionDto>> OwnActionsAsync(DocumentDto document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Task.FromResult<IReadOnlyList<RecordActionDto>>(
            document.State is PurchaseOrderStates.Ordered or PurchaseOrderStates.PartiallyReceived && Actor.Has(PurchasingModule.Receive)
                ? [new RecordActionDto("purchasing.receive", T("purchasing.Action.Receive"), PurchasingModule.ReceiptIcon, PurchasingModule.ReceivePage + "?id=" + document.Id.ToString("D"))]
                : []);
    }
}
