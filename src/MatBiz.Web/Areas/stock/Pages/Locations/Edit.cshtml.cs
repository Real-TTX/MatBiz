using MatBiz.Contracts;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Texts;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Stock.Pages.Locations;

/// <summary>A location as a page of its own: new, change, delete (one with movements is taken out of use instead).</summary>
[RequireRight(StockModule.Manage)]
public sealed class EditModel(LocationService locations) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Address { get; set; }

    [BindProperty]
    public bool IsDefault { get; set; }

    [BindProperty]
    public bool IsActive { get; set; }

    /// <summary>The location as it is stored; null for a new one.</summary>
    public LocationDto? Stored { get; private set; }

    /// <summary>Whether there is a location already: the first one is the default one without asking.</summary>
    public bool HasOthers { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        IsActive = true;
        if (Stored is { } stored)
        {
            (Revision, Code, Name, Address, IsDefault, IsActive) = (stored.Revision, stored.Code, stored.Name, stored.Address, stored.IsDefault, stored.IsActive);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            await locations.SaveAsync(new LocationInput { Id = Id, Code = Code, Name = Name, Address = Address, IsDefault = IsDefault, IsActive = IsActive, Revision = Revision }, ct: ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await LoadAsync(ct) ? Page() : NotFound();
        }

        Flash(Text.T(Id is null ? "stock.Locations.Created" : "stock.Locations.Saved"));
        return Redirect("/stock/Locations");
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await locations.DeleteAsync(id, Revision, ct);
        }
        catch (BizException ex)
        {
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
            return await LoadAsync(ct) ? Page() : NotFound();
        }

        Flash(Text.T("stock.Locations.Deleted"));
        return Redirect("/stock/Locations");
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        var all = await locations.ListAsync(all: true, ct);
        Stored = Id is { } id ? all.FirstOrDefault(l => l.Id == id) : null;
        HasOthers = all.Any(l => l.Id != Id);
        return Id is null || Stored is not null;
    }
}
