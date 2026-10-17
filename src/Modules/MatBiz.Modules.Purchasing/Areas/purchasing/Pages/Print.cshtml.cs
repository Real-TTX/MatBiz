using MatBiz.Modules.Purchasing.Data;
using MatBiz.Modules.Purchasing.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Purchasing.Pages;

/// <summary>A purchase order as a page for paper (or "print as PDF" of the browser).</summary>
[RequirePermission(PurchasingModule.Permissions.Read)]
public sealed class PrintModel(PurchasingService purchasing, ISettings settings) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    public PurchaseOrder Order { get; private set; } = null!;

    public IReadOnlyList<(decimal Rate, decimal Net, decimal Vat)> Vat { get; private set; } = [];

    public string? CompanyName => settings.Get(PurchasingModule.ModuleId, PurchasingModule.Settings.CompanyName);

    public string? CompanyAddress => settings.Get(PurchasingModule.ModuleId, PurchasingModule.Settings.CompanyAddress);

    public string Money(decimal amount) => Fmt.Money(amount, Order.Currency);

    public async Task<IActionResult> OnGetAsync()
    {
        if (await purchasing.FindAsync(Id, HttpContext.RequestAborted) is not { } order)
        {
            return NotFound();
        }

        Order = order;
        Vat = PurchasingService.VatGroups(order.Lines);
        return Page();
    }
}
