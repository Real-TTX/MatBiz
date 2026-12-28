using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages;

/// <summary>A price list (<c>/pricelists/Details?id=</c>) with its prices and whom it is for.</summary>
[RequireRight(PricelistRights.Read)]
public sealed class DetailsModel(PriceListService lists, IRecordContributions contributions, ITransfers transfers, IBizHost host) : PricelistsPage(host)
{
    public const string PricesTab = "prices";

    public const string ForTab = "for";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    public PriceListDto List { get; private set; } = null!;

    public RecordTabsModel Tabs { get; private set; } = null!;

    /// <summary>The prices; null on the other tab.</summary>
    public ListPage<PriceListLineDto>? Lines { get; private set; }

    public IReadOnlyList<PriceListAssignmentDto> Assignments { get; private set; } = [];

    /// <summary>The prices of the list as a file; null for whoever may not export.</summary>
    public string? ExportHref { get; private set; }

    public bool CanWrite => lists.CanWrite;

    public string PageLanguage => Language;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await lists.FindAsync(Id, ct) is not { } list)
        {
            return NotFound();
        }

        List = list;
        Tab = Tab == ForTab ? ForTab : PricesTab;
        RecordTabDto Own(string key, string text, string icon, int count) => new(key, Text.T(text), icon, PricelistsView.List(Id, key == PricesTab ? null : key), count == 0 ? null : count);
        Tabs = await RecordView.TabsAsync(
            contributions,
            new RecordRef(PricelistNames.ListRecord, Id),
            [Own(PricesTab, "pricelists.Tab.Prices", PricelistsModule.ListIcon, list.Lines), Own(ForTab, "pricelists.Tab.For", "users", list.Assignments)],
            Tab,
            ct);
        if (Tab == ForTab)
        {
            Assignments = await lists.AssignmentsAsync(Id, ct);
            return Page();
        }

        // which list it is stands in the address already
        var definition = await lists.LineDefinitionAsync(ct) with { Filters = [] };
        var request = ListRequests.Read(Request, definition);
        Lines = ListViews.Page(
            definition,
            new ListViewState(request, null, []),
            await lists.LinesAsync(Id, request, ct),
            PricelistsModule.Pages + "/Details",
            about: new Dictionary<string, string>(StringComparer.Ordinal) { ["id"] = Id.ToString("D") });
        ExportHref = await ListExport.HrefAsync(
            transfers, PricelistNames.LinesTransfer, request with { Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [PriceListLines.ListFilter] = Id.ToString("D") } }, ct);
        return Page();
    }
}
