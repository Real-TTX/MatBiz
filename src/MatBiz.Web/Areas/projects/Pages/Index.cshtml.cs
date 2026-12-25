using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Projects;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Projects.Pages;

/// <summary>The projects (<c>/projects</c>), the newest first, with the fixed views "Laufend", "Über Budget" and "Nicht berechnet" before the saved ones.</summary>
[RequireRight(ProjectsModule.Read)]
public sealed class IndexModel(ProjectService projects, SavedViewService views, IContactReader contacts, ICompanyReader companies, IBizHost host) : ProjectPageModel(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<ProjectDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>What is open, for the line under the title.</summary>
    public string Sub { get; private set; } = string.Empty;

    /// <summary>The currency of the company.</summary>
    public string Currency { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = await projects.ListDefinitionAsync(null, ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = await WithContactAsync(definition, state, ct);
        Currency = (await companies.CurrentAsync(ct)).Currency;
        List = ListViews.Page(definition, state, await projects.ListAsync(state.Request, ct), ProjectsModule.Pages);
        var summary = await projects.SummaryAsync(null, ct);
        Views = List.Views with { Tabs = Tabs(List.Views.Tabs, state, summary) };
        Sub = summary.UnbilledHours == 0m
            ? Text.T("projects.Sub.None")
            : summary.UnbilledValue is > 0m and var value
                ? Text.T("projects.Sub.Value", ProjectView.Hours(summary.UnbilledHours), ProjectView.Money(value, Currency))
                : Text.T("projects.Sub.Hours", ProjectView.Hours(summary.UnbilledHours));
        return Page();
    }

    /// <summary>The filter by customer is offered only for the one the address names, with its name for whoever may read it.</summary>
    private async Task<ListDefinitionDto> WithContactAsync(ListDefinitionDto definition, ListViewState state, CancellationToken ct)
    {
        if (!Guid.TryParse(state.Request.Filters.GetValueOrDefault(ProjectList.ContactFilter), out var chosen))
        {
            return definition with { Filters = [.. definition.Filters.Where(f => f.Options.Count > 0)] };
        }

        var name = (Has("contacts.read") ? (await contacts.FindAsync(chosen, ct))?.Name : null) ?? Text.T("doc.List.UnknownContact");
        return definition with
        {
            Filters = [.. definition.Filters.Select(f => f.Name == ProjectList.ContactFilter ? f with { Options = [new FilterOptionDto(chosen.ToString("D"), name)] } : f)],
        };
    }

    private static List<ViewTab> Tabs(IReadOnlyList<ViewTab> tabs, ListViewState state, ProjectSummaryDto summary)
    {
        var request = state.Request;
        ViewTab Fixed(string value, string query, int? count = null, bool alert = false)
        {
            var filters = query.Split('&').Select(f => f.Split('=')).ToList();
            return new ViewTab(
                Text.T("projects.View." + value),
                $"{ProjectsModule.Pages}?{query}&{ListAddress.View}={ListAddress.NoView}",
                state.Active is null && string.IsNullOrWhiteSpace(request.Search) && request.Filters.Count == filters.Count && filters.All(f => request.Filters.GetValueOrDefault(f[0]) == f[1]),
                Count: count,
                Alert: alert);
        }

        return
        [
            tabs[0],
            Fixed(ProjectList.Open, ProjectList.StatusFilter + "=" + ProjectList.Open, summary.Projects),
            Fixed(ProjectList.Over, ProjectList.OpenAndOver, summary.OverBudget, alert: true),
            Fixed(ProjectList.Unbilled, ProjectList.BudgetFilter + "=" + ProjectList.Unbilled),
            .. tabs.Skip(1),
        ];
    }
}
