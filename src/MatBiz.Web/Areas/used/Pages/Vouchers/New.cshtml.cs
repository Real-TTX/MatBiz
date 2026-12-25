using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Used;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Used;
using MatBiz.Used.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Used.Pages.Vouchers;

/// <summary>"Ankaufbeleg erstellen" at an item (<c>/used/Vouchers/New?item=</c>): the seller, the day and what was paid; the draft opens then.</summary>
[RequireRight(UsedRights.Voucher)]
public sealed class NewModel(UsedItemService pieces, VoucherDrafts drafts, IContactReader contacts, ICompanyClock clock, IBizHost host) : UsedPage(host)
{
    private const int PickSize = 20;

    [BindProperty(SupportsGet = true, Name = "item")]
    public Guid Item { get; set; }

    [BindProperty]
    public string? Seller { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    [BindProperty]
    public string? Price { get; set; }

    public UsedItemDto Piece { get; private set; } = null!;

    /// <summary>The seller chosen, for the picker.</summary>
    public IReadOnlyList<Choice> Chosen { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        Date = await clock.TodayAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        var seller = Guid.TryParse(Seller, out var chosen) ? await contacts.FindAsync(chosen, ct) : null;
        if (seller is null)
        {
            AddError(nameof(Seller), Text.T("used.Error.SellerRequired"));
        }
        else
        {
            Chosen = [new Choice(seller.AppId.ToString("D"), seller.Name)];
        }

        var price = ReadAmount(Price, nameof(Price));
        if (price is null && ModelState.GetValueOrDefault(nameof(Price))?.Errors.Count is null or 0)
        {
            AddError(nameof(Price), Text.T("used.Error.PriceRequired"));
        }
        else if (price is < 0m or > UsedItemService.MaxPrice)
        {
            AddError(nameof(Price), Text.T("used.Error.Price"));
        }

        var draft = Guid.Empty;
        if (await TryAsync(async () => draft = (await drafts.CreateAsync(seller!.AppId, Date, [(Item, price)], ct)).Id) is { } refused)
        {
            return refused;
        }

        return Redirect(UsedModule.VoucherPages + "/Edit?id=" + draft.ToString("D"));
    }

    /// <summary>The contacts for the picker, every role: whoever sells a piece is most often a customer.</summary>
    public async Task<IActionResult> OnGetSellersAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        var number = Math.Max(1, page ?? 1);
        var found = await contacts.SearchAsync(q, null, Math.Min((number * PickSize) + 1, 500), ct);
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickSize).Take(PickSize)
                .Select(c => new { value = c.AppId.ToString("D"), name = c.Name, description = string.IsNullOrEmpty(c.City) ? c.Number : c.Number + " \u00b7 " + c.City }),
            more = found.Count > number * PickSize,
        });
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (!Has(UsedRights.Read) || !Has(UsedRights.Margin) || await pieces.GetAsync(Item, ct) is not { } piece)
        {
            return false;
        }

        Piece = piece;
        return true;
    }
}
