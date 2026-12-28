using System.Globalization;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Rental.Data;
using MatBiz.Rental.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Rental.Business;

/// <summary>What the two lists of the module share.</summary>
internal static class RentalFilters
{
    /// <summary>
    /// A filter by a record of another list: what the address names counts, also when nobody knows it. An option that is not offered would be ignored, and a customer that is not found must
    /// never become all of them.
    /// </summary>
    public static FilterSpec<T> Any<T>(string name, string label, string? asked, Func<IQueryable<T>, Guid, IQueryable<T>> apply) =>
        new(name, label, asked is null ? [] : [new FilterOptionDto(asked, label)], (all, value) => apply(all, Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) ? id : Guid.Empty));

    /// <summary>The definition with the names of what the address names.</summary>
    public static ListDefinitionDto Named(ListDefinitionDto definition, string language, params (string Filter, string Label, Guid? Id, string? Name)[] named) => definition with
    {
        Filters =
        [
            .. definition.Filters.Where(f => named.All(n => n.Filter != f.Name)),
            .. named.Select(n => new FilterDefinitionDto(n.Filter, Text.In(language, n.Label), n is { Id: { } id, Name: { } name } ? [new FilterOptionDto(id.ToString("D"), name)] : []) { AnyValue = true }),
        ],
    };
}

/// <summary>The list of contracts: its search, filters, sorts and columns.</summary>
public static class ContractList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "rental.contracts";

    /// <summary>The filter of the state (<c>status</c>).</summary>
    public const string StatusFilter = "status";

    /// <summary>The value of <see cref="StatusFilter"/> for those with something out that should have been back.</summary>
    public const string Late = "late";

    /// <summary>The value of <see cref="StatusFilter"/> for those with rent that can be billed; nobody but who may bill gets any.</summary>
    public const string Due = "due";

    /// <summary>The filter by customer (<c>contact</c>).</summary>
    public const string ContactFilter = DocumentLists.ContactFilter;

    /// <summary>The filter by unit (<c>unit</c>).</summary>
    public const string UnitFilter = "unit";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The contracts with something out that should have been back.</summary>
    internal static IQueryable<RentalContract> AreLate(RentalDbContext db, IQueryable<RentalContract> contracts, DateOnly today) => contracts.Where(c =>
        c.Status == RentalStatus.Out && db.RentalLine.Any(l => l.ContractId == c.Id && l.HandedOutOn != null && l.ReturnedOn == null && l.ToDate < today));

    /// <summary>What a request does.</summary>
    /// <param name="db">The context the lines come from.</param>
    /// <param name="request">The request: a customer and a unit are values of their own.</param>
    /// <param name="due">The contracts with rent that can be billed.</param>
    /// <param name="today">Today in the company.</param>
    internal static ListSpec<RentalContract> Spec(RentalDbContext db, ListRequest? request, IReadOnlyCollection<long> due, DateOnly today) => new()
    {
        Id = Id,
        Title = "rental.Contracts.Title",
        PageSize = PageSize,
        Search = (all, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return all.Where(c => EF.Functions.ILike(c.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(c.ContactName!, pattern, SqlLike.Escape)
                || db.RentalLine.Any(l => l.ContractId == c.Id && (EF.Functions.ILike(l.Unit!.Name, pattern, SqlLike.Escape) || EF.Functions.ILike(l.Unit!.Number, pattern, SqlLike.Escape))));
        },
        Filters =
        [
            new FilterSpec<RentalContract>(
                StatusFilter,
                "rental.Filter.Status",
                [
                    .. new[] { Late, Due }.Select(s => new FilterOptionDto(s, "rental.Filter.Status." + s)),
                    .. Enum.GetValues<RentalStatus>().Select(s => new FilterOptionDto(s.ToString(), "rental.Status." + s)),
                ],
                (all, value) => value switch
                {
                    Late => AreLate(db, all, today),
                    Due => all.Where(c => due.Contains(c.Id)),
                    _ => Enum.TryParse<RentalStatus>(value, out var status) ? all.Where(c => c.Status == status) : all.Where(c => false),
                }),
            RentalFilters.Any<RentalContract>(ContactFilter, "rental.Filter.Contact", request?.Filters.GetValueOrDefault(ContactFilter), (all, id) => all.Where(c => c.ContactId == id)),
            RentalFilters.Any<RentalContract>(UnitFilter, "rental.Filter.Unit", request?.Filters.GetValueOrDefault(UnitFilter),
                (all, id) => all.Where(c => db.RentalLine.Any(l => l.ContractId == c.Id && l.Unit!.AppId == id))),
        ],
        Sorts =
        [
            SortSpec<RentalContract>.By("number", "rental.Sort.Number", c => c.Number),
            SortSpec<RentalContract>.By("contact", "rental.Sort.Contact", c => c.ContactName),
            SortSpec<RentalContract>.By("from", "rental.Sort.From", c => c.FromDate),
            SortSpec<RentalContract>.By("to", "rental.Sort.To", c => c.ToDate),
        ],
        DefaultSort = "number",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("number", "rental.Column.Contract", Fixed: true),
            new ColumnSpec("contact", "rental.Column.Contact"),
            new ColumnSpec("period", "rental.Column.Period"),
            new ColumnSpec("status", "rental.Column.Status"),
            new ColumnSpec("rent", "rental.Column.Rent", Numeric: true),
        ],
    };
}

/// <summary>The list of units: its search, filters, sorts and columns.</summary>
public static class UnitList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "rental.units";

    /// <summary>The filter of whether they can be rented out (<c>state</c>).</summary>
    public const string StateFilter = "state";

    /// <summary>They can.</summary>
    public const string Available = "available";

    /// <summary>They are blocked.</summary>
    public const string Blocked = "blocked";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    internal static ListSpec<RentalUnit> Spec() => new()
    {
        Id = Id,
        Title = "rental.Units.Title",
        PageSize = PageSize,
        Search = Search,
        Filters =
        [
            new FilterSpec<RentalUnit>(StateFilter, "rental.Filter.State", [.. new[] { Available, Blocked }.Select(s => new FilterOptionDto(s, "rental.Filter.State." + s))],
                (all, value) => value == Available ? all.Where(u => u.IsAvailable && u.OutOfService < u.Quantity) : all.Where(u => !u.IsAvailable || u.OutOfService >= u.Quantity)),
        ],
        Sorts =
        [
            SortSpec<RentalUnit>.By("number", "rental.Sort.Number", u => u.Number),
            SortSpec<RentalUnit>.By("name", "rental.Sort.Name", u => u.Name),
            SortSpec<RentalUnit>.By("price", "rental.Sort.Price", u => u.DayPrice),
        ],
        DefaultSort = "name",
        Columns =
        [
            new ColumnSpec("name", "rental.Column.Unit", Fixed: true),
            new ColumnSpec("serial", "rental.Column.Serial", Visible: false),
            new ColumnSpec("free", "rental.Column.Free"),
            new ColumnSpec("day", "rental.Column.Day", Numeric: true),
            new ColumnSpec("week", "rental.Column.Week", Numeric: true),
            new ColumnSpec("month", "rental.Column.Month", Numeric: true),
        ],
    };

    /// <summary>The units <paramref name="text"/> finds: by number, name and serial number.</summary>
    internal static IQueryable<RentalUnit> Search(IQueryable<RentalUnit> units, string text)
    {
        var pattern = SqlLike.Contains(text);
        return units.Where(u => EF.Functions.ILike(u.Name, pattern, SqlLike.Escape) || EF.Functions.ILike(u.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(u.SerialNumber!, pattern, SqlLike.Escape));
    }
}
