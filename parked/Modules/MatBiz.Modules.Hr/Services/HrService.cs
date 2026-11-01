using System.Globalization;
using MatBiz.Modules.Hr.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Hr.Services;

public sealed record EmployeeInput
{
    public string FirstName { get; init; } = "";

    public string LastName { get; init; } = "";

    public long? UserId { get; init; }

    public string? Email { get; init; }

    public string? Position { get; init; }

    public string? Department { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public System.Text.Json.JsonElement? CustomFields { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }

    public DateOnly? EntryDate { get; init; }

    public DateOnly? ExitDate { get; init; }

    public decimal WeeklyHours { get; init; } = 40m;

    public int VacationDays { get; init; } = 30;
}

public sealed record AbsenceInput(AbsenceKind Kind, DateOnly FromDate, DateOnly ToDate, string? Note);

/// <summary>The payload of the absence events (version 1).</summary>
public sealed record AbsenceEventPayload(long Id, long EmployeeId, string EmployeeName, long? UserId, string Kind, string FromDate, string ToDate, decimal Days, string Status);

/// <summary>The figures of an employee in a year: vacation (entitlement, taken, planned, left) and hours (worked, target so far).</summary>
public sealed record EmployeeYear(int Year, int Entitlement, decimal VacationTaken, decimal VacationRequested, decimal SickDays, decimal WorkedHours, decimal TargetHours)
{
    public decimal VacationLeft => Entitlement - VacationTaken;

    public decimal Balance => WorkedHours - TargetHours;
}

/// <summary>
/// The rules of HR: one employee per user account; clocking in once at a time, the break by law when none is given (more than 6 hours: 30 minutes,
/// more than 9: 45); absences over whole working days, never overlapping, vacation never beyond what is left; sick leave needs no approval.
/// </summary>
public sealed class HrService(HrDbContext db, IPlatformContext platform, IUserDirectory users, TimeProvider clock, ICustomFields customFields)
{
    public DateOnly Today => Fmt.Today(clock);

    public TimeOnly Now => TimeOnly.FromDateTime(Fmt.Local(clock.GetUtcNow().UtcDateTime));

    public IQueryable<Employee> Employees() => db.Employee.AsNoTracking();

    public Task<Employee?> FindAsync(long id, CancellationToken ct = default) => db.Employee.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct);

    /// <summary>The employee record of the signed-in person, or null.</summary>
    public Task<Employee?> MeAsync(CancellationToken ct = default)
        => platform.UserId is { } me ? db.Employee.AsNoTracking().FirstOrDefaultAsync(e => e.UserId == me, ct) : Task.FromResult<Employee?>(null);

    public Task<List<WorkSession>> SessionsAsync(long employeeId, DateOnly from, DateOnly to, CancellationToken ct = default)
        => db.WorkSession.AsNoTracking().Where(s => s.EmployeeId == employeeId && s.WorkDate >= from && s.WorkDate <= to).OrderBy(s => s.WorkDate).ThenBy(s => s.Start).ToListAsync(ct);

    public IQueryable<Absence> Absences() => db.Absence.AsNoTracking().Include(a => a.Employee);

    public static decimal Hours(WorkSession s, TimeOnly now)
    {
        var end = s.End ?? now;
        var minutes = (end - s.Start).TotalMinutes - s.BreakMinutes;
        return Math.Round((decimal)Math.Max(0, minutes) / 60m, 2);
    }

    /// <summary>The break the law asks for after <paramref name="minutes"/> of work.</summary>
    public static int LegalBreak(double minutes) => minutes > 9 * 60 ? 45 : minutes > 6 * 60 ? 30 : 0;

    /// <summary>Monday to Friday between two dates (both included).</summary>
    public static int WorkingDays(DateOnly from, DateOnly to)
    {
        var days = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            days += d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 0 : 1;
        }

