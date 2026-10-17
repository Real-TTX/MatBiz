using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Suppliers.Data;
using MatBiz.Modules.Suppliers.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Suppliers.Pages.Prices;

/// <summary>Creates and changes a purchase price of a supplier. The articles come from the read model (the events of the module "products").</summary>
[RequirePermission(SuppliersModule.Permissions.Prices)]
public sealed class EditModel(SupplierService suppliers, IEventReplay replay) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Artikel")]
        public long ProductId { get; set; }

        [Display(Name = "Artikelnummer des Lieferanten")]
        public string? SupplierSku { get; set; }

        [Display(Name = "Preis netto")]
        public decimal? Price { get; set; }

        [Display(Name = "ab Menge")]
        public decimal? MinQuantity { get; set; } = 1m;

        [Display(Name = "Lieferzeit (Tage)")]
        public int? LeadTimeDays { get; set; }

        [Display(Name = "Bevorzugter Lieferant für diesen Artikel")]
        public bool IsPreferred { get; set; }
    }

    [BindProperty(SupportsGet = true)]
    public long SupplierId { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public Supplier Supplier { get; private set; } = null!;

    public List<SelectListItem> Products { get; private set; } = [];

    public string Back => $"/suppliers/Details?id={SupplierId}&tab=prices";

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadAsync())
        {
            return NotFound();
        }

        if (Id is { } id)
        {
            if (await suppliers.FindPriceAsync(id) is not { } price || price.SupplierId != SupplierId)
            {
                return NotFound();
            }

            Input = new InputModel
            {
                ProductId = price.ProductId, SupplierSku = price.SupplierSku, Price = price.Price, MinQuantity = price.MinQuantity,
                LeadTimeDays = price.LeadTimeDays, IsPreferred = price.IsPreferred,
            };
            await PrepareAsync();
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await LoadAsync())
        {
            return NotFound();
        }

        var input = new PriceInput
        {
            ProductId = Input.ProductId, SupplierSku = Input.SupplierSku, Price = Input.Price, MinQuantity = Input.MinQuantity,
            LeadTimeDays = Input.LeadTimeDays, IsPreferred = Input.IsPreferred,
        };
        var result = await suppliers.SavePriceAsync(SupplierId, Id, input, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.Length == 0 ? string.Empty : "Input." + field, message);
            }

            await PrepareAsync();
            return Page();
        }

        Flash("Der Einkaufspreis ist gespeichert.");
        return Redirect(Back);
    }

    /// <summary>Reads the articles that existed before this module was switched on (their stored events, once more).</summary>
    public async Task<IActionResult> OnPostCatalogAsync()
    {
        var count = await replay.ReplayAsync(SuppliersModule.ModuleId, SuppliersModule.ProductEvents, HttpContext.RequestAborted);
        Flash(count == 0 ? "Es gibt noch keine Artikel." : $"{Ui.Plural(count, "Ereignis", "Ereignisse")} eingelesen.");
        return Redirect($"/suppliers/Prices/Edit?supplierId={SupplierId}");
    }

    private async Task<bool> LoadAsync()
    {
        if (await suppliers.FindAsync(SupplierId, HttpContext.RequestAborted) is not { } supplier)
        {
            return false;
        }

        Supplier = supplier;
        await PrepareAsync();
        return true;
    }

    private async Task PrepareAsync()
    {
        var title = Id is null ? "Neuer Einkaufspreis" : "Einkaufspreis";
        ViewData["ActiveHref"] = "/suppliers";
        Head(title, Supplier.Name, ("Einkauf", null), ("Lieferanten", "/suppliers"), (Supplier.Name, Back), (title, null));

        // An article that was discontinued after its price was set stays selectable for that price.
        var products = await suppliers.OrderableProductsAsync(HttpContext.RequestAborted);
        if (Input.ProductId > 0 && products.All(p => p.ProductId != Input.ProductId))
        {
            products.AddRange((await suppliers.ProductsAsync([Input.ProductId], HttpContext.RequestAborted)).Values);
        }

        Products = [.. products.Select(p => new SelectListItem($"{p.Name} ({p.Number})", p.ProductId.ToString(CultureInfo.InvariantCulture)))];
    }
}
