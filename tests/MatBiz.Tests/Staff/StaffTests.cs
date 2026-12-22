using MatBiz.Contracts;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Hosting;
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
}
