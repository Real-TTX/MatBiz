using System.Net;
using MatBiz.Contracts.Accounts;
using MatBiz.Host.Accounts;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Accounts;

/// <summary>The first start: the setup page (K-03); each test has an installation of its own.</summary>
public sealed class SetupTests
{
    [DatabaseFact]
    public async Task The_first_start_leads_to_the_setup_and_makes_company_administrator_and_membership()
    {
        await using var app = new BizFactory();
        var client = app.NewClient();

        // every page leads to the setup: the protected one to the sign-in, the sign-in to the setup
        var (status, location) = await client.VisitAsync("/");
        Assert.Equal((HttpStatusCode.Redirect, "/Account/Login?returnUrl=%2F"), (status, location));
        Assert.Equal((HttpStatusCode.Redirect, "/Account/Setup"), await client.VisitAsync(location!));
        Assert.Contains("Willkommen bei MatBiz", await client.AssertPageAsync("/Account/Setup"), StringComparison.Ordinal);

        var form = new Dictionary<string, string>
        {
            ["Company"] = "Erste Firma GmbH",
            ["Name"] = "Jana Albers",
            ["Email"] = "Jana@Erste.example",
            ["Password"] = "Geheim-2026!",
            ["PasswordRepeat"] = "Geheim-2026?",
        };
        using (var mismatch = await client.PostFormAsync("/Account/Setup", form))
        {
            Assert.Equal(HttpStatusCode.OK, mismatch.StatusCode);
            Assert.Contains("Die Kennw\u00f6rter stimmen nicht \u00fcberein.", await AccountKit.TextOf(mismatch), StringComparison.Ordinal);
        }

        form["PasswordRepeat"] = "Geheim-2026!";
        using (var done = await client.PostFormAsync("/Account/Setup", form))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
            Assert.Equal("/", done.Headers.Location?.OriginalString);
            Assert.NotNull(AccountKit.SessionCookieOf(done));
        }

        // signed in as the administrator, member of the new company, working in it
        Assert.Equal(HttpStatusCode.OK, (await client.VisitAsync("/Account/Profile")).Status);
        var person = await app.InScopeAsync(sp => sp.GetRequiredService<IAccounts>().FindByEmailAsync("jana@erste.example"));
        Assert.NotNull(person);
        Assert.True(person.IsAdmin);
        var companies = await app.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<CompanyMemberService>().ChoicesAsync(person.Id));
        Assert.Equal("Erste Firma GmbH", Assert.Single(companies).Name);
        var seen = await client.GetJsonAsync<ActorSeen>(ActorProbe.Path);
        Assert.Equal((person.Id, true, "Jana Albers"), (seen.PersonId, seen.IsAdmin, seen.DisplayName));
        Assert.NotNull(seen.CompanyId);
    }

    [DatabaseFact]
    public async Task The_setup_is_gone_once_there_is_an_administrator()
    {
        await using var app = new BizFactory();
        var client = app.NewClient();
        Assert.Equal(HttpStatusCode.OK, (await client.VisitAsync("/Account/Setup")).Status);
        var token = await client.TokenAsync("/Account/Setup");

        await app.CreateAccountAsync(role: AccountRole.Admin);

        Assert.Equal((HttpStatusCode.Redirect, "/Account/Login"), await client.VisitAsync("/Account/Setup"));
        Assert.Equal(HttpStatusCode.OK, (await client.VisitAsync("/Account/Login")).Status);

        // a form loaded before makes nothing either
        using var late = await client.PostAsync(new Uri("/Account/Setup", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Company"] = "Zweite",
            ["Name"] = "Zweiter",
            ["Email"] = "zweiter@example.test",
            ["Password"] = "Geheim-2026!",
            ["PasswordRepeat"] = "Geheim-2026!",
        }));
        Assert.Equal(HttpStatusCode.Redirect, late.StatusCode);
        Assert.Null(await app.InScopeAsync(sp => sp.GetRequiredService<IAccounts>().FindByEmailAsync("zweiter@example.test")));
    }
}

/// <summary>A start without a screen (after MatDo's <c>HeadlessInstallTests</c>).</summary>
public sealed class HeadlessTests
{
    [DatabaseFact]
    public async Task The_administrator_is_seeded_once_from_the_variables()
    {
        await using var app = new BizFactory();
        using (new EnvironmentScope(new Dictionary<string, string?>
               {
                   [SetupService.AdminPasswordVariable] = "Headless-2026!",
                   [SetupService.AdminEmailVariable] = null,
               }))
        {
            _ = app.Services;
        }

        var admin = await app.InScopeAsync(sp => sp.GetRequiredService<IAccounts>().FindByEmailAsync(SetupService.DefaultAdminEmail));
        Assert.NotNull(admin);
        Assert.True(admin.IsAdmin);

        // no setup page; the administrator without a company lands on the page of a new company
        Assert.Equal((HttpStatusCode.Redirect, "/Account/Login"), await app.NewClient().VisitAsync("/Account/Setup"));
        using (var signedIn = await app.NewClient().PostLoginAsync(SetupService.DefaultAdminEmail, "Headless-2026!"))
        {
            Assert.Equal("/Settings/Companies/Edit", signedIn.Headers.Location?.OriginalString);
        }

        // with an account there, another value changes nothing
        Assert.False(await app.InScopeAsync(sp => sp.GetRequiredService<SetupService>().SeedAdministratorAsync("other@example.test", "Another-Passw0rd-42")));
        var all = await app.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<IAccounts>().ListAsync(new AccountQuery()));
        Assert.Equal(1, all.Total);
    }
}
