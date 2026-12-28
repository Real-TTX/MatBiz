using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages;

/// <summary>The tab "Lagerplatz" of an item (<c>/pricelists/ItemBins?id=</c>, K-13): its bin in every location. 404 for a service and while the module stock is off.</summary>
[RequireRight(PricelistRights.Read)]
public sealed class ItemBinsModel(BinService bins, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PricelistsPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The head of the item with its tabs; null for whoever may not read items.</summary>
    public RecordHeadModel? Head { get; private set; }

    public IReadOnlyList<ItemBinDto> Places { get; private set; } = [];

    public bool CanWrite => bins.CanWrite;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await TryAsync(async () => Places = await bins.ForItemAsync(Id, ct)) is { } answer)
        {
            return answer;
        }

        Head = await RecordView.HeadAsync(links, contributions, new RecordRef(PricelistsModule.ItemType, Id), PricelistTabs.ItemBins, ct);
        return Page();
    }
}
