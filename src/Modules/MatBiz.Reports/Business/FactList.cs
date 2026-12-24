using System.Globalization;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Reports.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Reports.Business;

/// <summary>The list of single values (<c>/reports/Facts</c>): what a figure is made of. Every figure of the pages leads here with its filters.</summary>
public static class FactList
{
    /// <summary>The id of the list (saved views, CSV).</summary>
    public const string Id = "reports.facts";

    /// <summary>The filter by the kind of value (<see cref="FactKind"/>).</summary>
    public const string KindFilter = "kind";

    /// <summary>The filter by days: <c>2026-01-01..2026-12-31</c>.</summary>
    public const string PeriodFilter = "period";

    /// <summary>The filter by customer; <see cref="None"/> for the values without one.</summary>
    public const string ContactFilter = DocumentLists.ContactFilter;

    /// <summary>The filter by item; <see cref="None"/> for the values without one.</summary>
    public const string ItemFilter = "item";

    /// <summary>The filter by tax case; <see cref="None"/> for the values without one.</summary>
    public const string TaxFilter = "tax";

    /// <summary>The filter by currency: <see cref="Own"/> or <see cref="Other"/>.</summary>
    public const string CurrencyFilter = "currency";

    /// <summary>The value of a filter for "without".</summary>
    public const string None = "none";

    /// <summary>In the currency of the company: what the figures add up.</summary>
    public const string Own = "own";

    /// <summary>In another currency: what the figures leave out.</summary>
    public const string Other = "other";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The filters that take any value; the definition offers the one a request names.</summary>
    internal static IReadOnlyList<string> Open { get; } = [PeriodFilter, ContactFilter, ItemFilter, TaxFilter];

    /// <summary>The days as the filter writes them.</summary>
    public static string PeriodValue(DateOnly from, DateOnly to) => Iso(from) + ".." + Iso(to);

