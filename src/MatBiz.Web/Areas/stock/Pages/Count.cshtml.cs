using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Texts;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Stock.Pages;

/// <summary>Counts one item at one location (<c>/stock/Count?item=&amp;location=</c>): what was counted is the truth, the difference is booked.</summary>
[RequireRight(StockModule.Book)]
public sealed class CountModel(StockService stock, LocationService locations) : StockFormPage(stock, locations)
{
    [BindProperty(SupportsGet = true, Name = "location")]
    public Guid? LocationId { get; set; }

    [BindProperty]
    public string? Counted { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    /// <summary>What the books say of the item, for each location: "Hauptlager 12 Stueck".</summary>
    public string? Places => Level is null ? null : string.Join(" \u00b7 ", Level.Locations.Select(l => l.Name + " " + StockView.Quantity(l.OnHand, Level.Unit)));

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        await LoadAsync(ct);

        // the location where most of the item lies, else the default one
        LocationId ??= Level?.Locations.OrderByDescending(l => l.OnHand).FirstOrDefault()?.LocationId ?? DefaultLocation;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var counted = Number(Counted, nameof(Counted));
        MovementDto? booked = null;
        if (await TryAsync(
                async () => booked = await Stock.CountAsync(new CountInput { ItemId = ItemId, LocationId = LocationId, Counted = counted, Note = Note }, ct),
                field => field == nameof(CountInput.LocationId) ? "location" : field))
        {
            Flash(Text.T("stock.Booked", StockView.Signed(booked!.Quantity, booked.Unit), booked.ItemName, StockView.Quantity(booked.Balance)));
            return After(next: false, string.Empty);
        }

        await LoadAsync(ct);
        return Page();
    }
}
