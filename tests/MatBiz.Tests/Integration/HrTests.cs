using MatBiz.Modules.Hr.Data;
using MatBiz.Modules.Hr.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Web.Services;
using MatBiz.Web.Services.Auth;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>HR against a real PostgreSQL: one employee per account, clocking in once, absences over working days, vacation never beyond what is left, no approving oneself.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class HrTests(AppFixture app)
{
    [Fact]
    public void Working_days_and_the_legal_break()
    {
        Assert.Equal(5, HrService.WorkingDays(new DateOnly(2026, 10, 12), new DateOnly(2026, 10, 18)));
        Assert.Equal(0, HrService.WorkingDays(new DateOnly(2026, 10, 17), new DateOnly(2026, 10, 18)));
        Assert.Equal(0, HrService.LegalBreak(6 * 60));
        Assert.Equal(30, HrService.LegalBreak(6 * 60 + 1));
        Assert.Equal(45, HrService.LegalBreak(9 * 60 + 1));
        Assert.Equal(7.5m, HrService.Hours(new WorkSession { Start = new TimeOnly(8, 0), End = new TimeOnly(16, 0), BreakMinutes = 30 }, default));
    }

    [DatabaseFact]
    public async Task Clocking_and_absences_follow_the_rules()
    {
        var tenant = await app.CreateTenantAsync("Personal A");
        var userId = await app.AsAdminInAsync(null, async sp =>
        {
            var user = await sp.GetRequiredService<UserService>().CreateAsync($"{Guid.NewGuid():N}@matbiz.test", "Erik Einstempler", PlatformRole.User, "Ein-Langes-Passwort-2026");
            await sp.GetRequiredService<TenantService>().SetTenantsAsync(user.Id, [tenant]);
            return user.Id;
        });

        var employeeId = await app.AsAdminInAsync(tenant, async sp =>
        {
            var hr = sp.GetRequiredService<HrService>();
            var (employee, errors) = await hr.SaveAsync(null, new EmployeeInput { FirstName = "Erik", LastName = "Einstempler", UserId = userId, VacationDays = 3 });
            Assert.Empty(errors);
            Assert.Equal("M-0001", employee!.PersonnelNumber);
            var (_, again) = await hr.SaveAsync(null, new EmployeeInput { LastName = "Doppelt", UserId = userId });
            Assert.Contains(nameof(EmployeeInput.UserId), again.Keys);
            return employee.Id;
        });

        var absenceId = await app.WithScopeAsync(async sp =>
        {
            using var actor = sp.GetRequiredService<IPlatformContext>().RunAs(userId, tenant, "Erik", isAdmin: false);
            var hr = sp.GetRequiredService<HrService>();
            Assert.Null(await hr.ClockInAsync());
            Assert.NotNull(await hr.ClockInAsync());
            Assert.Null(await hr.ClockOutAsync(0));

            // Three vacation days: Monday to Wednesday fits, two more do not; sick leave is approved at once.
            var monday = new DateOnly(2026, 11, 2);
            var (vacation, error) = await hr.RequestAbsenceAsync(employeeId, new AbsenceInput(AbsenceKind.Vacation, monday, monday.AddDays(2), "Herbst"));
            Assert.Null(error);
            Assert.Equal(3m, vacation!.Days);
            Assert.NotNull((await hr.RequestAbsenceAsync(employeeId, new AbsenceInput(AbsenceKind.Vacation, monday.AddDays(7), monday.AddDays(8), null))).Error);
            Assert.NotNull((await hr.RequestAbsenceAsync(employeeId, new AbsenceInput(AbsenceKind.Sick, monday.AddDays(1), monday.AddDays(1), null))).Error); // overlaps
            var (sick, _) = await hr.RequestAbsenceAsync(employeeId, new AbsenceInput(AbsenceKind.Sick, monday.AddDays(14), monday.AddDays(15), null));
            Assert.Equal(AbsenceStatus.Approved, sick!.Status);
            Assert.NotNull(await hr.DecideAsync(vacation.Id, true)); // not oneself
            return vacation.Id;
        });

        await app.AsAdminInAsync(tenant, async sp =>
        {
            var hr = sp.GetRequiredService<HrService>();
            Assert.Null(await hr.DecideAsync(absenceId, true));
            var year = await hr.YearAsync((await hr.FindAsync(employeeId))!, 2026);
            Assert.Equal(0m, year.VacationLeft);
            Assert.Equal(2m, year.SickDays);
            return 0;
        });
    }
}
