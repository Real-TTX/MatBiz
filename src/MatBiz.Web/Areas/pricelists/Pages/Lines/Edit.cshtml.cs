using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pricelists;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages.Lines;

/// <summary>
/// One price of a list as a page of its own (<c>/pricelists/Lines/Edit?list=&amp;id=</c>): "Speichern und naechste" goes to the next price of the list, for a new one to
/// the next new one. <c>?handler=Items</c> answers its picker.
/// </summary>
[RequireRight(PricelistRights.Write)]
public sealed class EditModel(PriceListService lists, IItemReader items, IBizHost host) : PricelistsPage(host)
{
    [BindProperty(SupportsGet = true, Name = "list")]
    public Guid ListId { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The id a new price gets: a form sent twice makes one price.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty(SupportsGet = true, Name = "item")]
    public Guid? ItemId { get; set; }

    [BindProperty]
    public string? Price { get; set; }

    [BindProperty]
    public string? MinQuantity { get; set; }

    public PriceListDto List { get; private set; } = null!;

    /// <summary>The price as it is stored; null for a new one.</summary>
    public PriceListLineDto? Stored { get; private set; }

    /// <summary>The chosen item.</summary>
    public IReadOnlyList<Choice> ItemChoice { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (Stored is { } line)
        {
            (Revision, Price, MinQuantity) = (line.Revision, DocumentFormat.Price(line.Price, Language), DocumentFormat.Quantity(line.MinQuantity, Language));
        }
        else
        {
            (Key, MinQuantity) = (Guid.CreateVersion7(), "1");
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(bool next, CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        var input = new PriceListLineInput
        {
            Id = Id ?? (Key == Guid.Empty ? null : Key),
            ItemId = Stored?.ItemId ?? ItemId ?? Guid.Empty,
            Price = ReadNumber(Price, nameof(Price)),
            MinQuantity = ReadNumber(MinQuantity, nameof(MinQuantity)),
            Revision = Id is null ? null : Revision,
        };

        // which price comes next is asked before this one gets another quantity
        var after = next && Id is { } current ? await NextAsync(current, ct) : null;
        if (await TryAsync(() => lists.SaveLineAsync(ListId, input, ct)) is { } answer)
        {
            return answer;
        }

        Flash(Text.T("pricelists.Lines.Saved"));
        return Redirect(!next || (Id is not null && after is null) ? PricelistsView.List(ListId) : PricelistsView.Line(ListId, after));
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct) || Stored is not { } stored)
        {
            return NotFound();
        }

        ModelState.Clear();
        if (await TryAsync(() => lists.RemoveLineAsync(ListId, stored.Id, Revision, ct)) is { } answer)
        {
            return answer;
        }

        Flash(Text.T("pricelists.Lines.Deleted"));
        return Redirect(PricelistsView.List(ListId));
    }

    /// <summary>The items the picker offers.</summary>
    public Task<IActionResult> OnGetItemsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct) => OfferItemsAsync(items, q, page, ct);

    protected override string FieldOf(string field) => field == nameof(PriceListLineInput.ItemId) ? "item" : field;

    /// <summary>The price after <paramref name="current"/> as the list shows them; null for the last one.</summary>
    private async Task<Guid?> NextAsync(Guid current, CancellationToken ct)
    {
        for (var page = 1; ; page++)
        {
            var lines = await lists.LinesAsync(ListId, new ListRequest { Page = page, PageSize = ListRequest.MaxPageSize }, ct);
            var at = lines.Items.ToList().FindIndex(l => l.Id == current);
            if (at >= 0 && at + 1 < lines.Items.Count)
            {
                return lines.Items[at + 1].Id;
            }

            if (page >= lines.Pages)
            {
                return null;
            }

            if (at >= 0)
            {
                return (await lists.LinesAsync(ListId, new ListRequest { Page = page + 1, PageSize = ListRequest.MaxPageSize }, ct)).Items.FirstOrDefault()?.Id;
            }
        }
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await lists.FindAsync(ListId, ct) is not { } list)
        {
            return false;
        }

        List = list;
        Stored = Id is { } id ? await lists.FindLineAsync(ListId, id, ct) : null;
        ItemChoice = Stored is null && ItemId is { } item ? ChosenItem(await items.FindAsync(item, ct)) : [];
        return Id is null || Stored is not null;
    }
}
