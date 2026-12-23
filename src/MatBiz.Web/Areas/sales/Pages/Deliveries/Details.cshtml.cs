using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Sales;
using MatBiz.Sales;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Sales.Pages.Deliveries;

/// <summary>
/// The view of a delivery note (<c>/sales/Deliveries/Details?id=</c>): its actions, its order and what was billed of it. "In Rechnung stellen" comes from the
/// module invoicing (<c>IRecordActions</c>).
/// </summary>
[RequireRight(SalesModule.DeliveriesRead)]
public sealed class DetailsModel(IServiceProvider services) : DocumentViewPage(services)
{
    protected override string TypeId => SalesDocuments.Delivery;

    protected override string Icon => SalesModule.DeliveryIcon;

    /// <summary>The way to an invoice is the action of the module invoicing, which takes several delivery notes into one.</summary>
    protected override bool OffersSuccessor(DocumentDto document, DocumentTypeDto type, DocumentTypeDto target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Id != InvoicingDocuments.Invoice;
    }
}
