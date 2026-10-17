using MatBiz.Modules.Invoicing.Data;
using MatBiz.Modules.Invoicing.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Invoicing.Pages;

/// <summary>An invoice or credit note for paper (or "print as PDF"): with the details an invoice must carry (sender, tax number, service date, VAT per rate).</summary>
[RequirePermission(InvoicingModule.Permissions.Read)]
public sealed class PrintModel(InvoicingService invoicing, ISettings settings) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    public Invoice Invoice { get; private set; } = null!;

    public IReadOnlyList<VatAmount> Vat { get; private set; } = [];

    public string? Setting(string key) => settings.Get(InvoicingModule.ModuleId, key);

    public string Money(decimal amount) => Fmt.Money(amount, Invoice.Currency);

    public string Title => Invoice.Kind == InvoiceKind.Invoice ? "Rechnung" : "Gutschrift";

    public async Task<IActionResult> OnGetAsync()
    {
        if (await invoicing.FindAsync(Id, HttpContext.RequestAborted) is not { } invoice)
        {
            return NotFound();
        }

        Invoice = invoice;
        Vat = InvoicingService.VatGroups(invoice.Lines);
        return Page();
    }
}
