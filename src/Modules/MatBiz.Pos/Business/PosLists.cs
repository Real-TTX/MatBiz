using System.Globalization;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Pos;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Pos.Data;
using MatBiz.Pos.Models;
using MatBill.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pos.Business;

/// <summary>What the lists of the module share: the filter of the till.</summary>
public static class PosLists
{
    /// <summary>The filter of the till (<c>register</c>).</summary>
    public const string RegisterFilter = "register";

    /// <summary>The tills one can choose, those in use first.</summary>
    internal static async Task<IReadOnlyList<FilterOptionDto>> RegistersAsync(PosDbContext db, CancellationToken ct) =>
        [.. (await db.Register.AsNoTracking().OrderByDescending(r => r.IsActive).ThenBy(r => r.Name).Select(r => new { r.AppId, r.Name }).ToListAsync(ct)).Select(r => new FilterOptionDto(r.AppId.ToString("D"), r.Name))];

    /// <summary>The definition with the real tills in the filter of the till.</summary>
    internal static ListDefinitionDto With(ListDefinitionDto definition, string language, IReadOnlyList<FilterOptionDto> registers) => definition with
    {
        Filters = [.. definition.Filters.Where(f => f.Name != RegisterFilter), new FilterDefinitionDto(RegisterFilter, Text.In(language, "pos.Filter.Register"), registers) { AnyValue = true }],
    };
}

/// <summary>The list of sales and cancellations.</summary>
public static class SaleList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "pos.sales";

    /// <summary>The filter of the time (<c>period</c>).</summary>
    public const string PeriodFilter = "period";

    /// <summary>The filter of the kind (<c>kind</c>).</summary>
    public const string KindFilter = "kind";

    /// <summary>The filter of the way to pay (<c>payment</c>).</summary>
    public const string PaymentFilter = "payment";

    /// <summary>Today.</summary>
    public const string Today = "today";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    internal static ListDefinitionDto Definition(string language, IReadOnlyList<FilterOptionDto> registers) =>
        PosLists.With(Spec(null, DateOnly.MinValue, null).Describe(language), language, registers);

    /// <summary>What a request does to the sales; <paramref name="register"/> is the till it names.</summary>
    internal static ListSpec<Sale> Spec(string? register, DateOnly today, string? timeZone) => new()
    {
        Id = Id,
        Title = "pos.Sales.Title",
        PageSize = PageSize,
        Search = (rows, text) =>
        {
            var pattern = SqlLike.Contains(text);
            decimal? amount = Amount.TryParse(text, out var typed) && Math.Abs(typed) < 1_000_000_000m ? Math.Abs(typed) : null;
            return rows.Where(s => EF.Functions.ILike(s.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(s.ContactName!, pattern, SqlLike.Escape)
                || (amount != null && (s.Total == amount || s.Total == -amount)));
        },
        Filters =
        [
            new FilterSpec<Sale>(PeriodFilter, "pos.Filter.Period", [new FilterOptionDto(Today, "pos.Period.Today"), new FilterOptionDto("week", "pos.Period.Week"), new FilterOptionDto("month", "pos.Period.Month")], (rows, value) =>
            {
                var from = value switch { "week" => today.AddDays(-6), "month" => new DateOnly(today.Year, today.Month, 1), _ => today };
                var start = HomeClock.StartOfDayUtc(from, timeZone).UtcDateTime;
                return rows.Where(s => s.FinishedDate >= start);
            }),
            new FilterSpec<Sale>(KindFilter, "pos.Filter.Kind", [.. Enum.GetValues<TillSaleKind>().Select(k => new FilterOptionDto(k.ToString(), "pos.SaleKind." + k))], (rows, value) =>
                Enum.TryParse<TillSaleKind>(value, out var kind) ? rows.Where(s => s.Kind == kind) : rows),
            new FilterSpec<Sale>(PaymentFilter, "pos.Filter.Payment", [.. Enum.GetValues<TenderKind>().Select(k => new FilterOptionDto(k.ToString(), "pos.Tender." + k))], (rows, value) =>
                Enum.TryParse<TenderKind>(value, out var kind) ? rows.Where(s => s.Payments.Any(p => p.Kind == kind)) : rows),
            new FilterSpec<Sale>(PosLists.RegisterFilter, "pos.Filter.Register", register is null ? [] : [new FilterOptionDto(register, "pos.Filter.Register")], (rows, value) =>
                Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) ? rows.Where(s => s.Register.AppId == id) : rows.Where(s => false)),
        ],
        Sorts =
        [
            SortSpec<Sale>.By("time", "pos.Sort.Time", s => s.FinishedDate),
            SortSpec<Sale>.By("total", "pos.Sort.Total", s => s.Total),
            SortSpec<Sale>.By("number", "pos.Sort.Number", s => s.Number),
        ],
        DefaultSort = "time",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("number", "pos.Column.Number", Fixed: true),
            new ColumnSpec("time", "pos.Column.Time"),
            new ColumnSpec("register", "pos.Column.Register"),
            new ColumnSpec("contact", "pos.Column.Contact", Visible: false),
            new ColumnSpec("payment", "pos.Column.Payment"),
            new ColumnSpec("state", "pos.Column.State"),
            new ColumnSpec("total", "pos.Column.Total", Numeric: true),
        ],
    };
}

/// <summary>The list of shifts.</summary>
public static class ShiftList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "pos.shifts";

    /// <summary>The filter of the state (<c>state</c>).</summary>
    public const string StateFilter = "state";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    internal static ListDefinitionDto Definition(string language, IReadOnlyList<FilterOptionDto> registers) => PosLists.With(Spec(null).Describe(language), language, registers);

    /// <summary>What a request does to the shifts; <paramref name="register"/> is the till it names.</summary>
    internal static ListSpec<Shift> Spec(string? register) => new()
    {
        Id = Id,
        Title = "pos.Shifts.Title",
        PageSize = PageSize,
        Search = (rows, text) =>
        {
            var pattern = SqlLike.Contains(text);
            long? number = long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var typed) ? typed : null;
            return rows.Where(s => EF.Functions.ILike(s.Register.Name, pattern, SqlLike.Escape) || (number != null && s.ClosingNumber == number));
        },
        Filters =
        [
            new FilterSpec<Shift>(StateFilter, "pos.Filter.State", [.. Enum.GetValues<TillShiftState>().Select(s => new FilterOptionDto(s.ToString(), "pos.ShiftState." + s))], (rows, value) =>
                Enum.TryParse<TillShiftState>(value, out var state) ? rows.Where(s => s.State == state) : rows),
            new FilterSpec<Shift>(PosLists.RegisterFilter, "pos.Filter.Register", register is null ? [] : [new FilterOptionDto(register, "pos.Filter.Register")], (rows, value) =>
                Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) ? rows.Where(s => s.Register.AppId == id) : rows.Where(s => false)),
        ],
        Sorts = [SortSpec<Shift>.By("opened", "pos.Sort.Opened", s => s.OpenedDate), SortSpec<Shift>.By("closing", "pos.Sort.Closing", s => s.ClosingNumber)],
        DefaultSort = "opened",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("closing", "pos.Column.Closing", Fixed: true),
            new ColumnSpec("register", "pos.Column.Register"),
            new ColumnSpec("opened", "pos.Column.Opened"),
            new ColumnSpec("closed", "pos.Column.Closed"),
            new ColumnSpec("state", "pos.Column.State"),
            new ColumnSpec("difference", "pos.Column.Difference", Numeric: true),
            new ColumnSpec("total", "pos.Column.Total", Numeric: true),
        ],
    };
}
