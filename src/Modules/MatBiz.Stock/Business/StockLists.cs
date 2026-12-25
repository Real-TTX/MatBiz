using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Stock.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Stock.Business;

/// <summary>What the lists of the module offer (K-12): the stocks, the journal, the reservations and the stocktakes.</summary>
internal static class StockLists
{
    /// <summary>The stocks (rows come from two modules, so this list is worked out in memory with the same specification).</summary>
    public const string Levels = "stock.levels";

    public const string Movements = "stock.movements";

    public const string Reservations = "stock.reservations";

    public const string Stocktakes = "stock.stocktakes";

    /// <summary>The filter by location, in every list that has one: its code.</summary>
    public const string LocationFilter = "location";

    /// <summary>The filter of the stocks by what is up with them.</summary>
    public const string ShowFilter = "show";

    /// <summary>The order of the reservations by when they were made.</summary>
    public const string ReservedSort = "reserved";

    /// <summary>The filter of the journal: the kind of movement.</summary>
    public const string KindFilter = "kind";

    public const string ShowLow = "low";

    public const string ShowReserved = "reserved";

    public const string ShowMoved = "moved";

    /// <summary>The value of <see cref="ShowFilter"/>: something placed orders still bring (W-03).</summary>
    public const string ShowOrdered = "ordered";

    /// <summary>How long ago "moved lately" goes back.</summary>
    public const int MovedDays = 7;

    public static ListSpec<StockRowDto> LevelSpec(string language, IReadOnlyList<StockSite> sites, bool costs, bool orders, DateTime now)
    {
        var since = now.AddDays(-MovedDays);
        var spec = new ListSpec<StockRowDto>
        {
            Id = Levels,
            Title = "stock.List.Levels",
            Search = (query, _) => query,
            Filters =
            [
                Location<StockRowDto>(language, sites, (query, code) => query.Where(r => r.LocationCode == code)),
                new FilterSpec<StockRowDto>(
                    ShowFilter,
                    "stock.Filter.Show",
                    [
                        new FilterOptionDto(ShowLow, "stock.Filter.Low"), new FilterOptionDto(ShowReserved, "stock.Filter.Reserved"),
                        .. orders ? [new FilterOptionDto(ShowOrdered, "stock.Filter.Ordered")] : Array.Empty<FilterOptionDto>(), new FilterOptionDto(ShowMoved, "stock.Filter.Moved"),
                    ],
                    (query, value) => value switch
                    {
                        ShowLow => query.Where(r => r.IsLow),
                        ShowReserved => query.Where(r => r.Reserved != 0m),
                        ShowOrdered => query.Where(r => r.Ordered > 0m),
                        _ => query.Where(r => r.Moved >= since),
                    }),
            ],
            Sorts =
            [
                SortSpec<StockRowDto>.By("name", "stock.Sort.Name", r => r.ItemName),
                SortSpec<StockRowDto>.By("number", "stock.Sort.Number", r => r.ItemNumber),
                SortSpec<StockRowDto>.By("onHand", "stock.Sort.OnHand", r => r.OnHand),
                SortSpec<StockRowDto>.By("available", "stock.Sort.Available", r => r.Available),
            ],
            DefaultSort = "name",
            Columns =
            [
                new ColumnSpec("item", "stock.Column.Item", Fixed: true),
                new ColumnSpec("location", "stock.Column.Location"),
                new ColumnSpec("onHand", "stock.Column.OnHand", Numeric: true),
                new ColumnSpec("reserved", "stock.Column.Reserved", Numeric: true),
                new ColumnSpec("available", "stock.Column.Available", Numeric: true),
                new ColumnSpec("reorder", "stock.Column.Reorder", Numeric: true),
                .. orders ? [new ColumnSpec("ordered", "stock.Column.Ordered", Numeric: true)] : Array.Empty<ColumnSpec>(),
            ],
        };
        return costs
            ? spec with
            {
                Sorts = [.. spec.Sorts, SortSpec<StockRowDto>.By("value", "stock.Sort.Value", r => r.Value ?? 0m)],
                Columns = [.. spec.Columns, new ColumnSpec("value", "stock.Column.Value", Numeric: true)],
            }
            : spec;
    }

