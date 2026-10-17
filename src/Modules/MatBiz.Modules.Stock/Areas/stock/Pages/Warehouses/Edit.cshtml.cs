using System.ComponentModel.DataAnnotations;
using MatBiz.Modules.Stock.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Stock.Pages.Warehouses;

/// <summary>Creates and changes a warehouse. A warehouse is never deleted: its movements stay in the journal.</summary>
[RequirePermission(StockModule.Permissions.Manage)]
public sealed class EditModel(StockService stock) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Kürzel")]
        public string? Code { get; set; }

        [Display(Name = "Name")]
        public string? Name { get; set; }

        [Display(Name = "Anschrift")]
        public string? Address { get; set; }

        [Display(Name = "Standardlager")]
        public bool IsDefault { get; set; }
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            var warehouse = (await stock.WarehousesAsync(HttpContext.RequestAborted)).FirstOrDefault(w => w.Id == id);
            if (warehouse is null)
            {
                return NotFound();
            }

            Input = new InputModel { Code = warehouse.Code, Name = warehouse.Name, Address = warehouse.Address, IsDefault = warehouse.IsDefault };
        }

        Prepare();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Error = await stock.SaveWarehouseAsync(Id, Input.Code, Input.Name, Input.Address, Input.IsDefault, HttpContext.RequestAborted);
        if (Error is not null)
        {
            Prepare();
            return Page();
        }

        Flash("Das Lager ist gespeichert.");
        return Redirect("/stock/Warehouses");
    }

    private void Prepare()
    {
        var title = Id is null ? "Neues Lager" : Input.Name ?? "Lager";
        ViewData["Width"] = "narrow";
        ViewData["ActiveHref"] = "/stock/Warehouses";
        Head(title, null, ("Artikel & Lager", null), ("Lagerorte", "/stock/Warehouses"), (title, null));
    }
}
