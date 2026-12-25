namespace MatBiz.Domain.Tax.Reporting;

/// <summary>A period that has a VAT return.</summary>
/// <param name="Period">The month or the quarter.</param>
/// <param name="HandedIn">Whether its latest return went to the tax office.</param>
public sealed record KeptPeriod(TaxPeriod Period, bool HandedIn);

/// <summary>Which VAT returns there are to do, as a pure rule.</summary>
public static class ReturnPeriods
{
    /// <summary>
    /// The periods that are due, the oldest first: every kept return nobody handed in, and every period that is over, has none and is owed.
    /// <list type="bullet">
    /// <item>Periods are as long as the company says now. A year that is over keeps the length of its newest return: who changes the length in January still owes the last quarter as a quarter, the last
    /// months as months.</item>
    /// <item>A quarter of which a month has its return cannot get one any more: its other months stand for it, each as soon as it is over.</item>
    /// <item>A period somebody was reminded of stays until a return covers it or one of the periods above does.</item>
    /// </list>
    /// </summary>
    /// <param name="today">The day of today.</param>
    /// <param name="kind">The length of the periods the company hands in now.</param>
    /// <param name="start">The first day that counts: of the oldest return, or of the first period of a company that has none.</param>
    /// <param name="kept">The periods that have a return, of either length.</param>
    /// <param name="reminded">The periods that stand in "Zu erledigen" already.</param>
    /// <param name="owing">Which of these periods the company owes tax for. It is asked once, and only for periods without a return.</param>
    public static async Task<IReadOnlyList<TaxPeriod>> DueAsync(
        DateOnly today,
        TaxPeriodKind kind,
        DateOnly start,
        IReadOnlyCollection<KeptPeriod> kept,
        IReadOnlyCollection<TaxPeriod> reminded,
        Func<IReadOnlyList<TaxPeriod>, Task<IReadOnlyList<TaxPeriod>>> owing)
    {
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(reminded);
        ArgumentNullException.ThrowIfNull(owing);
        var covered = kept.Select(k => k.Period).ToList();
        var open = Open(today, kind, start, covered);

        // one of the running period is none: with the length of now it is not over yet
        var running = TaxPeriod.Of(today, kind).First;
        open.AddRange(reminded.Where(p => p.Last < running && !covered.Exists(p.Overlaps) && !open.Exists(p.Overlaps)).ToList());
        var owed = open.Count == 0 ? [] : await owing(open);
        return [.. kept.Where(k => !k.HandedIn).Select(k => k.Period).Concat(owed).OrderBy(p => p.First).ThenBy(p => p.Last)];
    }

    private static List<TaxPeriod> Open(DateOnly today, TaxPeriodKind kind, DateOnly start, List<TaxPeriod> covered)
    {
        var open = new List<TaxPeriod>();
        for (var year = start.Year; year <= today.Year; year++)
        {
            var newest = year < today.Year ? covered.Where(p => p.Year == year).MaxBy(p => p.Last) : null;
            foreach (var period in PeriodsOf(year, newest?.Kind ?? kind))
            {
                if (!covered.Exists(period.Overlaps))
                {
                    AddWhenOver(period);
                }
                else if (period.Kind == TaxPeriodKind.Quarter && !covered.Contains(period))
                {
                    foreach (var month in PeriodsOf(year, TaxPeriodKind.Month).Where(m => period.Overlaps(m) && !covered.Exists(m.Overlaps)))
                    {
                        AddWhenOver(month);
                    }
                }
            }
        }

        return open;

        void AddWhenOver(TaxPeriod period)
        {
            if (period.Last >= start && period.Last < today)
            {
                open.Add(period);
            }
        }
    }

    private static IEnumerable<TaxPeriod> PeriodsOf(int year, TaxPeriodKind kind) => Enumerable.Range(1, kind == TaxPeriodKind.Month ? 12 : 4).Select(number => new TaxPeriod(year, kind, number));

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
