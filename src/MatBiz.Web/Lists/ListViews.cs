using System.Web;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Texts;
using MatUi.Razor;

namespace MatBiz.Web.Lists;

/// <summary>A tab of the row of saved views above a list: its name, its address, whether it is shown now, whether it is the default.</summary>
/// <param name="Label">The name.</param>
/// <param name="Href">The address (<c>?view=&lt;id&gt;</c>, the tab "Alle" <c>?view=all</c>).</param>
/// <param name="Active">The list shows exactly this view.</param>
/// <param name="IsDefault">The person's default view of the list.</param>
/// <param name="Count">How many rows it has; null for none (a fixed view of a module, V-09).</param>
/// <param name="Alert">The count is a warning (what is overdue).</param>
public sealed record ViewTab(string Label, string Href, bool Active, bool IsDefault = false, int? Count = null, bool Alert = false);

/// <summary>
/// The row of saved views above a list (partial <c>_BizViews</c>): "Alle", the person's views, then "Ansicht speichern" (the page
/// <c>/Views/Edit</c> with the state of the list) and "Ansichten" (<c>/Views</c>). Until MatUi brings <c>mat-views</c> (U-04) it is a row of
/// link tabs (<c>mat-tabs</c>) as the first child of the list.
/// </summary>
/// <param name="Id">The id of the list in the page (the prefix of the toolbar's ids).</param>
/// <param name="Tabs">The tabs: "Alle" and the views.</param>
/// <param name="SaveHref">The address of "Ansicht speichern".</param>
/// <param name="ManageHref">The address of "Ansichten".</param>
/// <param name="ExportHref">The address of "Exportieren" (K-21, <see cref="ListExport"/>); null when the list has no source the person may export.</param>
public sealed record ViewsModel(string Id, IReadOnlyList<ViewTab> Tabs, string SaveHref, string ManageHref, string? ExportHref = null);

/// <summary>Everything a list page draws (<see cref="ListViews.Page{T}"/>): views, toolbar, rows, empty state and pager.</summary>
/// <typeparam name="T">The DTO of a row.</typeparam>
public sealed class ListPage<T>
{
    /// <summary>What the list offers.</summary>
    public required ListDefinitionDto Definition { get; init; }

    /// <summary>The request that counts (address and saved view).</summary>
    public required ListRequest Request { get; init; }

    /// <summary>The page of rows.</summary>
    public required PageResult<T> Result { get; init; }

    /// <summary>The row of saved views.</summary>
    public required ViewsModel Views { get; init; }

    /// <summary>The toolbar.</summary>
    public required ToolbarModel Toolbar { get; init; }

    /// <summary>The pager.</summary>
    public required PagerModel Pager { get; init; }

    /// <summary>The keys of the columns to show, in their order.</summary>
    public IReadOnlyList<string> Columns => ListAddress.ColumnsOf(Request, Definition);

    /// <summary>The empty state of the list: the first item to create (<paramref name="createHref"/>) or the filters to reset.</summary>
    public EmptyStateModel Empty(string icon, string title, string text, string? createHref = null, string? createLabel = null) =>
        ListViews.Empty(Toolbar, Result, icon, title, text, createHref, createLabel);
}

/// <summary>
/// From a list's definition, request and page of rows to MatUi's models (K-12): the toolbar (<c>_MatToolbar</c>), the pager
/// (<c>_MatPager</c>), the empty state (<c>_MatEmpty</c>) and the row of saved views (<c>_BizViews</c>). A list page needs four lines:
/// definition, request with views, page of rows, <see cref="Page{T}"/>.
/// </summary>
public static class ListViews
{
    /// <summary>The name under which <c>/Views/Edit</c> gets what the list is about, as a query of its own.</summary>
    internal const string AboutKey = "about";

    /// <summary>
    /// The page of a list: views, toolbar and pager for <paramref name="state"/> and <paramref name="result"/> on the page <paramref name="action"/>;
    /// <paramref name="exportHref"/> is the action "Exportieren" (<see cref="ListExport.HrefAsync"/>), null for none. <paramref name="about"/> is what
    /// the list is about beyond its search, filters and sort (the movements of one item: <c>item=&lt;id&gt;</c>), as names of the address: every address of
    /// the page keeps it, the saved views and "Ansicht speichern" too, but it is no part of a view.
    /// </summary>
    public static ListPage<T> Page<T>(
        ListDefinitionDto definition, ListViewState state, PageResult<T> result, string action, string? exportHref = null, IReadOnlyDictionary<string, string>? about = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(result);
        var toolbar = Toolbar(definition, state.Request, result, action, about);
        return new ListPage<T>
        {
            Definition = definition,
            Request = state.Request,
            Result = result,
            Views = Views(definition, state, action, about) with { ExportHref = exportHref },
            Toolbar = toolbar,
            Pager = Pager(toolbar, result),
        };
    }

