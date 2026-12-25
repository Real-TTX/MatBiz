using System.Net;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Modules;
using MatBiz.Sample.Business;
using MatBiz.Sample.Data;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Modules;

/// <summary>Switching a module: requirements in both directions, <c>OnEnabledAsync</c>, the right, the event, and the data that stay.</summary>
[Collection(ModuleCollection.Name)]
public sealed class SwitchTests(ModuleFactory app)
{
    [DatabaseFact]
    public async Task Switching_off_is_refused_while_a_module_that_is_on_requires_it()
    {
        var company = await app.CreateCompanyAsync("Abhaengig");
        var admin = TestActors.Admin(company.Id);
        await app.SwitchAsync(admin, s => s.EnableAsync("beta", withRequirements: false));

        var plan = await app.SwitchAsync(admin, s => s.PlanAsync("alpha", enable: false));
        Assert.Equal(["beta"], plan.BlockedBy);
        Assert.False(plan.CanSwitch);
        var refused = await Assert.ThrowsAsync<BizException>(() => app.SwitchAsync(admin, s => s.DisableAsync("alpha")));
        Assert.Equal("module_required_by", refused.Code);
        Assert.Equal("modules.Error.RequiredBy", refused.TextKey);
        Assert.Equal("beta.Module.Name", refused.Args[1]);
        Assert.True(app.Modules.IsOn("alpha", company.Id));

        var alpha = (await app.SwitchAsync(admin, s => s.ListAsync())).Single(m => m.Id == "alpha");
        Assert.Equal(["beta"], alpha.RequiredBy);

        // once beta is off, alpha can go
        await app.SwitchAsync(admin, s => s.DisableAsync("beta"));
        Assert.False((await app.SwitchAsync(admin, s => s.DisableAsync("alpha"))).IsOn);
    }

    [DatabaseFact]
    public async Task Switching_on_names_what_is_missing_and_takes_it_along()
    {
        var company = await app.CreateCompanyAsync("Mitnehmen");
        var admin = TestActors.Admin(company.Id);
        await app.SwitchAsync(admin, s => s.DisableAsync("alpha"));

        var plan = await app.SwitchAsync(admin, s => s.PlanAsync("beta", enable: true));
        Assert.Equal(["alpha"], plan.AlsoEnable);
        Assert.True(plan.CanSwitch);
        Assert.Equal(["alpha"], (await app.SwitchAsync(admin, s => s.ListAsync())).Single(m => m.Id == "beta").Missing);

        var refused = await Assert.ThrowsAsync<BizException>(() => app.SwitchAsync(admin, s => s.EnableAsync("beta", withRequirements: false)));
        Assert.Equal(("module_requires", "beta.Module.Name", "alpha.Module.Name"), (refused.Code, refused.Args[0], refused.Args[1]));
        Assert.False(app.Modules.IsOn("alpha", company.Id));

        var beta = await app.SwitchAsync(admin, s => s.EnableAsync("beta", withRequirements: true));
        Assert.True(beta.IsOn);
        Assert.True(app.Modules.IsOn("alpha", company.Id));

        var unknown = await Assert.ThrowsAsync<BizException>(() => app.SwitchAsync(admin, s => s.EnableAsync("nothing", withRequirements: true)));
        Assert.Equal("module_unknown", unknown.Code);
    }

    [DatabaseFact]
    public async Task OnEnabledAsync_runs_at_every_switch_on_and_a_failure_leaves_the_module_off()
    {
        var company = await app.CreateCompanyAsync("Vorbereiten");
        var admin = TestActors.Admin(company.Id);

        await app.SwitchAsync(admin, s => s.EnableAsync("gamma", withRequirements: false));
        await app.SwitchAsync(admin, s => s.DisableAsync("gamma"));
        await app.SwitchAsync(admin, s => s.EnableAsync("gamma", withRequirements: false));
        Assert.Equal([true, false], app.Probe.EnablesOf("gamma", company.Id));
        Assert.All(app.Probe.Enables.Where(e => e.Company == company.Id), e => Assert.Equal(company.Id, e.ActorCompany));

        // switching on what is already on runs nothing again
        await app.SwitchAsync(admin, s => s.EnableAsync("gamma", withRequirements: false));
        Assert.Equal(2, app.Probe.EnablesOf("gamma", company.Id).Count);

        app.Probe.Failing["beta"] = true;
        try
        {
            var failed = await Assert.ThrowsAsync<BizException>(() => app.SwitchAsync(admin, s => s.EnableAsync("beta", withRequirements: false)));
            Assert.Equal(("module_enable_failed", "beta fails on purpose."), (failed.Code, failed.Args[1]));
        }
        finally
        {
            app.Probe.Failing.TryRemove("beta", out _);
        }

        Assert.False(app.Modules.IsOn("beta", company.Id));
        Assert.Equal([true], app.Probe.EnablesOf("beta", company.Id));
        var row = await StateRowAsync(company.Id, "beta");
        Assert.False(row.IsEnabled);
        Assert.Empty(await EventsAsync(company.Id, ModuleEvents.Enabled, "beta"));

        // the next try works and is still the first time it was on
        await app.SwitchAsync(admin, s => s.EnableAsync("beta", withRequirements: false));
        Assert.Equal([true, true], app.Probe.EnablesOf("beta", company.Id));
        Assert.True(app.Modules.IsOn("beta", company.Id));
    }

