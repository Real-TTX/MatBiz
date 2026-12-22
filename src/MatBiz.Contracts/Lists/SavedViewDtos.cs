namespace MatBiz.Contracts.Lists;

/// <summary>A saved view of a list (K-12): search, filters, sort and columns under a name, of one person in one company.</summary>
/// <param name="Id">The id of the view (its <c>AppId</c>; <c>view=&lt;id&gt;</c> in the address).</param>
/// <param name="ListId">The list (<c>contacts.contacts</c>).</param>
/// <param name="Name">The name.</param>
/// <param name="Query">
/// Search, filters and sort as names of the address (<c>q</c>, each filter, <c>sort</c>, <c>dir</c>, <see cref="ListAddress"/>). A filter a
/// list renamed is only lost, the view stays valid.
/// </param>
/// <param name="Columns">The columns in their order; empty for the list's default columns.</param>
/// <param name="IsDefault">The person's default view of the list: it opens when the address says nothing.</param>
/// <param name="SortOrder">The place among the person's views of the list.</param>
public sealed record SavedViewDto(
    Guid Id,
    string ListId,
    string Name,
    IReadOnlyDictionary<string, string> Query,
    IReadOnlyList<string> Columns,
    bool IsDefault,
    int SortOrder);

/// <summary>What a page or a client sends to save a view.</summary>
/// <param name="Id">The view to change; null for a new one.</param>
/// <param name="ListId">The list (at most 80 characters).</param>
/// <param name="Name">The name (required, at most 80 characters, once per person and list).</param>
/// <param name="Query">Search, filters and sort as names of the address; null for none.</param>
/// <param name="Columns">The columns in their order; null or empty for the list's default columns.</param>
/// <param name="IsDefault">Make it the default view of the list (the one before stops being it).</param>
public sealed record SavedViewInput(
    Guid? Id,
    string ListId,
    string Name,
    IReadOnlyDictionary<string, string>? Query = null,
    IReadOnlyList<string>? Columns = null,
    bool IsDefault = false);

/// <summary>A list request with the saved views applied: what a list page shows.</summary>
/// <param name="Request">The request that counts: the address, filled from the view it names or the default view.</param>
/// <param name="Active">The view whose search, filters, sort and columns are exactly those of <paramref name="Request"/>; null for none.</param>
/// <param name="Views">The person's views of the list, in their order.</param>
public sealed record ListViewState(ListRequest Request, SavedViewDto? Active, IReadOnlyList<SavedViewDto> Views);
