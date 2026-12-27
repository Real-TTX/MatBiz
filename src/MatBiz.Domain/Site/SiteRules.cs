namespace MatBiz.Domain.Site;

/// <summary>Where a construction site stands.</summary>
public enum SiteStatus
{
    /// <summary>The work has not begun.</summary>
    Planned,

    /// <summary>Somebody works there.</summary>
    Running,

    /// <summary>The customer accepted the work; it has a day of acceptance, and the final invoice can be made.</summary>
    Accepted,

    /// <summary>Everything is done: nothing is measured or billed any more.</summary>
    Closed,
}

/// <summary>Whether a sheet of measurements counts.</summary>
public enum MeasurementStatus
{
    /// <summary>Somebody still writes on it; it counts for nothing.</summary>
    Draft,

    /// <summary>It counts and never changes; a new sheet corrects it.</summary>
    Final,
}

/// <summary>What an invoice of a site is.</summary>
public enum SiteInvoiceKind
{
    /// <summary>It bills what was done since the one before.</summary>
    Progress,

    /// <summary>The last one, after the acceptance: the rest, what is more than was ordered, and extra work.</summary>
    Final,
}

/// <summary>Where an invoice of a site stands.</summary>
public enum SiteInvoiceStatus
{
    Draft,

    Issued,

    /// <summary>It was taken back completely and counts no more.</summary>
    Cancelled,
}

/// <summary>What an invoice goes by.</summary>
public enum BillingBasis
{
    /// <summary>The measurements and the states in percent of single lines.</summary>
    Measured,

    /// <summary>One state in percent for every line.</summary>
    Percent,
}

/// <summary>What comes next at a site.</summary>
public enum SiteStep
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>It has no order.</summary>
    AddOrder,

    /// <summary>The work begins.</summary>
    Start,

    /// <summary>Something has to be measured.</summary>
    Measure,

    /// <summary>What was measured can be billed.</summary>
    BillProgress,

    /// <summary>A draft of an invoice waits to be issued.</summary>
    IssueInvoice,

    /// <summary>The final invoice can be made.</summary>
    BillFinal,

    /// <summary>Everything is billed.</summary>
    Close,
}

/// <summary>The rules of construction sites (E-07): which state follows which, what comes next, which days can be.</summary>
public static class SiteRules
{
    /// <summary>The first day a site can have: a year before it nobody meant.</summary>
    public static readonly DateOnly FirstDay = new(2000, 1, 1);

    /// <summary>The states a person can choose after <paramref name="status"/>; the one that goes on comes first.</summary>
    public static IReadOnlyList<SiteStatus> NextStatuses(SiteStatus status) => status switch
    {
        SiteStatus.Planned => [SiteStatus.Running],
        SiteStatus.Running => [SiteStatus.Accepted, SiteStatus.Planned],
        SiteStatus.Accepted => [SiteStatus.Closed, SiteStatus.Running],
        SiteStatus.Closed => [SiteStatus.Accepted],
        _ => [],
    };

    /// <summary>Whether <paramref name="to"/> can be chosen after <paramref name="from"/>.</summary>
    public static bool CanFollow(SiteStatus from, SiteStatus to) => NextStatuses(from).Contains(to);

    /// <summary>Whether something can still be measured or billed.</summary>
    public static bool IsOpen(SiteStatus status) => status != SiteStatus.Closed;

    /// <summary>What comes next.</summary>
    /// <param name="status">Where the site stands.</param>
    /// <param name="hasOrders">Whether it has an order.</param>
    /// <param name="hasDraft">Whether a draft of an invoice waits.</param>
    /// <param name="hasUnbilled">Whether something counts that is on no invoice.</param>
    /// <param name="hasFinal">Whether the final invoice is there.</param>
    public static SiteStep NextStep(SiteStatus status, bool hasOrders, bool hasDraft, bool hasUnbilled, bool hasFinal) => status switch
    {
        SiteStatus.Closed => SiteStep.None,
        _ when hasDraft => SiteStep.IssueInvoice,
        _ when !hasOrders => SiteStep.AddOrder,
        SiteStatus.Accepted => hasFinal ? SiteStep.Close : SiteStep.BillFinal,
        _ when hasUnbilled => SiteStep.BillProgress,
        SiteStatus.Planned => SiteStep.Start,
        _ => SiteStep.Measure,
    };

    /// <summary>Whether something can have been measured or accepted on <paramref name="day"/>: work of tomorrow was not done yet.</summary>
    public static bool IsWorkDay(DateOnly day, DateOnly today) => day >= FirstDay && day <= today;

    /// <summary>Whether <paramref name="percent"/> can be kept back: 0 to less than 100, with two places.</summary>
    public static bool IsRetention(decimal percent) => percent is >= 0m and < 100m && decimal.Round(percent, 2) == percent;

    /// <summary>Whether <paramref name="percent"/> can be the state of a line: 0 to 100, with two places.</summary>
    public static bool IsProgress(decimal percent) => percent is >= 0m and <= 100m && decimal.Round(percent, 2) == percent;

    /// <summary>
    /// The days an invoice bills. It ends with the last day of the work on it, never with the day somebody pressed a button; the final invoice ends with the acceptance, because work
    /// under a contract is supplied when the customer accepts it (UStAE 13.2 Abs. 1). It begins after the invoice before, or with the site.
    /// </summary>
    /// <param name="work">The days of the work it bills.</param>
    /// <param name="after">The last day the invoices before cover; null for none.</param>
    /// <param name="start">The begin of the site; null while nobody said it.</param>
    /// <param name="acceptance">The day of acceptance for the final invoice; null for a progress invoice.</param>
    /// <returns>Both days; null when nothing says when the work was done.</returns>
    public static (DateOnly From, DateOnly To)? Period(IReadOnlyCollection<DateOnly> work, DateOnly? after, DateOnly? start, DateOnly? acceptance)
    {
        ArgumentNullException.ThrowIfNull(work);
        if ((acceptance ?? (work.Count == 0 ? null : work.Max())) is not { } to)
        {
            return null;
        }

        var first = work.Count == 0 ? to : work.Min();
        var from = after?.AddDays(1) ?? start ?? first;

        // work from before the invoice before that was measured late still belongs to this one
        from = first < from ? first : from;
        return (from < to ? from : to, to);
    }
}
