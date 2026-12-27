using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Modules;

/// <summary>Whether a module is on, per company: the stored state, the tier without one, and the requirements.</summary>
[Collection(ModuleCollection.Name)]
public sealed class StateTests(ModuleFactory app)
{
    [DatabaseFact]
    public async Task A_core_module_is_on_and_an_extension_is_off_until_somebody_switches()
    {
        var company = await app.CreateCompanyAsync("Stand");
        Assert.True(app.Modules.IsOn("alpha", company.Id));
        Assert.False(app.Modules.IsOn("beta", company.Id));
        Assert.False(app.Modules.IsOn("gamma", company.Id));
        Assert.True(app.Modules.IsOn("kernel", company.Id));
        Assert.False(app.Modules.IsOn("unknown", company.Id));
        Assert.False(app.Modules.IsOn("alpha", companyId: null));

        await app.SwitchAsync(TestActors.Admin(company.Id), s => s.EnableAsync("beta", withRequirements: false));
        Assert.True(app.Modules.IsOn("beta", company.Id));
        await Assert.ThrowsAsync<BizException>(() => app.SwitchAsync(TestActors.Admin(company.Id), s => s.DisableAsync("alpha")));
        Assert.True(app.Modules.IsOn("alpha", company.Id));

        await app.SwitchAsync(TestActors.Admin(company.Id), s => s.DisableAsync("beta"));
        await app.SwitchAsync(TestActors.Admin(company.Id), s => s.DisableAsync("alpha"));
        Assert.False(app.Modules.IsOn("alpha", company.Id));
        Assert.Equal(["sample"], ProductModules.Without(app.Modules.On(company.Id).Select(m => m.Id)));
    }

    [Fact]
    public void A_module_whose_requirement_is_off_is_off_too()
    {
        var registry = ManifestTests.Registry(new AlphaModule(), new BetaModule(), new GammaModule());
        registry.Replace(7, new Dictionary<string, bool> { ["beta"] = true, ["gamma"] = true });
        Assert.Equal(["alpha", "beta", "gamma"], registry.On(7).Select(m => m.Id));

        // beta is stored on but requires alpha; gamma only uses it
        registry.Replace(7, new Dictionary<string, bool> { ["alpha"] = false, ["beta"] = true, ["gamma"] = true });
        Assert.False(registry.IsOn("beta", 7));
        Assert.True(registry.IsOn("gamma", 7));
        Assert.Equal(["gamma"], registry.On(7).Select(m => m.Id));
    }

    [DatabaseFact]
    public async Task What_another_process_switched_is_read_when_its_event_arrives()
    {
        var company = await app.CreateCompanyAsync("Nebenan");
        await app.SwitchAsync(TestActors.Admin(company.Id), s => s.EnableAsync("gamma", withRequirements: false));
        await app.SwitchAsync(TestActors.Admin(company.Id), s => s.DisableAsync("alpha"));

        // a process that never heard of the company: every core module, no extension
        var registry = app.Services.GetRequiredService<ModuleRegistry>();
        registry.Replace(company.Id, new Dictionary<string, bool>());
        Assert.True(registry.IsOn("alpha", company.Id));
        Assert.False(registry.IsOn("gamma", company.Id));

        // the dispatcher may have delivered the events of the two switches already, so one of them comes here by hand
        Assert.Equal(
            [ModuleEvents.Disabled, ModuleEvents.Enabled],
            app.Modules.Kernel.Of<EventSubscription>().Where(s => s.HandlerType == typeof(ModuleStateHandler)).Select(s => s.EventType).Order(StringComparer.Ordinal));
        await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<ModuleStateHandler>().HandleAsync(
            new EventEnvelope(
                Guid.NewGuid(), ModuleEvents.Enabled, ModuleEvents.Version, app.Clock.GetUtcNow().UtcDateTime, null, null, "kernel", null,
                JsonSerializer.SerializeToElement(new ModuleEventPayload("gamma"), BizJson.Options)),
            CancellationToken.None));
        Assert.False(registry.IsOn("alpha", company.Id));
        Assert.True(registry.IsOn("gamma", company.Id));
    }

    [DatabaseFact]
    public async Task The_state_of_one_company_does_not_touch_another()
    {
        var one = await app.CreateCompanyAsync("Eins");
        var two = await app.CreateCompanyAsync("Zwei");

        await app.SwitchAsync(TestActors.Admin(one.Id), s => s.EnableAsync("gamma", withRequirements: false));
        await app.SwitchAsync(TestActors.Admin(two.Id), s => s.DisableAsync("sample"));

        Assert.True(app.Modules.IsOn("gamma", one.Id));
        Assert.False(app.Modules.IsOn("gamma", two.Id));
        Assert.True(app.Modules.IsOn("sample", one.Id));
        Assert.False(app.Modules.IsOn("sample", two.Id));

        var list = await app.SwitchAsync(TestActors.Person(two.Id), s => s.ListAsync());
        Assert.Equal([("alpha", true), ("beta", false), ("gamma", false), ("sample", false)], list.Where(m => !ProductModules.Owns(m.Id)).Select(m => (m.Id, m.IsOn)));
    }
}
