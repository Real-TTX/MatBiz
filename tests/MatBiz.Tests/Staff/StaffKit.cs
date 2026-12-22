using System.Text.Json;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Staff;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Staff.Business;
using MatBiz.Staff.Data;
using MatBiz.Tests.Notifications;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

// (the folder is Staff and the namespace MatBiz.Tests.Personnel: MatBiz.Tests.Staff would hide the module's namespace MatBiz.Staff here)
namespace MatBiz.Tests.Personnel;

/// <summary>What the tests of the module "Personal" share: a company with the module on, real persons with their rights, employees, the outbox.</summary>
internal static class StaffKit
{
    /// <summary>The module's API.</summary>
    public const string Api = "/api/apps/v1/staff";

    /// <summary>A company of its own with the extension "Personal" switched on.</summary>
    public static async Task<TestCompany> CompanyAsync(this BizFactory app, string name)
    {
        var company = await app.CreateCompanyAsync(name + " " + Guid.NewGuid().ToString("N")[..6]);
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Staff, withRequirements: true));
        return company;
    }

    /// <summary>A real person of <paramref name="company"/> with the role <paramref name="role"/> and the actor that has its rights there.</summary>
    public static async Task<(TestAccount Account, BizActor Actor)> PersonAsync(this BizFactory app, TestCompany company, string role = "staff")
    {
        var account = await app.CreatePersonAsync(company.Id, role);
        return (account, await app.ActorAsync(account, company));
    }

    /// <summary>Creates an employee as the administrator of <paramref name="company"/>.</summary>
    public static Task<EmployeeDto> EmployeeAsync(this BizFactory app, TestCompany company, string lastName, long? personId = null, int vacationDays = 30) =>
        app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<EmployeeService>().CreateAsync(
            new EmployeeInput { FirstName = "Test", LastName = lastName, PersonId = personId, VacationDays = vacationDays, WeeklyHours = 40 }));

    /// <summary>The events of the module in <paramref name="company"/>, oldest first: type and payload.</summary>
    public static Task<List<(string Type, JsonElement Payload)>> EventsAsync(BizFactory app, long company) =>
        app.AsAsync(TestActors.System(company), async sp =>
        {
            var rows = await sp.GetRequiredService<StaffDbContext>().OutboxMessage.AsNoTracking()
                .Where(m => m.CompanyId == company)
                .OrderBy(m => m.Id)
                .Select(m => new { m.Type, m.Payload })
                .ToListAsync();
            return rows.Select(r => (r.Type, Payload: JsonDocument.Parse(r.Payload).RootElement.Clone())).ToList();
        });
}
