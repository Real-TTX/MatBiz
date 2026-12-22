using System.Net;
using MatBiz.Contracts.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Identity;

/// <summary>A new person through MatIdentity and its company (K-02's rule), and how the pages show a link to MatIdentity (C-02).</summary>
[Collection(IdentityCollection.Name)]
public sealed class IdentityAccountTests(IdentityFactory app)
{
    [DatabaseFact]
    public async Task With_one_company_a_new_person_becomes_its_member_and_with_several_none()
    {
        await using var own = new IdentityFactory();
        var only = await own.CreateCompanyAsync("Einzige GmbH");

        var first = await own.ResolveAsync(new ExternalPerson(IdentityFactory.Subject(), IdentityFactory.Subject() + "@example.test", true, "Erste", null, null));
        Assert.Equal([only.AppId], await CompaniesAsync(own, first.Person!.Id));

        await own.CreateCompanyAsync("Zweite GmbH");
        var second = await own.ResolveAsync(new ExternalPerson(IdentityFactory.Subject(), IdentityFactory.Subject() + "@example.test", true, "Zweite", null, null));
        Assert.Empty(await CompaniesAsync(own, second.Person!.Id));

        // the one who came first stays where it is
        Assert.Equal([only.AppId], await CompaniesAsync(own, first.Person.Id));
    }

    [DatabaseFact]
    public async Task A_role_set_by_matidentity_is_shown_as_fixed()
    {
        await app.EnsureAdministratorAsync();
        var subject = IdentityFactory.Subject();
        var person = IdentitySignInTests.Person(subject, subject + "@example.test", "user") with
        {
            Permissions = ["contacts-read"],
            Quotas = new Dictionary<string, long?> { ["storage"] = 1024, ["ai-tokens"] = null },
        };
        var browser = new IdentityBrowser(app);
        Assert.Equal("/", await browser.SignInThroughIdentityAsync(person));
        var account = await app.AccountOfAsync(subject);
        Assert.NotNull(account);

        var own = await browser.Client.AssertPageAsync("/Account/Profile", "Mein Konto");
        Assert.Contains("id=\"identity-link\"", own, StringComparison.Ordinal);
        Assert.Contains("id=\"identity-linked\"", own, StringComparison.Ordinal);
        Assert.Contains("id=\"identity-fixed\"", own, StringComparison.Ordinal);
        Assert.Contains("contacts-read", own, StringComparison.Ordinal);
        Assert.Contains("storage: 1024", own, StringComparison.Ordinal);
        Assert.Contains("ai-tokens: unbegrenzt", own, StringComparison.Ordinal);

        // the administration shows the role as fixed, and a posted role changes nothing
        var admin = await app.CreateAccountAsync(role: AccountRole.Admin);
        var adminClient = await app.LoginAsync(admin.Email);
        var edit = await adminClient.AssertPageAsync("/Settings/Users/Edit?id=" + account.AppId);
        Assert.Contains("id=\"user-role-fixed\"", edit, StringComparison.Ordinal);
        Assert.Contains("id=\"identity-fixed\"", edit, StringComparison.Ordinal);

        // without a local password there is no "Verknuepfung loesen"
        Assert.DoesNotContain("id=\"identity-unlink-form\"", edit, StringComparison.Ordinal);

        using var saved = await adminClient.PostFormAsync("/Settings/Users/Edit?id=" + account.AppId, new Dictionary<string, string>
        {
            ["Id"] = account.AppId.ToString(),
            ["Name"] = account.DisplayName,
            ["Email"] = account.Email,
            ["Role"] = "Admin",
            ["IsActive"] = "true",
            ["Revision"] = account.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Equal(AccountRole.User, (await app.AccountAsync(account.Id)).Role);
    }

    [DatabaseFact]
    public async Task An_administrator_unlinks_an_account_with_a_password_on_its_page()
    {
        await app.EnsureAdministratorAsync();
        var linked = await app.CreateAccountAsync();
        var subject = IdentityFactory.Subject();
        Assert.Equal("/", await new IdentityBrowser(app).SignInThroughIdentityAsync(IdentitySignInTests.Person(subject, linked.Email, null)));
        var admin = await app.CreateAccountAsync(role: AccountRole.Admin);
        var adminClient = await app.LoginAsync(admin.Email);

        var edit = await adminClient.AssertPageAsync("/Settings/Users/Edit?id=" + linked.AppId);
        Assert.Contains("id=\"identity-linked\"", edit, StringComparison.Ordinal);
        Assert.Contains("id=\"identity-unlink-form\"", edit, StringComparison.Ordinal);

        using var unlinked = await adminClient.PostFormAsync("/Settings/Users/Edit?id=" + linked.AppId, new Dictionary<string, string> { ["Id"] = linked.AppId.ToString() }, "/Settings/Users/Edit?handler=Unlink");

        Assert.Equal(HttpStatusCode.Redirect, unlinked.StatusCode);
        Assert.Null((await app.AccountAsync(linked.PersonId)).IdentitySubject);
        Assert.DoesNotContain("id=\"identity-link\"", await adminClient.AssertPageAsync("/Settings/Users/Edit?id=" + linked.AppId), StringComparison.Ordinal);
    }

    private static Task<IReadOnlyList<Guid>> CompaniesAsync(BizFactory app, long personId) =>
        app.AsAsync(TestActors.System(null), async sp =>
            (IReadOnlyList<Guid>)[.. (await sp.GetRequiredService<CompanyMemberService>().ChoicesAsync(personId)).Select(c => c.Id)]);
}
