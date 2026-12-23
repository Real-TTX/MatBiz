using MatBiz.Invoicing;
using MatBiz.Invoicing.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Invoicing.Pages.CreditNotes;

/// <summary>The address of the credit notes: the list of the invoices with only them (there is one list for both).</summary>
[RequireRight(InvoicingModule.Read)]
public sealed class IndexModel : PageModel
{
    public IActionResult OnGet() => Redirect($"{InvoicingModule.InvoicePages}?{InvoiceList.KindFilter}=creditNote&view=all");
}
