namespace MatBiz.Domain.Tax.Reporting;

/// <summary>Which periods still need a VAT return, as a pure rule over those that have one.</summary>
public static class ReturnPeriods
{
    /// <summary>
    /// The periods from the one of <paramref name="from"/> to <paramref name="last"/> no return covers, the oldest first. A quarter of which some months have their return cannot get one any more: its
    /// other months stand for it, as far as they are not before <paramref name="from"/>.
    /// </summary>
    /// <param name="from">The first day that counts.</param>
    /// <param name="last">The last period that is over; its length is the one the company hands in now.</param>
    /// <param name="kept">The periods that have a return, of either length.</param>
    public static IReadOnlyList<TaxPeriod> Open(DateOnly from, TaxPeriod last, IReadOnlyCollection<TaxPeriod> kept)
    {
        ArgumentNullException.ThrowIfNull(last);
        ArgumentNullException.ThrowIfNull(kept);
        var open = new List<TaxPeriod>();
        for (var period = last; period.Last >= from; period = period.Previous)
        {
            if (!kept.Any(period.Overlaps))
            {
                open.Add(period);
            }
            else if (period.Kind == TaxPeriodKind.Quarter && !kept.Contains(period))
            {
                for (var month = TaxPeriod.Of(period.Last, TaxPeriodKind.Month); month.First >= period.First; month = month.Previous)
                {
                    if (month.Last >= from && !kept.Any(month.Overlaps))
                    {
                        open.Add(month);
                    }
                }
            }
        }

        open.Reverse();
        return open;
    }

    /// <summary>
    /// The first period a company that never kept a return is reminded of: the one before the day the module was switched on, and the ones before that as long as they were not due then. What lies
    /// further back somebody else has handed in.
    /// </summary>
    /// <param name="since">The day the module was switched on.</param>
    /// <param name="kind">The length of the periods.</param>
    /// <param name="dueDay">The day of the month a return is due.</param>
    /// <param name="extension">Whether the company has a month more.</param>
    public static TaxPeriod First(DateOnly since, TaxPeriodKind kind, int dueDay, bool extension)
    {
        var first = TaxPeriod.Of(since, kind).Previous;
        while (first.Previous.DueDate(dueDay, extension) >= since)
        {
            first = first.Previous;
        }

        return first;
    }
}