    /// <summary>The journal; the search finds no reference of the kinds in <paramref name="hidden"/> (documents the person may not read).</summary>
    public static ListSpec<StockMovement> MovementSpec(string language, IReadOnlyList<StockSite> sites, bool costs, IReadOnlyList<string> hidden)
    {
        var spec = new ListSpec<StockMovement>
        {
            Id = Movements,
            Title = "stock.List.Movements",
            Search = (query, text) =>
            {
                var pattern = SqlLike.Contains(text);
                return query.Where(m => EF.Functions.ILike(m.ItemNumber, pattern, SqlLike.Escape) || EF.Functions.ILike(m.ItemName, pattern, SqlLike.Escape)
                                        || (m.ReferenceLabel != null && (m.ReferenceType == null || !hidden.Contains(m.ReferenceType))
                                            && EF.Functions.ILike(m.ReferenceLabel, pattern, SqlLike.Escape))
                                        || (m.Note != null && EF.Functions.ILike(m.Note, pattern, SqlLike.Escape)));
            },
            Filters =
            [
                Location<StockMovement>(language, sites, (query, code) => query.Where(m => m.Location!.Code == code)),
                new FilterSpec<StockMovement>(
                    KindFilter,
                    "stock.Filter.Kind",
                    [.. Enum.GetValues<StockMovementKind>().Select(k => new FilterOptionDto(k.ToString(), "stock.Kind." + k))],
                    (query, value) => Enum.TryParse<StockMovementKind>(value, out var kind) ? query.Where(m => m.Kind == kind) : query),
            ],
            Sorts =
            [
                SortSpec<StockMovement>.By("date", "stock.Sort.Date", m => m.MovementDate),
                SortSpec<StockMovement>.By("name", "stock.Sort.Name", m => m.ItemName),
                SortSpec<StockMovement>.By("number", "stock.Sort.Number", m => m.ItemNumber),
            ],
            DefaultSort = "date",
            DefaultDescending = true,
            PageSize = 50,
            Columns =
            [
                new ColumnSpec("item", "stock.Column.Item", Fixed: true),
                new ColumnSpec("date", "stock.Column.Date"),
                new ColumnSpec("kind", "stock.Column.Kind"),
                new ColumnSpec("location", "stock.Column.Location"),
                new ColumnSpec("quantity", "stock.Column.Quantity", Numeric: true),
                new ColumnSpec("balance", "stock.Column.Balance", Numeric: true),
                new ColumnSpec("reference", "stock.Column.Reference"),
            ],
        };
        return costs ? spec with { Columns = [.. spec.Columns, new ColumnSpec("cost", "stock.Column.Cost", Visible: false, Numeric: true)] } : spec;
    }

    /// <summary>
    /// What confirmed orders and records of other modules hold; nothing finds, sorts or shows by the number of a kind among <paramref name="hidden"/> (the person may
    /// not read it).
    /// </summary>
    public static ListSpec<StockReservation> ReservationSpec(string language, IReadOnlyList<StockSite> sites, IReadOnlyList<string> hidden)
    {
        var orders = !hidden.Contains(Contracts.Sales.SalesDocuments.Order);
        var spec = new ListSpec<StockReservation>
        {
            Id = Reservations,
            Title = "stock.List.Reservations",
            Search = (query, text) =>
            {
                var pattern = SqlLike.Contains(text);
                return query.Where(r => (!hidden.Contains(r.ReferenceType) && EF.Functions.ILike(r.OrderNumber, pattern, SqlLike.Escape)) || EF.Functions.ILike(r.ItemNumber, pattern, SqlLike.Escape)
                                        || EF.Functions.ILike(r.ItemName, pattern, SqlLike.Escape));
            },
            Filters = [Location<StockReservation>(language, sites, (query, code) => query.Where(r => r.Location!.Code == code))],
            Sorts =
            [
                SortSpec<StockReservation>.By("name", "stock.Sort.Name", r => r.ItemName),
                SortSpec<StockReservation>.By("number", "stock.Sort.Number", r => r.ItemNumber),
                SortSpec<StockReservation>.By(ReservedSort, "stock.Sort.Reserved", r => r.CreateDate),
            ],
            DefaultSort = ReservedSort,
            PageSize = 50,
            Columns =
            [
                new ColumnSpec("item", "stock.Column.Item", Fixed: true),
                new ColumnSpec("location", "stock.Column.Location"),
                new ColumnSpec("quantity", "stock.Column.Quantity", Numeric: true),
            ],
        };
        return orders
            ? spec with
            {
                Sorts = [SortSpec<StockReservation>.By("order", "stock.Sort.Order", r => hidden.Contains(r.ReferenceType) ? string.Empty : r.OrderNumber), .. spec.Sorts],
                DefaultSort = "order",
                Columns = [new ColumnSpec("order", "stock.Column.Order", Fixed: true), new ColumnSpec("item", "stock.Column.Item"), .. spec.Columns.Skip(1)],
            }
            : spec;
    }