    /// <summary>The days of a value of <see cref="PeriodFilter"/>; null when it is none.</summary>
    public static DateSpan? ReadPeriod(string? value)
    {
        var parts = value?.Split("..", 2) ?? [];
        return parts.Length == 2
               && DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
               && DateOnly.TryParseExact(parts[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
               && from <= to
            ? new DateSpan(from, to)
            : null;
    }

    /// <summary>The definition for one who may see <paramref name="kinds"/>, and customers when <paramref name="names"/> says so.</summary>
    /// <param name="language">The language of its labels.</param>
    /// <param name="kinds">The kinds of value.</param>
    /// <param name="names">Whether customers are among it.</param>
    /// <param name="chosen">The value of an open filter that is chosen, with its label.</param>
    internal static ListDefinitionDto Definition(string language, IReadOnlyList<FactKind> kinds, bool names, IReadOnlyDictionary<string, FilterOptionDto> chosen)
    {
        var definition = Spec(kinds, names, string.Empty, new Dictionary<string, string>()).Describe(language);
        return definition with
        {
            Filters =
            [
                .. definition.Filters.Select(f => Open.Contains(f.Name)
                    ? f with { Options = chosen.GetValueOrDefault(f.Name) is { } option ? [option] : [], AnyValue = true }
                    : f),
            ],
        };
    }

    /// <summary>What a request does to the values.</summary>
    /// <param name="kinds">The kinds of value the one who acts may see.</param>
    /// <param name="names">Whether they may see customers.</param>
    /// <param name="currency">The currency of the company.</param>
    /// <param name="values">The filters of the request: an open filter takes the value it names.</param>
    internal static ListSpec<Fact> Spec(IReadOnlyList<FactKind> kinds, bool names, string currency, IReadOnlyDictionary<string, string> values)
    {
        FilterSpec<Fact> OpenFilter(string name, string label, Func<IQueryable<Fact>, string, IQueryable<Fact>> apply) =>
            new(name, label, values.GetValueOrDefault(name) is { } value ? [new FilterOptionDto(value, label)] : [], apply);

        var filters = new List<FilterSpec<Fact>>
        {
            new(KindFilter, "reports.Facts.Filter.Kind", [.. kinds.Select(k => new FilterOptionDto(k.ToString(), "reports.Kind." + k))], (facts, value) =>
                Enum.TryParse<FactKind>(value, out var kind) ? facts.Where(f => f.Kind == kind) : facts),
            OpenFilter(PeriodFilter, "reports.Facts.Filter.Period", (facts, value) =>
                ReadPeriod(value) is { } span ? facts.Where(f => f.FactDate >= span.From && f.FactDate <= span.To) : facts.Where(_ => false)),
            OpenFilter(ItemFilter, "reports.Facts.Filter.Item", (facts, value) =>
            {
                var id = IdOf(value);
                return facts.Where(f => f.ItemAppId == id);
            }),
            OpenFilter(TaxFilter, "reports.Facts.Filter.TaxCase", (facts, value) =>
            {
                var (tax, percent) = ReadTax(value);
                if (tax is not null && !IsTaxCase(tax))
                {
                    // nothing is stored under it, and not every text is one the database takes
                    return facts.Where(_ => false);
                }

                facts = facts.Where(f => f.TaxCase == tax);
                return percent is { } rate ? facts.Where(f => f.TaxPercent == rate) : facts;
            }),
            new(CurrencyFilter, "reports.Facts.Filter.Currency", [new FilterOptionDto(Own, "reports.Facts.Currency.Own"), new FilterOptionDto(Other, "reports.Facts.Currency.Other")], (facts, value) =>
                value == Own ? facts.Where(f => f.Currency == currency) : facts.Where(f => f.Currency != currency)),
        };
        if (names)
        {
            filters.Insert(2, OpenFilter(ContactFilter, "reports.Facts.Filter.Contact", (facts, value) =>
            {
                var id = IdOf(value);
                return facts.Where(f => f.ContactAppId == id);
            }));
        }

        List<ColumnSpec> columns =
        [
            new("date", "reports.Column.Date"),
            new("document", "reports.Column.Document", Fixed: true),
            new("kind", "reports.Column.Kind"),
            new("item", "reports.Column.Item"),
            new("quantity", "reports.Column.Quantity", Visible: false, Numeric: true),
            new("tax", "reports.Column.TaxCase", Visible: false),
            new("amount", "reports.Column.Amount", Numeric: true),
        ];
        if (names)
        {
            columns.Insert(3, new ColumnSpec("contact", "reports.Column.Contact"));
        }

        return new ListSpec<Fact>
        {
            Id = Id,
            Title = "reports.Facts.Title",
            PageSize = PageSize,
            Search = (facts, text) =>
            {
                var pattern = SqlLike.Contains(text);
                return names
                    ? facts.Where(f => EF.Functions.ILike(f.Reference!, pattern, SqlLike.Escape) || EF.Functions.ILike(f.ContactName!, pattern, SqlLike.Escape)
                        || EF.Functions.ILike(f.ItemName!, pattern, SqlLike.Escape) || EF.Functions.ILike(f.ItemNumber!, pattern, SqlLike.Escape))
                    : facts.Where(f => EF.Functions.ILike(f.Reference!, pattern, SqlLike.Escape)
                        || EF.Functions.ILike(f.ItemName!, pattern, SqlLike.Escape) || EF.Functions.ILike(f.ItemNumber!, pattern, SqlLike.Escape));
            },
            Filters = filters,
            Sorts =
            [
                SortSpec<Fact>.By("date", "reports.Facts.Sort.Date", f => f.FactDate),
                SortSpec<Fact>.By("amount", "reports.Facts.Sort.Amount", f => f.Amount),
            ],
            DefaultSort = "date",
            DefaultDescending = true,
            Columns = columns,
        };
    }

    /// <summary>The value of <see cref="TaxFilter"/> for a tax case, with its rate when one is meant (<c>taxable:19</c>).</summary>
    public static string TaxValue(string? taxCase, decimal? percent) =>
        (string.IsNullOrEmpty(taxCase) ? None : taxCase) + (percent is { } rate ? ":" + rate.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty);

    /// <summary>The tax case and the rate a value of <see cref="TaxFilter"/> names.</summary>
    internal static (string? TaxCase, decimal? Percent) ReadTax(string value)
    {
        var parts = value.Split(':', 2);
        return (parts[0] == None ? null : parts[0],
            parts.Length == 2 && decimal.TryParse(parts[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) ? rate : null);
    }

    /// <summary>Whether <paramref name="value"/> can be the key of a tax case: letters, digits, <c>.</c>, <c>_</c> and <c>-</c>, no longer than its column.</summary>
    internal static bool IsTaxCase(string value) => value.Length is > 0 and <= Fact.TaxCaseLength && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    /// <summary>The id of a value, null for <see cref="None"/>; one that is no id finds nothing.</summary>
    internal static Guid? IdOf(string value) => value == None ? null : Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) ? id : Guid.Empty;

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
