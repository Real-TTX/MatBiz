using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Modules;

/// <summary>What else goes with a module that is off: its menu, rights, features, read contracts and jobs.</summary>
[Collection(ModuleCollection.Name)]
public sealed class VisibilityTests(ModuleFactory app)
{
    [DatabaseFact]
    public async Task Menu_rights_and_features_of_a_module_that_is_off_are_gone()
    {
        var company = await app.CreateCompanyAsync("Sichtbar");
        var modules = app.Modules;
        foreach (var product in ProductModules.OffOrder)
        {
            // the test modules and the sample module alone
            await app.SwitchAsync(TestActors.Admin(company.Id), s => s.DisableAsync(product));
        }

        // the kernel's rights are always there (K-04); here the modules'
        Assert.Equal(["alpha.things.read", "sample.notes.export", "sample.notes.read", "sample.notes.write"], ModuleRights(modules, company.Id));
        Assert.Equal(["/alpha", "/sample"], modules.Contributions<MenuEntry>(company.Id).Select(e => e.Href).Order(StringComparer.Ordinal));
        Assert.Equal(["alpha.basic", "sample.notes"], (await modules.FeaturesAsync(company.Id)).Order(StringComparer.Ordinal));
        Assert.Empty(ModuleRights(modules, companyId: null));
        Assert.Contains("kernel.roles.manage", modules.RightsOf(companyId: null).Select(r => r.Key));

        await app.SwitchAsync(TestActors.Admin(company.Id), s => s.EnableAsync("beta", withRequirements: false));
        app.Probe.Condition = true;
        try
        {
            Assert.Contains(BetaModule.Write, modules.RightsOf(company.Id).Select(r => r.Key));
            Assert.Contains("/beta", modules.Contributions<MenuEntry>(company.Id).Select(e => e.Href));
            Assert.Equal(["alpha.basic", "alpha.maybe", "beta.extra", "beta.reads", "sample.notes"], (await modules.FeaturesAsync(company.Id)).Order(StringComparer.Ordinal));
        }
        finally
        {
            app.Probe.Condition = false;
        }

        await app.SwitchAsync(TestActors.Admin(company.Id), s => s.DisableAsync("beta"));
        await app.SwitchAsync(TestActors.Admin(company.Id), s => s.DisableAsync("alpha"));
        Assert.Equal(["sample.notes.export", "sample.notes.read", "sample.notes.write"], ModuleRights(modules, company.Id));
        Assert.Equal(["/sample"], modules.Contributions<MenuEntry>(company.Id).Select(e => e.Href));
        Assert.Equal(["sample.notes"], await modules.FeaturesAsync(company.Id));

        // the catalogue still knows all of them, the kernel's own events included
        Assert.Contains(BetaModule.Write, modules.AllContributions<RightDefinition>().Select(r => r.Key));
        Assert.Contains(ModuleEvents.Enabled, modules.Contributions<Kernel.Events.EventDefinition>(company.Id).Select(e => e.Type));
    }

    private static IEnumerable<string> ModuleRights(IModules modules, long? companyId) =>
        modules.RightsOf(companyId).Where(r => r.ModuleId != "kernel").Select(r => r.Key).Order(StringComparer.Ordinal);

    [DatabaseFact]
    public async Task A_read_contract_falls_back_to_the_empty_implementation()
    {
        var on = await app.CreateCompanyAsync("Mit Beta");
        var off = await app.CreateCompanyAsync("Ohne Beta");
        await app.SwitchAsync(TestActors.Admin(on.Id), s => s.EnableAsync("beta", withRequirements: false));

        Assert.Equal("beta", await Reader(on.Id));
        Assert.Equal("nobody", await Reader(off.Id));
        Assert.Equal("nobody", await app.InScopeAsync(sp => Task.FromResult(sp.GetRequiredService<IBetaReader>().Who)));

        await app.SwitchAsync(TestActors.Admin(on.Id), s => s.DisableAsync("beta"));
        Assert.Equal("nobody", await Reader(on.Id));

        Task<string> Reader(long company) =>
            app.AsAsync(TestActors.Person(company), sp => Task.FromResult(sp.GetRequiredService<IBetaReader>().Who));
    }

    [DatabaseFact]
    public async Task A_job_runs_only_where_its_module_is_on()
    {
        var on = await app.CreateCompanyAsync("Job an");
        var off = await app.CreateCompanyAsync("Job aus");
        await app.SwitchAsync(TestActors.Admin(on.Id), s => s.EnableAsync("beta", withRequirements: false));
        var jobs = app.Services.GetRequiredService<ModuleJobs>();

        // due at the first look; afterwards only when its hour has passed
        app.Clock.Advance(TimeSpan.FromHours(2));
        app.Probe.Jobs.Clear();
        await jobs.RunDueAsync();
        Assert.Contains(on.Id, app.Probe.Jobs);
        Assert.DoesNotContain(off.Id, app.Probe.Jobs);

        app.Probe.Jobs.Clear();
        Assert.Equal(0, await jobs.RunDueAsync());
        app.Clock.Advance(TimeSpan.FromMinutes(61));
        await jobs.RunDueAsync();
        Assert.Equal([on.Id], app.Probe.Jobs.Where(c => c == on.Id || c == off.Id));
    }
}
