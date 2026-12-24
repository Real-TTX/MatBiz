using System.Globalization;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Texts;

namespace MatBiz.Reports.Business;

/// <summary>How reports name periods, their points and changes.</summary>
internal static class ReportText
{
    /// <summary>What stands where there is no value.</summary>
    public const string Nothing = "\u2013";

    /// <summary>The name of a period (<c>KW 52 2026</c>, <c>Dezember 2026</c>, <c>4. Quartal 2026</c>, <c>2026/27</c>, <c>10.03.2026 – 19.03.2026</c>).</summary>
    public static string Period(DateSpan span, PeriodKind kind, int fiscalStart, string language)
    {
        var culture = HomeClock.CultureOf(language);
        return kind switch
        {
            PeriodKind.Week => Text.In(language, "reports.Period.Week", ISOWeek.GetWeekOfYear(Noon(span.From)), ISOWeek.GetYear(Noon(span.From))),
            PeriodKind.Month => span.From.ToString("MMMM yyyy", culture),
            PeriodKind.Quarter => Text.In(language, "reports.Period.Quarter", PeriodRules.QuarterOf(span.From, fiscalStart), Year(span.From, fiscalStart)),
            PeriodKind.Year => Year(span.From, fiscalStart),
            _ => Days(span, language),
        };
    }

    /// <summary>The first and the last day.</summary>
    public static string Days(DateSpan span, string language) =>
        span.From == span.To ? Day(span.From, language) : Day(span.From, language) + " \u2013 " + Day(span.To, language);

    /// <summary>A day (<c>24.12.2026</c>).</summary>
    public static string Day(DateOnly day, string language) => day.ToString("d", HomeClock.CultureOf(language));

    /// <summary>A day without its year, in one piece: <c>24.11.</c>, <c>24 Nov</c>.</summary>
    public static string ShortDay(DateOnly day, string language)
    {
        var culture = HomeClock.CultureOf(language);
        return day.ToString(culture.TwoLetterISOLanguageName == "de" ? "d.M." : "d'\u00a0'MMM", culture);
    }

    /// <summary>The name of the fiscal year of <paramref name="day"/>: <c>2026</c>, or <c>2026/27</c> when it does not start in January.</summary>
    public static string Year(DateOnly day, int fiscalStart)
    {
        var year = PeriodRules.FiscalYearOf(day, fiscalStart);
        return fiscalStart == 1 ? year.ToString(CultureInfo.InvariantCulture) : year.ToString(CultureInfo.InvariantCulture) + "/" + ((year + 1) % 100).ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>The short name of a point of <paramref name="span"/>; the year stands with it when there would be two of the same name, or quarters of two fiscal years.</summary>
    public static string Point(DateSpan point, DateSpan span, PeriodGrain grain, int fiscalStart, string language)
    {
        var culture = HomeClock.CultureOf(language);
        var oneMonth = (span.From.Year, span.From.Month) == (span.To.Year, span.To.Month);
        var year = PeriodRules.CountOf(span, PeriodGrain.Month) > 12 ? " " + (point.From.Year % 100).ToString("00", CultureInfo.InvariantCulture) : string.Empty;
        return grain switch
        {
            PeriodGrain.Day when span.Days <= 7 => point.From.ToString("ddd d.", culture),
            PeriodGrain.Day => oneMonth ? point.From.Day.ToString(CultureInfo.InvariantCulture) : Text.In(language, "reports.Point.Day", point.From.Day, Month(point.From, culture)) + year,
            PeriodGrain.Week => PeriodRules.CountOf(span, PeriodGrain.Week) > 52
                ? Text.In(language, "reports.Period.Week", ISOWeek.GetWeekOfYear(Noon(point.From)), ISOWeek.GetYear(Noon(point.From)))
                : Text.In(language, "reports.Point.Week", ISOWeek.GetWeekOfYear(Noon(point.From))),
            PeriodGrain.Month => Month(point.From, culture) + year,
            _ => Text.In(language, "reports.Point.Quarter", PeriodRules.QuarterOf(point.From, fiscalStart))
                + (PeriodRules.FiscalYearOf(span.From, fiscalStart) == PeriodRules.FiscalYearOf(span.To, fiscalStart) ? string.Empty : " " + Year(point.From, fiscalStart)),
        };
    }

    /// <summary>
    /// The name of the values of <paramref name="span"/> in a legend: its fiscal year; the calendar year, or both, of days that lie in two fiscal years (<c>2026</c>, <c>2026/27</c>).
    /// </summary>
    public static string Series(DateSpan span, int fiscalStart)
    {
        var (from, to) = (PeriodRules.FiscalYearOf(span.From, fiscalStart), PeriodRules.FiscalYearOf(span.To, fiscalStart));
        var year = span.From.Year.ToString(CultureInfo.InvariantCulture);
        return from == to ? Year(span.From, fiscalStart) : span.From.Year == span.To.Year ? year : year + "/" + (span.To.Year % 100).ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>A change as a person reads it (<c>+12,4 %</c>); null for none.</summary>
    public static string? Change(decimal? change, CultureInfo culture) =>
        change is { } share ? (share > 0m ? "+" : string.Empty) + (share * 100m).ToString("0.0", culture).Replace('-', '\u2212') + "\u00a0%" : null;

    /// <summary>The short name of a month (<c>Dez</c>).</summary>
    private static string Month(DateOnly day, CultureInfo culture) => culture.DateTimeFormat.AbbreviatedMonthNames[day.Month - 1].TrimEnd('.');

    private static DateTime Noon(DateOnly day) => day.ToDateTime(new TimeOnly(12, 0));
}
