namespace MatBiz.Domain.Subscriptions;

/// <summary>The end of a contract with a minimum term, a renewal and a period of notice.</summary>
public static class ContractTerm
{
    /// <summary>
    /// The last day of a contract that is cancelled on <paramref name="cancelledOn"/>: the end of the first term whose period of notice is still kept (on its
    /// last day too). Every end is counted from the start, never from the end before, so a contract of 31 January does not drift. Without a renewal the
    /// contract goes on after its minimum term and ends when the period of notice is over; without a minimum term the first renewal is the first term.
    /// </summary>
    /// <param name="start">The first day of the contract.</param>
    /// <param name="minimumMonths">The minimum term in months; 0 for none.</param>
    /// <param name="renewalMonths">By how many months it renews when nobody cancels; 0 for a contract without fixed terms after the minimum term.</param>
    /// <param name="noticeDays">The days between the notice and the end, at least.</param>
    /// <param name="cancelledOn">The day the notice was given.</param>
    public static DateOnly EarliestEnd(DateOnly start, int minimumMonths, int renewalMonths, int noticeDays, DateOnly cancelledOn)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minimumMonths);
        ArgumentOutOfRangeException.ThrowIfNegative(renewalMonths);
        ArgumentOutOfRangeException.ThrowIfNegative(noticeDays);

        // what a notice of this day can end at the earliest
        var earliest = cancelledOn.AddDays(noticeDays);
        if (renewalMonths == 0)
        {
            var minimum = minimumMonths == 0 ? start : EndOf(start, minimumMonths);
            return earliest > minimum ? earliest : minimum;
        }

        var months = minimumMonths == 0 ? renewalMonths : minimumMonths;

        // an estimate that is never too high, then step forward
        var behind = ((earliest.Year - start.Year) * 12) + earliest.Month - start.Month - 1 - months;
        if (behind > 0)
        {
            months += behind / renewalMonths * renewalMonths;
        }

        while (EndOf(start, months) < earliest)
        {
            months += renewalMonths;
        }

        return EndOf(start, months);
    }

    /// <summary>The last day of a term of <paramref name="months"/> months from <paramref name="start"/>.</summary>
    private static DateOnly EndOf(DateOnly start, int months) => start.AddMonths(months).AddDays(-1);
}
