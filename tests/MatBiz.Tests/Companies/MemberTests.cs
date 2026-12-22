using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Companies;

/// <summary>Who works in which company, which company a request works in, and the rule for new persons from MatIdentity (K-02).</summary>
[Collection(AppCollection.Name)]
public sealed class MemberTests(BizFactory app)
{
    private static readonly BizActor System = TestActors.System(null);

    [DatabaseFact]
    public async Task A_person_sees_only_their_companies_and_an_administrator_all()
    {
        var person = NewPerson();
        var tag = CompanyTests.Tag();
        var b = await app.CreateCompanyAsync($"Wahl {tag} B", person);
        var a = await app.CreateCompanyAsync($"Wahl {tag} A", person);
        var c = await app.CreateCompanyAsync($"Wahl {tag} C");

        // the person itself, working in A
        var mine = await app.AsAsync(TestActors.Person(a.Id) with { PersonId = person }, sp => Members(sp).ChoicesAsync(person));
        Assert.Equal([a.AppId, b.AppId], mine.Select(x => x.Id));
        Assert.Equal([true, false], mine.Select(x => x.IsCurrent));

        // an administrator sees every company (here: the three of this test among them, by name)
        var all = await app.AsAsync(TestActors.Admin(c.Id), sp => Members(sp).ChoicesAsync(TestActors.AdminId, isAdmin: true));
        Assert.Equal([a.AppId, b.AppId, c.AppId], all.Where(x => x.Name.Contains(tag, StringComparison.Ordinal)).Select(x => x.Id));
        Assert.True(all.Single(x => x.Id == c.AppId).IsCurrent);

        // nobody asks for another person's companies but an administrator
        var other = TestActors.Person(a.Id, KernelRights.CompanyManage) with { PersonId = NewPerson() };
        var refused = await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(other, sp => Members(sp).ChoicesAsync(person)));
        Assert.Equal("forbidden", refused.Code);
        Assert.Equal(2, (await app.AsAsync(System, sp => Members(sp).ChoicesAsync(person))).Count);

