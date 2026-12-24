namespace MatBiz.Domain.Reports;

/// <summary>The period of a report.</summary>
public enum PeriodKind
{
    /// <summary>Monday to Sunday.</summary>
    Week = 0,

    /// <summary>A calendar month.</summary>
    Month = 1,

    /// <summary>Three months, counted from the start of the fiscal year.</summary>
    Quarter = 2,

    /// <summary>The fiscal year: twelve months from its first one.</summary>
    Year = 3,

    /// <summary>From one day to another.</summary>
    Custom = 4,
}

/// <summary>A period that moves on by itself with the day a view is run.</summary>
public enum RollingPeriod
{
    /// <summary>The month that runs.</summary>
    ThisMonth = 0,

    /// <summary>The month before.</summary>
    LastMonth = 1,

    /// <summary>The quarter that runs.</summary>
    ThisQuarter = 2,

    /// <summary>The quarter before.</summary>
    LastQuarter = 3,

    /// <summary>The fiscal year that runs.</summary>
    ThisYear = 4,

    /// <summary>The fiscal year before.</summary>
    LastYear = 5,

    /// <summary>Twelve months, the one that runs is the last of them.</summary>
    Last12Months = 6,
}

/// <summary>How fine a series is.</summary>
public enum PeriodGrain
{
    /// <summary>A value per day.</summary>
    Day = 0,

    /// <summary>A value per week, Monday to Sunday.</summary>
    Week = 1,

    /// <summary>A value per month.</summary>
    Month = 2,

    /// <summary>A value per quarter of the fiscal year.</summary>
    Quarter = 3,
}

/// <summary>Days from the first to the last, both included.</summary>
/// <param name="From">The first day.</param>
/// <param name="To">The last day.</param>
public readonly record struct DateSpan(DateOnly From, DateOnly To)
{
    /// <summary>How many days it has.</summary>
    public int Days => To.DayNumber - From.DayNumber + 1;

    /// <summary>Whether <paramref name="day"/> is one of them.</summary>
    public bool Contains(DateOnly day) => day >= From && day <= To;
}

/// <summary>A point of a series and what it is compared with.</summary>
/// <param name="Span">The days of the point, cut off at the ends of the period.</param>
/// <param name="LastYear">The days a year earlier; null when there are none (29 February).</param>
public readonly record struct PeriodBucket(DateSpan Span, DateSpan? LastYear);

/// <summary>
/// The periods of reports (W-05): their first and last day, the period before, the same one a year earlier, the points of a series, and what changed in
/// per cent. Pure arithmetic with days; the caller knows which day it is.
/// </summary>
/// <remarks>
/// What a period is compared with follows from its days alone. Whole months go back by months (February with 29 days is compared with the whole February
/// before), whole weeks by weeks (a year earlier are 52 weeks: the same weekdays, nearly the same dates, and no week is ever counted twice or left out,
/// week 53 included), anything else by its days. A period that still runs is compared up to the same day only.
/// </remarks>
public static class PeriodRules
{
    /// <summary>The most points a series has.</summary>
    public const int MaxBuckets = 400;

    /// <summary>The weeks that are a year.</summary>
    private const int WeeksOfYear = 52;

    /// <summary>The first year a report goes back to; a year of comparison still fits before it.</summary>
    public static readonly DateOnly Min = new(1900, 1, 1);

    /// <summary>The last day a report reaches.</summary>
    public static readonly DateOnly Max = new(2199, 12, 31);

