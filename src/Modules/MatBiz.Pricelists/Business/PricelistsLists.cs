using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Lists;

namespace MatBiz.Pricelists.Business;

/// <summary>
/// Searches, filters, sorts and cuts rows whose names come from other modules: they are worked out in memory. Every word of the search is in one of the texts of a row.
/// </summary>
internal static class MemoryList
{
    public static PageResult<T> Page<T>(IReadOnlyList<T> all, ListRequest request, ListSpec<T> spec, Func<T, string?[]> texts, Func<T, string?> last)
        where T : class
    {
        var found = Rows(all, request, spec, texts, last);
        var size = Math.Clamp(request.PageSize ?? spec.PageSize, 1, ListRequest.MaxPageSize);
        var page = Math.Clamp(request.Page, 1, Math.Max(1, (found.Count + size - 1) / size));
        return new PageResult<T>([.. found.Skip((page - 1) * size).Take(size)], all.Count, found.Count, page, size);
    }

    public static IReadOnlyList<T> Rows<T>(IReadOnlyList<T> all, ListRequest request, ListSpec<T> spec, Func<T, string?[]> texts, Func<T, string?> last)
        where T : class
    {
        var words = (request.Search ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var query = all.Where(row => words.All(w => texts(row).Any(t => t?.Contains(w, StringComparison.CurrentCultureIgnoreCase) == true))).AsQueryable();
        foreach (var filter in spec.Filters)
        {
            if (request.Filters.TryGetValue(filter.Name, out var value) && !string.IsNullOrEmpty(value) && (filter.Options.Count == 0 || filter.Offers(value)))
            {
                query = filter.Apply(query, value);
            }
        }

        var sort = spec.Sorts.FirstOrDefault(s => s.Name == request.Sort) ?? spec.Sorts.First(s => s.Name == spec.DefaultSort);
        return [.. sort.Order(query, request.Descending ?? false).ThenBy(row => last(row), StringComparer.Ordinal)];
    }
}

/// <summary>The list of the price lists.</summary>
public static class PriceLists
{
    /// <summary>The id of the list.</summary>
    public const string Id = "pricelists.lists";

    /// <summary>The filter by what a list does today.</summary>
    public const string StatusFilter = "status";

    /// <summary>It applies today.</summary>
    public const string Current = "current";

    /// <summary>It is switched off or outside its period.</summary>
    public const string Other = "other";

    internal static ListSpec<PriceListDto> Spec { get; } = new()
    {
        Id = Id,
        Title = "pricelists.Title",
        Search = (query, _) => query,
        Filters =
        [
            new FilterSpec<PriceListDto>(
                StatusFilter,
                "pricelists.Filter.Status",
                [new FilterOptionDto(Current, "pricelists.Filter.Current"), new FilterOptionDto(Other, "pricelists.Filter.Other")],
                (query, value) => value == Current ? query.Where(l => l.AppliesToday) : query.Where(l => !l.AppliesToday)),
        ],
        Sorts =
        [
            SortSpec<PriceListDto>.By("name", "pricelists.Column.Name", l => l.Name),
            SortSpec<PriceListDto>.By("code", "pricelists.Column.Code", l => l.Code),
        ],
        DefaultSort = "name",
        Columns =
        [
            new ColumnSpec("name", "pricelists.Column.Name", Fixed: true),
            new ColumnSpec("code", "pricelists.Column.Code"),
            new ColumnSpec("period", "pricelists.Column.Period"),
            new ColumnSpec("discount", "pricelists.Column.Discount", Numeric: true),
            new ColumnSpec("lines", "pricelists.Column.Lines", Numeric: true),
            new ColumnSpec("assignments", "pricelists.Column.Assignments", Numeric: true),
        ],
    };

    internal static PageResult<PriceListDto> Page(IReadOnlyList<PriceListDto> all, ListRequest request) => MemoryList.Page(all, request, Spec, l => [l.Name, l.Code], l => l.Code);
}

/// <summary>The prices of the lists: on the page of one, and for the export.</summary>
public static class PriceListLines
{
    /// <summary>The id of the list and of its export.</summary>
    public const string Id = PricelistNames.LinesTransfer;

    /// <summary>The filter by price list, the <c>Id</c> of it.</summary>
    public const string ListFilter = "list";

    internal static ListSpec<PriceListLineDto> Spec { get; } = new()
    {
        Id = Id,
        Title = "pricelists.Lines.Title",
        Search = (query, _) => query,
        Filters = [new FilterSpec<PriceListLineDto>(ListFilter, "pricelists.Filter.List", [], (query, value) => query.Where(l => l.PriceListId.ToString("D") == value))],
        Sorts =
        [
            SortSpec<PriceListLineDto>.By("item", "pricelists.Column.Item", l => l.ItemName),
            SortSpec<PriceListLineDto>.By("number", "pricelists.Column.ItemNumber", l => l.ItemNumber),
            SortSpec<PriceListLineDto>.By("price", "pricelists.Column.Price", l => l.Price),
        ],
        DefaultSort = "item",
        Columns =
        [
            new ColumnSpec("item", "pricelists.Column.Item", Fixed: true),
            new ColumnSpec("number", "pricelists.Column.ItemNumber"),
            new ColumnSpec("from", "pricelists.Column.MinQuantity", Numeric: true),
            new ColumnSpec("price", "pricelists.Column.Price", Numeric: true),
        ],
    };

