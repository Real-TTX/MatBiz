using System.Globalization;
using MatBiz.Accounting.Models;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Lists;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Accounting.Business;

/// <summary>The journal: its search, filters, sorts and columns.</summary>
public static class JournalList
{
    /// <summary>The id of the list (saved views, export).</summary>
    public const string Id = "accounting.entries";

    /// <summary>The filter by where an entry comes from (<c>source</c>).</summary>
    public const string SourceFilter = "source";

    /// <summary>The filter by time (<c>period</c>).</summary>
    public const string PeriodFilter = "period";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>What a request does.</summary>
    /// <param name="today">The day it is.</param>
    /// <param name="fiscalMonth">The month the fiscal year starts in.</param>
    internal static ListSpec<JournalEntry> Spec(DateOnly today, int fiscalMonth)
    {
        var month = new DateOnly(today.Year, today.Month, 1);
        var year = DatevRules.FiscalYearStart(today, fiscalMonth);
        return new ListSpec<JournalEntry>
        {
            Id = Id,
            Title = "accounting.Journal.Title",
            PageSize = PageSize,
            Search = (all, text) =>
            {
                var pattern = SqlLike.Contains(text);
                return all.Where(e => EF.Functions.ILike(e.Text, pattern, SqlLike.Escape) || EF.Functions.ILike(e.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(e.ReferenceLabel!, pattern, SqlLike.Escape)
                    || e.Lines.Any(l => EF.Functions.ILike(l.Account.Number, pattern, SqlLike.Escape)));
            },
            Filters =
            [
                new FilterSpec<JournalEntry>(
                    PeriodFilter, "accounting.Filter.Period",
                    [.. new[] { "month", "lastMonth", "year", "lastYear" }.Select(v => new FilterOptionDto(v, "accounting.Filter.Period." + v))],
                    (all, value) =>
                    {
                        var (from, to) = value switch
                        {
                            "month" => (month, month.AddMonths(1)), "lastMonth" => (month.AddMonths(-1), month), "year" => (year, year.AddYears(1)), _ => (year.AddYears(-1), year),
                        };
                        return all.Where(e => e.EntryDate >= from && e.EntryDate < to);
                    }),
                new FilterSpec<JournalEntry>(
                    SourceFilter, "accounting.Filter.Source", [.. Enum.GetValues<EntrySource>().Select(s => new FilterOptionDto(s.ToString(), "accounting.Source." + s))],
                    (all, value) => Enum.TryParse<EntrySource>(value, out var source) ? all.Where(e => e.Source == source) : all.Where(e => false)),
            ],
            Sorts =
            [
                // numbers are given one after the other, so the id has their order whatever they look like
                SortSpec<JournalEntry>.By("number", "accounting.Sort.Number", e => e.Id),
                SortSpec<JournalEntry>.By("date", "accounting.Sort.Date", e => e.EntryDate),
                SortSpec<JournalEntry>.By("total", "accounting.Sort.Total", e => e.Total),
            ],
            DefaultSort = "date",
            DefaultDescending = true,
            Columns =
            [
                new ColumnSpec("text", "accounting.Column.Entry", Fixed: true),
                new ColumnSpec("date", "accounting.Column.Date"),
                new ColumnSpec("reference", "accounting.Column.Reference"),
                new ColumnSpec("source", "accounting.Column.Source", Visible: false),
                new ColumnSpec("total", "accounting.Column.Total", Numeric: true),
            ],
        };
    }
}

/// <summary>The accounts of the books.</summary>
public static class AccountList
{
    /// <summary>The id of the list.</summary>
    public const string Id = "accounting.accounts";

    /// <summary>The filter by kind (<c>type</c>).</summary>
    public const string TypeFilter = "type";

    /// <summary>The filter by whether it is in use (<c>state</c>).</summary>
    public const string StateFilter = "state";

    /// <summary>The accounts of the ledger first, then the longer numbers of customers and suppliers.</summary>
    private static readonly SortSpec<Account> ByNumber = new(
        "number", "accounting.Sort.Account",
        (all, descending) => descending ? all.OrderByDescending(a => a.Number.Length).ThenByDescending(a => a.Number) : all.OrderBy(a => a.Number.Length).ThenBy(a => a.Number));

