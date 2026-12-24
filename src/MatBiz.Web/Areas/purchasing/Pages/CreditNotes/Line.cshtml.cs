using MatBiz.Contracts.Purchasing;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Purchasing.Pages.CreditNotes;

/// <summary>The page of one line of a credit note of a supplier (<c>/purchasing/CreditNotes/Line?document=</c>).</summary>
[RequireRight(PurchasingRights.InvoicesRead)]
public sealed class LineModel(IServiceProvider services) : DocumentLinePage(services)
{
    protected override string TypeId => PurchasingDocuments.CreditNote;
}
