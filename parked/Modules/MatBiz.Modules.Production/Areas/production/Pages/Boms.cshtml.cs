using System.Globalization;
using MatBiz.Modules.Production.Data;
using MatBiz.Modules.Production.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Production.Pages;

/// <summary>The bills of materials, and the form to set the one of an article (existing lines plus a few empty ones).</summary>
[RequirePermission(ProductionModule.Permissions.Read)]
public sealed class BomsModel(ProductionService production, IPlatformContext platform) : PageModelBase
{
    public sealed class LineModel
    {
        public long? ComponentId { get; set; }

        public decimal? Quantity { get; set; }
    }

    /// <summary>The article whose bill is edited.</summary>
    [BindProperty(SupportsGet = true)]
    public long? Product { get; set; }

    [BindProperty]
    public List<LineModel> Lines { get; set; } = [];

    [BindProperty]
    public string? Notes { get; set; }

    public List<Bom> All { get; private set; } = [];

    public Dictionary<long, ProductRef> Known { get; private set; } = [];

    public List<SelectListItem> Articles { get; private set; } = [];

    public List<SelectListItem> Components { get; private set; } = [];

    public string? Error { get; private set; }

    public bool CanEdit => platform.Has(ProductionModule.Permissions.Boms);

    public bool CanWrite => platform.Has(ProductionModule.Permissions.Write);

    public async Task OnGetAsync()
    {
        if (Product is { } id && await production.BomOfAsync(id, HttpContext.RequestAborted) is { } bom)
        {
            Lines = [.. bom.Lines.Select(l => new LineModel { ComponentId = l.ComponentId, Quantity = l.Quantity })];
            Notes = bom.Notes;
        }

        await LoadAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!CanEdit)
        {
            return Forbid();
        }

        var lines = Lines.Where(l => l.ComponentId is not null).Select(l => new BomLineInput(l.ComponentId!.Value, l.Quantity ?? 0)).ToList();
        var result = await production.SaveBomAsync(Product ?? 0, new BomInput(lines, Notes), HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            Error = string.Join(" ", result.Errors.Values);
            await LoadAsync();
            return Page();
        }

        Flash("Die Stückliste ist gespeichert.");
        return Redirect($"/production/Boms?product={Product}#bom-form");
    }

    private async Task LoadAsync()
    {
        Head("Stücklisten", platform.TenantName, ("Artikel & Lager", null), ("Stücklisten", null));
        var ct = HttpContext.RequestAborted;
        All = await production.Boms().ToListAsync(ct);
        Known = await production.Products().ToDictionaryAsync(p => p.ProductId, ct);
        var goods = Known.Values.Where(p => p.Kind != "Service").OrderBy(p => p.Name).ToList();
        Articles = [.. goods.Select(p => new SelectListItem($"{p.Name} ({p.Number})", p.ProductId.ToString(CultureInfo.InvariantCulture)))];
        Components = [.. Articles.Where(a => a.Value != Product?.ToString(CultureInfo.InvariantCulture))];
        var rows = Math.Max(5, Lines.Count(l => l.ComponentId is not null) + 3);
        Lines = [.. Lines.Where(l => l.ComponentId is not null)];
        while (Lines.Count < rows)
        {
            Lines.Add(new LineModel());
        }
    }

    public string Name(long productId) => Known.GetValueOrDefault(productId) is { } p ? p.Name : $"Artikel {productId}";
}
