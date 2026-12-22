using System.Globalization;

namespace MatBiz.Contracts.Lists;

/// <summary>
/// The names of a list in an address and the one rule to read them (K-12): <c>q</c>, <c>sort</c>, <c>dir</c>, <c>page</c>, <c>pageSize</c>,
/// <c>view</c>, <c>cols</c> and one name per filter. A value the list does not offer is dropped: an unknown filter value, an unknown sort, an
/// unknown column. The web reads its query string with it, the kernel the stored query of a saved view (the same names), a client its own.
/// </summary>
public static class ListAddress
{
    /// <summary>The search.</summary>
    public const string Search = "q";

    /// <summary>The sort.</summary>
    public const string Sort = "sort";

    /// <summary>The direction: <c>asc</c> or <c>desc</c>.</summary>
    public const string Direction = "dir";

    /// <summary>The page.</summary>
    public const string Page = "page";

    /// <summary>The rows of a page (the API only).</summary>
    public const string PageSize = "pageSize";

    /// <summary>The saved view: its id, or <see cref="NoView"/>.</summary>
    public const string View = "view";

    /// <summary>The columns, comma-separated, in their order.</summary>
    public const string Columns = "cols";

    /// <summary>The value of <see cref="View"/> that says "no saved view, not even the default one" (the tab "Alle").</summary>
    public const string NoView = "all";

    /// <summary>
    /// Reads a request from <paramref name="values"/> (name → value; an empty value counts as named, not as chosen) for the list
    /// <paramref name="definition"/>. <paramref name="pageSize"/>: whether <c>pageSize</c> counts (the API), else the list's own size.
    /// </summary>
    public static ListRequest Read(IReadOnlyDictionary<string, string?> values, ListDefinitionDto definition, bool pageSize = false)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(definition);

        var filters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var filter in definition.Filters)
        {
            if (Text(values, filter.Name) is { } chosen && filter.Offers(chosen))
            {
                filters[filter.Name] = chosen;
            }
        }

        var sort = Text(values, Sort);
        var view = Text(values, View);
        var stated = values.Keys.Any(k => k is Search or Sort or Direction or Page or View or Columns || (pageSize && k == PageSize) || definition.Filter(k) is not null);
        return new ListRequest
        {
            Search = definition.HasSearch ? Text(values, Search) : null,
            Filters = filters,
            Sort = definition.HasSort(sort) ? sort : null,
            Descending = Text(values, Direction)?.ToLowerInvariant() switch
            {
                "desc" => true,
                "asc" => false,
                _ => null,
            },
            Page = int.TryParse(Text(values, Page), NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page > 0 ? page : 1,
            PageSize = pageSize && int.TryParse(Text(values, PageSize), NumberStyles.None, CultureInfo.InvariantCulture, out var size) && size > 0
                ? Math.Min(size, ListRequest.MaxPageSize)
                : null,
            Columns = Text(values, Columns) is { } cols ? KnownColumns(cols.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), definition) : null,
            View = Guid.TryParse(view, out var id) ? id : null,
            Stated = stated,
        };
    }

    /// <summary>
    /// <paramref name="columns"/> without the keys the list does not have (a column it no longer has is dropped), each once, with every fixed
    /// column; null when nothing is left (the list's default columns).
    /// </summary>
    public static IReadOnlyList<string>? KnownColumns(IEnumerable<string>? columns, ListDefinitionDto definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (columns is null)
        {
            return null;
        }

        var known = columns.Where(c => definition.Columns.Any(d => d.Key == c)).Distinct(StringComparer.Ordinal).ToList();
        if (known.Count == 0)
        {
            return null;
        }

        foreach (var fixedColumn in definition.Columns.Where(c => c.Fixed).Reverse())
        {
            if (!known.Contains(fixedColumn.Key))
            {
                known.Insert(0, fixedColumn.Key);
            }
        }

        return known;
    }

    /// <summary>
    /// The search, the filters and the sort of <paramref name="request"/> as names of the address (what a saved view keeps in its query):
    /// <c>q</c>, each chosen filter, <c>sort</c> and <c>dir</c>; nothing that is not set.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Query(ListRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            query[Search] = request.Search.Trim();
        }

        foreach (var (name, value) in request.Filters.Where(f => !string.IsNullOrEmpty(f.Value)))
        {
            query[name] = value;
        }

        if (request.Sort is not null)
        {
            query[Sort] = request.Sort;
        }

        if (request.Descending is { } descending)
        {
            query[Direction] = descending ? "desc" : "asc";
        }

        return query;
    }

    /// <summary>The sort that counts for <paramref name="request"/>: its own when the list offers it, else the list's default.</summary>
    public static string SortOf(ListRequest request, ListDefinitionDto definition)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(definition);
        return definition.HasSort(request.Sort) ? request.Sort! : definition.DefaultSort;
    }

    /// <summary>The direction that counts for <paramref name="request"/>: its own, else the default (descending only for the default sort, when the list says so).</summary>
    public static bool DescendingOf(ListRequest request, ListDefinitionDto definition)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(definition);
        return request.Descending ?? (SortOf(request, definition) == definition.DefaultSort && definition.DefaultDescending);
    }

    /// <summary>The columns that count for <paramref name="request"/>: its own known ones, else the list's default ones.</summary>
    public static IReadOnlyList<string> ColumnsOf(ListRequest request, ListDefinitionDto definition)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(definition);
        return KnownColumns(request.Columns, definition) ?? definition.DefaultColumns;
    }

    private static string? Text(IReadOnlyDictionary<string, string?> values, string name)
    {
        var value = values.TryGetValue(name, out var v) ? v?.Trim() : null;
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
