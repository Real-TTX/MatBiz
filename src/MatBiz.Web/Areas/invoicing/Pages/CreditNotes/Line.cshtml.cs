using MatBiz.Contracts.Invoicing;
using MatBiz.Invoicing;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Invoicing.Pages.CreditNotes;

/// <summary>The page of one line of a credit note (<c>/invoicing/CreditNotes/Line?document=</c>): how much of the line of the invoice is given back.</summary>
[RequireRight(InvoicingModule.Read)]
public sealed class LineModel(IServiceProvider services) : DocumentLinePage(services)
{
    protected override string TypeId => InvoicingDocuments.CreditNote;
}
