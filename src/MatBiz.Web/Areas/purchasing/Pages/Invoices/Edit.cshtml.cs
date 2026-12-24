using MatBiz.Contracts.Purchasing;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages.Invoices;

/// <summary>The editor of an invoice of a supplier (<c>/purchasing/Invoices/Edit</c>).</summary>
[RequireRight(PurchasingRights.InvoicesRead)]
public sealed class EditModel(IServiceProvider services) : SupplierPaperEditPage(services)
{
    protected override string TypeId => PurchasingDocuments.Invoice;
}
