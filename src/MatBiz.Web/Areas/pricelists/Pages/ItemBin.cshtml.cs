using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Pricelists;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages;

/// <summary>The bin of an item in one location (<c>/pricelists/ItemBin?item=&amp;location=</c>); "Speichern und naechste" goes to the next location.</summary>
[RequireRight(PricelistRights.Bins)]
public sealed class ItemBinModel(BinService bins, IItemReader items, IBizHost host) : PricelistsPage(host)
{
    [BindProperty(SupportsGet = true, Name = "item")]
    public Guid ItemId { get; set; }

    [BindProperty(SupportsGet = true, Name = "location")]
    public Guid LocationId { get; set; }

    [BindProperty]
    public Guid? BinId { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    public string ItemName { get; private set; } = string.Empty;

    public ItemBinDto Place { get; private set; } = null!;

    /// <summary>The bins of the location, "keiner" first.</summary>
    public IReadOnlyList<Choice> Choices { get; private set; } = [];

    /// <summary>Whether there is a location after this one.</summary>
    public bool HasNext => _next is not null;

    private Guid? _next;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        (BinId, Revision) = (Place.BinId, Place.Revision);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(bool next, CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (await TryAsync(() => bins.AssignAsync(ItemId, LocationId, BinId, Revision, ct)) is { } answer)
        {
            return answer;
        }

        Flash(Text.T("pricelists.ItemBin.Saved"));
        return Redirect(next && _next is { } following
            ? $"{PricelistsModule.Pages}/ItemBin?item={ItemId:D}&location={following:D}"
            : $"{PricelistsModule.ItemBinsPage}?id={ItemId:D}");
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        try
        {
            var places = (await bins.ForItemAsync(ItemId, ct)).ToList();
            var at = places.FindIndex(p => p.LocationId == LocationId);
            if (at < 0)
            {
                return false;
            }

            Place = places[at];
            _next = at + 1 < places.Count ? places[at + 1].LocationId : null;
        }
        catch (BizException ex) when (ex.Code is "not_found" or "module_off")
        {
            return false;
        }

        ItemName = (await items.FindAsync(ItemId, ct))?.Name ?? string.Empty;
        var offered = (await bins.OfLocationAsync(LocationId, ct)).ToList();
        if (Place.BinId is { } now && offered.All(b => b.Id != now) && await bins.FindAsync(now, ct) is { } unused)
        {
            // the bin it lies in is offered also when it is out of use
            offered.Insert(0, unused);
        }

        Choices = [new Choice(string.Empty, Text.T("pricelists.ItemBin.None")), .. offered.Select(b => new Choice(b.Id.ToString("D"), b.Name is null ? b.Code : b.Code + " \u00b7 " + b.Name))];
        return true;
    }
}
