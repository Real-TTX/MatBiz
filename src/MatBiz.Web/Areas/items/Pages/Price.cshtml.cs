using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Items.Pages;

/// <summary>A further price of an item as a page of its own: from a quantity, for a price group (while contacts is on), in a period.</summary>
[RequireRight(ItemsModule.Write)]
public sealed class PriceModel(ItemService items, ItemPriceService prices) : UiPageModel
{
    /// <summary>The item.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? MinQuantity { get; set; } = "1";

    [BindProperty]
    public string? Price { get; set; }

    [BindProperty]
    public string? PriceGroup { get; set; }

    [BindProperty]
    public DateOnly? ValidFrom { get; set; }

    [BindProperty]
    public DateOnly? ValidTo { get; set; }

    public ItemDto Item { get; private set; } = null!;

    /// <summary>The price groups to choose from; empty while the module contacts is off.</summary>
    public IReadOnlyList<Choice> Groups { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ? Page() : NotFound();

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var quantity = ItemView.Parse(MinQuantity, out var quantityValid);
        var price = ItemView.Parse(Price, out var priceValid);
        if (!quantityValid)
        {
            AddError(nameof(MinQuantity), Text.T("items.Error.Number"));
        }

        if (!priceValid)
        {
            AddError(nameof(Price), Text.T("items.Error.Number"));
        }

        if (quantityValid && priceValid)
        {
            try
            {
                await prices.AddAsync(Id, new ItemPriceInput(quantity, price, PriceGroup, ValidFrom, ValidTo), ct);
                Flash(Text.T("items.Price.Added"));
                return Redirect($"/items/Details?id={Id}&tab={DetailsModel.Prices}");
            }
            catch (BizException ex)
            {
                AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            }
        }

        return await LoadAsync(ct) ? Page() : NotFound();
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await items.GetAsync(Id, ct) is not { } item)
        {
            return false;
        }

        Item = item;
        var groups = await prices.GroupLabelsAsync(ct);
        Groups = groups.Count == 0 ? [] : [new Choice(string.Empty, Text.T("items.Prices.Everybody")), .. groups.Select(g => new Choice(g.Key, g.Value))];
        return true;
    }
}
