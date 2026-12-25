using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production.Pages;

/// <summary>The tab "Fertigung" of an article (<c>/production/ItemOrders?id=</c>, K-13): the newest orders that make it.</summary>
[RequireRight(ProductionModule.Read)]
public sealed class ItemOrdersModel(ProductionOrderService orders, IItemReader items, IRecordLinks links, IRecordContributions contributions, IBizHost host) : ProductionPage(host)
{
    private const int Rows = 20;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public ItemRef Item { get; private set; } = null!;

    /// <summary>The head of the article with its tabs; null for whoever may not read items.</summary>
    public RecordHeadModel? Head { get; private set; }

    public PageResult<ProductionOrderDto> Orders { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await items.FindAsync(Id, ct) is not { Kind: ItemKind.Goods } item)
        {
            return NotFound();
        }

        Item = item;
        Head = await RecordView.HeadAsync(links, contributions, new RecordRef(ProductionTabs.ItemType, Id), ProductionTabs.Orders, ct);
        Orders = await orders.ListAsync(
            new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [ProductionLists.ItemFilter] = Id.ToString("D") } }, ct);
        return Page();
    }
}
