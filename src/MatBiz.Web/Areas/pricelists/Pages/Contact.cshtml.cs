using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Records;
using MatBiz.Domain;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages;

/// <summary>
/// The tab "Preise" of a contact (<c>/pricelists/Contact?id=</c>, K-13): its price lists in the order they are asked, and what an item costs it (<c>&amp;item=&amp;quantity=</c>).
/// 404 for a contact the one who acts does not see.
/// </summary>
[RequireRight(PricelistRights.Read)]
public sealed class ContactModel(PriceListService lists, PriceQuoteService quotes, IItemReader items, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PricelistsPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true, Name = "item")]
    public Guid? ItemId { get; set; }

    [BindProperty(SupportsGet = true, Name = "quantity")]
    public string? Quantity { get; set; }

    [BindProperty(SupportsGet = true, Name = "mode")]
    public PriceMode Mode { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    public IReadOnlyList<ContactPriceListDto> Lists { get; private set; } = [];

    /// <summary>The price asked for; null while nothing is asked.</summary>
    public PriceQuoteDto? Quote { get; private set; }

    public IReadOnlyList<Choice> ItemChoice { get; private set; } = [];

    public bool CanWrite => lists.CanWrite;

    public string PageLanguage => Language;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(PricelistsModule.ContactType, Id), PricelistTabs.ContactPrices, ct) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        Lists = await lists.ForContactAsync(Id, ct);
        if (string.IsNullOrWhiteSpace(Quantity))
        {
            Quantity = "1";
        }

        if (ItemId is not { } item)
        {
            return Page();
        }

        ItemChoice = ChosenItem(await items.FindAsync(item, ct));
        if (ReadNumber(Quantity, "quantity") is { } quantity)
        {
            try
            {
                Quote = await quotes.QuoteAsync(Id, item, quantity, mode: Mode, ct: ct);
            }
            catch (BizException ex)
            {
                AddError(ex.Code == "invalid_quantity" ? "quantity" : null, Text.T(ex.TextKey, [.. ex.Args]));
            }
        }

        return Page();
    }

    /// <summary>The items the picker offers.</summary>
    public Task<IActionResult> OnGetItemsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct) => OfferItemsAsync(items, q, page, ct);
}
