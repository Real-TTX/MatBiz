namespace MatBiz.Domain.Projects;

/// <summary>Where a project stands.</summary>
public enum ProjectStatus
{
    /// <summary>It comes; hours can be booked already.</summary>
    Planned,

    /// <summary>It runs.</summary>
    Active,

    /// <summary>It waits: no hours are booked.</summary>
    OnHold,

    /// <summary>It is done: no hours are booked any more, open ones can still be billed.</summary>
    Completed,

    /// <summary>It was given up: no hours are booked any more, open ones can still be billed.</summary>
    Cancelled,
}

/// <summary>Why hours cannot be booked.</summary>
public enum TimeProblem
{
    /// <summary>Not a quarter of an hour, nothing, or more than a day has.</summary>
    Hours,

    /// <summary>The person has more than 24 hours on that day then.</summary>
    DayFull,

    /// <summary>The day is more than <see cref="ProjectRules.DaysAhead"/> days away.</summary>
    TooFarAhead,

    /// <summary>The day is before <see cref="ProjectRules.FirstDay"/>: a year nobody meant.</summary>
    TooLongAgo,
}

/// <summary>
/// The rules of projects (E-05, port of generation 2's <c>ProjectService</c>): which projects take hours, what a booking may be, how much of a budget is used and when it
/// is worth a warning.
/// </summary>
public static class ProjectRules
{
    /// <summary>The most hours of an entry, and of a person on a day.</summary>
    public const decimal HoursPerDay = 24m;

    /// <summary>How many days ahead hours can be booked.</summary>
    public const int DaysAhead = 7;

    /// <summary>The first day hours can be booked on.</summary>
    public static readonly DateOnly FirstDay = new(2000, 1, 1);

    /// <summary>Whether hours are booked on a project in <paramref name="status"/>: planned and active ones only.</summary>
    public static bool TakesHours(ProjectStatus status) => status is ProjectStatus.Planned or ProjectStatus.Active;

    /// <summary>Whether <paramref name="hours"/> is a number of whole quarters of an hour.</summary>
    public static bool IsQuarters(decimal hours) => hours * 4m == decimal.Truncate(hours * 4m);

    /// <summary>What is wrong with a booking; null when nothing is.</summary>
    /// <param name="hours">The hours of the entry.</param>
    /// <param name="day">The day they were worked.</param>
    /// <param name="today">Today in the company.</param>
    /// <param name="others">What the person has on that day already, without this entry.</param>
    public static TimeProblem? Check(decimal hours, DateOnly day, DateOnly today, decimal others)
    {
        if (hours <= 0m || hours > HoursPerDay || !IsQuarters(hours))
        {
            return TimeProblem.Hours;
        }

        if (day < FirstDay)
        {
            return TimeProblem.TooLongAgo;
        }

        if (day > today.AddDays(DaysAhead))
        {
            return TimeProblem.TooFarAhead;
        }

        return others + hours > HoursPerDay ? TimeProblem.DayFull : null;
    }

    /// <summary>What <paramref name="hours"/> are worth at <paramref name="rate"/>, rounded to cents; null without a rate.</summary>
    public static decimal? Value(decimal hours, decimal? rate) => rate is { } price ? Rounding.Commercial(hours * price) : null;

    /// <summary>
    /// How much of <paramref name="budget"/> is used, in whole percent; null without a budget. It is cut off, not rounded: 100 stands there only when the budget is used up.
    /// </summary>
    public static int? UsedPercent(decimal? used, decimal? budget) =>
        budget is > 0m && used is { } amount ? (int)Math.Min(int.MaxValue, decimal.Floor(amount * 100m / budget.Value)) : null;

    /// <summary>Whether <paramref name="used"/> is more than <paramref name="budget"/>; never without a budget.</summary>
    public static bool IsOver(decimal? used, decimal? budget) => budget is > 0m && used > budget;

    /// <summary>
    /// Whether people are told that a budget is nearly used: hours or money reached <paramref name="threshold"/> percent, and nobody was told at this threshold or a higher
    /// one before.
    /// </summary>
    /// <param name="hoursPercent">The hours used of the budget in percent; null without such a budget.</param>
    /// <param name="amountPercent">The money used of the budget in percent; null without such a budget.</param>
    /// <param name="threshold">From how many percent; 0 is never.</param>
    /// <param name="warnedAt">The threshold people were told at; null for never.</param>
    public static bool Warns(int? hoursPercent, int? amountPercent, int threshold, int? warnedAt) =>
        threshold > 0 && (warnedAt is not { } told || told < threshold) && (hoursPercent >= threshold || amountPercent >= threshold);
}
