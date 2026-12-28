using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages.Contracts;

/// <summary>The rental contracts (<c>/rental/Contracts</c>), the newest first, with the fixed views "Verliehen", "Überfällig" and "Zu berechnen" before the saved ones.</summary>
[RequireRight(RentalModule.Read)]
public sealed class IndexModel(RentalContractService contracts, SavedViewService views, IBizHost host) : RentalPageModel(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<RentalContractDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>What there is to do, for the line under the title.</summary>
    public string Sub { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await contracts.ListDefinitionAsync(null, ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = RentalChoices.Offered(await contracts.ListDefinitionAsync(state.Request, ct), state.Request, ContractList.ContactFilter, ContractList.UnitFilter);
        List = ListViews.Page(definition, state, await contracts.ListAsync(state.Request, ct), RentalModule.ContractPages);
        var summary = await contracts.SummaryAsync(ct);
        Views = List.Views with { Tabs = Tabs(List.Views.Tabs, state, summary) };
        Sub = Text.T("rental.Contracts.Sub", summary.ReturnsToday, summary.HandOutsToday);
        return Page();
    }

    private List<ViewTab> Tabs(IReadOnlyList<ViewTab> tabs, ListViewState state, RentalSummaryDto summary)
    {
        ViewTab Fixed(string name, int? count, bool alert, string status) => RentalChoices.View(RentalModule.ContractPages, name, state, count, alert, (ContractList.StatusFilter, status));
        List<ViewTab> all =
        [
            tabs[0],
            Fixed("out", null, false, nameof(RentalStatus.Out)),
            Fixed("late", summary.Late, true, ContractList.Late),
        ];
        if (Has(RentalModule.Bill))
        {
            all.Add(Fixed("due", summary.Due, false, ContractList.Due));
        }

        all.AddRange(tabs.Skip(1));
        return all;
    }
}
