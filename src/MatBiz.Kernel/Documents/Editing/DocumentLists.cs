using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Documents.Editing;

/// <summary>
/// The list of the documents of a type (V-05, K-12): its definition (filters state, contact and period; orders date, number and amount; columns
/// number, date, contact, state, net and gross), the way from a <see cref="ListRequest"/> to a <see cref="DocumentQuery"/> and back to a page of
/// rows. The id of the list is the id of the type, so saved views are kept per type.
/// </summary>
public static class DocumentLists
{
    /// <summary>The filter of the state (<c>state</c>).</summary>
    public const string StateFilter = "state";

    /// <summary>The filter of the contact (<c>contact</c>): any contact id (from the page of the contact or a saved view); the one named is offered.</summary>
    public const string ContactFilter = "contact";

    /// <summary>The filter of the period (<c>period</c>).</summary>
    public const string PeriodFilter = "period";

    /// <summary>
    /// The filter of what is open (<c>open</c>, W-02): its value is the document type something is open for (<c>DocumentQuery.OpenFor</c>). A type has it when
    /// its module offers it (<see cref="AddDocumentList"/>).
    /// </summary>
    public const string OpenFilter = "open";

    /// <summary>The periods of <see cref="PeriodFilter"/>, by the day the list is asked.</summary>
    public static IReadOnlyList<string> Periods { get; } = ["month", "last-month", "quarter", "year", "last-year"];

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The id of the list of <paramref name="typeId"/>: the type itself (<c>sales.quote</c>).</summary>
    public static string ListId(string typeId) => typeId;

    /// <summary>
    /// The definition of the list of <paramref name="type"/> in <paramref name="language"/>. The filter of the contact takes any id, so that a saved
    /// view keeps it; <paramref name="contact"/> is the one it names (its id and name), if any. <paramref name="more"/> are the filters of the module
    /// (<see cref="OpenFilter"/>). A type without prices has neither their columns nor an order by them.
    /// </summary>
    public static ListDefinitionDto Definition(DocumentTypeDto type, string language, (Guid Id, string Name)? contact = null, IReadOnlyList<FilterDefinitionDto>? more = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        string T(string key) => Text.In(language, key);
        List<FilterDefinitionDto> filters =
        [
            new(StateFilter, T("doc.List.Filter.State"), [.. type.States.Select(s => new FilterOptionDto(s.Key, s.Label))]),
            new(ContactFilter, T("doc.List.Filter.Contact"), contact is { } c ? [new FilterOptionDto(c.Id.ToString("D"), c.Name)] : []) { AnyValue = true },
            new(PeriodFilter, T("doc.List.Filter.Period"), [.. Periods.Select(p => new FilterOptionDto(p, T("doc.List.Period." + p)))]),
            .. more ?? [],
        ];
        SortDefinitionDto[] byAmount = type.ShowPrices ? [new(DocumentSorts.Gross, T("doc.List.Sort.Gross"))] : [];
        ColumnDefinitionDto[] amounts = type.ShowPrices
            ? [new("net", T("doc.List.Column.Net"), Visible: false, Numeric: true), new("gross", T("doc.List.Column.Gross"), Numeric: true)]
            : [];

        return new ListDefinitionDto(
            ListId(type.Id),
            type.Name,
            true,
            filters,
            [
                new(DocumentSorts.Date, T("doc.List.Sort.Date")),
                new(DocumentSorts.Number, T("doc.List.Sort.Number")),
                .. byAmount,
            ],
            DocumentSorts.Date,
            true,
            [
                new("number", T("doc.List.Column.Number"), Fixed: true),
                new("date", T("doc.List.Column.Date")),
                new("contact", T("doc.List.Column.Contact")),
                new("state", T("doc.List.Column.State")),
                .. amounts,
            ],
            PageSize);
    }

    /// <summary>The query of <paramref name="request"/> for the documents of <paramref name="typeId"/>; the periods count from <paramref name="today"/>.</summary>
    public static DocumentQuery Query(string typeId, ListRequest request, ListDefinitionDto definition, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(definition);
        var (from, to) = Period(request.Filters.GetValueOrDefault(PeriodFilter), today);
        return new DocumentQuery(
            typeId,
            string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(),
            request.Filters.GetValueOrDefault(StateFilter),
            null,
            // a contact that is no id finds nothing rather than everything
            request.Filters.GetValueOrDefault(ContactFilter) is { } contactText ? (Guid.TryParse(contactText, out var contact) ? contact : Guid.Empty) : null,
            from,
            to,
            new PageQuery(Math.Max(1, request.Page), request.PageSize ?? definition.PageSize),
            ListAddress.SortOf(request, definition),
            ListAddress.DescendingOf(request, definition))
        {
            OpenFor = request.Filters.GetValueOrDefault(OpenFilter) is { } open && definition.Filters.Any(f => f.Name == OpenFilter && f.Options.Any(o => o.Value == open)) ? open : null,
        };
    }

    /// <summary>A page of documents as a page of a list.</summary>
    public static PageResult<DocumentListItem> Result(DocumentPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new PageResult<DocumentListItem>(page.Items, page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>The first and the last day of <paramref name="period"/> as seen on <paramref name="today"/>; nulls for none.</summary>
    public static (DateOnly? From, DateOnly? To) Period(string? period, DateOnly today)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        var quarter = new DateOnly(today.Year, ((today.Month - 1) / 3 * 3) + 1, 1);
        return period switch
        {
            "month" => (month, month.AddMonths(1).AddDays(-1)),
            "last-month" => (month.AddMonths(-1), month.AddDays(-1)),
            "quarter" => (quarter, quarter.AddMonths(3).AddDays(-1)),
            "year" => (new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31)),
            "last-year" => (new DateOnly(today.Year - 1, 1, 1), new DateOnly(today.Year - 1, 12, 31)),
            _ => (null, null),
        };
    }

    /// <summary>
    /// Makes the list of <paramref name="typeId"/> known to the saved views (<c>/Views</c>, K-12): <paramref name="href"/> is its page. A module calls
    /// it in <c>ConfigureServices</c> for every type with a list page. Whoever may not read the type is not offered its list.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="typeId">The document type.</param>
    /// <param name="href">Its page.</param>
    /// <param name="more">The filters of the module, from the types the one who acts may read and their language; its page names the same ones.</param>
    public static IServiceCollection AddDocumentList(
        this IServiceCollection services, string typeId, string href, Func<IReadOnlyList<DocumentTypeDto>, string, IReadOnlyList<FilterDefinitionDto>>? more = null) =>
        services.AddSingleton(new ListSource(ListId(typeId), href, async (sp, ct) =>
        {
            var types = await sp.GetRequiredService<IDocuments>().TypesAsync(ct);
            var language = sp.GetRequiredService<Hosting.IBizHost>().Actor.Language;
            return types.FirstOrDefault(t => t.Id == typeId) is { } type ? Definition(type, language, more: more?.Invoke(types, language)) : null;
        }));
}
