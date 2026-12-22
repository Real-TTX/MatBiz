namespace MatBiz.Staff.Business;

/// <summary>
/// One moment on the clock of the company, and how far the clocks were changed between two times of a day: a piece of working time keeps local
/// times, so the night the clocks are put back (25 October 2026: 03:00 becomes 02:00) needs the hour that shows in neither of them.
/// </summary>
/// <param name="utcNow">The moment.</param>
/// <param name="zone">The time zone of the company.</param>
internal sealed class StaffClock(DateTimeOffset utcNow, TimeZoneInfo zone)
{
    /// <summary>Where a piece of working time forgotten from an earlier day ends.</summary>
    public static readonly TimeOnly EndOfDay = new(23, 59);

    /// <summary>The moment as local time.</summary>
    public DateTime Now { get; } = TimeZoneInfo.ConvertTime(utcNow, zone).DateTime;

    /// <summary>The local day.</summary>
    public DateOnly Today => DateOnly.FromDateTime(Now);

    /// <summary>The local time, to the minute.</summary>
    public TimeOnly Minute => new(Now.Hour, Now.Minute);

    /// <summary>
    /// Where a piece of working time ends and by how many minutes the clocks were put back in it: as stored, or for an open one now on its day and
    /// 23:59 on an earlier one. An open piece was made by clocking in, so <paramref name="createdUtc"/> is the moment it began.
    /// </summary>
    public (TimeOnly End, int ClockShiftMinutes) EndOf(DateOnly workDate, TimeOnly? end, int clockShiftMinutes, DateTime createdUtc)
    {
        if (end is { } stored)
        {
            return (stored, clockShiftMinutes);
        }

        var began = zone.GetUtcOffset(DateTime.SpecifyKind(createdUtc, DateTimeKind.Utc));
        return workDate < Today
            ? (EndOfDay, Shift(began, OffsetAt(workDate, EndOfDay)))
            : (Minute, Shift(began, zone.GetUtcOffset(utcNow)));
    }

    /// <summary>By how many minutes the clocks were put back between two local times of a day; a time that comes twice counts as the second one.</summary>
    public int ShiftBetween(DateOnly day, TimeOnly start, TimeOnly end) => Shift(OffsetAt(day, start), OffsetAt(day, end));

    private TimeSpan OffsetAt(DateOnly day, TimeOnly time) => zone.GetUtcOffset(day.ToDateTime(time, DateTimeKind.Unspecified));

    private static int Shift(TimeSpan before, TimeSpan after) => (int)(before - after).TotalMinutes;
}
