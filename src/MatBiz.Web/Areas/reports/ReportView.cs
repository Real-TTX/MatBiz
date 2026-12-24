using MatBiz.Contracts.Home;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Texts;
using MatBiz.Reports.Business;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Reports;

/// <summary>How the pages of the module write figures, in the language of the page.</summary>
public static class ReportView
{
    /// <summary>How long a name under a bar may be; the table beside the chart has it whole.</summary>
    private const int LabelLength = 24;

    /// <summary>How long a name beside a ring may be: it has a line of its own.</summary>
    private const int RingLabelLength = 40;

    private static string Language => BizLanguages.Current;

    /// <summary>An amount with its currency, or a number of documents; a dash for none.</summary>
    public static string Value(decimal? value, string currency, bool count = false) =>
        value is not { } known ? "\u2013" : count ? known.ToString("N0", DocumentFormat.Culture(Language)) : DocumentFormat.Money(known, currency, Language);

    /// <summary>A day.</summary>
    public static string Day(DateOnly day) => DocumentFormat.Date(day, Language);

    /// <summary>A share (<c>80,0 %</c>); a dash for none.</summary>
    public static string Share(decimal? share) =>
        share is { } known ? (known * 100m).ToString("0.0", DocumentFormat.Culture(Language)).Replace('-', '\u2212') + "\u00a0%" : "\u2013";

    /// <summary>A change (<c>+12,4 %</c>); a dash without a basis.</summary>
    public static string Change(decimal? change) => (change > 0m ? "+" : string.Empty) + Share(change);

    /// <summary>The class of a change: up in green, down in red. More expense is neither good nor bad.</summary>
    public static string ChangeClass(decimal? change, string measure) => measure == ReportMeasures.Expense ? "mat-stat__delta" : change switch
    {
        > 0m => "mat-stat__delta mat-stat__delta--up",
        < 0m => "mat-stat__delta mat-stat__delta--down",
        _ => "mat-stat__delta",
    };

    /// <summary>The kind of single values a figure adds up.</summary>
    public static FactKind KindOf(string measure) => measure switch
    {
        ReportMeasures.Orders => FactKind.OrderIntake,
        ReportMeasures.Payments => FactKind.Payment,
        ReportMeasures.Expense => FactKind.Expense,
        _ => FactKind.Revenue,
    };

    /// <summary>The words for "than the period before" (<c>zum Vormonat</c>).</summary>
    public static string ThanBefore(PeriodKind kind) => Text.T("reports.Than." + kind);

    /// <summary>The chart of a series: the days, weeks or months beside those a year earlier, with every value the figure contains (<see cref="ReportService.Drawn"/>).</summary>
    public static ChartTile Chart(SeriesDto series)
    {
        ArgumentNullException.ThrowIfNull(series);
        var values = ReportService.Drawn(series.Points.Select(p => p.Value));
        var earlier = series.Points.Select(p => p.LastYear ?? 0m).ToList();
        var running = series.Points.ToList().FindIndex(p => p.Runs);
        return new ChartTile(
            ChartType.Bar,
            [.. series.Points.Select(p => p.Label)],
            [
                new ChartSeries(series.Name, [.. values.Select(v => v ?? 0m)], [.. values.Select(v => Value(v, series.Currency))]),
                new ChartSeries(series.LastYearName, earlier, [.. earlier.Select(v => Value(v, series.Currency))], IsComparison: true),
            ])
        {
            Partial = running < 0 ? null : running,
        };
    }

    /// <summary>The chart of a view with names that fit under a bar or beside a ring.</summary>
    public static ChartTile Short(ChartTile chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        var length = chart.Type == ChartType.Ring ? RingLabelLength : LabelLength;
        return chart with
        {
            Labels = [.. chart.Labels.Select(l => l.Length <= length ? l : Cut(l, length - 1).TrimEnd() + "\u2026")],
        };
    }

    /// <summary>The first characters of <paramref name="text"/>, never half of one (an emoji is two).</summary>
    private static string Cut(string text, int length) => text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
}
