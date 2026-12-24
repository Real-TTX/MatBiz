using MatBiz.Contracts.Home;
using MatBiz.Domain.Reports;
using MatBiz.Reports.Business;
using MatBiz.Web.Areas.Reports;

namespace MatBiz.Tests.Reports;

/// <summary>How periods, points and series are called, and what of a series is drawn: without a database.</summary>
public sealed class ReportTextTests
{
    [Theory]
    [InlineData("2026-06-29", "2026-07-05", 7, "2026", "2025")]
    [InlineData("2026-01-01", "2026-12-31", 7, "2026", "2025")]
    [InlineData("2026-07-01", "2027-06-30", 7, "2026/27", "2025/26")]
    [InlineData("2026-08-03", "2026-08-09", 7, "2026/27", "2025/26")]
    [InlineData("2025-12-29", "2026-01-04", 1, "2025/26", "2024/25")]
    [InlineData("2026-06-01", "2026-06-30", 1, "2026", "2025")]
    public void The_legend_names_the_years_a_series_lies_in(string from, string to, int fiscalStart, string name, string lastYear)
    {
        var span = Span(from, to);
        Assert.Equal((name, lastYear), (ReportText.Series(span, fiscalStart), ReportText.Series(PeriodRules.LastYear(span), fiscalStart)));
    }

    [Theory]
    [InlineData("2025-02-01", "2026-01-31", PeriodGrain.Quarter, 1, "Q1 2025", "Q1 2026")]
    [InlineData("2026-01-01", "2026-12-31", PeriodGrain.Quarter, 1, "Q1", "Q4")]
    [InlineData("2026-07-01", "2027-06-30", PeriodGrain.Quarter, 7, "Q1", "Q4")]
    [InlineData("2026-01-01", "2026-12-31", PeriodGrain.Quarter, 7, "Q3 2025/26", "Q2 2026/27")]
    [InlineData("2025-01-15", "2026-01-14", PeriodGrain.Month, 1, "Jan 25", "Jan 26")]
    [InlineData("2024-12-30", "2026-01-04", PeriodGrain.Week, 1, "KW 1 2025", "KW 1 2026")]
    [InlineData("2025-01-06", "2025-12-28", PeriodGrain.Week, 1, "KW 2", "KW 52")]
    [InlineData("2025-01-06", "2026-01-31", PeriodGrain.Day, 1, "6. Jan 25", "31. Jan 26")]
    public void No_two_points_of_a_series_have_the_same_name(string from, string to, PeriodGrain grain, int fiscalStart, string first, string last)
    {
        var span = Span(from, to);
        var names = PeriodRules.Buckets(span, grain, fiscalStart).Select(b => ReportText.Point(b.Span, span, grain, fiscalStart, "de")).ToList();
        Assert.Equal((first, last), (names[0], names[^1]));
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void A_series_is_drawn_up_to_its_last_value()
    {
        Assert.Equal([1m, null, 3m], ReportService.Drawn([1m, null, 3m, null, null]));
        Assert.Equal([0m], ReportService.Drawn([0m, null]));
        Assert.Empty(ReportService.Drawn([null, null]));
        Assert.Empty(ReportService.Drawn([]));
    }

    [Fact]
    public void A_name_under_a_bar_is_never_cut_through_an_emoji()
    {
        var chart = new ChartTile(ChartType.Bar, [new string('x', 22) + "\U0001F600\U0001F600", new string('x', 24), new string('x', 25)], []);
        Assert.Equal([new string('x', 22) + "\u2026", new string('x', 24), new string('x', 23) + "\u2026"], ReportView.Short(chart).Labels);
    }

    private static DateSpan Span(string from, string to) => new(Day(from), Day(to));

    private static DateOnly Day(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
