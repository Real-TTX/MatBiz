using System.Text.Json;
using MatBiz.Domain.Staff;

namespace MatBiz.Contracts.Staff;

// The module "Personal" (id staff, E-13): employees with weekly hours and vacation, working time (clocking in and out, entered afterwards),
// absences over whole days (vacation, sick leave, other) with approval, the company's holidays and the figures of a year. Sick leave is a
// health datum: the kind and the note of an absence reach only the person and those who may read the staff (staff.read); events,
// notifications, tasks and the tile say "absent" and never why.

/// <summary>An employee as pages and the API see it.</summary>
/// <param name="Id">The id of the employee (its <c>AppId</c>).</param>
/// <param name="PersonnelNumber">The personnel number (<c>M-0001</c>), given by the server.</param>
/// <param name="FirstName">The first name.</param>
/// <param name="LastName">The last name.</param>
/// <param name="Name">First and last name.</param>
/// <param name="PersonId">The account the person clocks in with (<c>BizActor.PersonId</c>); null for none.</param>
/// <param name="Email">The address.</param>
/// <param name="Position">The position.</param>
/// <param name="Department">The department.</param>
/// <param name="EntryDate">The entry; null for unknown.</param>
/// <param name="ExitDate">The exit; null for none.</param>
/// <param name="WeeklyHours">The hours of a week (0 to 60).</param>
/// <param name="Workdays">The working days of a week (<c>Mon,Tue,Wed,Thu,Fri</c>).</param>
/// <param name="VacationDays">The vacation days of a year (0 to 60).</param>
/// <param name="Revision">The revision: give it back when changing or deleting.</param>
public sealed record EmployeeDto(
    Guid Id,
    string PersonnelNumber,
    string FirstName,
    string LastName,
    string Name,
    long? PersonId,
    string? Email,
    string? Position,
    string? Department,
    DateOnly? EntryDate,
    DateOnly? ExitDate,
    decimal WeeklyHours,
    string Workdays,
    int VacationDays,
    long Revision)
{
    /// <summary>The name of the account (<see cref="PersonId"/>); null without one or when it is no member of the company any more.</summary>
    public string? PersonName { get; init; }

    /// <summary>Whether the person works here today (no exit, or an exit from today on).</summary>
    public bool IsActive { get; init; }

    /// <summary>The custom fields of the kind <c>staff.employee</c>; null without values.</summary>
    public JsonElement? CustomFields { get; init; }

    /// <summary>When the employee was created (UTC).</summary>
    public DateTime Created { get; init; }

    /// <summary>When the employee last changed (UTC).</summary>
    public DateTime Updated { get; init; }
}

/// <summary>What makes an employee: to create one (the server gives the personnel number), to change one, and the revision to delete one.</summary>
public sealed record EmployeeInput
{
    /// <summary>The id a client chose for a new employee; null lets the server choose. Ignored when changing.</summary>
    public Guid? Id { get; init; }

    /// <summary>The first name (at most 100 characters).</summary>
    public string? FirstName { get; init; }

    /// <summary>The last name (required, at most 100 characters).</summary>
    public string? LastName { get; init; }

    /// <summary>The account the person clocks in with: a member of the company, of no other employee; null for none.</summary>
    public long? PersonId { get; init; }

    /// <summary>The address.</summary>
    public string? Email { get; init; }

    /// <summary>The position.</summary>
    public string? Position { get; init; }

    /// <summary>The department.</summary>
    public string? Department { get; init; }

    /// <summary>The entry.</summary>
    public DateOnly? EntryDate { get; init; }

    /// <summary>The exit (not before the entry).</summary>
    public DateOnly? ExitDate { get; init; }

    /// <summary>The weekly hours (0 to 60); null takes the setting <c>staff.defaultWeeklyHours</c>.</summary>
    public decimal? WeeklyHours { get; init; }

    /// <summary>The working days (<c>Mon,Tue,Wed,Thu,Fri</c>); null or empty for Monday to Friday.</summary>
    public string? Workdays { get; init; }

    /// <summary>The vacation days of a year (0 to 60); null takes the setting <c>staff.defaultVacationDays</c>.</summary>
    public int? VacationDays { get; init; }