    [DatabaseFact]
    public async Task A_request_that_ends_leaves_a_module_that_is_on_and_ready_or_off()
    {
        var company = await app.CreateCompanyAsync("Abbruch");
        var admin = TestActors.Admin(company.Id);
        using var gone = new CancellationTokenSource();
        app.Probe.During = _ => gone.Cancel();
        try
        {
            await app.SwitchAsync(admin, s => s.EnableAsync("gamma", withRequirements: false, gone.Token));
        }
        finally
        {
            app.Probe.During = null;
        }

        Assert.True(app.Modules.IsOn("gamma", company.Id));
        Assert.Single(await EventsAsync(company.Id, ModuleEvents.Enabled, "gamma"));

        // gone before the switch began: nothing happened
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.SwitchAsync(admin, s => s.EnableAsync("beta", withRequirements: false, gone.Token)));
        Assert.False(app.Modules.IsOn("beta", company.Id));
        Assert.Empty(app.Probe.EnablesOf("beta", company.Id));
    }

    [DatabaseFact]
    public async Task Since_when_a_module_is_on_counts_from_the_last_switch_of_it_or_of_what_it_requires()
    {
        var company = await app.CreateCompanyAsync("Seit");
        var admin = TestActors.Admin(company.Id);
        await app.SwitchAsync(admin, s => s.EnableAsync("beta", withRequirements: false));
        var first = await app.SwitchAsync(admin, s => s.OnSinceAsync("beta"));
        Assert.NotNull(first);

        // alpha goes off with beta, and comes on again later: beta was off as well until then
        await app.SwitchAsync(admin, s => s.DisableAsync("beta"));
        await app.SwitchAsync(admin, s => s.DisableAsync("alpha"));
        app.Clock.Advance(TimeSpan.FromDays(2));
        await app.SwitchAsync(admin, s => s.EnableAsync("alpha", withRequirements: false));
        Assert.Equal(TimeSpan.FromDays(2), await app.SwitchAsync(admin, s => s.OnSinceAsync("beta")) - first);
        Assert.Equal("module_unknown", (await Assert.ThrowsAsync<BizException>(() => app.SwitchAsync(admin, s => s.OnSinceAsync("nothing")))).Code);
    }

    [DatabaseFact]
    public async Task Switching_needs_the_right_and_publishes_its_event()
    {
        var company = await app.CreateCompanyAsync("Recht");

        var member = TestActors.Person(company.Id);
        var forbidden = await Assert.ThrowsAsync<BizException>(() => app.SwitchAsync(member, s => s.EnableAsync("gamma", withRequirements: false)));
        Assert.Equal("forbidden", forbidden.Code);
        await Assert.ThrowsAsync<BizException>(() => app.SwitchAsync(member, s => s.DisableAsync("sample")));
        Assert.Equal(4, (await app.SwitchAsync(member, s => s.ListAsync())).Count(m => !ProductModules.Owns(m.Id)));
        var noCompany = await Assert.ThrowsAsync<BizException>(() => app.SwitchAsync(TestActors.Administrator(), s => s.ListAsync()));
        Assert.Equal("no_company", noCompany.Code);

        var manager = TestActors.Person(company.Id, KernelRights.ModulesManage);
        await app.SwitchAsync(manager, s => s.EnableAsync("gamma", withRequirements: false));
        await app.SwitchAsync(manager, s => s.DisableAsync("gamma"));

        Assert.Single(await EventsAsync(company.Id, ModuleEvents.Enabled, "gamma"));
        Assert.Single(await EventsAsync(company.Id, ModuleEvents.Disabled, "gamma"));

        // switching off what is off publishes nothing
        await app.SwitchAsync(manager, s => s.DisableAsync("gamma"));
        Assert.Single(await EventsAsync(company.Id, ModuleEvents.Disabled, "gamma"));
    }

    [DatabaseFact]
    public async Task Switching_off_keeps_the_data_and_switching_on_brings_it_back()
    {
        var company = await app.CreateCompanyAsync("Daten");
        var admin = TestActors.Admin(company.Id);
        var note = await app.AsAsync(admin, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "Bleibt", "da"), revision: null));
        var client = app.ClientAs(admin);

        await app.SwitchAsync(admin, s => s.DisableAsync("sample"));
        using (var off = await client.GetAsync(new Uri("/api/apps/v1/sample/notes", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, off.StatusCode);
        }

        // the data are still there, only the module is gone
        Assert.Equal(1, await app.AsAsync(TestActors.System(company.Id), async sp =>
            await sp.GetRequiredService<SampleDbContext>().Note.CountAsync()));

        await app.SwitchAsync(admin, s => s.EnableAsync("sample", withRequirements: false));
        var notes = (await client.GetJsonAsync<PageResult<SampleNoteDto>>("/api/apps/v1/sample/notes")).Items;
        Assert.Equal([note.Id], notes.Select(n => n.Id));
    }

    private Task<ModuleState> StateRowAsync(long company, string module) =>
        app.AsAsync(TestActors.System(company), sp => sp.GetRequiredService<KernelDbContext>().Set<ModuleState>().AsNoTracking().SingleAsync(s => s.ModuleId == module));

    private Task<List<string>> EventsAsync(long company, string type, string module) =>
        app.AsAsync(TestActors.System(company), async sp =>
        {
            var rows = await sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking()
                .Where(m => m.CompanyId == company && m.Type == type).Select(m => m.Payload).ToListAsync();
            return rows.Where(p => JsonDocument.Parse(p).RootElement.GetProperty("moduleId").GetString() == module).ToList();
        });
}