    /// <summary>The definition: the filter takes the id of any list.</summary>
    internal static ListDefinitionDto Definition(string language)
    {
        var definition = Spec.Describe(language);
        return definition with { Filters = [.. definition.Filters.Select(f => f with { AnyValue = true })] };
    }

    internal static PageResult<PriceListLineDto> Page(IReadOnlyList<PriceListLineDto> all, ListRequest request) => MemoryList.Page(all, request, Spec, Texts, Last);

    internal static IReadOnlyList<PriceListLineDto> Rows(IReadOnlyList<PriceListLineDto> all, ListRequest request) => MemoryList.Rows(all, request, Spec, Texts, Last);

    private static string?[] Texts(PriceListLineDto line) => [line.ItemName, line.ItemNumber];

    // the quantities of an item stand below each other, the smallest first
    private static string Last(PriceListLineDto line) =>
        line.ItemNumber + "|" + line.PriceListName + "|" + line.MinQuantity.ToString("0000000000000.000", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>The customers with a credit limit, a block or something against the limit of the settings.</summary>
public static class CreditList
{
    /// <summary>The id of the list.</summary>
    public const string Id = "pricelists.credit";

    /// <summary>The filter by state.</summary>
    public const string ShowFilter = "show";

    /// <summary>Only those over their limit.</summary>
    public const string Over = "over";

    /// <summary>Only those nothing is delivered to.</summary>
    public const string Blocked = "blocked";

    internal static ListSpec<CreditStateDto> Spec { get; } = new()
    {
        Id = Id,
        Title = "pricelists.Credit.Title",
        Search = (query, _) => query,
        Filters =
        [
            new FilterSpec<CreditStateDto>(
                ShowFilter,
                "pricelists.Filter.Show",
                [new FilterOptionDto(Over, "pricelists.Filter.Over"), new FilterOptionDto(Blocked, "pricelists.Filter.Blocked")],
                (query, value) => value == Over ? query.Where(c => c.IsOver) : query.Where(c => c.IsBlocked)),
        ],
        Sorts =
        [
            SortSpec<CreditStateDto>.By("name", "pricelists.Column.Contact", c => c.ContactName),
            SortSpec<CreditStateDto>.By("used", "pricelists.Column.Used", c => c.Used),
            SortSpec<CreditStateDto>.By("limit", "pricelists.Column.Limit", c => c.Limit),
        ],
        DefaultSort = "name",
        Columns =
        [
            new ColumnSpec("name", "pricelists.Column.Contact", Fixed: true),
            new ColumnSpec("limit", "pricelists.Column.Limit", Numeric: true),
            new ColumnSpec("used", "pricelists.Column.Used", Numeric: true),
            new ColumnSpec("meter", "pricelists.Column.Meter"),
            new ColumnSpec("status", "pricelists.Column.Status"),
        ],
    };

    internal static PageResult<CreditStateDto> Page(IReadOnlyList<CreditStateDto> all, ListRequest request) =>
        MemoryList.Page(all, request, Spec, c => [c.ContactName, c.ContactNumber], c => c.ContactNumber);
}

/// <summary>The storage bins.</summary>
public static class BinList
{
    /// <summary>The id of the list.</summary>
    public const string Id = "pricelists.bins";

    /// <summary>The filter by location, the <c>Id</c> of it.</summary>
    public const string LocationFilter = "location";

    internal static ListDefinitionDto Definition(string language, IReadOnlyList<LocationDto> locations)
    {
        var definition = Spec.Describe(language);
        return definition with
        {
            Filters = [.. definition.Filters.Select(f => f with { Options = [.. locations.Select(l => new FilterOptionDto(l.Id.ToString("D"), l.Name))], AnyValue = true })],
        };
    }

    internal static ListSpec<BinDto> Spec { get; } = new()
    {
        Id = Id,
        Title = "pricelists.Bins.Title",
        Search = (query, _) => query,
        Filters = [new FilterSpec<BinDto>(LocationFilter, "pricelists.Filter.Location", [], (query, value) => query.Where(b => b.LocationId.ToString("D") == value))],
        Sorts = [SortSpec<BinDto>.By("code", "pricelists.Column.Bin", b => b.Code), SortSpec<BinDto>.By("location", "pricelists.Column.Location", b => b.LocationName)],
        DefaultSort = "code",
        Columns =
        [
            new ColumnSpec("code", "pricelists.Column.Bin", Fixed: true),
            new ColumnSpec("name", "pricelists.Column.BinName"),
            new ColumnSpec("location", "pricelists.Column.Location"),
            new ColumnSpec("items", "pricelists.Column.Items", Numeric: true),
        ],
    };

    internal static PageResult<BinDto> Page(IReadOnlyList<BinDto> all, ListRequest request) =>
        MemoryList.Page(all, request, Spec, b => [b.Code, b.Name, b.LocationName], b => b.LocationName + "|" + b.Code);
}