    /// <summary>The custom fields (<c>{"key": value}</c>); a field that is left out keeps its value.</summary>
    public JsonElement? CustomFields { get; init; }

    /// <summary>The revision the client saw (<c>PUT</c> and <c>DELETE</c>).</summary>
    public long? Revision { get; init; }
}

/// <summary>Which employees: a search in name, number, position and department, and whether only those who work here today.</summary>
/// <param name="Search">Part of the name, the number, the position or the department; null for all.</param>
/// <param name="ActiveOnly">Only those without an exit before today.</param>
public sealed record EmployeeQuery(string? Search = null, bool ActiveOnly = false);

/// <summary>A piece of working time.</summary>
/// <param name="Id">The id.</param>
/// <param name="EmployeeId">The employee.</param>
/// <param name="WorkDate">The day.</param>
/// <param name="Start">When the person came.</param>
/// <param name="End">When the person went; null while still at work.</param>
/// <param name="BreakMinutes">The break in minutes.</param>
/// <param name="Hours">The hours without the break (up to now while open).</param>
/// <param name="Note">A note.</param>
/// <param name="Revision">The revision.</param>
public sealed record WorkSessionDto(
    Guid Id,
    Guid EmployeeId,
    DateOnly WorkDate,
    TimeOnly Start,
    TimeOnly? End,
    int BreakMinutes,
    decimal Hours,
    string? Note,
    long Revision);

/// <summary>A piece of working time entered afterwards or corrected: the end after the start, the day not in the future.</summary>
public sealed record WorkSessionInput
{
    /// <summary>The id a client chose for a new piece; null lets the server choose. Ignored when changing.</summary>
    public Guid? Id { get; init; }

    /// <summary>The employee; null for the one who acts. Ignored when changing.</summary>
    public Guid? EmployeeId { get; init; }

    /// <summary>The day.</summary>
    public DateOnly WorkDate { get; init; }

    /// <summary>When the person came.</summary>
    public TimeOnly Start { get; init; }

    /// <summary>When the person went.</summary>
    public TimeOnly End { get; init; }

    /// <summary>The break in minutes; null takes the default break (with the setting <c>staff.autoBreak</c>, else none).</summary>
    public int? BreakMinutes { get; init; }

    /// <summary>A note (at most 300 characters).</summary>
    public string? Note { get; init; }

    /// <summary>The revision the client saw (<c>PUT</c> and <c>DELETE</c>).</summary>
    public long? Revision { get; init; }
}

/// <summary>Whether the one who acts is at work now.</summary>
/// <param name="EmployeeId">The employee of the one who acts; null when the account belongs to none.</param>
/// <param name="EmployeeName">Its name.</param>
/// <param name="ClockedIn">Whether a piece of working time is open.</param>
/// <param name="SessionId">The open piece.</param>
/// <param name="WorkDate">Its day.</param>
/// <param name="Since">When it began.</param>
/// <param name="SuggestedBreak">The break that clocking out now takes when none is given (minutes).</param>
public sealed record ClockStateDto(
    Guid? EmployeeId,
    string? EmployeeName,
    bool ClockedIn,
    Guid? SessionId,
    DateOnly? WorkDate,
    TimeOnly? Since,
    int SuggestedBreak);

