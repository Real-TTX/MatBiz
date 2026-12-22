using MatBiz.Contracts.Records;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;

namespace MatBiz.Staff.Models;

/// <summary>
/// An employee of a company (table <c>staff.Employee</c>, record type <c>staff.employee</c>): the contract figures (weekly hours, working days,
/// vacation days) and, optionally, the account the person clocks in with (<see cref="PersonId"/>, the id of the account as in K-03, no foreign key).
/// </summary>
internal sealed class Employee : CompanyEntity, IHasCustomValues
{
    /// <summary>The longest personnel number.</summary>
    public const int NumberLength = 20;

    /// <summary>The longest first or last name.</summary>
    public const int NameLength = 100;

    /// <summary>The longest address.</summary>
    public const int EmailLength = 200;

    /// <summary>The longest position or department.</summary>
    public const int TextLength = 100;

    /// <summary>The longest weekly pattern (<c>Mon,Tue,Wed,Thu,Fri,Sat,Sun</c>).</summary>
    public const int WorkdaysLength = 40;

    public string PersonnelNumber { get; set; } = string.Empty;

    public string FirstName { get; set; } = string.Empty;

    public string LastName { get; set; } = string.Empty;

    /// <summary>The account of the person; null for none.</summary>
    public long? PersonId { get; set; }

    public string? Email { get; set; }

    public string? Position { get; set; }

    public string? Department { get; set; }

    public DateOnly? EntryDate { get; set; }

    public DateOnly? ExitDate { get; set; }

    public decimal WeeklyHours { get; set; } = 40m;

    /// <summary>The working days of a week as text (<c>Mon,Tue,Wed,Thu,Fri</c>).</summary>
    public string Workdays { get; set; } = StaffRules.DefaultWorkdaysText;

    public int VacationDays { get; set; } = 30;

    public string? CustomValues { get; set; }

    /// <summary>First and last name.</summary>
    public string FullName => $"{FirstName} {LastName}".Trim();
}

/// <summary>
/// A piece of working time (table <c>staff.WorkSession</c>): when somebody came, when they went, how long the break was. Its changes stand in the
/// history of its employee (K-14) with the old and the new value, but the note: it can say why somebody was away.
/// </summary>
internal sealed class WorkSession : CompanyEntity, IAuditChild
{
    /// <summary>The longest note.</summary>
    public const int NoteLength = 300;

    public long EmployeeId { get; set; }

    public Employee Employee { get; set; } = null!;

    public DateOnly WorkDate { get; set; }

    public TimeOnly Start { get; set; }

    /// <summary>Null while the person is still at work.</summary>
    public TimeOnly? End { get; set; }

    public int BreakMinutes { get; set; }

    /// <summary>
    /// By how much the clocks were put back between <see cref="Start"/> and <see cref="End"/>, both local times: 60 in the night of October, -60
    /// in the one of March, else 0.
    /// </summary>
    [NoAudit]
    public int ClockShiftMinutes { get; set; }

    [NoAudit]
    public string? Note { get; set; }

    public RecordRef AuditRoot => new(StaffNames.EmployeeType, Employee.AppId);
}

/// <summary>
/// An absence over whole days (table <c>staff.Absence</c>, record type <c>staff.absence</c>). The kind can be a health datum: neither it nor a note
/// goes to the audit log, and what gives it away (sick leave is approved the moment it is reported) shows there only with <c>staff.read</c>.
/// </summary>
internal sealed class Absence : CompanyEntity
{
    /// <summary>The longest note.</summary>
    public const int NoteLength = 300;

    public long EmployeeId { get; set; }

    public Employee Employee { get; set; } = null!;

    [NoAudit]
    public AbsenceKind Kind { get; set; }

    public DateOnly FromDate { get; set; }

    public DateOnly ToDate { get; set; }

    /// <summary>The working days in the span when it was asked for.</summary>
    public decimal Days { get; set; }

    [AuditRight(StaffModule.Read)]
    public AbsenceStatus Status { get; set; }

    /// <summary>The note of the request (and the word of the decision after it).</summary>
    [NoAudit]
    public string? Note { get; set; }

    /// <summary>The word of the one who decided to the person.</summary>
    [NoAudit]
    public string? DecisionNote { get; set; }

    /// <summary>The person who decided; null for nobody yet or the system.</summary>
    public long? DecidedById { get; set; }

    /// <summary>When it was decided (UTC).</summary>
    [AuditRight(StaffModule.Read)]
    public DateTime? DecidedDate { get; set; }
}

/// <summary>A holiday of a company (table <c>staff.Holiday</c>): one per day.</summary>
internal sealed class Holiday : CompanyEntity
{
    /// <summary>The longest name.</summary>
    public const int NameLength = 100;

    public DateOnly Date { get; set; }

    public string Name { get; set; } = string.Empty;
}

/// <summary>The names the module's data shares with its business layer.</summary>
internal static class StaffNames
{
    /// <summary>The kind of record of an employee.</summary>
    public const string EmployeeType = "staff.employee";

    /// <summary>The kind of record of an absence.</summary>
    public const string AbsenceType = "staff.absence";
}
