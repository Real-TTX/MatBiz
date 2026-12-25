using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Projects;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Projects.Pages.Times;

/// <summary>The hours of everybody (<c>/projects/Times/All</c>) by project, person, period and state, with their sum; without <c>projects.write</c> only one's own.</summary>
[RequireRight(ProjectsModule.Read)]
public sealed class AllModel(TimeService times, SavedViewService views, ITransfers transfers, IBizHost host) : ProjectPageModel(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<TimeEntryDto> List { get; private set; } = null!;

    /// <summary>The sum of the hours the filters find.</summary>
    public decimal Sum { get; private set; }

    /// <summary>Whether the hours of others are shown too.</summary>
    public bool SeesEverybody => times.SeesEverybody;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await times.ListDefinitionAsync(ListRequests.Read(Request, await times.ListDefinitionAsync(null, ct)), ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        Sum = await times.SumAsync(state.Request, ct);
        var result = await times.ListAsync(state.Request, ct);
        var shown = definition with { Filters = [.. definition.Filters.Where(f => f.Options.Count > 0)] };
        List = ListViews.Page(shown, state, result, ProjectsModule.AllTimesPage, await ListExport.HrefAsync(transfers, TimeList.Id, state.Request, ct));
        return Page();
    }
}
