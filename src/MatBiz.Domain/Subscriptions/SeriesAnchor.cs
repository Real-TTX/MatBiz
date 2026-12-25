using MatBill.Domain.Billing;

namespace MatBiz.Domain.Subscriptions;

/// <summary>The dates of a series: counted from <paramref name="Anchor"/>, on the day <paramref name="Day"/> of a month as far as it has one, the next one on <paramref name="Next"/>.</summary>
/// <param name="Anchor">The day the dates are counted from.</param>
/// <param name="Day">The day of the month the series comes on; it can be later than that of the anchor (the 31st, counted from 28 February).</param>
/// <param name="Next">The next date; null while there is none.</param>
public readonly record struct SeriesDates(DateOnly Anchor, int Day, DateOnly? Next);

/// <summary>The day the dates of a series are counted from, when the series goes on from somewhere else than its beginning.</summary>
public static class SeriesAnchor
{
    /// <summary>The most steps back that are looked at: a leap day is within eight years.</summary>
    private const int MaxSteps = 12;

    /// <summary>Whether <paramref name="day"/> is one of the dates counted from <paramref name="anchor"/>.</summary>
    public static bool Has(DateOnly anchor, RecurrenceInterval interval, DateOnly day) => day >= anchor && Recurrence.OnOrAfter(anchor, interval, day) == day;

    /// <summary>
    /// The series with another interval. What has its invoice gets none again, and no day is left out that is not over: a date that is due stays the next one, and one to
    /// come is only ever moved to an earlier one. That happens after dates were skipped (a late start, a pause, the module off): the new interval is then counted from the
    /// first day without an invoice, and goes on with its first date from today.
    /// </summary>
    /// <param name="series">The series as it is.</param>
    /// <param name="open">The first day without an invoice.</param>
    /// <param name="first">The day the dates are counted from while there is no invoice; null when there is one.</param>
    /// <param name="before">The interval so far.</param>
    /// <param name="after">The new interval; the same one when only the series has to go on from <paramref name="open"/>.</param>
    /// <param name="today">Today.</param>
    public static SeriesDates Change(SeriesDates series, DateOnly open, DateOnly? first, RecurrenceInterval before, RecurrenceInterval after, DateOnly today)
    {
        var day = first?.Day ?? DayOf(open, series.Day);
        var fromOpen = first ?? GoOn(open, after, day);
        var candidate = Recurrence.OnOrAfter(fromOpen, after, today > open ? today : open);
        if (series.Next is not { } next || (next > today && candidate < next))
        {
            return new SeriesDates(fromOpen, day, candidate);
        }

        // the date of a week says nothing about the day of the month
        day = before == RecurrenceInterval.Weekly && next != open ? next.Day : DayOf(next, series.Day);
        return new SeriesDates(GoOn(next, after, day), day, next);
    }

    /// <summary>The day of a series of <paramref name="day"/> that goes on with <paramref name="date"/>: the same as long as the date is one of that day, else its own.</summary>
    private static int DayOf(DateOnly date, int day) => date.Day == Math.Min(day, DateTime.DaysInMonth(date.Year, date.Month)) ? day : date.Day;

    /// <summary>
    /// The anchor of a series that goes on with <paramref name="next"/>, after one that came on <paramref name="dayOfMonth"/>: normally <paramref name="next"/> itself.
    /// When the month of <paramref name="next"/> is too short for that day, an earlier one is taken that has it, so a series of the 31st stays at the end of the
    /// month: after 28 February comes 31 May, not 28 May.
    /// </summary>
    public static DateOnly GoOn(DateOnly next, RecurrenceInterval interval, int dayOfMonth)
    {
        if (interval == RecurrenceInterval.Weekly || dayOfMonth <= next.Day || next.Day != DateTime.DaysInMonth(next.Year, next.Month))
        {
            return next;
        }

        var months = interval switch
        {
            RecurrenceInterval.Monthly => 1,
            RecurrenceInterval.Quarterly => 3,
            RecurrenceInterval.HalfYearly => 6,
            _ => 12,
        };
        for (var step = 1; step <= MaxSteps; step++)
        {
            var month = next.AddMonths(-months * step);
            if (DateTime.DaysInMonth(month.Year, month.Month) >= dayOfMonth && new DateOnly(month.Year, month.Month, dayOfMonth) is var anchor && Has(anchor, interval, next))
            {
                return anchor;
            }
        }

        return next;
    }
}
