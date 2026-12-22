using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Rights;
using MatBiz.Sample;
using MatBiz.Tests.Companies;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rights;

/// <summary>What a person may do in a company (K-04, <c>RightsResolver</c>): the union of its roles there, every right for an administrator, the catalogue.</summary>
[Collection(AppCollection.Name)]
public sealed class ResolverTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_person_has_the_union_of_their_roles_in_this_company_only()
    {
        var tag = CompanyTests.Tag();
        var a = await app.CreateCompanyAsync("Union A " + tag);
        var b = await app.CreateCompanyAsync("Union B " + tag);

        // in A a role of its own with the audit log, and "Lesen"; in B only "Lesen"
        var own = await app.AsAsync(TestActors.Admin(a.Id), sp => RightsKit.Roles(sp).SaveAsync(new RoleInput { Name = "Pruefung", Key = "audit" }, null));
        await app.AsAsync(TestActors.Admin(a.Id), sp => RightsKit.Roles(sp).SetRightsAsync(own.Id, [KernelRights.AuditRead], null));
        var person = await app.CreatePersonAsync(a.Id, RoleRules.Viewer, "audit");
        await app.AsAsync(TestActors.System(b.Id), sp => RightsKit.People(sp).AddByEmailAsync(person.Email, null));
        var viewerB = await RightsKit.RoleAsync(app, b.Id, RoleRules.Viewer);
        await app.AsAsync(TestActors.Admin(b.Id), sp => RightsKit.People(sp).SetRolesAsync(person.PersonId, [viewerB.Id]));

        Assert.Equal([KernelRights.AuditRead, SampleModule.NotesRead], await RightsKit.RightsAsync(app, person.PersonId, a.Id));
        Assert.Equal([SampleModule.NotesRead], await RightsKit.RightsAsync(app, person.PersonId, b.Id));

        // without a company there are none; a company the person is no member of gives none either
        var c = await app.CreateCompanyAsync("Union C " + tag);
        Assert.Empty(await RightsKit.RightsAsync(app, person.PersonId, c.Id));
        Assert.Empty(await app.AsAsync(TestActors.System(null), sp => RightsKit.Resolver(sp).ResolveAsync(person.PersonId, null, false)));
    }

    [DatabaseFact]
    public async Task An_administrator_has_every_right_in_every_company()
    {
        var tag = CompanyTests.Tag();
        var a = await app.CreateCompanyAsync("Verwalter A " + tag);
        var b = await app.CreateCompanyAsync("Verwalter B " + tag);
        var modules = app.Services.GetRequiredService<IModules>();
        foreach (var company in new[] { a, b })
        {
            var all = ProductModules.Without(modules.RightsOf(company.Id).Select(r => r.Key)).Order(StringComparer.Ordinal);
            Assert.Equal(all, await RightsKit.RightsAsync(app, TestActors.AdminId, company.Id, isAdmin: true));
        }

        // and the actor of an administrator has every right, also one nobody declared
        Assert.True(TestActors.Admin(a.Id).Has("anything.at.all"));
    }

    [DatabaseFact]
    public async Task The_rights_of_a_module_that_is_off_are_gone_and_come_back()
    {
        var company = await app.CreateCompanyAsync("Schalten " + CompanyTests.Tag());
        var person = await app.CreatePersonAsync(company.Id, RoleRules.Staff);
        Assert.Contains(SampleModule.NotesWrite, await RightsKit.RightsAsync(app, person.PersonId, company.Id));

        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Sample));
        var off = await RightsKit.RightsAsync(app, person.PersonId, company.Id);
        Assert.DoesNotContain(off, r => r.StartsWith("sample.", StringComparison.Ordinal));
        var matrix = await app.AsAsync(TestActors.Admin(company.Id), sp => RightsKit.Roles(sp).MatrixAsync());
        Assert.DoesNotContain(matrix.Groups, g => g.ModuleId == ModuleIds.Sample);
        Assert.DoesNotContain(await RightsKit.RightsAsync(app, TestActors.AdminId, company.Id, isAdmin: true), r => r.StartsWith("sample.", StringComparison.Ordinal));

        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Sample, withRequirements: false));
        Assert.Contains(SampleModule.NotesWrite, await RightsKit.RightsAsync(app, person.PersonId, company.Id));
    }

    [DatabaseFact]
    public async Task A_change_of_a_role_reaches_the_next_request()
    {
        var company = await app.CreateCompanyAsync("Naechste " + CompanyTests.Tag());
        var person = await app.CreatePersonAsync(company.Id, RoleRules.Staff);
        var browser = await app.LoginAsync(person.Email);

        var before = await browser.GetJsonAsync<ActorSeen>(ActorProbe.Path);
        Assert.Equal(company.Id, before.CompanyId);
        Assert.Contains(SampleModule.NotesRead, before.Rights);
        await browser.AssertPageAsync("/sample");

        // the manager takes "read notes" from "Mitarbeit": the very next request has it no more
        var staff = await RightsKit.RoleAsync(app, company.Id, RoleRules.Staff);
        await app.AsAsync(TestActors.Admin(company.Id), sp => RightsKit.Roles(sp).SetRightsAsync(staff.Id, [.. staff.Rights.Where(r => r != SampleModule.NotesRead)], staff.Revision));
        var after = await browser.GetJsonAsync<ActorSeen>(ActorProbe.Path);
        Assert.DoesNotContain(SampleModule.NotesRead, after.Rights);
        using (var page = await browser.GetAsync(new Uri("/sample", UriKind.Relative)))
        {
            Assert.Equal(System.Net.HttpStatusCode.Forbidden, page.StatusCode);
        }

        // and a change of the person's roles too
        var viewer = await RightsKit.RoleAsync(app, company.Id, RoleRules.Viewer);
        await app.AsAsync(TestActors.Admin(company.Id), sp => RightsKit.People(sp).SetRolesAsync(person.PersonId, [viewer.Id, staff.Id]));
        Assert.Contains(SampleModule.NotesRead, (await browser.GetJsonAsync<ActorSeen>(ActorProbe.Path)).Rights);
        await browser.AssertPageAsync("/sample");
    }
}
