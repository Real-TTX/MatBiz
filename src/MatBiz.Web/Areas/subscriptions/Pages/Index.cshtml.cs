using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Subscriptions;
using MatBiz.Subscriptions.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Subscriptions.Pages;

/// <summary>The subscriptions (<c>/subscriptions</c>), the next date first, with the fixed views "Fehler", "Pausiert" and "Beendet" before the saved ones.</summary>
[RequireRight(SubscriptionsModule.Read)]
public sealed class IndexModel(SubscriptionService subscriptions, SavedViewService views, IContactReader contacts, IBizHost host) : SubscriptionPageModel(host)
{
    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<SubscriptionDto> List { get; private set; } = null!;

    /// <summary>The row of views.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>What they bring in a month, for the line under the title.</summary>
    public string Sub { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var definition = subscriptions.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = await WithContactAsync(definition, state, ct);
        var result = await subscriptions.ListAsync(state.Request, ct);
        List = ListViews.Page(definition, state, result, SubscriptionsModule.Pages);
        var summary = await subscriptions.SummaryAsync(null, ct);
        Views = List.Views with { Tabs = Tabs(List.Views.Tabs, state, summary) };
        Sub = summary.Revenue.Count == 0
            ? Text.T("subscriptions.Sub.None")
            : Text.T("subscriptions.Sub.Revenue", string.Join(" + ", summary.Revenue.Select(r => SubscriptionView.Money(r.PerMonth, r.Currency))));
        return Page();
    }

    /// <summary>The filter by contact is offered only for the one the address names, with its name for whoever may read it.</summary>
    private async Task<ListDefinitionDto> WithContactAsync(ListDefinitionDto definition, ListViewState state, CancellationToken ct)
    {
        if (!Guid.TryParse(state.Request.Filters.GetValueOrDefault(SubscriptionList.ContactFilter), out var chosen))
        {
            return definition with { Filters = [.. definition.Filters.Where(f => f.Options.Count > 0)] };
        }

        var found = Has("contacts.read") ? await contacts.FindAsync(chosen, ct) : null;
        return subscriptions.ListDefinition((chosen, found?.Name ?? Text.T("doc.List.UnknownContact")));
    }

    private static List<ViewTab> Tabs(IReadOnlyList<ViewTab> tabs, ListViewState state, SubscriptionSummaryDto summary)
    {
        var request = state.Request;
        var only = state.Active is null && string.IsNullOrWhiteSpace(request.Search) && request.Filters.Count == 1 ? request.Filters.GetValueOrDefault(SubscriptionList.StatusFilter) : null;
        ViewTab Fixed(string status, int? count, bool alert = false) => new(
            Text.T("subscriptions.Filter.Status." + status),
            $"{SubscriptionsModule.Pages}?{SubscriptionList.StatusFilter}={status}&{ListAddress.View}={ListAddress.NoView}",
            only == status,
            Count: count,
            Alert: alert);
        return
        [
            tabs[0],
            Fixed(SubscriptionList.Active, summary.Active),
            Fixed(SubscriptionList.Failed, summary.Failed, alert: true),
            Fixed(SubscriptionList.Paused, summary.Paused),
            Fixed(SubscriptionList.Ended, null),
            .. tabs.Skip(1),
        ];
    }
}
