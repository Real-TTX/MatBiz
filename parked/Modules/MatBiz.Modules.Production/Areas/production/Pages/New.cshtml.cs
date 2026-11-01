using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Production.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Production.Pages;

/// <summary>A new production order for an article with a bill of materials.</summary>
[RequirePermission(ProductionModule.Permissions.Write)]
public sealed class NewModel(ProductionService production) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Artikel")] public long? ProductId { get; set; }
        [Display(Name = "Menge")] public decimal? Quantity { get; set; }
        [Display(Name = "Start")] public DateOnly? PlannedStart { get; set; }
        [Display(Name = "Termin")] public DateOnly? DueDate { get; set; }
        [Display(Name = "Notizen")] public string? Notes { get; set; }
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public List<SelectListItem> Products { get; private set; } = [];

    public async Task OnGetAsync(long? product)
    {
        Input.ProductId = product;
        Input.PlannedStart = production.Today;
        await PrepareAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var result = await production.CreateOrderAsync(new ProductionOrderInput(Input.ProductId ?? 0, Input.Quantity ?? 0, Input.PlannedStart, Input.DueDate, Input.Notes), HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError("Input." + field, message);
            }

            await PrepareAsync();
            return Page();
        }

        Flash($"Fertigungsauftrag {result.Value!.Number} ist angelegt.");
        return Redirect($"/production/Details?id={result.Value.Id}");
    }

    private async Task PrepareAsync()
    {
        ViewData["ActiveHref"] = "/production";
        Head("Neuer Fertigungsauftrag", null, ("Fertigungsaufträge", "/production"), ("Neu", null));
        var withBom = await production.Boms().Select(b => b.ProductId).ToListAsync(HttpContext.RequestAborted);
        Products = [.. (await production.Products().Where(p => withBom.Contains(p.ProductId)).OrderBy(p => p.Name).ToListAsync(HttpContext.RequestAborted))
            .Select(p => new SelectListItem($"{p.Name} ({p.Number})", p.ProductId.ToString(CultureInfo.InvariantCulture)))];
    }
}
