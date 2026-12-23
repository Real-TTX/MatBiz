using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Records;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Stock.Pages;

/// <summary>
/// The journal of the stock (<c>/stock/Movements</c>): every movement, the newest first; nothing in it can be changed. With <c>?item=</c> only those of
/// one item, whatever its number was at the time.
/// </summary>
[RequireRight(StockModule.Read)]
public sealed class MovementsModel(StockService stock, SavedViewService views, IRecordLinks links) : PageModel
{
    /// <summary>Only the movements of this item.</summary>
    [BindProperty(SupportsGet = true, Name = "item")]
    public Guid? ItemId { get; set; }

    /// <summary>What <see cref="ItemId"/> is called: name and number; null without one, or when nobody knows it.</summary>
    public (string Name, string Number)? Item { get; private set; }

    public ListPage<MovementDto> List { get; private set; } = null!;

    /// <summary>The currency of the costs.</summary>
    public string Currency { get; private set; } = string.Empty;

    public IRecordLinks Links => links;

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await stock.MovementDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        var movements = await stock.MovementsAsync(state.Request, ItemId, ct);
        List = ListViews.Page(
            definition, state, movements, "/stock/Movements", about: ItemId is { } id ? new Dictionary<string, string> { ["item"] = id.ToString("D") } : null);
        if (ItemId is { } item)
        {
            // one that is no longer counted is called as it was
            Item = await stock.LevelAsync(item, ct) is { } level ? (level.ItemName, level.ItemNumber)
                : movements.Items.Count > 0 ? (movements.Items[0].ItemName, movements.Items[0].ItemNumber) : null;
        }

        Currency = await stock.CurrencyAsync(ct);
    }
}
