using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages.CreditNotes;

/// <summary>The credit notes of suppliers (<c>/purchasing/CreditNotes</c>) are in the list of the invoices: leads there, with the credit notes only.</summary>
[RequireRight(PurchasingRights.InvoicesRead)]
public sealed class IndexModel : UiPageModel
{
    public IActionResult OnGet() =>
        Redirect($"{SupplierInvoiceTypes.InvoicePages}?{SupplierInvoiceList.KindFilter}={SupplierInvoiceList.CreditNoteKind}&{ListAddress.View}={ListAddress.NoView}");
}
