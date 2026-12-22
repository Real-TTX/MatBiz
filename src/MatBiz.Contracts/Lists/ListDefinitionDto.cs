namespace MatBiz.Contracts.Lists;

/// <summary>
/// What a list offers (K-12): its filters with their options, its sorts, its columns and its page size. A module's
/// <c>ListDefinitionAsync()</c> describes its list with it; the web draws the toolbar and the table from it, the client its own controls.
/// </summary>
/// <param name="Id">The id of the list, <c>&lt;module&gt;.&lt;things&gt;</c> (<c>contacts.contacts</c>); saved views are kept under it.</param>
/// <param name="Title">The name of the list in the language of the one who asks.</param>
/// <param name="HasSearch">Whether the list can be searched (<c>q</c>).</param>
/// <param name="Filters">The filters, in the order of the dialog.</param>
/// <param name="Sorts">The sorts, in the order of the dialog.</param>
/// <param name="DefaultSort">The name of the sort when the request names none (or an unknown one).</param>
/// <param name="DefaultDescending">Whether the default sort runs descending.</param>
/// <param name="Columns">The columns, in their default order.</param>
/// <param name="PageSize">The rows of a page.</param>
public sealed record ListDefinitionDto(
    string Id,
    string Title,
    bool HasSearch,
    IReadOnlyList<FilterDefinitionDto> Filters,
    IReadOnlyList<SortDefinitionDto> Sorts,
    string DefaultSort,
    bool DefaultDescending,
    IReadOnlyList<ColumnDefinitionDto> Columns,
    int PageSize)
{
    /// <summary>The filter named <paramref name="name"/>; null when the list has none of that name.</summary>
    public FilterDefinitionDto? Filter(string name) => Filters.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.Ordinal));

    /// <summary>Whether the list offers the sort <paramref name="name"/>.</summary>
    public bool HasSort(string? name) => name is not null && Sorts.Any(s => string.Equals(s.Name, name, StringComparison.Ordinal));

    /// <summary>The keys of the columns shown when nobody chose any, in their order.</summary>
    public IReadOnlyList<string> DefaultColumns => [.. Columns.Where(c => c.Visible || c.Fixed).Select(c => c.Key)];
}

/// <summary>A filter of a list: its name in the address, its label and the values it offers.</summary>
/// <param name="Name">The name in the address (<c>status</c>, <c>cf-industry</c>).</param>
/// <param name="Label">The label.</param>
/// <param name="Options">The values to choose from; any other value is ignored.</param>
public sealed record FilterDefinitionDto(string Name, string Label, IReadOnlyList<FilterOptionDto> Options)
{
    /// <summary>
    /// A filter by an id that is not one of a short list (the contact of a list of documents, V-05): every value counts, <see cref="Options"/> only
    /// names the ones known; a value nobody knows still filters (and finds nothing).
    /// </summary>
    public bool AnyValue { get; init; }

    /// <summary>Whether <paramref name="value"/> is one of <see cref="Options"/> (with <see cref="AnyValue"/>: any value that is not empty).</summary>
    public bool Offers(string? value) =>
        value is not null && (AnyValue ? value.Length > 0 : Options.Any(o => string.Equals(o.Value, value, StringComparison.Ordinal)));
}

/// <summary>A value a filter offers.</summary>
/// <param name="Value">The value in the address.</param>
/// <param name="Label">The label.</param>
public sealed record FilterOptionDto(string Value, string Label);

/// <summary>A sort of a list.</summary>
/// <param name="Name">The name in the address (<c>sort=name</c>).</param>
/// <param name="Label">The label.</param>
public sealed record SortDefinitionDto(string Name, string Label);

/// <summary>A column of a list.</summary>
/// <param name="Key">The key (<c>cols=name,city</c>).</param>
/// <param name="Title">The heading.</param>
/// <param name="Visible">Shown when nobody chose the columns.</param>
/// <param name="Numeric">A number: right-aligned.</param>
/// <param name="Fixed">The main column: always shown, cannot be switched off.</param>
public sealed record ColumnDefinitionDto(string Key, string Title, bool Visible = true, bool Numeric = false, bool Fixed = false);
