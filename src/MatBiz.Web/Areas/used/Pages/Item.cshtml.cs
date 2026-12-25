using MatBiz.Contracts.Records;
using MatBiz.Contracts.Used;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Used.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Used.Pages;

/// <summary>The tab "Gebrauchtware" of an item (<c>/used/Item?id=</c>, K-13): condition, serial number, whether it can still be sold, and what it cost for whoever may see it.</summary>
[RequireRight(UsedRights.Read)]
public sealed class ItemModel(UsedItemService pieces, IRecordLinks links, IRecordContributions contributions, IBizHost host) : UsedPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The head of the item with its tabs; null for whoever may read used goods but no items.</summary>
    public RecordHeadModel? Head { get; private set; }

    public UsedItemDto Piece { get; private set; } = null!;

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Whether the person may change it.</summary>
    public bool CanWrite => pieces.CanWrite;

    /// <summary>Whether a voucher can be written for it now.</summary>
    public bool CanBuy => Piece.Revision > 0 && Has(UsedRights.Voucher) && Has(UsedRights.Margin) && !(Piece is { IsUnique: true, Status: UsedItemStatus.Available, VoucherId: not null });

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await pieces.GetAsync(Id, ct) is not { } piece)
        {
            return NotFound();
        }

        Piece = piece;
        Currency = await pieces.CurrencyAsync(ct);
        Head = await RecordView.HeadAsync(links, contributions, new RecordRef(UsedTabs.ItemType, Id), UsedTabs.Item, ct);
        return Page();
    }
}
