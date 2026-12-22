using System.Linq.Expressions;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Lists;

/// <summary>
/// One filter of a list (port of generation 2's <c>FilterSpec</c>): its name in the address, its label, the values it offers and what it does
/// to the query. A value it does not offer is ignored.
/// </summary>
/// <typeparam name="T">The row of the module's query.</typeparam>
/// <param name="Name">The name in the address (<c>status</c>).</param>
/// <param name="Label">The key of the label in the catalogue (or the label itself with <see cref="Literal"/>).</param>
/// <param name="Options">The values: value and key of its label (or the label itself with <see cref="Literal"/>).</param>
/// <param name="Apply">What a chosen value does to the query.</param>
public sealed record FilterSpec<T>(string Name, string Label, IReadOnlyList<FilterOptionDto> Options, Func<IQueryable<T>, string, IQueryable<T>> Apply)
{
    /// <summary>The labels are texts already (a custom field's), not keys of the catalogue.</summary>
    public bool Literal { get; init; }

    /// <summary>Whether <paramref name="value"/> is one of <see cref="Options"/>.</summary>
    public bool Offers(string? value) => value is not null && Options.Any(o => string.Equals(o.Value, value, StringComparison.Ordinal));
}

/// <summary>One sort of a list: its name in the address, the key of its label and how it orders (the bool says descending).</summary>
/// <typeparam name="T">The row of the module's query.</typeparam>
/// <param name="Name">The name in the address (<c>sort=title</c>).</param>
/// <param name="Label">The key of the label in the catalogue.</param>
/// <param name="Order">How to order; <see cref="ListRunner"/> adds the id as the last key, so pages do not overlap.</param>
public sealed record SortSpec<T>(string Name, string Label, Func<IQueryable<T>, bool, IOrderedQueryable<T>> Order)
{
    /// <summary>A sort by one key: <c>SortSpec&lt;Note&gt;.By("title", "sample.Sort.Title", n =&gt; n.Title)</c>.</summary>
    public static SortSpec<T> By<TKey>(string name, string label, Expression<Func<T, TKey>> key) =>
        new(name, label, (query, descending) => descending ? query.OrderByDescending(key) : query.OrderBy(key));
}

/// <summary>One column of a list.</summary>
/// <param name="Key">The key (<c>cols=title,body</c>).</param>
/// <param name="Title">The key of its heading in the catalogue.</param>
/// <param name="Visible">Shown when nobody chose the columns.</param>
/// <param name="Numeric">A number: right-aligned.</param>
/// <param name="Fixed">The main column: always shown.</param>
public sealed record ColumnSpec(string Key, string Title, bool Visible = true, bool Numeric = false, bool Fixed = false);

/// <summary>
/// What a module says about one of its lists (port of generation 2's <c>ListSpec</c>, without the request and without the toolbar): search,
/// filters, sorts and columns. It stays inside the module's <c>Business/</c>: the service runs it with <see cref="ListRunner.RunAsync"/>
/// and describes it with <see cref="Describe"/>; no public signature of a module carries it.
/// </summary>
/// <typeparam name="T">The row of the module's query (an internal entity is fine: the call is in the module).</typeparam>
public sealed record ListSpec<T>
{
    /// <summary>The rows of a page when the list says nothing.</summary>
    public const int DefaultPageSize = 20;

    /// <summary>The id of the list, <c>&lt;module&gt;.&lt;things&gt;</c>.</summary>
    public required string Id { get; init; }

    /// <summary>The key of the list's name in the catalogue.</summary>
    public required string Title { get; init; }

    /// <summary>What a search for a text does to the query; null: the list has no search. Build patterns with <see cref="SqlLike.Contains"/>.</summary>
    public Func<IQueryable<T>, string, IQueryable<T>>? Search { get; init; }

    /// <summary>The filters, in the order of the dialog.</summary>
    public IReadOnlyList<FilterSpec<T>> Filters { get; init; } = [];

    /// <summary>The sorts, in the order of the dialog.</summary>
    public IReadOnlyList<SortSpec<T>> Sorts { get; init; } = [];

    /// <summary>The sort when the request names none or an unknown one.</summary>
    public required string DefaultSort { get; init; }

    /// <summary>Whether the default sort runs descending.</summary>
    public bool DefaultDescending { get; init; }

    /// <summary>The rows of a page.</summary>
    public int PageSize { get; init; } = DefaultPageSize;

    /// <summary>The columns, in their default order.</summary>
    public IReadOnlyList<ColumnSpec> Columns { get; init; } = [];

    /// <summary>
    /// The same list with a filter for every custom field of <paramref name="fields"/> (<c>ICustomFields.FiltersAsync(recordType)</c>): a choice
    /// or a yes/no field, named <c>cf-&lt;key&gt;</c>, applied with <see cref="CustomFieldQuery.Apply{T}(IQueryable{T}, Expression{Func{T, string}}, CustomFieldFilterDto, string)"/>
    /// on <paramref name="column"/> (the <c>jsonb</c> column of the values).
    /// </summary>
    /// <param name="recordType">The kind of record the fields belong to; filters of another kind are left out.</param>
    /// <param name="column">The column of the custom values.</param>
    /// <param name="fields">The filters of the custom fields.</param>
    public ListSpec<T> WithCustomFields(string recordType, Expression<Func<T, string?>> column, IReadOnlyList<CustomFieldFilterDto> fields)
    {
        ArgumentException.ThrowIfNullOrEmpty(recordType);
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(fields);
        var added = fields
            .Where(f => f.Name.StartsWith(CustomFieldFilterDto.Prefix, StringComparison.Ordinal) && Filters.All(existing => existing.Name != f.Name))
            .Select(f => new FilterSpec<T>(
                f.Name,
                f.Label,
                [.. f.Options.Select(o => new FilterOptionDto(o.Value, o.Label))],
                (query, value) => CustomFieldQuery.Apply(query, column, f, value)) { Literal = true });
        return this with { Filters = [.. Filters, .. added] };
    }

    /// <summary>What the list offers, in <paramref name="language"/> (<c>de</c>, <c>en</c>): the definition a page and a client draw from.</summary>
    public ListDefinitionDto Describe(string language)
    {
        string T(string key) => Text.In(language, key);
        return new ListDefinitionDto(
            Id,
            T(Title),
            Search is not null,
            [.. Filters.Select(f => new FilterDefinitionDto(
                f.Name,
                f.Literal ? f.Label : T(f.Label),
                [.. f.Options.Select(o => new FilterOptionDto(o.Value, f.Literal ? o.Label : T(o.Label)))]))],
            [.. Sorts.Select(s => new SortDefinitionDto(s.Name, T(s.Label)))],
            DefaultSort,
            DefaultDescending,
            [.. Columns.Select(c => new ColumnDefinitionDto(c.Key, T(c.Title), c.Visible, c.Numeric, c.Fixed))],
            Math.Clamp(PageSize, 1, ListRequest.MaxPageSize));
    }
}
