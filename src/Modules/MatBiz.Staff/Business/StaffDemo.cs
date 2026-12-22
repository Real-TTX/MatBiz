using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Modules;

namespace MatBiz.Staff.Business;

/// <summary>
/// The demo data of the staff module for Klangwerk: the module on, four employees (the test account is the managing director's), the
/// holidays of the year with a fixed date, some working time of the last days, an approved vacation, an open request and a sick leave. Through
/// the module's services as the system of the company; an employee that exists (by name) is left as it is, and with it its absences.
/// </summary>
public sealed class StaffDemo(ModuleSwitchService modules, EmployeeService employees, WorkTimeService times, AbsenceService absences, HolidayService holidays) : IDemoData
{
    /// <summary>The key the test account's person id is remembered under (<c>AccountDemo</c> of the host).</summary>
    public const string AdminKey = "account.admin";

    /// <summary>The key the managing director is remembered under.</summary>
    public const string DirectorKey = "staff.director";

    public int Order => 700;

    public string Key => "staff";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await modules.EnableAsync(ModuleIds.Staff, withRequirements: true, ct);

        var today = context.Today;
        var year = today.Year;
        foreach (var (month, day, name) in new[]
                 {
                     (1, 1, "Neujahr"), (5, 1, "Tag der Arbeit"), (10, 3, "Tag der Deutschen Einheit"), (10, 31, "Reformationstag"),
                     (12, 25, "1. Weihnachtstag"), (12, 26, "2. Weihnachtstag"),
                 })
        {
            var date = new DateOnly(year, month, day);
            if ((await holidays.ListAsync(year, ct)).All(h => h.Date != date))
            {
                await holidays.SaveAsync(new HolidayInput { Date = date, Name = name }, ct);
            }
        }

        var existing = await employees.ListAsync(new EmployeeQuery(), ct);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));

        var director = await EnsureAsync(existing, new EmployeeInput
        {
            FirstName = "Jonas",
            LastName = "Petersen",
            PersonId = context.Find(AdminKey),
            Email = "jonas.petersen@klangwerk.example",
            Position = "Gesch\u00e4ftsf\u00fchrung",
            Department = "Verwaltung",
            EntryDate = new DateOnly(2019, 3, 1),
            WeeklyHours = 40,
            VacationDays = 30,
        }, ct);
        context.Remember(DirectorKey, director.Employee.Id);

        var mia = await EnsureAsync(existing, new EmployeeInput
        {
            FirstName = "Mia",
            LastName = "Schr\u00f6der",
            Email = "mia.schroeder@klangwerk.example",
            Position = "Beratung",
            Department = "Verkauf",
            EntryDate = new DateOnly(2021, 8, 1),
            WeeklyHours = 32,
            Workdays = "Mon,Tue,Wed,Thu",
            VacationDays = 24,
        }, ct);

        var tim = await EnsureAsync(existing, new EmployeeInput
        {
            FirstName = "Tim",
            LastName = "Krause",
            Email = "tim.krause@klangwerk.example",
            Position = "Servicetechnik",
            Department = "Werkstatt",
            EntryDate = new DateOnly(2022, 2, 1),
            WeeklyHours = 40,
            VacationDays = 30,
        }, ct);

        var aylin = await EnsureAsync(existing, new EmployeeInput
        {
            FirstName = "Aylin",
            LastName = "Demir",
            Email = "aylin.demir@klangwerk.example",
            Position = "Lager und Versand",
            Department = "Lager",
            EntryDate = new DateOnly(2024, 4, 15),
            WeeklyHours = 20,
            Workdays = "Mon,Wed,Fri",
            VacationDays = 15,
        }, ct);

        // the working time of the last working days of the director and the technician
        foreach (var (employee, start, end) in new[] { (director, new TimeOnly(8, 0), new TimeOnly(16, 30)), (tim, new TimeOnly(7, 30), new TimeOnly(16, 0)) })
        {
            if (!employee.IsNew)
            {
                continue;
            }

            for (var day = today.AddDays(-7); day < today; day = day.AddDays(1))
            {
                if (StaffRules.DefaultWorkdays.Contains(day.DayOfWeek))
                {
                    await times.AddSessionAsync(new WorkSessionInput { EmployeeId = employee.Employee.Id, WorkDate = day, Start = start, End = end }, ct);
                }
            }
        }

        // an approved vacation in four weeks, an open request in six, a sick leave of last week
        await TryAsync(mia, () => AbsenceAsync(mia, AbsenceKind.Vacation, monday.AddDays(28), monday.AddDays(32), decide: true, ct), ct);
        await TryAsync(tim, () => AbsenceAsync(tim, AbsenceKind.Vacation, monday.AddDays(42), monday.AddDays(44), decide: false, ct), ct);
        await TryAsync(aylin, () => AbsenceAsync(aylin, AbsenceKind.Sick, monday.AddDays(-7), monday.AddDays(-5), decide: false, ct), ct);
    }

    private async Task<Seeded> EnsureAsync(IReadOnlyList<EmployeeDto> existing, EmployeeInput input, CancellationToken ct)
    {
        var found = existing.FirstOrDefault(e => e.FirstName == input.FirstName && e.LastName == input.LastName);
        return found is not null ? new Seeded(found, false) : new Seeded(await employees.CreateAsync(input, ct: ct), true);
    }

    private async Task AbsenceAsync(Seeded employee, AbsenceKind kind, DateOnly from, DateOnly to, bool decide, CancellationToken ct)
    {
        var absence = await absences.RequestAsync(employee.Employee.Id, new AbsenceInput { Kind = kind, FromDate = from, ToDate = to }, ct);
        if (decide)
        {
            await absences.DecideAsync(absence.Id, approve: true, ct: ct);
        }
    }

    // a span the rules refuse on this day (a holiday, the end of a year) is left out: the demo goes on
    private static async Task TryAsync(Seeded employee, Func<Task> seed, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!employee.IsNew)
        {
            return;
        }

        try
        {
            await seed();
        }
        catch (Contracts.BizException)
        {
        }
    }

    private sealed record Seeded(EmployeeDto Employee, bool IsNew);
}
