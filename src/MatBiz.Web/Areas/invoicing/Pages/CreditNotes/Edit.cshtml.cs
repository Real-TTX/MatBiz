using MatBiz.Contracts.Invoicing;
using MatBiz.Invoicing;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Invoicing.Pages.CreditNotes;

/// <summary>
/// The editor of the draft of a credit note (<c>/invoicing/CreditNotes/Edit?id=</c>): the lines of the invoice with what is given back. There is no
/// new one here: a credit note starts at its invoice (<c>Gutschrift</c>).
/// </summary>
[RequireRight(InvoicingModule.Read)]
public sealed class EditModel(IServiceProvider services) : DocumentEditPage(services)
{
    protected override string TypeId => InvoicingDocuments.CreditNote;

    public override void OnPageHandlerExecuting(Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        base.OnPageHandlerExecuting(context);
        if (Id is null && HttpMethods.IsGet(Request.Method) && context.HandlerMethod?.Name is null)
        {
            context.Result = Redirect(InvoicingModule.InvoicePages);
        }
    }
}
