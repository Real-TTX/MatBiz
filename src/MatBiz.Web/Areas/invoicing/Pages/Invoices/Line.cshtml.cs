using MatBiz.Contracts.Invoicing;
using MatBiz.Invoicing;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Areas.Invoicing.Pages.Invoices;

/// <summary>The page of one line of an invoice (<c>/invoicing/Invoices/Line?document=</c>).</summary>
[RequireRight(InvoicingModule.Read)]
public sealed class LineModel(IServiceProvider services) : DocumentLinePage(services)
{
    protected override string TypeId => InvoicingDocuments.Invoice;
}
