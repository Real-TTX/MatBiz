using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Reports;
using MatBiz.Reports.Business;

namespace MatBiz.Web.Areas.Reports;

/// <summary>The addresses of the reports: a period in the query (<c>?period=quarter&amp;day=2026-12-24</c>, <c>?period=custom&amp;from=…&amp;to=…</c>) and the way to the single values.</summary>
public static class ReportAddress
{
    /// <summary>The kinds of period of the switch, as on "Heute".</summary>
    public static IReadOnlyList<PeriodKind> Kinds { get; } = [PeriodKind.Week, PeriodKind.Month, PeriodKind.Quarter, PeriodKind.Year];

    /// <summary>The period an address names; without a name this month, or the days it says.</summary>
    /// <exception cref="BizException"><c>period_invalid</c> for a kind there is not.</exception>
    public static PeriodInput Read(string? period, DateOnly? day, DateOnly? from, DateOnly? to)
    {
        if (string.IsNullOrWhiteSpace(period))
        {
            return from is null && to is null ? new PeriodInput { Day = day } : new PeriodInput { Kind = PeriodKind.Custom, From = from, To = to };
        }

        return ReportPeriods.ParseKind(period.Trim()) is { } kind
            ? new PeriodInput { Kind = kind, Day = day, From = from, To = to }
            : throw new BizException("period_invalid", "reports.Error.Period") { Field = nameof(PeriodInput.Kind) };
    }

    /// <summary>The points an address names (<c>day</c>, <c>week</c>, <c>month</c>, <c>quarter</c>); null without a name.</summary>
    /// <exception cref="BizException"><c>period_invalid</c> for one there is not.</exception>
    public static PeriodGrain? Grain(string? grain) => string.IsNullOrWhiteSpace(grain)
        ? null
        : Enum.GetValues<PeriodGrain>().Cast<PeriodGrain?>().FirstOrDefault(g => string.Equals(g.ToString(), grain.Trim(), StringComparison.OrdinalIgnoreCase))
          ?? throw new BizException("period_invalid", "reports.Error.Period") { Field = "grain" };

    /// <summary>The page of the figures for a period; <paramref name="day"/> null for the one that holds today.</summary>
    public static string Page(PeriodKind kind, DateOnly? day = null) =>
        ReportsModule.Pages + "?period=" + ReportPeriods.NameOf(kind) + (day is { } d ? "&day=" + Iso(d) : string.Empty);

    /// <summary>The single values of <paramref name="kind"/> from <paramref name="from"/> to <paramref name="to"/> in the currency of the company.</summary>
    public static string Facts(FactKind kind, DateOnly from, DateOnly to, string? contact = null, string? item = null) => Facts(
        [(FactList.KindFilter, kind.ToString()), (FactList.PeriodFilter, FactList.PeriodValue(from, to)), (FactList.ContactFilter, contact), (FactList.ItemFilter, item), (FactList.CurrencyFilter, FactList.Own)]);

    /// <summary>The single values the figures from <paramref name="from"/> to <paramref name="to"/> leave out.</summary>
    public static string LeftOut(DateOnly from, DateOnly to) => Facts([(FactList.PeriodFilter, FactList.PeriodValue(from, to)), (FactList.CurrencyFilter, FactList.Other)]);

    /// <summary>The single values a view leaves out in <paramref name="period"/>: those of its figure, its customer, its item and its tax case.</summary>
    public static string LeftOut(ReportPeriodDto period, ViewDefinition view)
    {
        ArgumentNullException.ThrowIfNull(period);
        ArgumentNullException.ThrowIfNull(view);
        return Facts(
        [
            (FactList.KindFilter, ReportView.KindOf(view.Measure).ToString()), (FactList.PeriodFilter, FactList.PeriodValue(period.From, period.To)),
            (FactList.ContactFilter, view.ContactId?.ToString("D")), (FactList.ItemFilter, view.ItemId?.ToString("D")), (FactList.TaxFilter, view.TaxCase), (FactList.CurrencyFilter, FactList.Other),
        ]);
    }

    /// <summary>The single values with these filters, whatever the person's own default view of the list says.</summary>
    public static string Facts(IEnumerable<(string Name, string? Value)> filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        return ReportsModule.FactPages + "?" + string.Concat(filters.Where(f => f.Value is not null).Select(f => f.Name + "=" + Uri.EscapeDataString(f.Value!) + "&")) + "view=all";
    }

    /// <summary>The page that shows the view <paramref name="id"/>.</summary>
    public static string Run(Guid id) => ReportsModule.ViewPages + "/Run?id=" + id.ToString("D");

    /// <summary>The form of the view <paramref name="id"/>.</summary>
    public static string Edit(Guid id) => ReportsModule.ViewPages + "/Edit?id=" + id.ToString("D");

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
