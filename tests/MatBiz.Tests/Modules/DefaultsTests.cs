using MatBiz.Kernel.Data;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Modules;

/// <summary>The modules of a company before anybody switched: for a new company, and for a module that comes with an update.</summary>
public sealed class DefaultsTests
{
    [DatabaseFact]
    public async Task A_new_company_gets_its_core_modules_and_their_OnEnabledAsync()
    {
        await using var app = new ModuleFactory();
        var company = await app.CreateCompanyAsync("Neu");

        Assert.Equal([("alpha", true), ("sample", true)], await RowsAsync(app, company.Id));
        Assert.Equal([true], app.Probe.EnablesOf("alpha", company.Id));
        Assert.Empty(app.Probe.EnablesOf("beta", company.Id));
        Assert.Equal(company.Id, app.Probe.Enables.Single(e => e.Company == company.Id).ActorCompany);
        Assert.Equal(["alpha", "sample"], app.Modules.On(company.Id).Select(m => m.Id));
    }

    [DatabaseFact]
    public async Task A_module_that_arrives_with_an_update_is_prepared_at_start()
    {
        await using var db = TestDb.Reserve();
        TestCompany active, inactive;
        await using (var before = ModuleFactory.On(db, new AlphaModule()))
        {
            active = await before.CreateCompanyAsync("Bestand");
            inactive = await before.CreateCompanyAsync("Ruht");
            await before.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<Kernel.Companies.CompanyService>().SetActiveAsync(inactive.AppId, active: false));
            await before.SwitchAsync(TestActors.Admin(active.Id), s => s.DisableAsync("sample"));
        }

        // the update brings delta, a core module: the start prepares it in the active company, keeps what was switched, and leaves a company
        // out of use alone
        await using var after = ModuleFactory.On(db, new AlphaModule(), new DeltaModule());
        _ = after.Services;
        Assert.Equal([("alpha", true), ("delta", true), ("sample", false)], await RowsAsync(after, active.Id));
        Assert.Equal([true], after.Probe.EnablesOf("delta", active.Id));
        Assert.Empty(after.Probe.EnablesOf("alpha", active.Id));
        Assert.Equal(["alpha", "delta"], after.Modules.On(active.Id).Select(m => m.Id));

        Assert.Equal([("alpha", true), ("sample", true)], await RowsAsync(after, inactive.Id));
        Assert.Empty(after.Probe.EnablesOf("delta", inactive.Id));
    }

    private static Task<List<(string, bool)>> RowsAsync(BizFactory app, long company) =>
        app.AsAsync(TestActors.System(company), async sp =>
            (await sp.GetRequiredService<KernelDbContext>().Set<ModuleState>().AsNoTracking().OrderBy(s => s.ModuleId).ToListAsync())
                .Select(s => (s.ModuleId, s.IsEnabled)).ToList());
}