    /// <summary>The days of the <paramref name="kind"/> that holds <paramref name="day"/>.</summary>
    /// <param name="kind">Week, month, quarter or year.</param>
    /// <param name="day">A day of it.</param>
    /// <param name="fiscalStart">The month the fiscal year starts with (1 to 12); it moves quarters and years.</param>
    /// <exception cref="ArgumentOutOfRangeException">A period of its own (<see cref="PeriodKind.Custom"/>) follows from no day.</exception>
    public static DateSpan Of(PeriodKind kind, DateOnly day, int fiscalStart = 1)
    {
        switch (kind)
        {
            case PeriodKind.Week:
                var monday = MondayOf(day);
                return new DateSpan(monday, monday.AddDays(6));
            case PeriodKind.Month:
                return Months(FirstOfMonth(day), 1);
            case PeriodKind.Quarter:
                return Months(FirstOfMonth(day).AddMonths(-(MonthOfYear(day, fiscalStart) % 3)), 3);
            case PeriodKind.Year:
                return Months(FirstOfMonth(day).AddMonths(-MonthOfYear(day, fiscalStart)), 12);
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "A period of its own says its days itself.");
        }
    }

    /// <summary>The days of the rolling <paramref name="period"/> on <paramref name="today"/>.</summary>
    public static DateSpan Of(RollingPeriod period, DateOnly today, int fiscalStart = 1) => period switch
    {
        RollingPeriod.ThisMonth => Of(PeriodKind.Month, today, fiscalStart),
        RollingPeriod.LastMonth => Previous(Of(PeriodKind.Month, today, fiscalStart)),
        RollingPeriod.ThisQuarter => Of(PeriodKind.Quarter, today, fiscalStart),
        RollingPeriod.LastQuarter => Previous(Of(PeriodKind.Quarter, today, fiscalStart)),
        RollingPeriod.ThisYear => Of(PeriodKind.Year, today, fiscalStart),
        RollingPeriod.LastYear => Previous(Of(PeriodKind.Year, today, fiscalStart)),
        RollingPeriod.Last12Months => Months(FirstOfMonth(today).AddMonths(-11), 12),
        _ => throw new ArgumentOutOfRangeException(nameof(period), period, "Unknown period."),
    };

    /// <summary>The calendar year the fiscal year of <paramref name="day"/> starts in.</summary>
    public static int FiscalYearOf(DateOnly day, int fiscalStart = 1) => Of(PeriodKind.Year, day, fiscalStart).From.Year;

    /// <summary>The quarter of the fiscal year <paramref name="day"/> lies in, 1 to 4.</summary>
    public static int QuarterOf(DateOnly day, int fiscalStart = 1) => (MonthOfYear(day, fiscalStart) / 3) + 1;

    /// <summary>The period of the same length right before <paramref name="span"/>.</summary>
    public static DateSpan Previous(DateSpan span)
    {
        if (WholeMonths(span) is { } months)
        {
            return Months(span.From.AddMonths(-months), months);
        }

        return new DateSpan(span.From.AddDays(-span.Days), span.From.AddDays(-1));
    }

    /// <summary>The period of the same length right after <paramref name="span"/>, the other way of <see cref="Previous"/>.</summary>
    public static DateSpan Next(DateSpan span) => WholeMonths(span) is { } months
        ? Months(span.From.AddMonths(months), months)
        : new DateSpan(span.To.AddDays(1), span.To.AddDays(span.Days));

    /// <summary>The same period a year earlier.</summary>
    public static DateSpan LastYear(DateSpan span)
    {
        if (WholeMonths(span) is { } months)
        {
            return Months(span.From.AddYears(-1), months);
        }

        return WholeWeeks(span)
            ? new DateSpan(span.From.AddDays(-7 * WeeksOfYear), span.To.AddDays(-7 * WeeksOfYear))
            : new DateSpan(span.From.AddYears(-1), span.To.AddYears(-1));
    }

    /// <summary>Whether <paramref name="span"/> still runs on <paramref name="today"/>: its last day is not reached.</summary>
    public static bool Runs(DateSpan span, DateOnly today) => span.Contains(today) && today < span.To;

    /// <summary>
    /// The days of <paramref name="span"/> up to <paramref name="today"/> while it still runs, else all of them. What is dated ahead belongs to the period; its change to an earlier
    /// one is worked out without it, because the earlier one ends on the same day (<see cref="PreviousToDate"/>, <see cref="LastYearToDate"/>).
    /// </summary>
    public static DateSpan ToDate(DateSpan span, DateOnly today) => Runs(span, today) ? span with { To = today } : span;

    /// <summary><see cref="Previous"/>, up to the same day while <paramref name="span"/> still runs.</summary>
    public static DateSpan PreviousToDate(DateSpan span, DateOnly today)
    {
        var before = Previous(span);
        if (!Runs(span, today))
        {
            return before;
        }

        var day = WholeMonths(span) is { } months ? today.AddMonths(-months) : today.AddDays(-span.Days);
        return Until(before, day);
    }

    /// <summary><see cref="LastYear"/>, up to the same day while <paramref name="span"/> still runs.</summary>
    public static DateSpan LastYearToDate(DateSpan span, DateOnly today)
    {
        var before = LastYear(span);
        if (!Runs(span, today))
        {
            return before;
        }

        var day = WholeMonths(span) is null && WholeWeeks(span) ? today.AddDays(-7 * WeeksOfYear) : today.AddYears(-1);
        return Until(before, day);
    }

    /// <summary>
    /// The change from <paramref name="basis"/> to <paramref name="value"/> as a share (0.124 is 12.4 per cent), rounded to a tenth of a per cent; null
    /// without a basis above zero, because nothing grows from nothing.
    /// </summary>
    public static decimal? Change(decimal value, decimal? basis) => basis is { } known ? Share(value - known, known) : null;

    /// <summary>The share of <paramref name="part"/> in <paramref name="total"/> (0.8 is 80 per cent), rounded to a tenth of a per cent; null without a total above zero.</summary>
    public static decimal? Share(decimal part, decimal total) => total > 0m ? Math.Round(part / total, 3, MidpointRounding.AwayFromZero) : null;

    /// <summary>How many points <paramref name="span"/> has at <paramref name="grain"/>.</summary>
    public static int CountOf(DateSpan span, PeriodGrain grain, int fiscalStart = 1)
    {
        int Quarter(DateOnly day) => ((day.Year * 12) + day.Month - fiscalStart) / 3;
        return grain switch
        {
            PeriodGrain.Day => span.Days,
            PeriodGrain.Week => ((MondayOf(span.To).DayNumber - MondayOf(span.From).DayNumber) / 7) + 1,
            PeriodGrain.Month => ((span.To.Year - span.From.Year) * 12) + span.To.Month - span.From.Month + 1,
            _ => Quarter(span.To) - Quarter(span.From) + 1,
        };
    }

    /// <summary>
    /// The points of <paramref name="span"/>, cut off at its ends, each with the days a year earlier. The days a year earlier follow each other without a gap
    /// from the first to the last day of <see cref="LastYear"/>, so the points compared add up to the period compared, leap years and week 53 included.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">More than <see cref="MaxBuckets"/> points.</exception>
    public static IReadOnlyList<PeriodBucket> Buckets(DateSpan span, PeriodGrain grain, int fiscalStart = 1)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(CountOf(span, grain, fiscalStart), MaxBuckets, nameof(grain));
        var before = LastYear(span);

        // what is compared by weeks as a whole is so day by day too: a Tuesday with a Tuesday
        var byWeeks = grain == PeriodGrain.Week || (grain == PeriodGrain.Day && WholeMonths(span) is null && WholeWeeks(span));
        var starts = new List<DateOnly>();
        for (var day = span.From; day <= span.To; day = Next(day, grain, fiscalStart))
        {
            starts.Add(day);
        }

        var buckets = new List<PeriodBucket>(starts.Count);
        for (var i = 0; i < starts.Count; i++)
        {
            var last = i == starts.Count - 1;
            var to = last ? span.To : starts[i + 1].AddDays(-1);
            var from = i == 0 ? before.From : YearEarlier(starts[i], byWeeks);
            var until = last ? before.To : YearEarlier(starts[i + 1], byWeeks).AddDays(-1);
            var earlier = new DateSpan(from < before.From ? before.From : from, until > before.To ? before.To : until);
            buckets.Add(new PeriodBucket(new DateSpan(starts[i], to), earlier.Days > 0 ? earlier : null));
        }

        return buckets;
    }

    /// <summary>The first day of the point after the one <paramref name="day"/> lies in.</summary>
    private static DateOnly Next(DateOnly day, PeriodGrain grain, int fiscalStart) => grain switch
    {
        PeriodGrain.Day => day.AddDays(1),
        PeriodGrain.Week => MondayOf(day).AddDays(7),
        PeriodGrain.Month => FirstOfMonth(day).AddMonths(1),
        _ => Of(PeriodKind.Quarter, day, fiscalStart).To.AddDays(1),
    };

    /// <summary>Where a point that starts on <paramref name="day"/> started a year earlier. What starts on 29 February started after the 28th: on 1 March.</summary>
    private static DateOnly YearEarlier(DateOnly day, bool byWeeks)
    {
        if (byWeeks)
        {
            return day.AddDays(-7 * WeeksOfYear);
        }

        return day is { Month: 2, Day: 29 } ? new DateOnly(day.Year - 1, 3, 1) : day.AddYears(-1);
    }

    private static DateSpan Until(DateSpan span, DateOnly day) => new(span.From, day < span.From ? span.From : day > span.To ? span.To : day);

    private static DateSpan Months(DateOnly first, int count) => new(first, first.AddMonths(count).AddDays(-1));

    /// <summary>How many calendar months <paramref name="span"/> is, from a first to a last day; null when it is none.</summary>
    private static int? WholeMonths(DateSpan span) =>
        span.From.Day == 1 && span.To.AddDays(1).Day == 1 && span.To > span.From ? CountOf(span, PeriodGrain.Month) : null;

    /// <summary>Whether <paramref name="span"/> runs from a Monday to a Sunday.</summary>
    private static bool WholeWeeks(DateSpan span) => span.From.DayOfWeek == DayOfWeek.Monday && span.Days % 7 == 0;

    private static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private static DateOnly FirstOfMonth(DateOnly day) => new(day.Year, day.Month, 1);

    /// <summary>The month of the fiscal year, 0 to 11.</summary>
    private static int MonthOfYear(DateOnly day, int fiscalStart)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fiscalStart, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fiscalStart, 12);
        return (day.Month - fiscalStart + 12) % 12;
    }
}
