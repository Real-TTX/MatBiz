namespace MatBiz.Domain.Rental;

/// <summary>Where a rental contract stands.</summary>
public enum RentalStatus
{
    /// <summary>It is being written; it holds nothing.</summary>
    Draft,

    /// <summary>Its units are held for its days.</summary>
    Reserved,

    /// <summary>At least one unit was handed out, and not everything is back.</summary>
    Out,

    /// <summary>Everything is back.</summary>
    Returned,

    /// <summary>Nothing is left to do.</summary>
    Closed,

    /// <summary>It was given up before anything was handed out.</summary>
    Cancelled,
}

/// <summary>When the rent is billed.</summary>
public enum RentalCycle
{
    /// <summary>Once, after the last day.</summary>
    AtEnd,

    /// <summary>After every seven days, counted from the first one.</summary>
    Weekly,

    /// <summary>After every month, counted from the first day.</summary>
    Monthly,
}

/// <summary>How a unit came back.</summary>
public enum RentalReturnState
{
    Ok,

    Damaged,

    /// <summary>It did not come back.</summary>
    Missing,
}

/// <summary>What happened to the deposit.</summary>
public enum RentalDepositKind
{
    Received,

    Refunded,

    /// <summary>The firm keeps it, with a reason.</summary>
    Retained,
}

/// <summary>What is wrong with a line of a contract.</summary>
public enum RentalLineProblem
{
    /// <summary>Less than one or more than <see cref="RentalRules.MaxQuantity"/>.</summary>
    Quantity,

    /// <summary>It ends before it starts, or is not between <see cref="RentalRules.FirstDay"/> and <see cref="RentalRules.LastDay"/>.</summary>
    Period,

    /// <summary>More than <see cref="RentalRules.MaxDays"/> days.</summary>
    Length,
}

/// <summary>What a piece of a unit costs without tax.</summary>
/// <param name="Day">A day; 0 is free of charge.</param>
/// <param name="Week">Seven days; null for no price of its own.</param>
/// <param name="Month">A month; null for no price of its own.</param>
public readonly record struct RentalPrices(decimal Day, decimal? Week = null, decimal? Month = null);

/// <summary>Whole days, both ends included.</summary>
/// <param name="From">The first day.</param>
/// <param name="To">The last day.</param>
public readonly record struct RentalPeriod(DateOnly From, DateOnly To)
{
    /// <summary>How many days it has.</summary>
    public int Days => To.DayNumber - From.DayNumber + 1;

    /// <summary>Whether both have a day in common: back on the 10th and out on the 10th have.</summary>
    public bool Touches(RentalPeriod other) => From <= other.To && other.From <= To;
}

/// <summary>Pieces of a unit that are taken for some days.</summary>
/// <param name="Period">The days.</param>
/// <param name="Quantity">How many pieces.</param>
public readonly record struct RentalUse(RentalPeriod Period, int Quantity);

/// <summary>A part of a line that is billed in one go.</summary>
/// <param name="Period">Its days.</param>
/// <param name="Amount">What a piece costs for them without tax.</param>
public readonly record struct RentalSection(RentalPeriod Period, decimal Amount);

/// <summary>
/// The rules of renting out (E-12): what is free on which days, what days cost, in which sections they are billed, which state follows which and what is left of a deposit. Days are
/// whole days, both ends included; there are no hours.
/// </summary>
public static class RentalRules
{
    /// <summary>The most pieces of a unit.</summary>
    public const int MaxQuantity = 9_999;

    /// <summary>The highest price of a day, a week or a month, and the highest deposit.</summary>
    public const decimal MaxPrice = 9_999_999.99m;

    /// <summary>The most days of a line: ten years.</summary>
    public const int MaxDays = 3_660;

    /// <summary>The days of a week.</summary>
    public const int WeekDays = 7;

    /// <summary>The first day a line can start on: a year before it nobody meant.</summary>
    public static readonly DateOnly FirstDay = new(2000, 1, 1);