        // the members of a company: an administrator, or the company's own manager
        Assert.Equal([person], (await app.AsAsync(System, sp => Members(sp).MembersAsync(a.AppId))).Select(m => m.PersonId));
        Assert.Equal([person], (await app.AsAsync(other, sp => Members(sp).MembersAsync(a.AppId))).Select(m => m.PersonId));
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(other, sp => Members(sp).MembersAsync(b.AppId)))).Code);
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(TestActors.Person(a.Id) with { PersonId = person }, sp => Members(sp).MembersAsync(a.AppId)))).Code);

        // set from the side of the person: C instead of B
        await app.AsAsync(System, sp => Members(sp).SetCompaniesAsync(person, [a.AppId, c.AppId]));
        var now = await app.AsAsync(System, sp => Members(sp).ChoicesAsync(person));
        Assert.Equal([a.AppId, c.AppId], now.Select(x => x.Id));
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(other, sp => Members(sp).SetCompaniesAsync(person, [b.AppId])))).Code);
        Assert.Equal("not_found", (await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(System, sp => Members(sp).SetCompaniesAsync(person, [Guid.NewGuid()])))).Code);
    }

    [DatabaseFact]
    public async Task The_resolver_refuses_a_company_the_person_is_no_member_of()
    {
        var person = NewPerson();
        var tag = CompanyTests.Tag();
        var a = await app.CreateCompanyAsync($"Resolver {tag} A", person);
        var b = await app.CreateCompanyAsync($"Resolver {tag} B", person);
        var c = await app.CreateCompanyAsync($"Resolver {tag} C");

        Task<ResolvedCompany?> Resolve(long? who, bool isAdmin, Guid? wanted) =>
            app.AsAsync(TestActors.Nobody, sp => sp.GetRequiredService<CompanyResolver>().ResolveAsync(who, isAdmin, wanted));

        // what the person may: the wish
        Assert.Equal(new ResolvedCompany(b.Id, b.AppId), await Resolve(person, false, b.AppId));

        // a company it is no member of is refused; two companies and none used yet: none
        Assert.Null(await Resolve(person, false, c.AppId));
        Assert.Null(await Resolve(person, false, null));
        Assert.Null(await Resolve(person, false, Guid.NewGuid()));

        // the last one used wins over nothing, never over a valid wish
        await app.AsAsync(System, sp => Members(sp).TouchAsync(person, a.Id));
        Assert.Equal(a.Id, (await Resolve(person, false, c.AppId))?.Id);
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await app.AsAsync(System, sp => Members(sp).TouchAsync(person, b.Id));
        Assert.Equal(b.Id, (await Resolve(person, false, null))?.Id);
        Assert.Equal(a.Id, (await Resolve(person, false, a.AppId))?.Id);

        // the only company of a person
        var single = NewPerson();
        await app.AsAsync(System, sp => Members(sp).SetCompaniesAsync(single, [c.AppId]));
        Assert.Equal(c.Id, (await Resolve(single, false, null))?.Id);
        Assert.Equal(c.Id, (await Resolve(single, false, a.AppId))?.Id);

        // an administrator works in every company without a membership; nobody in none
        Assert.Equal(c.Id, (await Resolve(NewPerson(), true, c.AppId))?.Id);

        // an administrator who is a member of one company lands there, though the installation has more (the demo's test account, X-04)
        Assert.Equal(c.Id, (await Resolve(single, true, null))?.Id);
        Assert.Equal(b.Id, (await Resolve(single, true, b.AppId))?.Id);
        Assert.Null(await Resolve(NewPerson(), true, null));
        Assert.Equal(c.Id, (await Resolve(null, true, c.AppId))?.Id);
        Assert.Null(await Resolve(null, false, c.AppId));
    }

    [DatabaseFact]
    public async Task A_deactivated_company_is_not_offered_and_keeps_its_data()
    {
        var person = NewPerson();
        var tag = CompanyTests.Tag();
        var d = await app.CreateCompanyAsync($"Still {tag} D", person);
        var e = await app.CreateCompanyAsync($"Still {tag} E", person);
        await app.AsAsync(TestActors.Admin(e.Id), sp => CompanyTests.Companies(sp).SaveBankAccountAsync(new(null, "Konto", null, "DE89370400440532013000", null, null), null));

        var off = await app.AsAsync(System, sp => CompanyTests.Companies(sp).SetActiveAsync(e.AppId, false));
        Assert.False(off.IsActive);

        // not offered, not resolved, even when asked for; the other one is now the only one
        Assert.Equal([d.AppId], (await app.AsAsync(System, sp => Members(sp).ChoicesAsync(person))).Select(x => x.Id));
        var resolved = await app.AsAsync(TestActors.Nobody, sp => sp.GetRequiredService<CompanyResolver>().ResolveAsync(person, false, e.AppId));
        Assert.Equal(d.Id, resolved?.Id);
        Assert.NotEqual(e.Id, (await app.AsAsync(TestActors.Nobody, sp => sp.GetRequiredService<CompanyResolver>().ResolveAsync(null, true, e.AppId)))?.Id);

        // its data stay: the administrator still reads them, with the bank account and the membership
        var kept = await app.AsAsync(System, sp => CompanyTests.Companies(sp).GetAsync(e.AppId));
        Assert.NotNull(kept);
        Assert.Equal(["DE89370400440532013000"], kept.BankAccounts.Select(x => x.Iban));
        Assert.Equal([person], (await app.AsAsync(System, sp => Members(sp).MembersAsync(e.AppId))).Select(m => m.PersonId));
        Assert.Contains(CompanyEvents.Deactivated, await EventTypesAsync(e));

        // and it comes back
        await app.AsAsync(System, sp => CompanyTests.Companies(sp).SetActiveAsync(e.AppId, true));
        Assert.Equal([d.AppId, e.AppId], (await app.AsAsync(System, sp => Members(sp).ChoicesAsync(person))).Select(x => x.Id));
    }

    [DatabaseFact]
    public async Task A_new_person_joins_the_only_company_with_the_default_role()
    {
        var joined = new List<string>();
        await using var own = BizFactory.With(services =>
        {
            services.AddSingleton(joined);
            services.AddScoped<ICompanyMemberStep, DefaultRole>();
        });
        var only = await own.CreateCompanyAsync("Einzige");
        var gone = await own.CreateCompanyAsync("Stillgelegt");
        await own.AsAsync(System, sp => CompanyTests.Companies(sp).SetActiveAsync(gone.AppId, false));

        var company = await own.AsAsync(System, sp => Members(sp).JoinNewPersonAsync(700));

        Assert.Equal(only.AppId, company?.Id);
        Assert.Equal([700L], (await own.AsAsync(System, sp => Members(sp).MembersAsync(only.AppId))).Select(m => m.PersonId));
        Assert.Equal([$"default role for 700 in {only.Id} (acting in {only.Id})"], joined);
        Assert.Equal(only.Id, (await own.AsAsync(TestActors.Nobody, sp => sp.GetRequiredService<CompanyResolver>().ResolveAsync(700, false, null)))?.Id);

        // a person that is a member already is not new; only the system or an administrator applies the rule
        Assert.Null(await own.AsAsync(System, sp => Members(sp).JoinNewPersonAsync(700)));
        Assert.Single(joined);
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() =>
            own.AsAsync(TestActors.Person(only.Id, KernelRights.CompanyManage), sp => Members(sp).JoinNewPersonAsync(701)))).Code);
    }

    [DatabaseFact]
    public async Task A_new_person_joins_nothing_when_there_are_several()
    {
        await using var own = new BizFactory();
        var first = await own.CreateCompanyAsync("Erste");
        var second = await own.CreateCompanyAsync("Zweite");

        var company = await own.AsAsync(System, sp => Members(sp).JoinNewPersonAsync(800));

        Assert.Null(company);
        Assert.Empty(await own.AsAsync(System, sp => Members(sp).ChoicesAsync(800)));
        Assert.Empty(await own.AsAsync(System, sp => Members(sp).MembersAsync(first.AppId)));
        Assert.Empty(await own.AsAsync(System, sp => Members(sp).MembersAsync(second.AppId)));
        Assert.Null(await own.AsAsync(TestActors.Nobody, sp => sp.GetRequiredService<CompanyResolver>().ResolveAsync(800, false, null)));
    }

    [DatabaseFact]
    public async Task A_new_member_gets_the_member_steps_in_that_company()
    {
        var joined = new List<string>();
        await using var own = BizFactory.With(services =>
        {
            services.AddSingleton(joined);
            services.AddScoped<ICompanyMemberStep, DefaultRole>();
        });
        var company = await own.CreateCompanyAsync("Mitglieder", 901, 902);

        await own.AsAsync(System, sp => Members(sp).SetMembersAsync(company.AppId, [902, 903]));

        Assert.Equal(
            [$"default role for 901 in {company.Id} (acting in {company.Id})", $"default role for 902 in {company.Id} (acting in {company.Id})", $"default role for 903 in {company.Id} (acting in {company.Id})"],
            joined);
        Assert.Equal([902L, 903L], (await own.AsAsync(System, sp => Members(sp).MembersAsync(company.AppId))).Select(m => m.PersonId));
    }

    private static CompanyMemberService Members(IServiceProvider sp) => sp.GetRequiredService<CompanyMemberService>();

    private static long NewPerson() => Random.Shared.NextInt64(10_000, 1_000_000_000);

    private Task<List<string>> EventTypesAsync(TestCompany company) =>
        app.AsAsync(TestActors.System(company.Id), async sp =>
        {
            var kernel = sp.GetRequiredService<Kernel.Data.KernelDbContext>();
            return await kernel.OutboxMessage.Where(m => m.CompanyId == company.Id).Select(m => m.Type).ToListAsync();
        });

    private sealed class DefaultRole(List<string> joined, IBizHost host) : ICompanyMemberStep
    {
        public int Order => 1;

        public Task JoinedAsync(long companyId, long personId, CancellationToken ct)
        {
            joined.Add($"default role for {personId} in {companyId} (acting in {host.Actor.CompanyId})");
            return Task.CompletedTask;
        }
    }
}
