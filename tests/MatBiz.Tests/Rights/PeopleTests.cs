using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Rights;
using MatBiz.Sample;
using MatBiz.Tests.Companies;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rights;

/// <summary>The persons of a company (K-04): membership, account and roles together.</summary>
[Collection(AppCollection.Name)]
public sealed class PeopleTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_person_is_added_by_their_exact_address_and_nobody_lists_all_accounts()
    {
        var company = await app.CreateCompanyAsync("Personen " + CompanyTests.Tag());
        var account = await app.CreateAccountAsync();
        var manager = TestActors.Person(company.Id, KernelRights.RolesManage) with { PersonId = Random.Shared.NextInt64(10_000, 1_000_000_000) };

        // part of an address finds nobody; the exact one (case and spaces aside) does
        var part = account.Email[..account.Email.IndexOf('@', StringComparison.Ordinal)];
        var none = await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(manager, sp => RightsKit.People(sp).AddByEmailAsync(part)));
        Assert.Equal(("no_account", "Email"), (none.Code, none.Field));
        var added = await app.AsAsync(manager, sp => RightsKit.People(sp).AddByEmailAsync("  " + account.Email.ToUpperInvariant() + " "));
        Assert.Equal((account.PersonId, account.Email), (added.PersonId, added.Email));
        Assert.Equal([RoleRules.MemberRole], added.Roles.Select(r => r.Key));
        Assert.Contains(SampleModule.NotesWrite, added.Rights);
        Assert.Equal("already_member", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(manager, sp => RightsKit.People(sp).AddByEmailAsync(account.Email)))).Code);

        // the list of the company has the person; the list of every account is the administrator's alone
        var list = await app.AsAsync(manager, sp => RightsKit.People(sp).ListAsync(new PeopleQuery()));
        Assert.Equal([account.PersonId], list.Items.Select(p => p.PersonId));
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(manager, sp => sp.GetRequiredService<IAccounts>().ListAsync(new AccountQuery())))).Code);

        // without the right to manage roles the persons of the company are closed; the read contract gives names only
        var member = TestActors.Person(company.Id);
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(member, sp => RightsKit.People(sp).ListAsync(new PeopleQuery())))).Code);
        var names = await app.AsAsync(member, sp => sp.GetRequiredService<IPeopleReader>().MembersAsync());
        Assert.Equal([account.PersonId], names.Select(p => p.PersonId));
        Assert.Empty(await app.AsAsync(member, sp => sp.GetRequiredService<IPeopleReader>().FindAsync([manager.PersonId!.Value])));

        // with roles given they replace the default
        var other = await app.CreateAccountAsync();
        var viewer = await RightsKit.RoleAsync(app, company.Id, RoleRules.Viewer);
        var withRoles = await app.AsAsync(manager, sp => RightsKit.People(sp).AddByEmailAsync(other.Email, [viewer.Id]));
        Assert.Equal([RoleRules.Viewer], withRoles.Roles.Select(r => r.Key));
        Assert.Equal([SampleModule.NotesRead], ProductModules.Without(withRoles.Rights));
    }

    [DatabaseFact]
    public async Task Leaving_the_company_takes_the_roles()
    {
        var tag = CompanyTests.Tag();
        var a = await app.CreateCompanyAsync("Gehen A " + tag);
        var b = await app.CreateCompanyAsync("Gehen B " + tag);
        var person = await app.CreatePersonAsync(a.Id, RoleRules.Manager);
        await app.AsAsync(TestActors.System(b.Id), sp => RightsKit.People(sp).AddByEmailAsync(person.Email, null));
        Assert.Contains(KernelRights.RolesManage, await RightsKit.RightsAsync(app, person.PersonId, a.Id));

        // leaving through the persons of the company
        await app.AsAsync(TestActors.Admin(a.Id), sp => RightsKit.People(sp).RemoveAsync(person.PersonId));
        Assert.Null(await app.AsAsync(TestActors.Admin(a.Id), sp => RightsKit.People(sp).GetAsync(person.PersonId)));
        Assert.Empty(await RightsKit.RightsAsync(app, person.PersonId, a.Id));
        Assert.Equal("not_found", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(TestActors.Admin(a.Id), sp => RightsKit.People(sp).RemoveAsync(person.PersonId)))).Code);

        // coming back gives the role of a new member, not the old one
        var back = await app.AsAsync(TestActors.Admin(a.Id), sp => RightsKit.People(sp).AddByEmailAsync(person.Email));
        Assert.Equal([RoleRules.MemberRole], back.Roles.Select(r => r.Key));

        // leaving through the companies of the account (K-02) takes them too, and only in that company
        await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyMemberService>().SetCompaniesAsync(person.PersonId, [a.AppId]));
        Assert.Empty(await RightsKit.RightsAsync(app, person.PersonId, b.Id));
        await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyMemberService>().SetCompaniesAsync(person.PersonId, [a.AppId, b.AppId]));
        var again = await app.AsAsync(TestActors.Admin(b.Id), sp => RightsKit.People(sp).GetAsync(person.PersonId));
        Assert.Equal([RoleRules.MemberRole], again!.Roles.Select(r => r.Key));
        Assert.Contains(SampleModule.NotesWrite, await RightsKit.RightsAsync(app, person.PersonId, a.Id));
    }
}
