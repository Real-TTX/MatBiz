using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Items;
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

/// <summary>The tab "St&#252;ckliste" of an article (<c>/production/ItemBom?id=</c>, K-13): what it is made of, and what it goes into.</summary>
[RequireRight(ProductionModule.Read)]
public sealed class ItemBomModel(BomService boms, IItemReader items, IRecordLinks links, IRecordContributions contributions, ICompanyReader companies, IBizHost host) : ProductionPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public ItemRef Item { get; private set; } = null!;

    /// <summary>The head of the article with its tabs; null for whoever may not read items.</summary>
    public RecordHeadModel? Head { get; private set; }

    public BomDto? Bom { get; private set; }

    public IReadOnlyList<BomUseDto> Uses { get; private set; } = [];

    /// <summary>The currency of the company.</summary>
    public string Currency { get; private set; } = string.Empty;

    public bool SeesCosts => boms.SeesCosts;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await items.FindAsync(Id, ct) is not { Kind: ItemKind.Goods } item)
        {
            return NotFound();
        }

        Item = item;
        Head = await RecordView.HeadAsync(links, contributions, new RecordRef(ProductionTabs.ItemType, Id), ProductionTabs.Bom, ct);
        Bom = await boms.FindAsync(Id, ct);
        Uses = await boms.WhereUsedAsync(Id, ct);
        Currency = (await companies.CurrentAsync(ct)).Currency;
        return Page();
    }
}
