namespace MatBiz.Domain.Projects;

/// <summary>
/// What a stopwatch counted (E-05): the time that really passed, also over midnight and over a change of the clocks, in quarters of an hour and on the days it belongs to.
/// </summary>
public static class TimerRules
{
    /// <summary>The longest time a stopwatch is believed: one that runs longer was forgotten, and a person says how many hours it were.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromHours(16);

    /// <summary>Whether a stopwatch that runs from <paramref name="start"/> to <paramref name="end"/> was forgotten.</summary>
    public static bool IsForgotten(DateTimeOffset start, DateTimeOffset end) => end - start > Longest;

    /// <summary>
    /// The hours from <paramref name="start"/> to <paramref name="end"/> on each day of <paramref name="zone"/>. The whole time is rounded to the nearest quarter of an hour, at least one; the
    /// days add up to it, so midnight neither adds nor takes a quarter. A day without a quarter is left out.
    /// </summary>
    public static IReadOnlyList<(DateOnly Day, decimal Hours)> Split(DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var first = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, zone).DateTime);
        if (Quarters(end - start) == 0)
        {
            return [(first, 0.25m)];
        }

        var days = new List<(DateOnly, decimal)>();
        var counted = 0L;
        for (var day = first; ; day = day.AddDays(1))
        {
            var next = StartOf(day.AddDays(1), zone);
            var until = Quarters((next < end ? next : end) - start);
            if (until > counted)
            {
                days.Add((day, (until - counted) / 4m));
                counted = until;
            }

            if (next >= end)
            {
                return days;
            }
        }
    }

    /// <summary>The nearest number of quarters; half a quarter counts.</summary>
    private static long Quarters(TimeSpan time) => time <= TimeSpan.Zero ? 0 : (long)Math.Round(time.TotalMinutes / 15d, MidpointRounding.AwayFromZero);

    /// <summary>The moment <paramref name="day"/> begins in <paramref name="zone"/>, also where the clocks change at midnight.</summary>
    private static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(15);
        }

        return new DateTimeOffset(local, zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local));
    }
}
