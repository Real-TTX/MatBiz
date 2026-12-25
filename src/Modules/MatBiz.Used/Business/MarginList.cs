using System.Globalization;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Used;
using MatBiz.Kernel.Lists;

namespace MatBiz.Used.Business;

/// <summary>The period of the margins as a list request, for the address of the page and the export (K-21): <c>from</c>, <c>to</c> and <c>by</c>.</summary>
public static class MarginList
{
    /// <summary>The id of the list and of its export.</summary>
    public const string Id = "used.margins";

    public const string From = "from";

    public const string To = "to";

    public const string By = "by";

    /// <summary>The days a period can go by; the first, that of the VAT return, is meant when nobody says one.</summary>
    public static IReadOnlyList<InvoiceDateKind> Days { get; } = [InvoiceDateKind.TaxDay, .. Enum.GetValues<InvoiceDateKind>().Where(k => k != InvoiceDateKind.TaxDay)];

    internal static ListDefinitionDto Definition(string language)
    {
        var definition = new ListSpec<MarginRecordDto>
        {
            Id = Id,
            Title = "used.Margins.Title",
            Filters =
            [
                new FilterSpec<MarginRecordDto>(From, "used.Field.From", [], (rows, _) => rows),
                new FilterSpec<MarginRecordDto>(To, "used.Field.To", [], (rows, _) => rows),
                new FilterSpec<MarginRecordDto>(By, "used.Field.By", [.. Days.Select(k => new FilterOptionDto(k.ToString(), "used.By." + k))], (rows, _) => rows),
            ],
            Sorts = [SortSpec<MarginRecordDto>.By("date", "used.Column.TaxDay", r => r.TaxDay)],
            DefaultSort = "date",
            Columns = [new ColumnSpec("document", "used.Column.Document", Fixed: true)],
        }.Describe(language);
        return definition with { Filters = [.. definition.Filters.Select(f => f with { AnyValue = true })] };
    }

    /// <summary>The filters that say <paramref name="query"/>.</summary>
    public static ListRequest Request(MarginQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var filters = new Dictionary<string, string>(StringComparer.Ordinal) { [By] = query.By.ToString() };
        if (query.From is { } from)
        {
            filters[From] = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (query.To is { } to)
        {
            filters[To] = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return new ListRequest { Filters = filters };
    }

    /// <summary>The query the filters of <paramref name="request"/> say; what is no day is left out.</summary>
    public static MarginQuery Read(ListRequest? request)
    {
        DateOnly? Day(string name) =>
            request?.Filters.GetValueOrDefault(name) is { } text && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
        return new MarginQuery(Day(From), Day(To), Enum.TryParse<InvoiceDateKind>(request?.Filters.GetValueOrDefault(By), out var by) && Enum.IsDefined(by) ? by : InvoiceDateKind.TaxDay);
    }
}
