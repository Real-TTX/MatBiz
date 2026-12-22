namespace MatBiz.Domain.Staff;

/// <summary>What an absence over whole days is (E-13). Stored and sent as text.</summary>
public enum AbsenceKind
{
    /// <summary>Vacation: counts against the yearly entitlement, needs an approval.</summary>
    Vacation = 0,

    /// <summary>Sick leave: approved at once. A health datum: only the person and those who may read the staff see it.</summary>
    Sick = 1,

    /// <summary>Anything else (a training, a special leave): needs an approval, does not count against the entitlement.</summary>
    Other = 2,
}

/// <summary>Where an absence stands. Stored and sent as text.</summary>
public enum AbsenceStatus
{
    /// <summary>Asked for, not decided yet.</summary>
    Requested = 0,

    /// <summary>Approved (sick leave at once).</summary>
    Approved = 1,

    /// <summary>Refused: counts nowhere.</summary>
    Rejected = 2,

    /// <summary>Taken back by the person (or the staff office) before it began: counts nowhere.</summary>
    Withdrawn = 3,
}

/// <summary>An absence as the rules see it: kind, status, first and last day (both included) and the working days it was stored with.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Status">The status.</param>
/// <param name="From">The first day.</param>
/// <param name="To">The last day.</param>
/// <param name="Days">The working days of the whole span, as stored when it was asked for.</param>
public sealed record AbsenceSpan(AbsenceKind Kind, AbsenceStatus Status, DateOnly From, DateOnly To, decimal Days);

/// <summary>The figures of a person in a year (E-13): vacation and hours.</summary>
/// <param name="Year">The year.</param>
/// <param name="Entitlement">The vacation days of the year (the person's yearly vacation days).</param>
/// <param name="VacationTaken">Approved vacation days in the year (past and planned).</param>
/// <param name="VacationRequested">Vacation days asked for and not decided yet.</param>
/// <param name="SickDays">Days of sick leave in the year.</param>
/// <param name="WorkedHours">Hours worked in the year (up to today).</param>
/// <param name="TargetHours">The hours the person owed from the entry (or the first of January) up to today (or the exit, or the end of the year).</param>
public sealed record StaffYear(int Year, int Entitlement, decimal VacationTaken, decimal VacationRequested, decimal SickDays, decimal WorkedHours, decimal TargetHours)
{
    /// <summary>What is still free: entitlement minus taken minus requested.</summary>
    public decimal VacationLeft => Entitlement - VacationTaken - VacationRequested;

    /// <summary>The balance of hours: worked minus target.</summary>
    public decimal Balance => WorkedHours - TargetHours;
}

/// <summary>
/// The pure rules of the staff module (E-13, port of generation 2's <c>HrService</c>): hours of a piece of working time, the default break, the
/// working days of a span by the person's weekly pattern without the company's holidays, and the figures of a year. No clock: "today" is an
/// argument.
/// </summary>
public static class StaffRules
{
    /// <summary>The working days of a week when nobody says otherwise: Monday to Friday.</summary>
    public static IReadOnlyList<DayOfWeek> DefaultWorkdays { get; } =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    /// <summary>The default pattern as text: <c>Mon,Tue,Wed,Thu,Fri</c>.</summary>
    public const string DefaultWorkdaysText = "Mon,Tue,Wed,Thu,Fri";

    /// <summary>The most weekly hours of a person.</summary>
    public const decimal MaxWeeklyHours = 60m;

    /// <summary>The most vacation days of a year.</summary>
    public const int MaxVacationDays = 60;

    /// <summary>The most calendar days of one absence: a year. A longer one is a mistyped date.</summary>
    public const int MaxAbsenceDays = 366;

    /// <summary>The most calendar days of one sick leave: a year and a half.</summary>
    public const int MaxSickDays = 550;

    // the short names of the days in the stored text, Monday first
    private static readonly (DayOfWeek Day, string Name)[] DayNames =
    [
        (DayOfWeek.Monday, "Mon"), (DayOfWeek.Tuesday, "Tue"), (DayOfWeek.Wednesday, "Wed"), (DayOfWeek.Thursday, "Thu"),
        (DayOfWeek.Friday, "Fri"), (DayOfWeek.Saturday, "Sat"), (DayOfWeek.Sunday, "Sun"),
    ];