/// <summary>
/// An absence over whole days. <see cref="Kind"/> and <see cref="Note"/> are there only for the person and for those who may read the staff
/// (an approver sees the kind of an open request): else they are null, and the revision is 0 (it would give sick leave away).
/// </summary>
/// <param name="Id">The id.</param>
/// <param name="EmployeeId">The employee.</param>
/// <param name="EmployeeName">Its name.</param>
/// <param name="Kind">Vacation, sick leave or other; null when the one who asks may not know it.</param>
/// <param name="FromDate">The first day.</param>
/// <param name="ToDate">The last day.</param>
/// <param name="Days">The working days in it.</param>
/// <param name="Status">Requested, approved, rejected or withdrawn.</param>
/// <param name="Note">The note; null for none or when the one who asks may not know it.</param>
/// <param name="Revision">The revision.</param>
public sealed record AbsenceDto(
    Guid Id,
    Guid EmployeeId,
    string EmployeeName,
    AbsenceKind? Kind,
    DateOnly FromDate,
    DateOnly ToDate,
    decimal Days,
    AbsenceStatus Status,
    string? Note,
    long Revision)
{
    /// <summary>Who decided (the name); null for nobody yet, for sick leave or when the one who asks may not know the kind.</summary>
    public string? DecidedBy { get; init; }

    /// <summary>When it was decided (UTC); null for nobody yet or when the one who asks may not know the kind.</summary>
    public DateTime? DecidedDate { get; init; }

    /// <summary>The word of the one who decided; null for none or when the one who asks may not know it.</summary>
    public string? DecisionNote { get; init; }

    /// <summary>What the one who asks may do with it now: <c>approve</c>, <c>reject</c>, <c>withdraw</c>.</summary>
    public IReadOnlyList<string> Actions { get; init; } = [];

    /// <summary>When it was asked for (UTC).</summary>
    public DateTime Created { get; init; }
}

/// <summary>An absence asked for (or sick leave reported).</summary>
public sealed record AbsenceInput
{
    /// <summary>The id a client chose; null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The employee; null for the one who acts.</summary>
    public Guid? EmployeeId { get; init; }

    /// <summary>Vacation, sick leave or other.</summary>
    public AbsenceKind Kind { get; init; }

    /// <summary>The first day.</summary>
    public DateOnly FromDate { get; init; }

    /// <summary>The last day.</summary>
    public DateOnly ToDate { get; init; }

    /// <summary>A note (at most 300 characters).</summary>
    public string? Note { get; init; }
}

/// <summary>The decision about a request.</summary>
/// <param name="Approve">True approves, false rejects.</param>
/// <param name="Note">A word to the person (at most 300 characters), kept as the note of the decision.</param>
public sealed record AbsenceDecisionInput(bool Approve, string? Note = null);

/// <summary>Which absences: one employee, one status, one year, some days.</summary>
/// <param name="EmployeeId">The employee; null for all the one who asks may see.</param>
/// <param name="Status">The status; null for all.</param>
/// <param name="Year">Only those that touch this year; null for all.</param>
/// <param name="From">Only those that end on this day or later; null for all.</param>
/// <param name="To">Only those that begin on this day or before; null for all.</param>
public sealed record AbsenceQuery(Guid? EmployeeId = null, AbsenceStatus? Status = null, int? Year = null, DateOnly? From = null, DateOnly? To = null);

/// <summary>The figures of an employee in a year.</summary>
/// <param name="EmployeeId">The employee.</param>
/// <param name="EmployeeName">Its name.</param>
/// <param name="Year">The year.</param>
/// <param name="Entitlement">The vacation days of the year.</param>
/// <param name="VacationTaken">Approved vacation days.</param>
/// <param name="VacationRequested">Vacation days asked for and not decided.</param>
/// <param name="VacationLeft">What is free: entitlement minus taken minus requested.</param>
/// <param name="SickDays">Days of sick leave.</param>
/// <param name="WorkedHours">Hours worked up to today.</param>
/// <param name="TargetHours">Hours owed from the entry up to today.</param>
/// <param name="Balance">Worked minus target.</param>
public sealed record YearSummaryDto(
    Guid EmployeeId,
    string EmployeeName,
    int Year,
    int Entitlement,
    decimal VacationTaken,
    decimal VacationRequested,
    decimal VacationLeft,
    decimal SickDays,
    decimal WorkedHours,
    decimal TargetHours,
    decimal Balance);

/// <summary>A holiday of the company: no working day for anybody.</summary>
/// <param name="Id">The id.</param>
/// <param name="Date">The day.</param>
/// <param name="Name">Its name.</param>
/// <param name="Revision">The revision.</param>
public sealed record HolidayDto(Guid Id, DateOnly Date, string Name, long Revision);

/// <summary>A holiday to add or to rename.</summary>
public sealed record HolidayInput
{
    /// <summary>The id a client chose for a new one; with the id of one that exists it is renamed.</summary>
    public Guid? Id { get; init; }

    /// <summary>The day (one holiday per day).</summary>
    public DateOnly Date { get; init; }