    /// <summary>The last day a line can end on.</summary>
    public static readonly DateOnly LastDay = new(2199, 12, 31);

    // ------------------------------------------------------------------------------------------------------------- what is free

    /// <summary>
    /// How many pieces are free on every day of <paramref name="period"/>: the pieces there are, less the most that are taken on the same day. Two contracts one after the other take the
    /// same piece.
    /// </summary>
    /// <param name="pieces">The pieces that can be rented out.</param>
    /// <param name="uses">What is taken; whatever has no day in <paramref name="period"/> does not count.</param>
    /// <param name="period">The days asked for.</param>
    public static int Free(int pieces, IEnumerable<RentalUse> uses, RentalPeriod period)
    {
        ArgumentNullException.ThrowIfNull(uses);
        var taken = uses.Where(u => u.Period.Touches(period)).ToList();

        // the most are taken on the first day asked for, or on one something starts
        var most = taken.Select(u => u.Period.From > period.From ? u.Period.From : period.From).Distinct()
            .Select(day => taken.Where(u => u.Period.From <= day && u.Period.To >= day).Sum(u => u.Quantity))
            .DefaultIfEmpty(0).Max();
        return Math.Max(0, pieces - most);
    }

    /// <summary>
    /// The days a line takes its pieces: from the day they left when that was earlier, and as long as they are out until today at least. One that is back takes nothing any more.
    /// </summary>
    /// <param name="period">The days agreed.</param>
    /// <param name="handedOut">The day the pieces left; null while they are here.</param>
    /// <param name="today">Today in the company.</param>
    public static RentalPeriod Taken(RentalPeriod period, DateOnly? handedOut, DateOnly today) =>
        handedOut is not { } left ? period : new RentalPeriod(left < period.From ? left : period.From, period.To < today ? today : period.To);

    // ------------------------------------------------------------------------------------------------------------- what it costs

    /// <summary>
    /// What a piece costs for <paramref name="period"/>: the cheapest way to cover it with months (counted from its first day), weeks and days. Six days never cost more than a week.
    /// </summary>
    public static decimal Price(RentalPrices prices, RentalPeriod period)
    {
        if (period.Days <= 0)
        {
            return 0m;
        }

        var best = WeeksAndDays(prices, period.Days);
        if (prices.Month is not { } month)
        {
            return best;
        }

        for (var months = 1; ; months++)
        {
            var rest = period.To.DayNumber - period.From.AddMonths(months).DayNumber + 1;
            best = Math.Min(best, (months * month) + WeeksAndDays(prices, Math.Max(0, rest)));
            if (rest <= 0)
            {
                return best;
            }
        }
    }

    private static decimal WeeksAndDays(RentalPrices prices, int days)
    {
        var single = days * prices.Day;
        if (prices.Week is not { } week)
        {
            return single;
        }

        var (weeks, rest) = Math.DivRem(days, WeekDays);
        return Math.Min(single, (weeks * week) + (rest == 0 ? 0m : Math.Min(week, rest * prices.Day)));
    }

    // ------------------------------------------------------------------------------------------------------------- how it is billed

    /// <summary>
    /// The sections of a line that are not billed yet and are over on <paramref name="until"/>. A section costs what the rent grows by with it, so all of them together cost exactly what
    /// the whole line does, also when it was made longer or shorter, or a section in the middle was taken back.
    /// </summary>
    /// <param name="prices">The prices of a piece.</param>
    /// <param name="period">The days of the line.</param>
    /// <param name="cycle">When the rent is billed.</param>
    /// <param name="billed">The days that are billed already.</param>
    /// <param name="until">The last day a section may end on; null for all.</param>
    public static IReadOnlyList<RentalSection> Sections(RentalPrices prices, RentalPeriod period, RentalCycle cycle, IEnumerable<RentalPeriod> billed, DateOnly? until = null)
    {
        ArgumentNullException.ThrowIfNull(billed);
        var done = billed.Where(b => b.Touches(period)).OrderBy(b => b.From).ToList();
        var sections = new List<RentalSection>();
        for (var number = 0; Start(period.From, cycle, number) is { } start && start <= period.To; number++)
        {
            var end = Start(period.From, cycle, number + 1) is { } next && next <= period.To ? next.AddDays(-1) : period.To;
            sections.AddRange(Open(new RentalPeriod(start, end), done).Where(o => until is null || o.To <= until)
                .Select(open => new RentalSection(open, Price(prices, period with { To = open.To }) - Price(prices, period with { To = open.From.AddDays(-1) }))));
        }

        return sections;
    }

