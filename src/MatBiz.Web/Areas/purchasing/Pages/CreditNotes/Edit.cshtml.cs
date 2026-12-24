using MatBiz.Contracts.Purchasing;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages.CreditNotes;

/// <summary>The editor of a credit note of a supplier (<c>/purchasing/CreditNotes/Edit</c>).</summary>
[RequireRight(PurchasingRights.InvoicesRead)]
public sealed class EditModel(IServiceProvider services) : SupplierPaperEditPage(services)
{
    protected override string TypeId => PurchasingDocuments.CreditNote;
}
