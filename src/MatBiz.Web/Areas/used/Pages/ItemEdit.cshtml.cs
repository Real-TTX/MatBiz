using MatBiz.Contracts.Used;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Used.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Used.Pages;

/// <summary>What is known of an item as used goods (<c>/used/ItemEdit?id=</c>). The purchase price is a field only for whoever may see it, and only while no voucher gave it.</summary>
[RequireRight(UsedRights.Write)]
public sealed class ItemEditModel(UsedItemService pieces, ILookups lookups, IBizHost host) : UsedPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Condition { get; set; }

    [BindProperty]
    public string? ConditionNote { get; set; }

    [BindProperty]
    public string? SerialNumber { get; set; }

    [BindProperty]
    public bool IsUnique { get; set; }

    [BindProperty]
    public bool MarginScheme { get; set; }

    [BindProperty]
    public string? PurchasePrice { get; set; }

    [BindProperty]
    public DateOnly? PurchaseDate { get; set; }

    public UsedItemDto Piece { get; private set; } = null!;

    /// <summary>The conditions on offer, with that of the piece.</summary>
    public IReadOnlyList<Choice> Conditions { get; private set; } = [];

    /// <summary>The currency of the company: every purchase price is in it.</summary>
    public string Currency { get; private set; } = string.Empty;

    /// <summary>Whether the purchase price is a field.</summary>
    public bool TypesPrice => Piece is { SeesPurchase: true, PurchaseLocked: null };

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        (Revision, Condition, ConditionNote, SerialNumber) = (Piece.Revision, Piece.Condition, Piece.ConditionNote, Piece.SerialNumber);

        // a new piece is most often a single one; the tax is never assumed
        (IsUnique, MarginScheme) = (Piece.Revision == 0 || Piece.IsUnique, Piece.MarginScheme);
        (PurchasePrice, PurchaseDate) = (Piece.PurchasePrice is { } price ? DocumentFormat.Price(price, Language) : null, Piece.PurchaseDate);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        var input = new UsedItemInput
        {
            Revision = Revision,
            Condition = Condition,
            ConditionNote = ConditionNote,
            SerialNumber = SerialNumber,
            IsUnique = IsUnique,
            MarginScheme = MarginScheme,
            PurchasePrice = TypesPrice ? ReadAmount(PurchasePrice, nameof(PurchasePrice)) : null,
            PurchaseDate = TypesPrice ? PurchaseDate : null,
        };
        if (await TryAsync(() => pieces.SaveAsync(Id, input, ct)) is { } refused)
        {
            return refused;
        }

        Flash(Text.T("used.Item.Saved"));
        return Redirect(UsedView.Item(Id));
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        // the form shows what it changes: who may write needs to read as well
        if (!Has(UsedRights.Read) || await pieces.GetAsync(Id, ct) is not { } piece)
        {
            return false;
        }

        Piece = piece;
        Currency = await pieces.CurrencyAsync(ct);
        Conditions = [.. (await lookups.ValuesAsync(UsedNames.ConditionLookup, includeInactive: true, ct)).Where(v => v.Active || v.Key == piece.Condition).Select(v => new Choice(v.Key, v.Label))];
        return true;
    }
}
