using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Texts;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Stock.Pages;

/// <summary>Moves goods from one location to another (<c>/stock/Transfer?item=&amp;from=</c>).</summary>
[RequireRight(StockModule.Book)]
public sealed class TransferModel(StockService stock, LocationService locations) : StockFormPage(stock, locations)
{
    [BindProperty(SupportsGet = true, Name = "from")]
    public Guid? FromLocationId { get; set; }

    [BindProperty(Name = "to")]
    public Guid? ToLocationId { get; set; }

    [BindProperty]
    public string? Quantity { get; set; }

    [BindProperty]
    public DateOnly? MovementDate { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    /// <summary>What is there of the item where: "Hauptlager 12 Stueck".</summary>
    public string? Places => Level is null ? null : string.Join(" \u00b7 ", Level.Locations.Select(l => l.Name + " " + StockView.Quantity(l.OnHand, Level.Unit)));

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        await LoadAsync(ct);

        // the location where most of the item lies, else the default one
        FromLocationId ??= Level?.Locations.OrderByDescending(l => l.OnHand).FirstOrDefault()?.LocationId ?? DefaultLocation;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(bool next, CancellationToken ct)
    {
        var quantity = Number(Quantity, nameof(Quantity));
        if (await TryAsync(
                async () => await Stock.TransferAsync(
                    new TransferInput { ItemId = ItemId, FromLocationId = FromLocationId, ToLocationId = ToLocationId, Quantity = quantity, MovementDate = MovementDate, Note = Note }, ct),
                field => field switch
                {
                    nameof(TransferInput.FromLocationId) => "from",
                    nameof(TransferInput.ToLocationId) => "to",
                    _ => field,
                }))
        {
            Flash(Text.T("stock.Transferred"));
            return After(next, $"/stock/Transfer?from={FromLocationId}");
        }

        await LoadAsync(ct);
        return Page();
    }
}
