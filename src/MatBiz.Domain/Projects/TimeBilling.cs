using MatBiz.Domain.Documents;

namespace MatBiz.Domain.Projects;

/// <summary>How the hours of a project become the lines of an invoice.</summary>
public enum TimeGrouping
{
    /// <summary>One line with all hours.</summary>
    Total,

    /// <summary>One line for each person.</summary>
    PerPerson,

    /// <summary>One line for each entry, with its day and what was done.</summary>
    PerEntry,
}

/// <summary>Hours that are billed.</summary>
/// <param name="PersonId">Who worked them.</param>
/// <param name="PersonName">The name of the person.</param>
/// <param name="Day">The day.</param>
/// <param name="Hours">The hours.</param>
/// <param name="Description">What was done.</param>
public sealed record BillableTime(long PersonId, string PersonName, DateOnly Day, decimal Hours, string? Description);

/// <summary>A line of the invoice for hours.</summary>
/// <param name="PersonName">The person, with <see cref="TimeGrouping.PerPerson"/>; null else.</param>
/// <param name="Day">The day, with <see cref="TimeGrouping.PerEntry"/>; null else.</param>
/// <param name="Description">What was done, with <see cref="TimeGrouping.PerEntry"/>; null else.</param>
/// <param name="Hours">The hours, the quantity of the line.</param>
/// <param name="UnitPrice">The price of an hour.</param>
/// <param name="Amount">The amount of the line, rounded as every line of a document.</param>
public sealed record BilledTime(string? PersonName, DateOnly? Day, string? Description, decimal Hours, decimal UnitPrice, decimal Amount);

/// <summary>
/// Makes the lines of an invoice from the hours of a project (E-05): one, one per person or one per entry. Every hour is in exactly one line, whatever the grouping. Each
/// line is rounded by itself, as a document does it, so the sums of the groupings can differ by cents with a rate that is not whole.
/// </summary>
public static class TimeBilling
{
    /// <summary>The lines for <paramref name="times"/> at <paramref name="rate"/>; none for no hours.</summary>
    public static IReadOnlyList<BilledTime> Lines(IEnumerable<BillableTime> times, TimeGrouping grouping, decimal rate)
    {
        ArgumentNullException.ThrowIfNull(times);
        var all = times.OrderBy(t => t.Day).ThenBy(t => t.PersonName, StringComparer.Ordinal).ThenBy(t => t.PersonId).ToList();
        if (all.Count == 0)
        {
            return [];
        }

        return grouping switch
        {
            TimeGrouping.PerEntry => [.. all.Select(t => Line(null, t.Day, t.Description, t.Hours, rate))],

            // two people can have the same name: they are two lines
            TimeGrouping.PerPerson =>
            [
                .. all.GroupBy(t => t.PersonId).Select(g => (g.Key, g.Last().PersonName, Hours: g.Sum(t => t.Hours)))
                    .OrderBy(g => g.PersonName, StringComparer.Ordinal).ThenBy(g => g.Key).Select(g => Line(g.PersonName, null, null, g.Hours, rate)),
            ],
            _ => [Line(null, null, null, all.Sum(t => t.Hours), rate)],
        };
    }

    /// <summary>The first and the last day of <paramref name="times"/>: the time of supply an invoice has to name. Null for no hours.</summary>
    public static (DateOnly From, DateOnly To)? Period(IReadOnlyCollection<BillableTime> times)
    {
        ArgumentNullException.ThrowIfNull(times);
        return times.Count == 0 ? null : (times.Min(t => t.Day), times.Max(t => t.Day));
    }

    private static BilledTime Line(string? person, DateOnly? day, string? description, decimal hours, decimal rate) =>
        new(person, day, description, hours, rate, DocumentMath.LineAmount(hours, rate));
}