    /// <summary>What a request does.</summary>
    internal static ListSpec<Account> Spec { get; } = new()
    {
        Id = Id,
        Title = "accounting.Accounts.Title",
        PageSize = 50,
        Search = (all, text) =>
        {
            var pattern = SqlLike.Contains(text);
            var start = SqlLike.Contains(text)[1..];
            return all.Where(a => EF.Functions.ILike(a.Number, start, SqlLike.Escape) || EF.Functions.ILike(a.Name, pattern, SqlLike.Escape));
        },
        Filters =
        [
            new FilterSpec<Account>(
                TypeFilter, "accounting.Filter.Type", [.. Enum.GetValues<LedgerAccountType>().Select(t => new FilterOptionDto(t.ToString(), "accounting.Type." + t))],
                (all, value) => Enum.TryParse<LedgerAccountType>(value, out var type) ? all.Where(a => a.Type == type) : all.Where(a => false)),
            new FilterSpec<Account>(
                StateFilter, "accounting.Filter.State", [new FilterOptionDto("active", "accounting.Filter.State.active"), new FilterOptionDto("inactive", "accounting.Filter.State.inactive")],
                (all, value) => all.Where(a => a.IsActive == (value == "active"))),
        ],
        Sorts = [ByNumber, SortSpec<Account>.By("name", "accounting.Sort.Name", a => a.Name)],
        DefaultSort = "number",
        Columns =
        [
            new ColumnSpec("account", "accounting.Column.Account", Fixed: true),
            new ColumnSpec("type", "accounting.Column.Type"),
            new ColumnSpec("tax", "accounting.Column.Tax"),
            new ColumnSpec("state", "accounting.Column.State"),
        ],
    };
}

/// <summary>What is not booked.</summary>
public static class UnpostedList
{
    /// <summary>The id of the list.</summary>
    public const string Id = "accounting.unposted";

    /// <summary>The filter by state (<c>state</c>).</summary>
    public const string StateFilter = "state";

    /// <summary>What a request does; without a state it shows what is open.</summary>
    internal static ListSpec<Unposted> Spec { get; } = new()
    {
        Id = Id,
        Title = "accounting.Unposted.Title",
        PageSize = 25,
        Search = (all, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return all.Where(u => EF.Functions.ILike(u.Text, pattern, SqlLike.Escape) || EF.Functions.ILike(u.ReferenceLabel!, pattern, SqlLike.Escape));
        },
        Filters =
        [
            new FilterSpec<Unposted>(
                StateFilter, "accounting.Filter.State", [.. Enum.GetValues<UnpostedState>().Select(s => new FilterOptionDto(s.ToString(), "accounting.Unposted.State." + s))],
                (all, value) => Enum.TryParse<UnpostedState>(value, out var state) ? all.Where(u => u.State == state) : all.Where(u => false)),
        ],
        Sorts = [SortSpec<Unposted>.By("date", "accounting.Sort.Date", u => u.Date), SortSpec<Unposted>.By("amount", "accounting.Sort.Total", u => u.Amount)],
        DefaultSort = "date",
        Columns =
        [
            new ColumnSpec("text", "accounting.Column.Record", Fixed: true),
            new ColumnSpec("reason", "accounting.Column.Reason"),
            new ColumnSpec("date", "accounting.Column.Date"),
            new ColumnSpec("amount", "accounting.Column.Amount", Numeric: true),
        ],
    };
}

/// <summary>The reports as sources of files: their time and account are filters of the address.</summary>
public static class ReportLists
{
    /// <summary>The balances.</summary>
    public const string Balances = "accounting.balances";

    /// <summary>The sheet of an account.</summary>
    public const string Ledger = "accounting.ledger";

    /// <summary>The VAT.</summary>
    public const string Vat = "accounting.vat";

    /// <summary>The result.</summary>
    public const string Result = "accounting.result";

    /// <summary>The first day (<c>from</c>).</summary>
    public const string From = "from";

    /// <summary>The last day (<c>to</c>).</summary>
    public const string To = "to";

    /// <summary>The number of the account (<c>account</c>).</summary>
    public const string Account = "account";

    /// <summary>The last day of so many months from <paramref name="from"/> on; the last day there is when they would end after it.</summary>
    public static DateOnly EndOf(DateOnly from, int months) => from > DateOnly.MaxValue.AddMonths(-months) ? DateOnly.MaxValue : from.AddMonths(months).AddDays(-1);

    /// <summary>What an address may name.</summary>
    internal static ListDefinitionDto Definition(string id, string title) => new(
        id, title, false, [.. new[] { From, To, Account }.Select(f => new FilterDefinitionDto(f, f, []) { AnyValue = true })], [], string.Empty, false, [], 1);

    /// <summary>The request for a file.</summary>
    public static ListRequest Request(DateOnly from, DateOnly to, string? account = null)
    {
        Dictionary<string, string> filters = new(StringComparer.Ordinal) { [From] = Day(from), [To] = Day(to) };
        if (account is not null)
        {
            filters[Account] = account;
        }

        return ListRequest.Default with { Filters = filters };
    }

    internal static DateOnly? DayOf(ListRequest? request, string name) =>
        DateOnly.TryParseExact(request?.Filters.GetValueOrDefault(name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
