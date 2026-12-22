using System.Net;
using System.Security.Claims;
using System.Text.Json;
using MatBiz.Contracts.Accounts;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Tests.Accounts;
using MatBiz.Tests.Support;
using MatPlatform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Identity;

/// <summary>
/// The account is linked after its own password (port of generation 2, MatPlatform <see cref="MatIdentityPendingLink"/>): the way of an installation that
/// left <see cref="IMatIdentityAccountLinks"/> out (<see cref="PasswordLinkFactory"/>). The attack this guards against: someone puts the address of another
/// person into an account; at that person's first sign-in through MatIdentity they would land in it.
/// </summary>
[Collection(PasswordLinkCollection.Name)]
public sealed class PendingLinkTests(PasswordLinkFactory app)
{
    private const string LinkPage = "/Account/Login?local=1&link=1";

    [DatabaseFact]
    public async Task A_pre_claimed_address_does_not_let_the_person_into_that_account()
    {
        await app.EnsureAdministratorAsync();
        var mallory = await app.CreateAccountAsync();
        var subject = IdentityFactory.Subject();
        var browser = new IdentityBrowser(app);

        var target = await browser.SignInThroughIdentityAsync(IdentitySignInTests.Person(subject, mallory.Email, null));

        Assert.Equal(LinkPage, target);
        Assert.False(browser.HasSession);
        Assert.True(browser.HasPendingLink);
        Assert.Null((await app.AccountAsync(mallory.PersonId)).IdentitySubject);
        Assert.Null(await app.AccountOfAsync(subject));
        Assert.Equal(HttpStatusCode.Redirect, (await browser.VisitAsync("/Account/Profile")).Status);

        var page = await browser.Client.AssertPageAsync(LinkPage);
        Assert.Contains("id=\"login-link\"", page, StringComparison.Ordinal);
        Assert.Contains(mallory.Email, page, StringComparison.Ordinal);
        Assert.Contains("id=\"login-link-cancel\"", page, StringComparison.Ordinal);
        Assert.Contains("id=\"login-form\"", page, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_local_sign_in_of_the_matched_account_links_it()
    {
        await app.EnsureAdministratorAsync();
        var vera = await app.CreateAccountAsync();
        var subject = IdentityFactory.Subject();
        var browser = new IdentityBrowser(app);
        Assert.Equal(LinkPage, await browser.SignInThroughIdentityAsync(IdentitySignInTests.Person(subject, vera.Email, "admin", sid: "sid-" + subject)));

        using var response = await browser.SignInLocallyAsync(vera.Email);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var linked = await app.AccountAsync(vera.PersonId);
        Assert.Equal(subject, linked.IdentitySubject);
        Assert.Equal(AccountRole.Admin, linked.Role);
        Assert.False(browser.HasPendingLink);
        Assert.Equal(HttpStatusCode.OK, (await browser.VisitAsync("/Account/Profile")).Status);
        Assert.True(await app.InScopeAsync(sp => sp.GetRequiredService<KernelDbContext>().Set<AuditLog>()
            .AnyAsync(a => a.Action == "account.linked" && a.RecordId == vera.AppId)));

        // the session keeps the ID token (protected) and the sid for the sign-out at MatIdentity
        var session = Assert.Single(await app.SessionsAsync(vera.PersonId));
        Assert.Equal("sid-" + subject, session.IdentitySessionId);
        Assert.NotNull(session.IdToken);

        // the next sign-in through MatIdentity goes straight into the account
        Assert.Equal("/", await new IdentityBrowser(app).SignInThroughIdentityAsync(IdentitySignInTests.Person(subject, vera.Email, null)));
    }

    [DatabaseFact]
    public async Task With_a_second_factor_the_account_is_linked_only_after_the_code()
    {
        await app.EnsureAdministratorAsync();
        var tara = await app.CreateAccountAsync();
        var (secret, _) = await app.EnableSecondStepAsync(tara);
        var subject = IdentityFactory.Subject();
        var browser = new IdentityBrowser(app);
        Assert.Equal(LinkPage, await browser.SignInThroughIdentityAsync(IdentitySignInTests.Person(subject, tara.Email, null)));

        using var first = await browser.SignInLocallyAsync(tara.Email);
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal("/Account/TwoFactor", first.Headers.Location!.OriginalString);
        Assert.Null((await app.AccountAsync(tara.PersonId)).IdentitySubject);
        Assert.True(browser.HasPendingLink);

        using var second = await browser.Client.PostCodeAsync(app.Code(secret));

        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Equal(subject, (await app.AccountAsync(tara.PersonId)).IdentitySubject);
        Assert.False(browser.HasPendingLink);
    }

    [DatabaseFact]
    public async Task Another_account_signing_in_links_nothing()
    {
        await app.EnsureAdministratorAsync();
        var walter = await app.CreateAccountAsync();
        var other = await app.CreateAccountAsync();
        var subject = IdentityFactory.Subject();
        var browser = new IdentityBrowser(app);
        Assert.Equal(LinkPage, await browser.SignInThroughIdentityAsync(IdentitySignInTests.Person(subject, walter.Email, "admin")));

        using var response = await browser.SignInLocallyAsync(other.Email);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Null((await app.AccountAsync(walter.PersonId)).IdentitySubject);
        Assert.Null((await app.AccountAsync(other.PersonId)).IdentitySubject);
        Assert.Null(await app.AccountOfAsync(subject));
        Assert.False(browser.HasPendingLink);

        // the link is gone: Walter's own sign-in afterwards links nothing either
        using (await new IdentityBrowser(app).SignInLocallyAsync(walter.Email))
        {
            Assert.Null((await app.AccountAsync(walter.PersonId)).IdentitySubject);
        }
    }

    [DatabaseFact]
    public async Task Cancel_deletes_the_pending_link()
    {
        await app.EnsureAdministratorAsync();
        var clara = await app.CreateAccountAsync();
        var browser = new IdentityBrowser(app);
        Assert.Equal(LinkPage, await browser.SignInThroughIdentityAsync(IdentitySignInTests.Person(IdentityFactory.Subject(), clara.Email, null)));

        using var cancel = await browser.Client.PostFormAsync(LinkPage, new Dictionary<string, string>(), "/Account/Login?handler=CancelLink");

        Assert.Equal(HttpStatusCode.Redirect, cancel.StatusCode);
        Assert.Equal("/Account/Login?local=1", cancel.Headers.Location!.OriginalString);
        Assert.False(browser.HasPendingLink);
        var page = await browser.Client.AssertPageAsync(LinkPage);
        Assert.DoesNotContain("id=\"login-link\"", page, StringComparison.Ordinal);
        Assert.Contains("id=\"login-link-expired\"", page, StringComparison.Ordinal);

        using (await browser.SignInLocallyAsync(clara.Email))
        {
            Assert.Null((await app.AccountAsync(clara.PersonId)).IdentitySubject);
        }
    }

    [DatabaseFact]
    public async Task An_expired_or_forged_pending_link_is_ignored()
    {
        await app.EnsureAdministratorAsync();
        var erik = await app.CreateAccountAsync();
        var subject = IdentityFactory.Subject();
        var link = new MatIdentityPendingLink(subject, erik.Email, "Erik", null, "admin", null, erik.AppId.ToString("D"));
        var json = JsonSerializer.Serialize(link, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var provider = app.Services.GetRequiredService<IDataProtectionProvider>();
        var protector = provider.CreateProtector(MatIdentityPendingLink.Purpose).ToTimeLimitedDataProtector();
        var otherPurpose = provider.CreateProtector("Another.Purpose").ToTimeLimitedDataProtector();

        // data protection counts lifetimes on the wall clock (not the app's): a fixed day long past, and minutes from now
        string[] values =
        [
            protector.Protect(json, new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            "CfDJ8forged-" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)),
            otherPurpose.Protect(json, TimeSpan.FromMinutes(5)),
        ];

        foreach (var value in values)
        {
            var browser = new IdentityBrowser(app);
            browser.SetPendingLink(value);

            var page = await browser.Client.AssertPageAsync(LinkPage);
            Assert.DoesNotContain("id=\"login-link\"", page, StringComparison.Ordinal);
            Assert.Contains("id=\"login-link-expired\"", page, StringComparison.Ordinal);

            using var signedIn = await browser.SignInLocallyAsync(erik.Email);
            Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
            Assert.Null((await app.AccountAsync(erik.PersonId)).IdentitySubject);
            Assert.Equal(AccountRole.User, (await app.AccountAsync(erik.PersonId)).Role);
        }

        // the same link with time left does link: the values above failed for their age, forgery or purpose only
        var fresh = new IdentityBrowser(app);
        fresh.SetPendingLink(protector.Protect(json, TimeSpan.FromMinutes(5)));
        using (await fresh.SignInLocallyAsync(erik.Email))
        {
            Assert.Equal(subject, (await app.AccountAsync(erik.PersonId)).IdentitySubject);
        }
    }

    [DatabaseFact]
    public async Task A_confirmed_address_still_asks_for_the_password_without_the_account_links()
    {
        await app.EnsureAdministratorAsync();
        var gerd = await app.CreateAccountAsync();
        var browser = new IdentityBrowser(app);

        Assert.Equal(LinkPage, await browser.SignInThroughIdentityAsync(IdentitySignInTests.Person(IdentityFactory.Subject(), gerd.Email, null, verified: true)));
        Assert.Null((await app.AccountAsync(gerd.PersonId)).IdentitySubject);
        Assert.False(browser.HasSession);
    }
}
