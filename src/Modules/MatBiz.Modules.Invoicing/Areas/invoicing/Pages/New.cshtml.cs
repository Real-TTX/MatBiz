using System.Globalization;
using MatBiz.Modules.Invoicing.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Invoicing.Pages;

/// <summary>A new invoice: from a confirmed or completed order (with its lines), or empty for a customer.</summary>
[RequirePermission(InvoicingModule.Permissions.Write)]
public sealed class NewModel(InvoicingService invoicing) : PageModelBase
{
    [BindProperty]
    public long? OrderId { get; set; }

    [BindProperty]
    public long? CustomerId { get; set; }

    public List<SelectListItem> Orders { get; private set; } = [];

    public List<SelectListItem> Customers { get; private set; } = [];

    public string? Error { get; private set; }

    public async Task OnGetAsync() => await PrepareAsync();

    public async Task<IActionResult> OnPostOrderAsync()
    {
        var result = await invoicing.CreateFromOrderAsync(OrderId ?? 0, HttpContext.RequestAborted);
        return await DoneAsync(result);
    }

    public async Task<IActionResult> OnPostCustomerAsync()
    {
        var result = await invoicing.CreateDraftAsync(CustomerId ?? 0, HttpContext.RequestAborted);
        return await DoneAsync(result);
    }

    private async Task<IActionResult> DoneAsync(ChangeResult<Data.Invoice> result)
    {
        if (result.Succeeded)
        {
            Flash("Der Entwurf ist angelegt. Prüfe ihn und stelle ihn aus.");
            return Redirect($"/invoicing/Details?id={result.Value!.Id}");
        }

        Error = result.Errors.Values.First();
        await PrepareAsync();
        return Page();
    }

    private async Task PrepareAsync()
    {
        ViewData["Width"] = "narrow";
        ViewData["ActiveHref"] = "/invoicing";
        Head("Neue Rechnung", null, ("Finanzen", null), ("Rechnungen", "/invoicing"), ("Neu", null));
        Orders = [.. (await invoicing.OpenOrdersAsync(HttpContext.RequestAborted)).Select(o => new SelectListItem(
            $"{o.Number} · {o.CustomerName} · {Fmt.Money(o.NetTotal, invoicing.Currency)} netto", o.OrderId.ToString(CultureInfo.InvariantCulture)))];
        Customers = [.. (await invoicing.CustomersAsync(HttpContext.RequestAborted)).Select(c => new SelectListItem($"{c.Name} ({c.Number})", c.CustomerId.ToString(CultureInfo.InvariantCulture)))];
    }
}
