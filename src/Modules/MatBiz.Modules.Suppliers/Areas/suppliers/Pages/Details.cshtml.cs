using MatBiz.Modules.Suppliers.Data;
using MatBiz.Modules.Suppliers.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Suppliers.Pages;

/// <summary>A supplier: contact, terms, and (with the right "Einkaufskonditionen") the purchase prices per article.</summary>
[RequirePermission(SuppliersModule.Permissions.Read)]
public sealed class DetailsModel(SupplierService suppliers, IPlatformContext platform, ICustomFields customFields, IRecordLinks links) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    public Supplier Supplier { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplay> CustomValues { get; private set; } = [];

    public string? CompanyHref { get; private set; }

    public List<(SupplierPrice Price, ProductRef? Product)> Prices { get; private set; } = [];

    public bool CanWrite => platform.Has(SuppliersModule.Permissions.Write);

    public bool SeesPrices => platform.Has(SuppliersModule.Permissions.Prices);

    public bool CanShare => platform.Has(PlatformPermissions.Share);

    public string ShareUrl => $"/Shares/Create?type={SupplierShare.Type}&id={Id}&returnUrl={Uri.EscapeDataString($"/suppliers/Details?id={Id}")}";

    public async Task<IActionResult> OnGetAsync()
    {
        if (await suppliers.FindAsync(Id, HttpContext.RequestAborted) is not { } supplier)
        {
            return NotFound();
        }

        Supplier = supplier;
        CustomValues = await customFields.DisplayAsync(SuppliersModule.Records.Supplier, supplier.CustomValues, HttpContext.RequestAborted);
        CompanyHref = links.Href("crm.customer", supplier.CompanyId);
        if (SeesPrices)
        {
            Prices = await suppliers.PricesAsync(Id, HttpContext.RequestAborted);
        }

        ViewData["OwnHead"] = true;
        ViewData["ActiveHref"] = "/suppliers";
        Head(supplier.Name, supplier.Number, ("Einkauf", null), ("Lieferanten", "/suppliers"), (supplier.Name, null));
        return Page();
    }

    public async Task<IActionResult> OnPostDeletePriceAsync(long priceId)
    {
        if (!SeesPrices)
        {
            return Forbid();
        }

        if (await suppliers.DeletePriceAsync(Id, priceId, HttpContext.RequestAborted))
        {
            Flash("Der Einkaufspreis ist entfernt.");
        }

        return Redirect($"/suppliers/Details?id={Id}&tab=prices");
    }
}
