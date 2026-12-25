using MatBill.Domain.Billing;

namespace MatBiz.Domain.Subscriptions;

/// <summary>The day the dates of a series are counted from, when the series goes on from somewhere else than its beginning.</summary>
public static class SeriesAnchor
{
    /// <summary>The most steps back that are looked at: a leap day is within eight years.</summary>
    private const int MaxSteps = 12;

    /// <summary>Whether <paramref name="day"/> is one of the dates counted from <paramref name="anchor"/>.</summary>
    public static bool Has(DateOnly anchor, RecurrenceInterval interval, DateOnly day) => day >= anchor && Recurrence.OnOrAfter(anchor, interval, day) == day;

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
