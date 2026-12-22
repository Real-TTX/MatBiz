using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Companies;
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
    public async Task A_new_company_gets_the_modules_of_its_edition_and_none_before()
    {
        await using var app = new ModuleFactory();

        // before its industry: every installed module off, no OnEnabledAsync (K-22)
        var bare = await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().CreateAsync(new CompanyInput { Name = "Leer" }));
        var bareId = (await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().IdOfAsync(bare.Id)))!.Value;
        Assert.Equal([("alpha", false), ("beta", false), ("gamma", false), ("sample", false)], await RowsAsync(app, bareId));
        Assert.DoesNotContain(app.Probe.Enables, e => e.Company == bareId);
        Assert.Empty(app.Modules.On(bareId));

        // own choice: the core modules with their OnEnabledAsync, as the new company's system
        var own = await app.CreateCompanyAsync("Neu");
        Assert.Equal([("alpha", true), ("beta", false), ("gamma", false), ("sample", true)], await RowsAsync(app, own.Id));
        Assert.Equal([true], app.Probe.EnablesOf("alpha", own.Id));
        Assert.Empty(app.Probe.EnablesOf("beta", own.Id));
        Assert.Equal(own.Id, app.Probe.Enables.Single(e => e.Company == own.Id).ActorCompany);
        Assert.Equal(["alpha", "sample"], ProductModules.Without(app.Modules.On(own.Id).Select(m => m.Id)));

        // an industry (the development one names sample): only its modules
        var muster = await app.CreateCompanyAsync("Muster", "muster");
        Assert.Equal(["sample"], ProductModules.Without(app.Modules.On(muster.Id).Select(m => m.Id)));
        Assert.Empty(app.Probe.EnablesOf("alpha", muster.Id));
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
            await before.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().SetActiveAsync(inactive.AppId, active: false));
            await before.SwitchAsync(TestActors.Admin(active.Id), s => s.DisableAsync("sample"));
        }

        // the update brings delta, a core module: the start prepares it in the active company, keeps what was switched, and leaves a company
        // out of use alone
        await using var after = ModuleFactory.On(db, new AlphaModule(), new DeltaModule());
        _ = after.Services;
        Assert.Equal([("alpha", true), ("delta", true), ("sample", false)], await RowsAsync(after, active.Id));
        Assert.Equal([true], after.Probe.EnablesOf("delta", active.Id));
        Assert.Empty(after.Probe.EnablesOf("alpha", active.Id));
        Assert.Equal(["alpha", "delta"], ProductModules.Without(after.Modules.On(active.Id).Select(m => m.Id)));

        Assert.Equal([("alpha", true), ("sample", true)], await RowsAsync(after, inactive.Id));
        Assert.Empty(after.Probe.EnablesOf("delta", inactive.Id));
    }

    private static Task<List<(string, bool)>> RowsAsync(BizFactory app, long company) =>
        app.AsAsync(TestActors.System(company), async sp =>
            (await sp.GetRequiredService<KernelDbContext>().Set<ModuleState>().AsNoTracking().OrderBy(s => s.ModuleId).ToListAsync())
                .Where(s => !ProductModules.Owns(s.ModuleId)).Select(s => (s.ModuleId, s.IsEnabled)).ToList());
}