    /// <summary>Its name (at most 100 characters).</summary>
    public string? Name { get; init; }
}

/// <summary>The absences of a month as a table of employees and days.</summary>
/// <param name="Year">The year.</param>
/// <param name="Month">The month (1 to 12).</param>
/// <param name="Days">Every day of the month.</param>
/// <param name="Holidays">The holidays of the month.</param>
/// <param name="Rows">One row per employee who works in the month.</param>
public sealed record AbsenceCalendarDto(int Year, int Month, IReadOnlyList<DateOnly> Days, IReadOnlyList<HolidayDto> Holidays, IReadOnlyList<AbsenceCalendarRowDto> Rows);

/// <summary>An employee in the calendar with the days they are absent.</summary>
/// <param name="EmployeeId">The employee.</param>
/// <param name="Name">Its name.</param>
/// <param name="Cells">The absent days of the month (requested and approved).</param>
public sealed record AbsenceCalendarRowDto(Guid EmployeeId, string Name, IReadOnlyList<AbsenceCalendarCellDto> Cells);

/// <summary>A day an employee is absent.</summary>
/// <param name="Date">The day.</param>
/// <param name="Kind">The kind; null when the one who asks may not know it.</param>
/// <param name="Status">Requested or approved.</param>
/// <param name="AbsenceId">The absence.</param>
public sealed record AbsenceCalendarCellDto(DateOnly Date, AbsenceKind? Kind, AbsenceStatus Status, Guid AbsenceId);

/// <summary>What <c>GET staff/me</c> answers: the employee of the one who acts, whether it is at work, its year.</summary>
/// <param name="Employee">The employee; null when the account belongs to none.</param>
/// <param name="Clock">Whether it is at work.</param>
/// <param name="Year">The figures of this year; null without an employee.</param>
public sealed record StaffMeDto(EmployeeDto? Employee, ClockStateDto Clock, YearSummaryDto? Year);

/// <summary>
/// The payload of <c>staff.absence.requested</c> and <c>staff.absence.decided</c> (version 1): who, when, how many days and the status – never the
/// kind or the note (sick leave is a health datum).
/// </summary>
/// <param name="Id">The absence.</param>
/// <param name="EmployeeId">The employee.</param>
/// <param name="Name">The name of the employee.</param>
/// <param name="PersonId">The account of the employee; null for none.</param>
/// <param name="FromDate">The first day.</param>
/// <param name="ToDate">The last day.</param>
/// <param name="Days">The working days.</param>
/// <param name="Status">Requested, approved, rejected or withdrawn.</param>
public sealed record AbsenceEvent(Guid Id, Guid EmployeeId, string Name, long? PersonId, DateOnly FromDate, DateOnly ToDate, decimal Days, AbsenceStatus Status);

/// <summary>The payload of <c>staff.employee.created</c> and <c>staff.employee.left</c> (version 1).</summary>
/// <param name="Id">The employee.</param>
/// <param name="PersonnelNumber">The personnel number.</param>
/// <param name="Name">The name.</param>
/// <param name="EntryDate">The entry.</param>
/// <param name="ExitDate">The exit.</param>
public sealed record EmployeeEvent(Guid Id, string PersonnelNumber, string Name, DateOnly? EntryDate, DateOnly? ExitDate);

/// <summary>The body of <c>POST staff/clock/out</c>.</summary>
/// <param name="BreakMinutes">The break in minutes; null takes the default break.</param>
public sealed record ClockOutInput(int? BreakMinutes = null);

/// <summary>The body of a <c>DELETE</c> of the staff module: the revision the client saw.</summary>
/// <param name="Revision">The revision; null checks nothing.</param>
public sealed record StaffRevisionInput(long? Revision = null);

/// <summary>The body of <c>POST staff/holidays/copy</c>.</summary>
/// <param name="From">The year to copy from.</param>
/// <param name="To">The year to copy to.</param>
public sealed record HolidayCopyInput(int From, int To);

/// <summary>What <c>POST staff/holidays/copy</c> answers.</summary>
/// <param name="Added">How many holidays were added.</param>
public sealed record HolidayCopyResultDto(int Added);