    /// <summary>
    /// The toolbar of the list: search, the filters as a dialog (with the chosen ones as chips), the sorts as a dialog, the counts. Every
    /// address of the toolbar carries <c>view=all</c> (what it shows is the address, no view fills it any more) and the chosen columns.
    /// </summary>
    public static ToolbarModel Toolbar<T>(
        ListDefinitionDto definition, ListRequest request, PageResult<T> result, string action, IReadOnlyDictionary<string, string>? about = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(result);
        var keep = new Dictionary<string, string?>(StringComparer.Ordinal) { [ListAddress.View] = ListAddress.NoView };
        if (Cols(definition, request) is { } cols)
        {
            keep[ListAddress.Columns] = cols;
        }

        foreach (var (key, value) in about ?? new Dictionary<string, string>())
        {
            keep[key] = value;
        }

        return new ToolbarModel
        {
            Id = HtmlId(definition),
            Action = action,
            Label = definition.Title,
            Search = request.Search,
            SearchPlaceholder = Text.T("lists.Search"),
            Filters = [.. definition.Filters.Select(f => new FilterField(
                f.Name,
                f.Label,
                [.. f.Options.Select(o => new FilterOption(o.Value, o.Label))],
                request.Filters.TryGetValue(f.Name, out var chosen) && f.Offers(chosen) ? chosen : null))],
            SortOptions = [.. definition.Sorts.Select(s => new SortOption(s.Name, s.Label))],
            Sort = ListAddress.SortOf(request, definition),
            Descending = ListAddress.DescendingOf(request, definition),
            DefaultSort = definition.DefaultSort,
            DefaultDescending = definition.DefaultDescending,
            DescendingLabel = Text.T("lists.Descending"),
            AscendingLabel = Text.T("lists.Ascending"),
            Total = result.Total,
            Matching = result.Matching,
            Keep = keep,
        };
    }

    /// <summary>The pager under the list: the page of <paramref name="result"/>, every address with the state of <paramref name="toolbar"/>.</summary>
    public static PagerModel Pager<T>(ToolbarModel toolbar, PageResult<T> result)
    {
        ArgumentNullException.ThrowIfNull(toolbar);
        ArgumentNullException.ThrowIfNull(result);
        return new PagerModel { Page = result.Page, PageSize = result.PageSize, Total = result.Matching, Url = toolbar.UrlWithPage };
    }

    /// <summary>
    /// The empty state of the list (LIST-11): without any row at all the first one to create (<paramref name="createHref"/>), else (search
    /// or filters left nothing) "Filter zuruecksetzen".
    /// </summary>
    public static EmptyStateModel Empty<T>(ToolbarModel toolbar, PageResult<T> result, string icon, string title, string text, string? createHref = null, string? createLabel = null)
    {
        ArgumentNullException.ThrowIfNull(toolbar);
        ArgumentNullException.ThrowIfNull(result);
        return result.Total == 0
            ? new EmptyStateModel(icon, title, text, true, createHref, createLabel)
            : new EmptyStateModel(icon, Text.T("lists.Empty.Title"), Text.T("lists.Empty.Text"), false, ResetUrl: toolbar.UrlReset());
    }

    /// <summary>The row of saved views: "Alle" and the person's views, the active one marked; "Ansicht speichern" carries the state of the list.</summary>
    public static ViewsModel Views(ListDefinitionDto definition, ListViewState state, string action, IReadOnlyDictionary<string, string>? about = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(state);
        var request = state.Request;
        IReadOnlyList<(string Key, string? Value)> kept = [.. (about ?? new Dictionary<string, string>()).Select(p => (p.Key, (string?)p.Value))];
        var plain = state.Active is null
                    && string.IsNullOrWhiteSpace(request.Search)
                    && request.Filters.Count == 0
                    && ListAddress.SortOf(request, definition) == definition.DefaultSort
                    && ListAddress.DescendingOf(request, definition) == definition.DefaultDescending
                    && Cols(definition, request) is null;
        var tabs = new List<ViewTab> { new(Text.T("lists.Views.All"), Url(action, [(ListAddress.View, ListAddress.NoView), .. kept]), plain) };
        tabs.AddRange(state.Views.Select(v => new ViewTab(v.Name, Url(action, [(ListAddress.View, v.Id.ToString()), .. kept]), state.Active?.Id == v.Id, v.IsDefault)));

        var save = new List<(string, string?)> { ("list", definition.Id) };
        save.AddRange(ListAddress.Query(request).Select(p => (p.Key, (string?)p.Value)));
        if (Cols(definition, request) is { } cols)
        {
            save.Add((ListAddress.Columns, cols));
        }

        if (state.Active is { } active)
        {
            save.Add(("id", active.Id.ToString()));
        }

        if (kept.Count > 0)
        {
            save.Add((AboutKey, Query(kept)));
        }

        return new ViewsModel(HtmlId(definition), tabs, Url("/Views/Edit", save), Url("/Views", [("list", definition.Id)]));
    }

    /// <summary>The id of the list in a page: its id with hyphens for dots (<c>sample-notes</c>).</summary>
    public static string HtmlId(ListDefinitionDto definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.Id.Replace('.', '-');
    }

    /// <summary><c>cols</c> of the request when it differs from the list's default columns; else null.</summary>
    private static string? Cols(ListDefinitionDto definition, ListRequest request)
    {
        var columns = ListAddress.ColumnsOf(request, definition);
        return columns.SequenceEqual(definition.DefaultColumns, StringComparer.Ordinal) ? null : string.Join(',', columns);
    }

    private static string Url(string path, IEnumerable<(string Key, string? Value)> pairs)
    {
        var query = Query(pairs);
        return query.Length == 0 ? path : $"{path}?{query}";
    }

    private static string Query(IEnumerable<(string Key, string? Value)> pairs) =>
        string.Join("&", pairs.Where(p => !string.IsNullOrEmpty(p.Value)).Select(p => $"{HttpUtility.UrlEncode(p.Key)}={HttpUtility.UrlEncode(p.Value)}"));

    /// <summary>
    /// The address <paramref name="href"/> of a list with what it was about when its view was saved (<see cref="AboutKey"/>); written anew name by name,
    /// so whatever stands there it leads nowhere else.
    /// </summary>
    internal static string About(string href, string? about)
    {
        var pairs = HttpUtility.ParseQueryString(about ?? string.Empty);
        var query = Query(pairs.AllKeys.OfType<string>().Select(k => (k, pairs[k])));
        return query.Length == 0 ? href : href + (href.Contains('?', StringComparison.Ordinal) ? "&" : "?") + query;
    }
}
