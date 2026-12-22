using MatBiz.Contracts.Items;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Lists;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Items.Pages;

/// <summary>
/// The items of the company as a list (K-12): search, filters kind, status and category (and the custom fields), saved views, columns. Purchase
/// price and margin only with <see cref="ItemsModule.PurchasePrices"/>.
/// </summary>
[RequireRight(ItemsModule.Read)]
public sealed class IndexModel(ItemService items, SavedViewService views) : PageModel
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<ItemListItem> List { get; private set; } = null!;

    /// <summary>The labels of the units by key.</summary>
    public IReadOnlyDictionary<string, string> Units { get; private set; } = new Dictionary<string, string>();

    /// <summary>Whether the person may create items.</summary>
    public bool CanWrite { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await items.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        var result = await items.ListAsync(state.Request, ct);
        Units = (await items.UnitsAsync(ct)).ToDictionary(u => u.Key, u => u.Label, StringComparer.Ordinal);
        CanWrite = items.CanWrite;
        List = ListViews.Page(definition, state, result, "/items");
    }
}
