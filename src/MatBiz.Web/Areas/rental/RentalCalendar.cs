using MatBiz.Contracts.Rental;

namespace MatBiz.Web.Areas.Rental;

/// <summary>What the calendar draws: the days as columns, every unit with as many lanes as contracts overlap.</summary>
/// <param name="Days">The days, in their order.</param>
/// <param name="Units">The units.</param>
public sealed record RentalCalendar(IReadOnlyList<DateOnly> Days, IReadOnlyList<RentalCalendar.UnitRow> Units)
{
    /// <summary>A unit with its lanes, one at least.</summary>
    public sealed record UnitRow(UnitAvailabilityDto Unit, IReadOnlyList<IReadOnlyList<Part>> Lanes);

    /// <summary>A part of a lane: a contract over <paramref name="Span"/> days, or one free day.</summary>
    /// <param name="Day">Its first day that is shown.</param>
    /// <param name="Span">The days it covers.</param>
    /// <param name="Use">The contract; null for a free day.</param>
    /// <param name="IsBefore">Whether it began before the first day that is shown.</param>
    /// <param name="IsAfter">Whether it goes on after the last one.</param>
    public sealed record Part(DateOnly Day, int Span, UnitUseDto? Use, bool IsBefore, bool IsAfter);

    /// <summary>The calendar of <paramref name="free"/>.</summary>
    public static RentalCalendar Of(AvailabilityDto free)
    {
        ArgumentNullException.ThrowIfNull(free);
        List<DateOnly> days = [.. Enumerable.Range(0, free.ToDate.DayNumber - free.FromDate.DayNumber + 1).Select(free.FromDate.AddDays)];
        return new RentalCalendar(days, [.. free.Units.Select(u => new UnitRow(u, Lanes(u, free.FromDate, free.ToDate, days)))]);
    }

    private static List<IReadOnlyList<Part>> Lanes(UnitAvailabilityDto unit, DateOnly from, DateOnly to, List<DateOnly> days)
    {
        // the first lane that is free takes the next contract
        var lanes = new List<List<UnitUseDto>>();
        foreach (var use in unit.Uses.OrderBy(u => u.FromDate).ThenBy(u => u.ToDate))
        {
            if (lanes.Find(l => l[^1].ToDate < use.FromDate) is { } lane)
            {
                lane.Add(use);
            }
            else
            {
                lanes.Add([use]);
            }
        }

        return lanes.Count == 0 ? [Fill([], from, to, days)] : [.. lanes.Select(l => Fill(l, from, to, days))];
    }

    private static IReadOnlyList<Part> Fill(List<UnitUseDto> uses, DateOnly from, DateOnly to, List<DateOnly> days)
    {
        var parts = new List<Part>();
        var day = from;
        foreach (var use in uses)
        {
            var (first, last) = (use.FromDate < from ? from : use.FromDate, use.ToDate > to ? to : use.ToDate);
            parts.AddRange(days.Where(d => d >= day && d < first).Select(d => new Part(d, 1, null, false, false)));
            parts.Add(new Part(first, last.DayNumber - first.DayNumber + 1, use, use.FromDate < from, use.ToDate > to));
            day = last.AddDays(1);
        }

        parts.AddRange(days.Where(d => d >= day).Select(d => new Part(d, 1, null, false, false)));
        return parts;
    }

    /// <summary>What is taken on <paramref name="day"/>, unit by unit.</summary>
    public IEnumerable<(UnitAvailabilityDto Unit, UnitUseDto Use)> On(DateOnly day) =>
        Units.SelectMany(u => u.Unit.Uses.Where(x => x.FromDate <= day && x.ToDate >= day).Select(x => (u.Unit, x)));
}
