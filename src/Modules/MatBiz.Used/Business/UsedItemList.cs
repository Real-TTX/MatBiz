using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Used;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;

namespace MatBiz.Used.Business;

/// <summary>
/// The list of the pieces: its search, filters, sorts and columns. The names come from the module items, so it is searched and sorted after reading. What a piece cost is
/// no column, no filter and no sort for whoever may not see it: also an order would tell something.
/// </summary>
public static class UsedItemList
{
    /// <summary>The id of the list, of its export and of its import.</summary>
    public const string Id = "used.items";

    public const string StatusFilter = "status";

    public const string ConditionFilter = "condition";

    public const string ShowFilter = "show";

    /// <summary>Only what is sold under the margin scheme.</summary>
    public const string ShowMargin = "margin";

    /// <summary>Only what is sold under the margin scheme and has no purchase price.</summary>
    public const string ShowNoPrice = "noPrice";

    private const string PriceColumn = "price";

    internal static ListDefinitionDto Definition(string language, IReadOnlyList<LookupValueDto> conditions, bool seesPurchase)
    {
        var definition = Spec(seesPurchase).Describe(language);
        return definition with
        {
            Filters =
            [
                .. definition.Filters.Select(f => f.Name == ConditionFilter ? f with { Options = [.. conditions.Select(c => new FilterOptionDto(c.Key, c.Label))], AnyValue = true } : f),
            ],
        };
    }

    internal static PageResult<UsedItemDto> Page(IReadOnlyList<UsedItemDto> all, ListRequest request, bool seesPurchase)
    {
        var found = Rows(all, request, seesPurchase);
        var size = Math.Clamp(request.PageSize ?? Spec(seesPurchase).PageSize, 1, ListRequest.MaxPageSize);
        var page = Math.Clamp(request.Page, 1, Math.Max(1, (found.Count + size - 1) / size));
        return new PageResult<UsedItemDto>([.. found.Skip((page - 1) * size).Take(size)], all.Count, found.Count, page, size);
    }

    /// <summary>The rows the search and the filters let through, sorted; every word of the search is in the name, the number or the serial number.</summary>
    internal static IReadOnlyList<UsedItemDto> Rows(IReadOnlyList<UsedItemDto> all, ListRequest request, bool seesPurchase)
    {
        var spec = Spec(seesPurchase);
        var words = (request.Search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var query = all.Where(i => words.All(w => new[] { i.ItemName, i.ItemNumber, i.SerialNumber }.Any(t => t?.Contains(w, StringComparison.CurrentCultureIgnoreCase) == true))).AsQueryable();
        foreach (var filter in spec.Filters)
        {
            if (request.Filters.TryGetValue(filter.Name, out var value) && !string.IsNullOrEmpty(value) && (filter.Name == ConditionFilter || filter.Offers(value)))
            {
                query = filter.Apply(query, value);
            }
        }

        var sort = spec.Sorts.FirstOrDefault(s => s.Name == request.Sort) ?? spec.Sorts.First(s => s.Name == spec.DefaultSort);
        return [.. sort.Order(query, request.Descending ?? false).ThenBy(i => i.ItemNumber, StringComparer.Ordinal)];
    }

    private static ListSpec<UsedItemDto> Spec(bool seesPurchase) => new()
    {
        Id = Id,
        Title = "used.Items.Title",
        Search = (query, _) => query,
        Filters =
        [
            new FilterSpec<UsedItemDto>(
                StatusFilter,
                "used.Filter.Status",
                [.. Enum.GetValues<UsedItemStatus>().Select(s => new FilterOptionDto(s.ToString(), "used.Status." + s))],
                (query, value) => Enum.TryParse<UsedItemStatus>(value, out var status) ? query.Where(i => i.Status == status) : query),
            new FilterSpec<UsedItemDto>(ConditionFilter, "used.Filter.Condition", [], (query, value) => query.Where(i => i.Condition == value)),
            new FilterSpec<UsedItemDto>(
                ShowFilter,
                "used.Filter.Show",
                seesPurchase
                    ? [new FilterOptionDto(ShowMargin, "used.Filter.Margin"), new FilterOptionDto(ShowNoPrice, "used.Filter.NoPrice")]
                    : [new FilterOptionDto(ShowMargin, "used.Filter.Margin")],
                (query, value) => value == ShowNoPrice ? query.Where(i => i.MarginScheme && i.PurchasePrice == null) : query.Where(i => i.MarginScheme)),
        ],
        Sorts =
        [
            SortSpec<UsedItemDto>.By("item", "used.Column.Item", i => i.ItemName),
            SortSpec<UsedItemDto>.By("number", "used.Column.ItemNumber", i => i.ItemNumber),
            .. seesPurchase ? new[] { SortSpec<UsedItemDto>.By(PriceColumn, "used.Column.PurchasePrice", i => i.PurchasePrice) } : [],
        ],
        DefaultSort = "item",
        Columns =
        [
            new ColumnSpec("item", "used.Column.Item", Fixed: true),
            new ColumnSpec("number", "used.Column.ItemNumber"),
            new ColumnSpec("condition", "used.Column.Condition"),
            new ColumnSpec("serial", "used.Column.SerialNumber"),
            new ColumnSpec("status", "used.Column.Status"),
            .. seesPurchase ? new[] { new ColumnSpec(PriceColumn, "used.Column.PurchasePrice", Numeric: true) } : [],
        ],
    };
}
