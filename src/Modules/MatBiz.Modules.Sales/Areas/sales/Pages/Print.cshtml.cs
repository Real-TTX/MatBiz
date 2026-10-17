using MatBiz.Modules.Sales.Data;
using MatBiz.Modules.Sales.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Sales.Pages;

/// <summary>A quote or an order as a page for paper (or "print as PDF" of the browser): sender, address, lines, totals per VAT rate, terms.</summary>
[RequirePermission(SalesModule.Permissions.Read)]
public sealed class PrintModel(SalesService sales, ISettings settings) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    public SalesDocument Document { get; private set; } = null!;

    public IReadOnlyList<VatGroup> Vat { get; private set; } = [];

    public string? CompanyName => settings.Get(SalesModule.ModuleId, SalesModule.Settings.CompanyName);

    public string? CompanyAddress => settings.Get(SalesModule.ModuleId, SalesModule.Settings.CompanyAddress);

    public string Title => Document.Kind == SalesKind.Quote ? "Angebot" : "Auftragsbestätigung";

    public string Money(decimal amount) => Fmt.Money(amount, Document.Currency);

    public async Task<IActionResult> OnGetAsync()
    {
        if (await sales.FindAsync(Id, HttpContext.RequestAborted) is not { } document)
        {
            return NotFound();
        }

        Document = document;
        Vat = SalesService.VatGroups(document.Lines);
        return Page();
    }
}
