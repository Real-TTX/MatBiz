using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Records;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Stock.Pages;

/// <summary>
/// The tab "Bestand" of an item (<c>/stock/Item?id=</c>, K-13): how much is there and where, what confirmed orders hold, the latest movements, and the
/// ways to book. 404 for an item the stock keeps no count of.
/// </summary>
[RequireRight(StockModule.Read)]
public sealed class ItemModel(StockService stock, IRecordLinks links, IRecordContributions contributions) : PageModel
{
    /// <summary>How many reservations and movements the tab shows.</summary>
    public const int Rows = 10;

    /// <summary>The key of the tab.</summary>
    public const string Tab = "stock.item";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The head of the item with its tabs; null for whoever may read stocks but no items.</summary>
    public RecordHeadModel? Head { get; private set; }

    public StockLevelDto Level { get; private set; } = null!;

    public PageResult<ReservationDto> Reservations { get; private set; } = null!;

    public PageResult<MovementDto> Movements { get; private set; } = null!;

    public string Currency { get; private set; } = string.Empty;

    public bool CanBook => stock.CanBook;

    public bool CanManage => stock.CanManage;

    public IRecordLinks Links => links;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await stock.LevelAsync(Id, ct) is not { } level)
        {
            return NotFound();
        }

        Level = level;
        Head = await RecordView.HeadAsync(links, contributions, new RecordRef(StockModule.ItemType, Id), Tab, ct);
        var latest = ListRequest.Default with { PageSize = Rows };
        Reservations = await stock.ReservationsAsync(latest, Id, ct);
        Movements = await stock.MovementsAsync(latest, Id, ct);
        Currency = await stock.CurrencyAsync(ct);
        return Page();
    }

    /// <summary>The page of the order <paramref name="reservation"/> belongs to; null while sales is off, and for whoever may not read orders.</summary>
    public string? OrderHref(ReservationDto reservation)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        return reservation.OrderId is { } order ? links.HrefOf(new RecordRef(Contracts.Sales.SalesDocuments.Order, order)) : null;
    }
}
