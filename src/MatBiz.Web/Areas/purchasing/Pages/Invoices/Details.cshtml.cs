using MatBiz.Contracts.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages.Invoices;

/// <summary>The view of an invoice of a supplier (<c>/purchasing/Invoices/Details?id=</c>).</summary>
[RequireRight(PurchasingRights.InvoicesRead)]
public sealed class DetailsModel(IServiceProvider services, IncomingInvoiceService invoices, InvoiceMatchService matches, PayablesService payables)
    : SupplierPaperViewPage(services, invoices, matches, payables)
{
    protected override string TypeId => PurchasingDocuments.Invoice;
}
