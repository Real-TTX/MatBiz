using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Areas.Service;

/// <summary>What the two lists of the module draw the same way.</summary>
internal static class ServiceChoices
{
    /// <summary>
    /// The filters the page offers: one by a record of another list (<paramref name="named"/>) only when the address names one, and then also when nobody may read what it is called.
    /// </summary>
    public static ListDefinitionDto Offered(ListDefinitionDto definition, ListRequest request, params string[] named) => definition with
    {
        Filters =
        [
            .. definition.Filters.Select(f => named.Contains(f.Name) && f.Options.Count == 0 && request.Filters.GetValueOrDefault(f.Name) is { Length: > 0 } asked
                ? f with { Options = [new FilterOptionDto(asked, Text.T("service.Filter.Unknown"))] }
                : f).Where(f => f.Options.Count > 0),
        ],
    };

    /// <summary>A fixed view of a list.</summary>
    public static ViewTab View(string page, string name, ListViewState state, int? count, bool alert, params (string Filter, string Value)[] filters)
    {
        var request = state.Request;
        return new ViewTab(
            Text.T("service.View." + name),
            $"{page}?{string.Join('&', filters.Select(f => f.Filter + "=" + f.Value))}&{ListAddress.View}={ListAddress.NoView}",
            state.Active is null && string.IsNullOrWhiteSpace(request.Search) && request.Filters.Count == filters.Length && filters.All(f => request.Filters.GetValueOrDefault(f.Filter) == f.Value),
            Count: count,
            Alert: alert);
    }
}
