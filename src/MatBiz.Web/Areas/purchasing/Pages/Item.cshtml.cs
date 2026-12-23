using MatBiz.Contracts.Items;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>
/// The tab "Einkauf" of an item (<c>/purchasing/Item?id=</c>, K-13): where it is bought and at what price, and what is on its way. 404 for an item the one
/// who acts does not see.
/// </summary>
[RequireRight(PurchasingModule.Read)]
public sealed class ItemModel(ConditionService conditions, IPurchaseReader purchasing, IItemReader items, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PurchasingPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The head of the item with its tabs; null for whoever may read purchasing but no items.</summary>
    public RecordHeadModel? Head { get; private set; }

    public ItemRef Item { get; private set; } = null!;

    /// <summary>Where the item is bought, the preferred supplier first.</summary>
    public IReadOnlyList<SupplierConditionDto> Sources { get; private set; } = [];

    /// <summary>What placed orders still expect; null for nothing.</summary>
    public OnOrderDto? OnOrder { get; private set; }

    public bool CanManage => conditions.CanManage;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await items.FindAsync(Id, ct) is not { } item)
        {
            return NotFound();
        }

        Item = item;
        Head = await RecordView.HeadAsync(links, contributions, new RecordRef(PurchasingModule.ItemType, Id), PurchasingTabs.Item, ct);
        Sources = await conditions.SourcesAsync(Id, ct);
        OnOrder = (await purchasing.OnOrderAsync([Id], ct)).FirstOrDefault(o => o.Ordered > 0m);
        return Page();
    }
}