        return days;
    }

    // ------------------------------------------------------------------------------------------------ employees

    public async Task<(Employee? Employee, Dictionary<string, string> Errors)> SaveAsync(long? id, EmployeeInput input, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(input.LastName))
        {
            errors[nameof(EmployeeInput.LastName)] = "Bitte gib den Nachnamen ein.";
        }

        if (input.WeeklyHours is < 0 or > 60)
        {
            errors[nameof(EmployeeInput.WeeklyHours)] = "Die Wochenstunden liegen zwischen 0 und 60.";
        }

        if (input.VacationDays is < 0 or > 60)
        {
            errors[nameof(EmployeeInput.VacationDays)] = "Die Urlaubstage liegen zwischen 0 und 60.";
        }

        if (input.EntryDate is { } entry && input.ExitDate is { } exit && exit < entry)
        {
            errors[nameof(EmployeeInput.ExitDate)] = "Der Austritt liegt vor dem Eintritt.";
        }

        if (input.UserId is { } user)
        {
            if ((await users.MembersAsync(ct)).All(m => m.Id != user))
            {
                errors[nameof(EmployeeInput.UserId)] = "Diese Person arbeitet nicht in diesem Mandanten.";
            }
            else if (await db.Employee.AnyAsync(e => e.UserId == user && e.Id != id, ct))
            {
                errors[nameof(EmployeeInput.UserId)] = "Dieses Konto gehört schon einem anderen Mitarbeiter.";
            }
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        var employee = id is { } existing ? await db.Employee.FirstOrDefaultAsync(e => e.Id == existing, ct) : new Employee { PersonnelNumber = await NextNumberAsync(ct) };
        if (employee is null)
        {
            return (null, new Dictionary<string, string> { [string.Empty] = "Den Mitarbeiter gibt es nicht (mehr)." });
        }

        employee.FirstName = input.FirstName.Trim();
        employee.LastName = input.LastName.Trim();
        employee.UserId = input.UserId;
        employee.Email = Text(input.Email);
        employee.Position = Text(input.Position);
        employee.Department = Text(input.Department);
        var custom = await customFields.ValidateAsync(HrModule.Records.Employee, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), employee.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return (null, custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        employee.CustomValues = custom.Json;
        employee.EntryDate = input.EntryDate;
        employee.ExitDate = input.ExitDate;
        employee.WeeklyHours = input.WeeklyHours;
        employee.VacationDays = input.VacationDays;
        if (id is null)
        {
            db.Employee.Add(employee);
        }

        await db.SaveChangesAsync(ct);
        return (employee, errors);
    }

    // ------------------------------------------------------------------------------------------------ time

    public async Task<string?> ClockInAsync(CancellationToken ct = default)
    {
        if (await MeAsync(ct) is not { } me)
        {
            return "Für dein Konto gibt es keinen Mitarbeiter-Eintrag.";
        }

        if (await db.WorkSession.AnyAsync(s => s.EmployeeId == me.Id && s.End == null, ct))
        {
            return "Du bist schon eingestempelt.";
        }

        db.WorkSession.Add(new WorkSession { EmployeeId = me.Id, WorkDate = Today, Start = TruncateMinutes(Now) });
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Clocks out; without a break given, the legal break is taken.</summary>
    public async Task<string?> ClockOutAsync(int? breakMinutes, CancellationToken ct = default)
    {
        if (await MeAsync(ct) is not { } me)
        {
            return "Für dein Konto gibt es keinen Mitarbeiter-Eintrag.";
        }

        var open = await db.WorkSession.FirstOrDefaultAsync(s => s.EmployeeId == me.Id && s.End == null, ct);
        if (open is null)
        {
            return "Du bist nicht eingestempelt.";
        }

        var end = open.WorkDate < Today ? new TimeOnly(23, 59) : TruncateMinutes(Now);
        var minutes = (end - open.Start).TotalMinutes;
        open.End = end < open.Start ? open.Start : end;
        open.BreakMinutes = Math.Clamp(breakMinutes ?? LegalBreak(minutes), 0, (int)Math.Max(0, minutes));
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>A working time entered afterwards (own, or anybody's with the right to manage).</summary>
    public async Task<string?> AddSessionAsync(long employeeId, DateOnly date, TimeOnly start, TimeOnly end, int? breakMinutes, string? note, CancellationToken ct = default)
    {
        if (!await MayActForAsync(employeeId, ct))
        {
            return "Nur eigene Zeiten können erfasst werden.";
        }

        if (end <= start)
        {
            return "Das Ende liegt vor dem Beginn.";
        }

        if (date > Today)
        {
            return "Zeiten in der Zukunft werden nicht erfasst.";
        }

        var minutes = (end - start).TotalMinutes;
        db.WorkSession.Add(new WorkSession
        {
            EmployeeId = employeeId, WorkDate = date, Start = start, End = end, BreakMinutes = Math.Clamp(breakMinutes ?? LegalBreak(minutes), 0, (int)minutes), Note = Text(note),
        });
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ------------------------------------------------------------------------------------------------ absences

    public async Task<(Absence? Absence, string? Error)> RequestAbsenceAsync(long employeeId, AbsenceInput input, CancellationToken ct = default)
    {
        if (!await MayActForAsync(employeeId, ct))
        {
            return (null, "Abwesenheiten beantragt jeder für sich.");
        }

        if (input.ToDate < input.FromDate)
        {
            return (null, "Das Ende liegt vor dem Beginn.");
        }

        var days = WorkingDays(input.FromDate, input.ToDate);
        if (days == 0)
        {
            return (null, "In diesem Zeitraum liegt kein Arbeitstag.");
        }

        if (await db.Absence.AnyAsync(a => a.EmployeeId == employeeId && a.Status != AbsenceStatus.Rejected && a.FromDate <= input.ToDate && a.ToDate >= input.FromDate, ct))
        {
            return (null, "In diesem Zeitraum gibt es schon eine Abwesenheit.");
        }

        var employee = await db.Employee.AsNoTracking().FirstAsync(e => e.Id == employeeId, ct);
        if (input.Kind == AbsenceKind.Vacation)
        {
            var year = await YearAsync(employee, input.FromDate.Year, ct);
            if (days > year.VacationLeft - year.VacationRequested)
            {
                return (null, $"Es sind nur noch {Fmt.Number(year.VacationLeft - year.VacationRequested, 1)} Urlaubstage frei.");
            }
        }

        var absence = new Absence
        {
            EmployeeId = employeeId, Kind = input.Kind, FromDate = input.FromDate, ToDate = input.ToDate, Days = days, Note = Text(input.Note),
            Status = input.Kind == AbsenceKind.Sick ? AbsenceStatus.Approved : AbsenceStatus.Requested,
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Absence.Add(absence);
        await db.SaveChangesAsync(ct);
        db.Publish(absence.Status == AbsenceStatus.Requested ? HrModule.Events.AbsenceRequested : HrModule.Events.AbsenceDecided, 1, Payload(absence, employee));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (absence, null);
    }

    public async Task<string?> DecideAsync(long absenceId, bool approve, CancellationToken ct = default)
    {
        var absence = await db.Absence.Include(a => a.Employee).FirstOrDefaultAsync(a => a.Id == absenceId, ct);
        if (absence is null)
        {
            return "Den Antrag gibt es nicht (mehr).";
        }

        if (absence.Status != AbsenceStatus.Requested)
        {
            return "Über diesen Antrag ist schon entschieden.";
        }

        if (absence.Employee!.UserId is { } own && own == platform.UserId && !platform.IsAdmin)
        {
            return "Den eigenen Antrag genehmigt jemand anderes.";
        }

        absence.Status = approve ? AbsenceStatus.Approved : AbsenceStatus.Rejected;
        absence.DecidedByUserId = platform.UserId;
        db.Publish(HrModule.Events.AbsenceDecided, 1, Payload(absence, absence.Employee));
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<EmployeeYear> YearAsync(Employee e, int year, CancellationToken ct = default)
    {
        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);
        var absences = await db.Absence.AsNoTracking().Where(a => a.EmployeeId == e.Id && a.FromDate <= to && a.ToDate >= from && a.Status != AbsenceStatus.Rejected).ToListAsync(ct);
        var sessions = await SessionsAsync(e.Id, from, to, ct);
        var until = year == Today.Year ? Today : to;
        var start = e.EntryDate is { } entry && entry > from ? entry : from;
        var targetDays = until < start ? 0 : WorkingDays(start, until) - absences.Where(a => a.Status == AbsenceStatus.Approved)
            .Sum(a => WorkingDays(a.FromDate < start ? start : a.FromDate, a.ToDate > until ? until : a.ToDate) is var d and > 0 ? d : 0);
        return new EmployeeYear(year, e.VacationDays,
            absences.Where(a => a.Kind == AbsenceKind.Vacation && a.Status == AbsenceStatus.Approved).Sum(a => a.Days),
            absences.Where(a => a.Kind == AbsenceKind.Vacation && a.Status == AbsenceStatus.Requested).Sum(a => a.Days),
            absences.Where(a => a.Kind == AbsenceKind.Sick).Sum(a => a.Days),
            sessions.Sum(s => Hours(s, Now)), Math.Round(Math.Max(0, targetDays) * e.WeeklyHours / 5m, 2));
    }

    public static AbsenceEventPayload Payload(Absence a, Employee e)
        => new(a.Id, e.Id, e.FullName, e.UserId, a.Kind.ToString(), a.FromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            a.ToDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), a.Days, a.Status.ToString());

    private async Task<bool> MayActForAsync(long employeeId, CancellationToken ct)
        => platform.Has(HrModule.Permissions.Manage) || (platform.UserId is { } me && await db.Employee.AnyAsync(e => e.Id == employeeId && e.UserId == me, ct));

    private static TimeOnly TruncateMinutes(TimeOnly t) => new(t.Hour, t.Minute);

    private static string? Text(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private async Task<string> NextNumberAsync(CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO hr."NumberSequence" ("TenantId", "Name", "NextValue", "CreateDate", "UpdateDate")
            VALUES ({0}, 'employee', 1, now(), now())
            ON CONFLICT ("TenantId", "Name") DO NOTHING
            """, [tenant], ct);
        var values = await db.Database.SqlQueryRaw<long>(
            """
            UPDATE hr."NumberSequence" SET "NextValue" = "NextValue" + 1, "UpdateDate" = now()
            WHERE "TenantId" = {0} AND "Name" = 'employee'
            RETURNING "NextValue" - 1 AS "Value"
            """, tenant).ToListAsync(ct);
        return "M-" + values.Single().ToString(CultureInfo.InvariantCulture).PadLeft(4, '0');
    }
}

public static class Labels
{
    public static string Of(AbsenceKind kind) => kind switch
    {
        AbsenceKind.Vacation => "Urlaub",
        AbsenceKind.Sick => "Krank",
        _ => "Sonstiges",
    };

    public static string Of(AbsenceStatus status) => status switch
    {
        AbsenceStatus.Requested => "Beantragt",
        AbsenceStatus.Approved => "Genehmigt",
        _ => "Abgelehnt",
    };

    public static string Tone(AbsenceStatus status) => status switch
    {
        AbsenceStatus.Requested => "warn",
        AbsenceStatus.Approved => "ok",
        _ => "plain",
    };
}

/// <summary>The tile of the dashboard: who is absent today, how many requests wait.</summary>
public sealed class HrTile(HrDbContext db, TimeProvider clock) : IDashboardTile
{
    public string? Permission => HrModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var today = Fmt.Today(clock);
        var absent = await db.Absence.CountAsync(a => a.Status == AbsenceStatus.Approved && a.FromDate <= today && a.ToDate >= today, ct);
        var open = await db.Absence.CountAsync(a => a.Status == AbsenceStatus.Requested, ct);
        return new DashboardTileValue("Heute abwesend", Fmt.Integer(absent), open > 0 ? $"{Ui.Plural(open, "Antrag", "Anträge")} offen" : "keine offenen Anträge", "calendar",
            "/hr/Absences", open > 0 ? "warn" : null, Order: 40);
    }
}

/// <summary>The open requests at the menu entry, for those who decide them.</summary>
public sealed class ApprovalBadge(HrDbContext db, IPlatformContext platform) : IMenuBadge
{
    public string Href => "/hr/Absences";

    public async Task<NavBadge?> GetAsync(CancellationToken ct)
        => platform.Has(HrModule.Permissions.Approve) && await db.Absence.CountAsync(a => a.Status == AbsenceStatus.Requested, ct) is var n and > 0 ? NavBadge.Count(n, "warn", "offen") : null;
}
