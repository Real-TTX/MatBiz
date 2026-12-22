using System.Net;
using System.Security.Claims;
using MatBiz.Host.Accounts;
using MatBiz.Host.Data;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Tests.Accounts;
using MatBiz.Tests.Support;
using MatPlatform;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Identity;

/// <summary>Without <c>MATIDENTITY_AUTHORITY</c> nothing changes: the local form, no word of MatIdentity.</summary>
[Collection(AppCollection.Name)]
public sealed class LocalSignInTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_sign_in_page_is_the_local_form()
    {
        await app.EnsureAdministratorAsync();
        var html = await app.NewClient().AssertPageAsync("/Account/Login");

        Assert.Contains("id=\"login-form\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("MatIdentity", html, StringComparison.Ordinal);
    }
}

/// <summary>
/// With MatIdentity (C-02, port of generation 2): the automatic sign-in at MatIdentity with code and PKCE, the local way in with <c>?local=1</c>, the
/// sign-out at MatIdentity, the page "Kein Zugang".
/// </summary>
[Collection(IdentityCollection.Name)]
public sealed class IdentitySignInTests(IdentityFactory app)
{
    [DatabaseFact]
    public async Task The_sign_in_page_goes_straight_to_matidentity_with_code_and_pkce()
    {
        await app.EnsureAdministratorAsync();
        using var response = await app.NewClient().GetAsync(new Uri("/Account/Login?returnUrl=%2FSettings%2FUsers", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.StartsWith(IdentityFactory.Authority + "/connect/authorize", location.OriginalString, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("matbiz", query["client_id"].ToString());
        Assert.Equal("code", query["response_type"].ToString());
        Assert.Equal("S256", query["code_challenge_method"].ToString());
        Assert.False(string.IsNullOrEmpty(query["code_challenge"].ToString()));
        Assert.EndsWith("/signin-oidc", query["redirect_uri"].ToString(), StringComparison.Ordinal);
        Assert.Equal(["openid", "profile", "email", "roles", "offline_access"], query["scope"].ToString().Split(' '));
    }

    [DatabaseFact]
    public async Task A_page_that_needs_a_sign_in_ends_at_matidentity()
    {
        await app.EnsureAdministratorAsync();
        var client = app.NewClient();
        using var first = await client.GetAsync(new Uri("/Account/Profile", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.StartsWith("/Account/Login", first.Headers.Location!.OriginalString, StringComparison.Ordinal);

        using var second = await client.GetAsync(first.Headers.Location);
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.StartsWith(IdentityFactory.Authority, second.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_local_form_stays_reachable_and_works()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();
        var browser = new IdentityBrowser(app);

        var html = await browser.Client.AssertPageAsync("/Account/Login?local=1&returnUrl=%2FAccount%2FProfile");
        Assert.Contains("id=\"login-form\"", html, StringComparison.Ordinal);
        Assert.Contains("Mit MatIdentity anmelden", html, StringComparison.Ordinal);
        Assert.Contains("E-Mail", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/Account/Login?returnUrl=%2FAccount%2FProfile\"", html, StringComparison.Ordinal);

        using var signedIn = await browser.SignInLocallyAsync(account.Email);
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.VisitAsync("/Account/Profile")).Status);
    }

    [DatabaseFact]
    public async Task After_the_sign_out_there_is_no_automatic_sign_in()
    {
        await app.EnsureAdministratorAsync();
        var html = await app.NewClient().AssertPageAsync("/Account/Login?signedOut=1");

        Assert.Contains("Mit MatIdentity anmelden", html, StringComparison.Ordinal);
        Assert.Contains("id=\"login-signed-out\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"login-local\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"login-form\"", html, StringComparison.Ordinal);

        // a failed sign-in at MatIdentity: the local form and a message, no loop back to MatIdentity
        var error = await app.NewClient().AssertPageAsync("/Account/Login?local=1&ssoError=1");
        Assert.Contains("id=\"login-sso-error\"", error, StringComparison.Ordinal);
        Assert.Contains("id=\"login-form\"", error, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_sign_in_through_matidentity_opens_a_session_and_the_sign_out_ends_it_there_too()
    {
        await app.EnsureAdministratorAsync();
        var browser = new IdentityBrowser(app);
        var subject = IdentityFactory.Subject();

        var target = await browser.SignInThroughIdentityAsync(Person(subject, subject + "@example.test", "user", sid: "sid-" + subject), "/Account/Profile");

        Assert.Equal("/Account/Profile", target);
        Assert.True(browser.HasSession);
        Assert.Equal(HttpStatusCode.OK, (await browser.VisitAsync("/Account/Profile")).Status);
        var account = await app.AccountOfAsync(subject);
        Assert.NotNull(account);
        var session = Assert.Single(await app.SessionsAsync(account.Id));
        Assert.Equal("sid-" + subject, session.IdentitySessionId);

        // the ID token is kept protected: never in the clear in the database or the audit log
        Assert.NotNull(session.IdToken);
        Assert.DoesNotContain(subject + ".id.token", session.IdToken, StringComparison.Ordinal);
        var entries = await app.InScopeAsync(sp => sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking().ToListAsync());
        Assert.DoesNotContain(entries, e => (e.Summary + " " + e.Changes).Contains(".id.token", StringComparison.Ordinal));
        Assert.True(await app.InScopeAsync(sp => sp.GetRequiredService<KernelDbContext>().Set<AuditLog>()
            .AnyAsync(a => a.Action == "signin.matidentity" && a.RecordId == account.AppId)));

        using var signOut = await browser.Client.LogoutAsync();
        Assert.Equal(HttpStatusCode.Redirect, signOut.StatusCode);
        var location = signOut.Headers.Location!;
        Assert.StartsWith(IdentityFactory.Authority + "/connect/logout", location.OriginalString, StringComparison.Ordinal);
        Assert.Equal(subject + ".id.token", QueryHelpers.ParseQuery(location.Query)["id_token_hint"].ToString());
        Assert.Equal(HttpStatusCode.Redirect, (await browser.VisitAsync("/Account/Profile")).Status);
        Assert.NotNull(Assert.Single(await app.SessionsAsync(account.Id)).RevokedDate);
    }

    [DatabaseFact]
    public async Task A_local_session_signs_out_without_matidentity_and_without_the_automatic_sign_in()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();
        var client = await app.LoginAsync(account.Email);

        using var signOut = await client.LogoutAsync();

        Assert.Equal(HttpStatusCode.Redirect, signOut.StatusCode);
        Assert.Equal("/Account/Login?signedOut=1", signOut.Headers.Location!.OriginalString);
    }

    [DatabaseFact]
    public async Task A_refused_person_lands_on_the_access_denied_page()
    {
        await app.EnsureAdministratorAsync();
        var browser = new IdentityBrowser(app);
        var target = await browser.SignInThroughIdentityAsync(new MatIdentityPerson(" ", null, null, null, null, null, new ClaimsPrincipal()));

        Assert.Equal("/Account/AccessDenied", target);
        Assert.False(browser.HasSession);
        var html = await browser.Client.AssertPageAsync(target, "Kein Zugang");
        Assert.Contains("href=\"/Account/Login?local=1\"", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_person_without_an_address_gets_no_account()
    {
        await app.EnsureAdministratorAsync();
        var subject = IdentityFactory.Subject();
        var browser = new IdentityBrowser(app);

        var target = await browser.SignInThroughIdentityAsync(new MatIdentityPerson(subject, null, "Ohne Adresse", "ohne", "admin", "t", new ClaimsPrincipal()));

        Assert.Equal("/Account/AccessDenied", target);
        Assert.Null(await app.AccountOfAsync(subject));
        Assert.False(browser.HasSession);
    }

    [DatabaseFact]
    public async Task A_confirmed_address_links_the_account_without_its_password()
    {
        await app.EnsureAdministratorAsync();
        var anna = await app.CreateAccountAsync();
        var subject = IdentityFactory.Subject();
        var browser = new IdentityBrowser(app);

        var target = await browser.SignInThroughIdentityAsync(Person(subject, anna.Email.ToUpperInvariant(), "admin", verified: true));

        Assert.Equal("/", target);
        Assert.True(browser.HasSession);
        Assert.False(browser.HasPendingLink);
        var linked = await app.AccountAsync(anna.PersonId);
        Assert.Equal(subject, linked.IdentitySubject);
        Assert.Equal(app.Clock.GetUtcNow().UtcDateTime, linked.IdentityLinkedAt);
        Assert.Equal(Contracts.Accounts.AccountRole.Admin, linked.Role);
        Assert.True(await app.InScopeAsync(sp => sp.GetRequiredService<KernelDbContext>().Set<AuditLog>()
            .AnyAsync(a => a.Action == "account.linked" && a.RecordId == anna.AppId)));

        // from now on MatIdentity finds the account by its subject, also with another address
        Assert.Equal("/", await new IdentityBrowser(app).SignInThroughIdentityAsync(Person(subject, "anders@example.test", null)));
        Assert.Equal(HttpStatusCode.OK, (await browser.VisitAsync("/Account/Profile")).Status);
    }

    [DatabaseFact]
    public async Task An_unconfirmed_address_links_nothing_and_leaves_the_password_sign_in()
    {
        await app.EnsureAdministratorAsync();
        var bert = await app.CreateAccountAsync();
        var subject = IdentityFactory.Subject();
        var browser = new IdentityBrowser(app);

        // MatPlatform 2.7.0: an address MatIdentity has not confirmed links nothing, not even after a password
        var target = await browser.SignInThroughIdentityAsync(Person(subject, bert.Email, "admin", verified: false));

        Assert.Equal("/Account/Login?local=1&ssoError=1&unverified=1", target);
        Assert.False(browser.HasSession);
        Assert.False(browser.HasPendingLink);
        Assert.Null((await app.AccountAsync(bert.PersonId)).IdentitySubject);
        Assert.Null(await app.AccountOfAsync(subject));

        var page = await browser.Client.AssertPageAsync(target);
        Assert.Contains("id=\"login-unverified\"", page, StringComparison.Ordinal);
        Assert.Contains("id=\"login-form\"", page, StringComparison.Ordinal);

        // the password still works, and still links nothing
        using var signedIn = await browser.SignInLocallyAsync(bert.Email);
        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Null((await app.AccountAsync(bert.PersonId)).IdentitySubject);
        Assert.Equal(Contracts.Accounts.AccountRole.User, (await app.AccountAsync(bert.PersonId)).Role);
    }

    internal static MatIdentityPerson Person(string subject, string? email, string? role, bool verified = true, string? sid = null) =>
        new(subject, email, "Person " + subject, null, role, subject + ".id.token", new ClaimsPrincipal()) { EmailVerified = verified, SessionId = sid };
}