    /// <summary>The first day of the section with <paramref name="number"/> (from 0); null when there is none.</summary>
    private static DateOnly? Start(DateOnly from, RentalCycle cycle, int number) => cycle switch
    {
        _ when number == 0 => from,
        RentalCycle.Weekly => from.AddDays(number * WeekDays),
        RentalCycle.Monthly => from.AddMonths(number),
        _ => null,
    };

    /// <summary>What of <paramref name="section"/> is not in <paramref name="billed"/>, which is in its order.</summary>
    private static IEnumerable<RentalPeriod> Open(RentalPeriod section, List<RentalPeriod> billed)
    {
        var from = section.From;
        foreach (var done in billed.Where(b => b.Touches(section)))
        {
            if (done.From > from)
            {
                yield return new RentalPeriod(from, done.From.AddDays(-1));
            }

            from = done.To >= from ? done.To.AddDays(1) : from;
        }

        if (from <= section.To)
        {
            yield return section with { From = from };
        }
    }

    // ------------------------------------------------------------------------------------------------------------- the states

    /// <summary>The states that can follow <paramref name="status"/>. A contract is given up only before anything was handed out.</summary>
    public static IReadOnlyList<RentalStatus> NextStatuses(RentalStatus status) => status switch
    {
        RentalStatus.Draft => [RentalStatus.Reserved, RentalStatus.Cancelled],
        RentalStatus.Reserved => [RentalStatus.Out, RentalStatus.Cancelled],
        RentalStatus.Out => [RentalStatus.Returned],
        RentalStatus.Returned => [RentalStatus.Closed],
        _ => [],
    };

    /// <summary>Whether <paramref name="to"/> can follow <paramref name="from"/>.</summary>
    public static bool CanFollow(RentalStatus from, RentalStatus to) => NextStatuses(from).Contains(to);

    /// <summary>Whether a contract holds units: only such a one takes something from what is free.</summary>
    public static bool Holds(RentalStatus status) => status is RentalStatus.Reserved or RentalStatus.Out;

    /// <summary>Whether the rent of a contract can be billed: something was handed out.</summary>
    public static bool IsBillable(RentalStatus status) => status is RentalStatus.Out or RentalStatus.Returned;

    // ------------------------------------------------------------------------------------------------------------- checks

    /// <summary>What is wrong with a line; null when nothing is.</summary>
    public static RentalLineProblem? Check(int quantity, RentalPeriod period)
    {
        if (quantity is < 1 or > MaxQuantity)
        {
            return RentalLineProblem.Quantity;
        }

        if (period.To < period.From || period.From < FirstDay || period.To > LastDay)
        {
            return RentalLineProblem.Period;
        }

        return period.Days > MaxDays ? RentalLineProblem.Length : null;
    }

    /// <summary>Whether <paramref name="price"/> can be a price or a deposit: not negative, not too high, whole cents.</summary>
    public static bool IsPrice(decimal price) => price is >= 0m and <= MaxPrice && decimal.Round(price, 2) == price;

    // ------------------------------------------------------------------------------------------------------------- the deposit

    /// <summary>What the firm still holds: received, less what was given back and what it kept.</summary>
    public static decimal Held(IEnumerable<(RentalDepositKind Kind, decimal Amount)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries.Sum(e => e.Kind == RentalDepositKind.Received ? e.Amount : -e.Amount);
    }
}