    /// <summary>The hours from <paramref name="start"/> to <paramref name="end"/> without the break: never negative, two decimals.</summary>
    public static decimal Hours(TimeOnly start, TimeOnly end, int breakMinutes) => Hours(start, end, breakMinutes, 0);

    /// <summary>
    /// The hours from <paramref name="start"/> to <paramref name="end"/> without the break, when the clocks were changed in between: never negative,
    /// two decimals.
    /// </summary>
    /// <param name="start">The local time of the start.</param>
    /// <param name="end">The local time of the end.</param>
    /// <param name="breakMinutes">The break.</param>
    /// <param name="clockShiftMinutes">By how much the clocks were put back in between: 60 in autumn, -60 in spring, else 0.</param>
    public static decimal Hours(TimeOnly start, TimeOnly end, int breakMinutes, int clockShiftMinutes)
    {
        var minutes = Minutes(start, end, clockShiftMinutes) - Math.Max(0, breakMinutes);
        return Math.Round((decimal)Math.Max(0, minutes) / 60m, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// The minutes that passed from <paramref name="start"/> to <paramref name="end"/> of one day, <paramref name="clockShiftMinutes"/> as in
    /// <see cref="Hours(TimeOnly, TimeOnly, int, int)"/>; never negative.
    /// </summary>
    public static double Minutes(TimeOnly start, TimeOnly end, int clockShiftMinutes = 0) =>
        Math.Max(0, (end.ToTimeSpan() - start.ToTimeSpan()).TotalMinutes + clockShiftMinutes);

    /// <summary>
    /// The break suggested after <paramref name="minutes"/> of work (generation 2's <c>LegalBreak</c>): 45 minutes above nine hours, 30 above
    /// six, else none. Only a suggestion when clocking out, no check.
    /// </summary>
    public static int DefaultBreak(double minutes) => minutes > 9 * 60 ? 45 : minutes > 6 * 60 ? 30 : 0;

    /// <summary>
    /// The working days from <paramref name="from"/> to <paramref name="to"/> (both included) by the weekly pattern <paramref name="workdays"/>
    /// (Monday to Friday without one), without the days of <paramref name="holidays"/>; 0 when the span is empty.
    /// </summary>
    public static int WorkingDays(DateOnly from, DateOnly to, IReadOnlyCollection<DayOfWeek>? workdays = null, IReadOnlyCollection<DateOnly>? holidays = null)
    {
        var pattern = workdays ?? DefaultWorkdays;
        var days = 0;
        for (var number = from.DayNumber; number <= to.DayNumber; number++)
        {
            var d = DateOnly.FromDayNumber(number);
            if (pattern.Contains(d.DayOfWeek) && (holidays is null || !holidays.Contains(d)))
            {
                days++;
            }
        }

        return days;
    }

    /// <summary>The weekly pattern of a text (<c>Mon,Tue,Wed</c>, any order and case); false for an unknown day or none at all.</summary>
    public static bool TryParseWorkdays(string? text, out IReadOnlyList<DayOfWeek> workdays)
    {
        var found = new HashSet<DayOfWeek>();
        foreach (var part in (text ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var match = DayNames.Where(n => string.Equals(n.Name, part, StringComparison.OrdinalIgnoreCase)).Select(n => (DayOfWeek?)n.Day).FirstOrDefault();
            if (match is null)
            {
                workdays = [];
                return false;
            }

            found.Add(match.Value);
        }

        workdays = [.. DayNames.Where(n => found.Contains(n.Day)).Select(n => n.Day)];
        return workdays.Count > 0;
    }

    /// <summary>The weekly pattern of a stored text; Monday to Friday for one that cannot be read.</summary>
    public static IReadOnlyList<DayOfWeek> ParseWorkdays(string? text) => TryParseWorkdays(text, out var days) ? days : DefaultWorkdays;

    /// <summary>The weekly pattern as the stored text, Monday first (<c>Mon,Tue,Wed,Thu,Fri</c>).</summary>
    public static string FormatWorkdays(IEnumerable<DayOfWeek> workdays)
    {
        ArgumentNullException.ThrowIfNull(workdays);
        var set = workdays.ToHashSet();
        return string.Join(',', DayNames.Where(n => set.Contains(n.Day)).Select(n => n.Name));
    }

    /// <summary>The short name of a day in the stored text (<c>Mon</c>).</summary>
    public static string NameOf(DayOfWeek day) => DayNames.First(n => n.Day == day).Name;

    /// <summary>
    /// The working days of <paramref name="absence"/> that fall into <paramref name="from"/> to <paramref name="to"/>: its stored days when it lies
    /// inside completely, else counted anew for the part inside.
    /// </summary>
    public static decimal DaysWithin(AbsenceSpan absence, DateOnly from, DateOnly to, IReadOnlyCollection<DayOfWeek> workdays, IReadOnlyCollection<DateOnly> holidays)
    {
        ArgumentNullException.ThrowIfNull(absence);
        if (absence.To < from || absence.From > to)
        {
            return 0;
        }

        if (absence.From >= from && absence.To <= to)
        {
            return absence.Days;
        }

        return WorkingDays(absence.From < from ? from : absence.From, absence.To > to ? to : absence.To, workdays, holidays);
    }

    /// <summary>
    /// The figures of a person in <paramref name="year"/>: vacation taken (approved) and requested and the sick days of the year (a span across the
    /// turn of the year counts with its days in it); the target hours from the entry (or the first of January) to <paramref name="today"/> (or the
    /// exit, or the thirty-first of December), working days by the pattern without holidays and without approved absences, each worth the weekly
    /// hours divided by the days of the pattern; the hours worked as given. The target counts the days of an absence as it counts every other day,
    /// with today's holidays and pattern: a holiday entered after the vacation was approved is free once, not twice.
    /// </summary>
    /// <param name="year">The year.</param>
    /// <param name="today">Today, in the company's time zone.</param>
    /// <param name="vacationDays">The yearly vacation days of the person.</param>
    /// <param name="weeklyHours">The weekly hours.</param>
    /// <param name="workdays">The weekly pattern.</param>
    /// <param name="entry">The entry; null for always.</param>
    /// <param name="exit">The exit; null for none.</param>
    /// <param name="holidays">The company's holidays.</param>
    /// <param name="absences">The person's absences (every status; only requested and approved ones count).</param>
    /// <param name="workedHours">The hours worked in the year up to today.</param>
    public static StaffYear YearSummary(
        int year,
        DateOnly today,
        int vacationDays,
        decimal weeklyHours,
        IReadOnlyCollection<DayOfWeek> workdays,
        DateOnly? entry,
        DateOnly? exit,
        IReadOnlyCollection<DateOnly> holidays,
        IEnumerable<AbsenceSpan> absences,
        decimal workedHours)
    {
        ArgumentNullException.ThrowIfNull(workdays);
        ArgumentNullException.ThrowIfNull(holidays);
        ArgumentNullException.ThrowIfNull(absences);
        var first = new DateOnly(year, 1, 1);
        var last = new DateOnly(year, 12, 31);
        var list = absences.ToList();

        decimal Sum(AbsenceKind kind, AbsenceStatus status, DateOnly from, DateOnly to) =>
            list.Where(a => a.Kind == kind && a.Status == status).Sum(a => DaysWithin(a, from, to, workdays, holidays));

        var start = entry is { } e && e > first ? e : first;
        var until = last;
        if (today < until)
        {
            until = today;
        }

        if (exit is { } x && x < until)
        {
            until = x;
        }

        var target = 0m;
        if (until >= start && workdays.Count > 0)
        {
            var days = WorkingDays(start, until, workdays, holidays)
                       - list.Where(a => a.Status == AbsenceStatus.Approved).Sum(a => WorkingDays(a.From > start ? a.From : start, a.To < until ? a.To : until, workdays, holidays));
            target = Math.Round(Math.Max(0, days) * weeklyHours / workdays.Count, 2, MidpointRounding.AwayFromZero);
        }

        return new StaffYear(
            year,
            vacationDays,
            Sum(AbsenceKind.Vacation, AbsenceStatus.Approved, first, last),
            Sum(AbsenceKind.Vacation, AbsenceStatus.Requested, first, last),
            Sum(AbsenceKind.Sick, AbsenceStatus.Approved, first, last),
            Math.Round(workedHours, 2, MidpointRounding.AwayFromZero),
            target);
    }

    /// <summary>Whether two spans of days share a day (both ends included).</summary>
    public static bool Overlaps(DateOnly fromA, DateOnly toA, DateOnly fromB, DateOnly toB) => fromA <= toB && toA >= fromB;
}
