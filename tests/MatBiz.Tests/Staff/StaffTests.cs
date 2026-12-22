using MatBiz.Contracts;
using MatBiz.Contracts.Staff;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Todos;
using MatBiz.Staff.Business;
using MatBiz.Staff.Data;
using MatBiz.Tests.Notifications;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Personnel;

/// <summary>
/// The rules of the module "Personal" against PostgreSQL (from generation 2's <c>HrTests</c>): one employee per account, clocking in once,
/// absences over working days, vacation never beyond what is free, nobody approves their own request.
/// </summary>
[Collection(AppCollection.Name)]
public sealed class StaffTests(BizFactory app)
{
    [DatabaseFact]
    public async Task Clocking_and_absences_follow_the_rules()
    {
        var company = await app.CompanyAsync("Personal A");
        var (erik, erikActor) = await app.PersonAsync(company);

        var employeeId = await app.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var employees = sp.GetRequiredService<EmployeeService>();
            var employee = await employees.CreateAsync(new EmployeeInput { FirstName = "Erik", LastName = "Einstempler", PersonId = erik.PersonId, VacationDays = 3 });
            Assert.Equal("M-0001", employee.PersonnelNumber);
            var again = await Assert.ThrowsAsync<BizException>(() => employees.CreateAsync(new EmployeeInput { LastName = "Doppelt", PersonId = erik.PersonId }));
            Assert.Equal(("person_taken", nameof(EmployeeInput.PersonId)), (again.Code, again.Field));
            return employee.Id;
        });

        var vacationId = await app.AsAsync(erikActor, async sp =>
        {
            var times = sp.GetRequiredService<WorkTimeService>();
            Assert.True((await times.ClockInAsync()).ClockedIn);
            Assert.Equal("already_in", (await Assert.ThrowsAsync<BizException>(() => times.ClockInAsync())).Code);
            await times.ClockOutAsync(0);

            // three vacation days: Monday to Wednesday fit, two more do not; sick leave is approved at once
            var absences = sp.GetRequiredService<AbsenceService>();
            var monday = new DateOnly(2026, 11, 2);
            var vacation = await absences.RequestAsync(null, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = monday, ToDate = monday.AddDays(2), Note = "Herbst" });
            Assert.Equal((3m, AbsenceStatus.Requested), (vacation.Days, vacation.Status));
            var tooMuch = await Assert.ThrowsAsync<BizException>(() => absences.RequestAsync(null, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = monday.AddDays(7), ToDate = monday.AddDays(8) }));
            Assert.Equal("not_enough_vacation", tooMuch.Code);
            var overlap = await Assert.ThrowsAsync<BizException>(() => absences.RequestAsync(null, new AbsenceInput { Kind = AbsenceKind.Sick, FromDate = monday.AddDays(1), ToDate = monday.AddDays(1) }));
            Assert.Equal("overlap", overlap.Code);
            var weekend = await Assert.ThrowsAsync<BizException>(() => absences.RequestAsync(null, new AbsenceInput { Kind = AbsenceKind.Other, FromDate = monday.AddDays(5), ToDate = monday.AddDays(6) }));
            Assert.Equal("no_working_day", weekend.Code);
            var sick = await absences.RequestAsync(null, new AbsenceInput { Kind = AbsenceKind.Sick, FromDate = monday.AddDays(14), ToDate = monday.AddDays(15) });
            Assert.Equal(AbsenceStatus.Approved, sick.Status);
            return vacation.Id;
        });

        // not oneself, not even with every right
        var ownBoss = TestActors.Admin(company.Id) with { PersonId = erik.PersonId };
        var own = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(ownBoss, sp => sp.GetRequiredService<AbsenceService>().DecideAsync(vacationId, approve: true)));
        Assert.Equal("own_request", own.Code);

        await app.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var decided = await sp.GetRequiredService<AbsenceService>().DecideAsync(vacationId, approve: true);
            Assert.Equal(AbsenceStatus.Approved, decided.Status);
            var year = await sp.GetRequiredService<EmployeeService>().YearAsync(employeeId, 2026);
            Assert.Equal(0m, year.VacationLeft);
            Assert.Equal(2m, year.SickDays);
            Assert.Equal(3m, year.VacationTaken);
        });
    }

    [DatabaseFact]
    public async Task Two_clock_ins_at_once_leave_one_open_session()
    {
        var company = await app.CompanyAsync("Personal Stempel");
        var (person, actor) = await app.PersonAsync(company);
        var employee = await app.EmployeeAsync(company, "Gleichzeitig", person.PersonId);

        async Task<string?> ClockInAsync()
        {
            try
            {
                await app.AsAsync(actor, sp => sp.GetRequiredService<WorkTimeService>().ClockInAsync());
                return null;
            }
            catch (BizException ex)
            {
                return ex.Code;
            }
        }

        var results = await Task.WhenAll(ClockInAsync(), ClockInAsync());

        Assert.Single(results, r => r is null);
        Assert.Single(results, r => r == "already_in");
        var open = await app.AsAsync(TestActors.System(company.Id), sp =>
            sp.GetRequiredService<StaffDbContext>().WorkSession.CountAsync(s => s.Employee.AppId == employee.Id && s.End == null));
        Assert.Equal(1, open);
    }

    [DatabaseFact]
    public async Task A_forgotten_session_ends_at_midnight_and_corrections_stand_in_the_history()
    {
        var company = await app.CompanyAsync("Personal Vergessen");
        var (person, actor) = await app.PersonAsync(company);
        var employee = await app.EmployeeAsync(company, "Vergessen", person.PersonId);

        await app.AsAsync(actor, sp => sp.GetRequiredService<WorkTimeService>().ClockInAsync());
        app.Clock.Advance(TimeSpan.FromDays(1));
        var closed = await app.AsAsync(actor, sp => sp.GetRequiredService<WorkTimeService>().ClockOutAsync());
        Assert.Equal(WorkTimeService.EndOfDay, closed.End);

        // a time in the future is refused; a correction by the staff office stands with old and new value in the history of the employee
        var tomorrow = await app.AsAsync(actor, sp => sp.GetRequiredService<EmployeeService>().TodayAsync());
        var future = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(actor, sp => sp.GetRequiredService<WorkTimeService>().AddSessionAsync(
            new WorkSessionInput { WorkDate = tomorrow.AddDays(1), Start = new TimeOnly(8, 0), End = new TimeOnly(9, 0) })));
        Assert.Equal("in_future", future.Code);
        var corrected = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<WorkTimeService>().UpdateSessionAsync(
            closed.Id,
            new WorkSessionInput { WorkDate = closed.WorkDate, Start = closed.Start, End = new TimeOnly(17, 0), BreakMinutes = 30 },
            closed.Revision));
        Assert.Equal(new TimeOnly(17, 0), corrected.End);
        var history = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<MatBiz.Kernel.Audit.AuditTrail>()
            .HistoryAsync(new Contracts.Records.RecordRef("staff.employee", employee.Id)));
        Assert.Contains(history.Items, e => e.Changes.Any(c => c.Field == "End" && c.Old?.StartsWith("23:59", StringComparison.Ordinal) == true
                                                              && c.New?.StartsWith("17:00", StringComparison.Ordinal) == true));
    }

    [DatabaseFact]
    public async Task A_sick_leave_with_a_mistyped_end_is_refused_and_the_office_can_take_one_back()
    {
        var company = await app.CompanyAsync("Personal Tippfehler");
        var (person, actor) = await app.PersonAsync(company);
        await app.EmployeeAsync(company, "Tippfehler", person.PersonId);
        var today = await app.AsAsync(actor, sp => sp.GetRequiredService<EmployeeService>().TodayAsync());
        Task<AbsenceDto> ReportAsync(AbsenceKind kind, DateOnly to) => app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            null, new AbsenceInput { Kind = kind, FromDate = today, ToDate = to }));

        foreach (var (kind, to) in new[]
                 {
                     (AbsenceKind.Sick, new DateOnly(2062, 1, 14)), (AbsenceKind.Sick, DateOnly.MaxValue), (AbsenceKind.Other, DateOnly.MaxValue),
                     (AbsenceKind.Vacation, today.AddDays(StaffRules.MaxAbsenceDays)), (AbsenceKind.Sick, today.AddDays(StaffRules.MaxSickDays)),
                 })
        {
            var refused = await Assert.ThrowsAsync<BizException>(() => ReportAsync(kind, to));
            Assert.Equal(("span_too_long", nameof(AbsenceInput.ToDate)), (refused.Code, refused.Field));
        }

        // the longest sick leave is taken; a week keeps the test away from a weekend
        var sick = await ReportAsync(AbsenceKind.Sick, today.AddDays(StaffRules.MaxSickDays - 1));
        Assert.Equal(AbsenceStatus.Approved, sick.Status);

        // it has begun: the person cannot take it back any more, the staff office can, and the days are free again
        var own = await app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().GetAsync(sick.Id));
        Assert.DoesNotContain("withdraw", own!.Actions);
        Assert.Equal("already_begun", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().WithdrawAsync(sick.Id)))).Code);
        var office = TestActors.Admin(company.Id);
        var seen = await app.AsAsync(office, sp => sp.GetRequiredService<AbsenceService>().GetAsync(sick.Id));
        Assert.Contains("withdraw", seen!.Actions);
        var withdrawn = await app.AsAsync(office, sp => sp.GetRequiredService<AbsenceService>().WithdrawAsync(sick.Id));
        Assert.Equal(AbsenceStatus.Withdrawn, withdrawn.Status);
        Assert.Equal(AbsenceStatus.Approved, (await ReportAsync(AbsenceKind.Sick, today.AddDays(7))).Status);
    }

    [DatabaseFact]
    public async Task Two_requests_at_once_leave_one_absence()
    {
        var company = await app.CompanyAsync("Personal Doppelantrag");
        var monday = new DateOnly(2026, 11, 2);

        // (often enough to meet the moment between the check and the save)
        for (var round = 0; round < 5; round++)
        {
            var (person, actor) = await app.PersonAsync(company);
            var employee = await app.EmployeeAsync(company, "Doppelantrag", person.PersonId, vacationDays: 5);
            Task<string?> RequestAsync() => CodeOfAsync(() => app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
                null, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = monday, ToDate = monday.AddDays(4) })));

            var results = await Task.WhenAll(RequestAsync(), RequestAsync());

            Assert.Equal(["overlap", null], results.OrderByDescending(r => r, StringComparer.Ordinal));
            var stored = await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<StaffDbContext>().Absence.CountAsync(a => a.Employee.AppId == employee.Id));
            Assert.Equal(1, stored);
        }
    }

    [DatabaseFact]
    public async Task An_approval_checks_the_entitlement_again()
    {
        var company = await app.CompanyAsync("Personal Anspruch");
        var (person, actor) = await app.PersonAsync(company);
        var employee = await app.EmployeeAsync(company, "Anspruch", person.PersonId, vacationDays: 5);
        var monday = new DateOnly(2026, 11, 2);
        var request = await app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            null, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = monday, ToDate = monday.AddDays(4) }));
        var admin = TestActors.Admin(company.Id);
        Task<EmployeeDto> EntitleAsync(int days) => app.AsAsync(admin, sp => sp.GetRequiredService<EmployeeService>().SaveAsync(
            employee.Id, new EmployeeInput { FirstName = "Test", LastName = "Anspruch", PersonId = person.PersonId, VacationDays = days, WeeklyHours = 40 }, null));
        Task<AbsenceDto> DecideAsync(Guid id, bool approve) => app.AsAsync(admin, sp => sp.GetRequiredService<AbsenceService>().DecideAsync(id, approve));

        await EntitleAsync(3);
        Assert.Equal("not_enough_vacation", await CodeOfAsync(() => DecideAsync(request.Id, approve: true)));
        var waiting = await app.AsAsync(admin, sp => sp.GetRequiredService<AbsenceService>().GetAsync(request.Id));
        Assert.Equal(AbsenceStatus.Requested, waiting!.Status);

        // the request itself does not count against it; rejecting needs no days
        await EntitleAsync(5);
        Assert.Equal(AbsenceStatus.Approved, (await DecideAsync(request.Id, approve: true)).Status);
        await EntitleAsync(6);
        var more = await app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            null, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = monday.AddDays(7), ToDate = monday.AddDays(7) }));
        await EntitleAsync(5);
        Assert.Equal(AbsenceStatus.Rejected, (await DecideAsync(more.Id, approve: false)).Status);
    }

    [DatabaseFact]
    public async Task Deleting_an_employee_ends_the_open_requests()
    {
        var company = await app.CompanyAsync("Personal Austritt");
        var (person, actor) = await app.PersonAsync(company);
        var employee = await app.EmployeeAsync(company, "Austritt", person.PersonId);
        var admin = TestActors.Admin(company.Id);
        var monday = new DateOnly(2026, 11, 2);
        var request = await app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            null, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = monday, ToDate = monday }));
        await app.DispatchAsync();
        Assert.Equal((1, "1"), await WaitingAsync());

        await app.AsAsync(admin, sp => sp.GetRequiredService<EmployeeService>().DeleteAsync(employee.Id));
        await app.DispatchAsync();

        Assert.Equal((0, null), await WaitingAsync());
        var key = StaffAbsenceHandler.RequestKey(request.Id);
        var done = await app.AsAsync(admin, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(TodoState.Done)));
        Assert.Contains(done.Items, t => t.Key == key);
        var open = await app.AsAsync(admin, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery(TodoState.Open)));
        Assert.DoesNotContain(open.Items, t => t.Key == key);

        // the row keeps its employee and says what became of it
        var row = await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<StaffDbContext>().Absence.AsNoTracking().SingleAsync(a => a.AppId == request.Id));
        Assert.Equal(AbsenceStatus.Withdrawn, row.Status);
        Assert.NotEqual(0, row.EmployeeId);

        Task<(int, string?)> WaitingAsync() => app.AsAsync(admin, async sp =>
            (await sp.GetRequiredService<AbsenceService>().OpenCountAsync(), (await new StaffApprovalBadge(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<StaffDbContext>()).GetAsync(default))?.Text));
    }

    [DatabaseFact]
    public async Task Clocking_over_the_change_of_the_clock_counts_the_real_hours()
    {
        // an app of its own: its clock goes to the night of 25 October 2026, in which 03:00 becomes 02:00
        await using var own = new BizFactory();
        var company = await own.CompanyAsync("Personal Zeitumstellung");
        var (night, nightActor) = await own.PersonAsync(company);
        var (late, lateActor) = await own.PersonAsync(company);
        var nightEmployee = await own.EmployeeAsync(company, "Nacht", night.PersonId);
        var lateEmployee = await own.EmployeeAsync(company, "Spaet", late.PersonId);
        void At(int day, int hour, int minute) => own.Clock.SetUtcNow(new DateTimeOffset(2026, 10, day, hour, minute, 0, TimeSpan.Zero));
        Task<T> TimesAsync<T>(BizActor actor, Func<WorkTimeService, Task<T>> action) => own.AsAsync(actor, sp => action(sp.GetRequiredService<WorkTimeService>()));

        At(24, 23, 0);
        await TimesAsync(nightActor, t => t.ClockInAsync());
        At(25, 0, 50);
        await TimesAsync(lateActor, t => t.ClockInAsync());
        At(25, 1, 10);
        var twenty = await TimesAsync(lateActor, t => t.ClockOutAsync(0));
        Assert.Equal((new TimeOnly(2, 50), new TimeOnly(2, 10), 0.33m), (twenty.Start, twenty.End, twenty.Hours));

        // an open piece counts them too: 02:30 for the second time is two and a half hours after 01:00
        At(25, 1, 30);
        var running = Assert.Single(await TimesAsync(nightActor, t => t.SessionsAsync(nightEmployee.Id, new DateOnly(2026, 10, 25), new DateOnly(2026, 10, 25))));
        Assert.Equal(2.5m, running.Hours);
        At(25, 5, 0);
        var whole = await TimesAsync(nightActor, t => t.ClockOutAsync(0));
        Assert.Equal((new TimeOnly(1, 0), new TimeOnly(6, 0), 6m), (whole.Start, whole.End, whole.Hours));

        // the year counts the same, a changed note leaves the hours, and times entered by hand count them as well
        var admin = TestActors.Admin(company.Id);
        Assert.Equal(6m, (await own.AsAsync(admin, sp => sp.GetRequiredService<EmployeeService>().YearAsync(nightEmployee.Id, 2026))).WorkedHours);
        var noted = await TimesAsync(admin, t => t.UpdateSessionAsync(
            twenty.Id, new WorkSessionInput { WorkDate = twenty.WorkDate, Start = twenty.Start, End = twenty.End!.Value, BreakMinutes = 0, Note = "Inventur" }, twenty.Revision));
        Assert.Equal((0.33m, "Inventur"), (noted.Hours, noted.Note));
        var entered = await TimesAsync(admin, t => t.AddSessionAsync(
            new WorkSessionInput { EmployeeId = lateEmployee.Id, WorkDate = new DateOnly(2026, 10, 25), Start = new TimeOnly(0, 0), End = new TimeOnly(1, 0), BreakMinutes = 0 }));
        Assert.Equal(1m, entered.Hours);
        var over = await TimesAsync(admin, t => t.UpdateSessionAsync(
            entered.Id, new WorkSessionInput { WorkDate = entered.WorkDate, Start = new TimeOnly(1, 0), End = new TimeOnly(4, 0), BreakMinutes = 0 }, entered.Revision));
        Assert.Equal(4m, over.Hours);
    }

    /// <summary>The code <paramref name="action"/> is refused with; null when it succeeds.</summary>
    private static async Task<string?> CodeOfAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (BizException ex)
        {
            return ex.Code;
        }
    }
}
