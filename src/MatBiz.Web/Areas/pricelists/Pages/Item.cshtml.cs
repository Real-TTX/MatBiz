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

/// <summary>The tab "Preislisten" of an item (<c>/pricelists/Item?id=</c>, K-13): its prices on every list. 404 for an item the one who acts does not see.</summary>
[RequireRight(PricelistRights.Read)]
public sealed class ItemModel(PriceListService lists, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PricelistsPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    public IReadOnlyList<PriceListLineDto> Lines { get; private set; } = [];

    public bool CanWrite => lists.CanWrite;

    public string PageLanguage => Language;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(PricelistsModule.ItemType, Id), PricelistTabs.ItemLists, ct) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        Lines = await lists.ForItemAsync(Id, ct);
        return Page();
    }
}
