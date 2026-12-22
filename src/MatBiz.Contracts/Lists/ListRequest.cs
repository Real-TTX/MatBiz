namespace MatBiz.Contracts.Lists;

/// <summary>
/// What a page or a client asks of a list (K-12): the search, the chosen filters, the sort, the page and the columns. Every module's
/// <c>ListAsync(ListRequest)</c> takes it and answers with a <see cref="PageResult{T}"/>; the web reads it from the address
/// (<c>q</c>, <c>sort</c>, <c>dir</c>, <c>page</c>, <c>view</c>, <c>cols</c> and one name per filter, <see cref="ListAddress"/>).
/// Named <c>ListRequest</c> on purpose: <c>MatUi.Razor.ListQuery</c> exists already and both meet in a page.
/// </summary>
public sealed record ListRequest
{
    /// <summary>No search, no filter, the default sort, the first page.</summary>
    public static ListRequest Default { get; } = new();

    /// <summary>The text to search for; null for none.</summary>
    public string? Search { get; init; }

    /// <summary>The chosen filters by their name in the address (<c>status</c> → <c>open</c>); a filter the list does not offer is ignored.</summary>
    public IReadOnlyDictionary<string, string> Filters { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The name of the sort; null (or one the list does not offer) for the list's default.</summary>
    public string? Sort { get; init; }

    /// <summary>Descending (<c>dir=desc</c>), ascending (<c>dir=asc</c>) or null for the default of the sort.</summary>
    public bool? Descending { get; init; }

    /// <summary>The page, from 1; a page behind the end becomes the last one.</summary>
    public int Page { get; init; } = 1;

    /// <summary>The rows of a page; null for the list's own size. At most <see cref="MaxPageSize"/>.</summary>
    public int? PageSize { get; init; }

    /// <summary>The keys of the columns to show, in their order; null for the list's default columns.</summary>
    public IReadOnlyList<string>? Columns { get; init; }

    /// <summary>The saved view the address names (<c>view=&lt;id&gt;</c>); its search, filters, sort and columns fill what the address leaves open.</summary>
    public Guid? View { get; init; }

    /// <summary>
    /// The address says something about the list (any of its names, <c>view=all</c> included). A list opened without any of them shows the
    /// person's default view; with one, what the address says counts.
    /// </summary>
    public bool Stated { get; init; }

    /// <summary>The most rows a page of a list may have.</summary>
    public const int MaxPageSize = 200;
}