    public static ListSpec<Stocktake> StocktakeSpec(string language, IReadOnlyList<StockSite> sites) => new()
    {
        Id = Stocktakes,
        Title = "stock.List.Stocktakes",
        Filters =
        [
            Location<Stocktake>(language, sites, (query, code) => query.Where(s => s.Location!.Code == code)),
            new FilterSpec<Stocktake>(
                "status",
                "stock.Filter.Status",
                [.. Enum.GetValues<StocktakeStatus>().Select(s => new FilterOptionDto(s.ToString(), "stock.Status." + s))],
                (query, value) => Enum.TryParse<StocktakeStatus>(value, out var status) ? query.Where(s => s.Status == status) : query),
        ],
        Sorts = [SortSpec<Stocktake>.By("date", "stock.Sort.Date", s => s.CountDate), SortSpec<Stocktake>.By("location", "stock.Sort.Location", s => s.Location!.Name)],
        DefaultSort = "date",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("location", "stock.Column.Location", Fixed: true),
            new ColumnSpec("date", "stock.Column.Date"),
            new ColumnSpec("counted", "stock.Column.Counted", Numeric: true),
            new ColumnSpec("differences", "stock.Column.Differences", Numeric: true),
            new ColumnSpec("status", "stock.Column.Status"),
        ],
    };

    /// <summary>
    /// One page of <paramref name="rows"/> that are in memory already, as <see cref="ListRunner.RunAsync"/> answers for a query: filters, sort,
    /// page. <paramref name="searched"/> says that <paramref name="rows"/> match a search already.
    /// </summary>
    public static PageResult<T> Page<T>(IReadOnlyList<T> rows, ListRequest request, ListSpec<T> spec, int total)
    {
        var found = Rows(rows, request, spec).ToList();
        var pageSize = Math.Clamp(request.PageSize ?? spec.PageSize, 1, ListRequest.MaxPageSize);
        var page = Math.Clamp(request.Page, 1, Math.Max(1, (found.Count + pageSize - 1) / pageSize));
        return new PageResult<T>([.. found.Skip((page - 1) * pageSize).Take(pageSize)], total, found.Count, page, pageSize);
    }

    /// <summary>The rows the filters of <paramref name="request"/> let through, sorted; equal ones stay in the order they came.</summary>
    public static IEnumerable<T> Rows<T>(IReadOnlyList<T> rows, ListRequest request, ListSpec<T> spec)
    {
        var query = rows.AsQueryable();
        foreach (var filter in spec.Filters)
        {
            if (request.Filters.TryGetValue(filter.Name, out var value) && filter.Offers(value))
            {
                query = filter.Apply(query, value);
            }
        }

        var sort = spec.Sorts.FirstOrDefault(s => s.Name == request.Sort) ?? spec.Sorts.First(s => s.Name == spec.DefaultSort);
        return sort.Order(query, request.Descending ?? (sort.Name == spec.DefaultSort && spec.DefaultDescending));
    }

    /// <summary>The filter by location; its choices are the company's, in <paramref name="language"/> already.</summary>
    private static FilterSpec<T> Location<T>(string language, IReadOnlyList<StockSite> sites, Func<IQueryable<T>, string, IQueryable<T>> apply) =>
        new(LocationFilter, Text.In(language, "stock.Filter.Location"), [.. sites.Select(s => new FilterOptionDto(s.Code, s.Name))], apply) { Literal = true };
}
