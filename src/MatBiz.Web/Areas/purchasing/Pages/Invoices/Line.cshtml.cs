using MatBiz.Contracts.Purchasing;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages.Invoices;

/// <summary>The page of one line of an invoice of a supplier (<c>/purchasing/Invoices/Line?document=</c>).</summary>
[RequireRight(PurchasingRights.InvoicesRead)]
public sealed class LineModel(IServiceProvider services) : DocumentLinePage(services)
{
    protected override string TypeId => PurchasingDocuments.Invoice;
}
