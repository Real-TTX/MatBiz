using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Texts;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Stock.Pages.Stocktakes;

/// <summary>
/// One item of a stocktake (<c>/stock/Stocktakes/Line?id=&amp;item=</c>): what the books say and what was counted, "Speichern und naechste" goes to the
/// next item nobody counted yet. Without an item: one that is on the shelf but not on the stocktake. It sends no revision, so several people can count
/// the same location at once; whoever counts an item last is right.
/// </summary>
[RequireRight(StockModule.Book)]
public sealed class LineModel(StocktakeService stocktakes, StockService stock, LocationService locations) : StockFormPage(stock, locations)
{
    /// <summary>The stocktake.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? Counted { get; set; }

    public StocktakeDto Stocktake { get; private set; } = null!;

    /// <summary>The item on the stocktake; null for one to add.</summary>
    public StocktakeLineDto? Line { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await ShowAsync(ct) is { } answer)
        {
            return answer;
        }

        Counted = StockView.Field(Line?.Counted);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(bool next, CancellationToken ct)
    {
        var counted = Number(Counted, nameof(Counted));
        if (ItemId is null)
        {
            AddError("item", Text.T("stock.Error.ItemRequired"));
        }

        if (next && counted is null && ModelState.IsValid)
        {
            AddError(nameof(Counted), Text.T("stock.Error.CountedRequired"));
        }

        StocktakeDto? saved = null;
        if (await TryAsync(async () => saved = await stocktakes.SetCountsAsync(Id, new StocktakeCountsInput { Counts = [new StocktakeCountInput(ItemId!.Value, counted)] }, ct)))
        {
            if (next && NextHref(saved!, ItemId) is { } href)
            {
                return Redirect(href);
            }

            Flash(Text.T(saved!.Counted == saved.Lines ? "stock.Stocktakes.AllCounted" : "stock.Stocktakes.LineSaved"));
            return Redirect(EditModel.Href(Id));
        }

        var answer = await ShowAsync(ct);
        if (answer is RedirectResult)
        {
            // posted meanwhile: what was typed is not taken, and the page it leads to says why
            FlashError(Text.T("stock.Error.StocktakePosted"));
        }

        return answer ?? Page();
    }

    /// <summary>The page of one item of a stocktake.</summary>
    public static string Href(Guid stocktake, Guid item) => $"/stock/Stocktakes/Line?id={stocktake:D}&item={item:D}";

    /// <summary>The next item of <paramref name="stocktake"/> nobody counted, after <paramref name="item"/> and then from the top; null when there is none.</summary>
    public static string? NextHref(StocktakeDto stocktake, Guid? item)
    {
        ArgumentNullException.ThrowIfNull(stocktake);
        var from = stocktake.Items.ToList().FindIndex(l => l.ItemId == item) + 1;
        return stocktake.Items.Skip(from).Concat(stocktake.Items.Take(from)).FirstOrDefault(l => l.Counted is null) is { } next ? Href(stocktake.Id, next.ItemId) : null;
    }

    /// <summary>Reads what the page draws; an answer when there is nothing to count (gone, posted).</summary>
    private async Task<IActionResult?> ShowAsync(CancellationToken ct)
    {
        if (await stocktakes.GetAsync(Id, ct) is not { } stocktake)
        {
            return NotFound();
        }

        if (stocktake.Status == StocktakeStatus.Posted)
        {
            return Redirect(EditModel.Href(Id));
        }

        Stocktake = stocktake;
        Line = stocktake.Items.FirstOrDefault(l => l.ItemId == ItemId);
        await LoadAsync(ct);
        return null;
    }
}
