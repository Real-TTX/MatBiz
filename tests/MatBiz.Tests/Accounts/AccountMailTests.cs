using System.Net;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Rights;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Models;
using MatBiz.Host.Data;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Rights;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Accounts;

/// <summary>
/// The links in mails (K-24, port of MatIdentity's <c>AccountMailTests</c>): "Forgot your password?" (the same answer for every address, a link
/// that works once and is stored as a hash only, at most three an hour), the invitation of a new person, and what a new password does to the
/// sessions and the lock. Mail goes through the test way in memory; never a real mail.
/// </summary>
[Collection(AccountMailCollection.Name)]
public sealed class AccountMailTests(AccountMailFactory app)
{
    private const string NewPassword = "Neues-Kennwort-2026";

    [DatabaseFact]
    public async Task A_forgotten_password_is_set_again_with_a_link_that_works_once()
    {
        var company = await app.CreateCompanyAsync("Vergesslich " + Tag());
        var person = await app.CreateAccountAsync(companies: company);
        var browser = app.NewClient();
        Assert.Contains("id=\"login-forgot\"", await browser.TextAsync("/Account/Login"));

        using (var asked = await browser.PostFormAsync("/Account/Forgot", Fields(("Email", person.Email.ToUpperInvariant()))))
        {
            Assert.Contains("id=\"forgot-sent\"", await AccountKit.TextOf(asked));
        }

        var mails = await app.MailsToAsync(person.Email);
        Assert.Single(mails);
        Assert.True(await MailInCompanyAsync(company.Id, person.Email));
        var key = await app.KeyOfLastMailAsync(person.Email);

        var page = "/Account/Reset?token=" + key;
        var reset = app.NewClient();
        var html = await reset.TextAsync(page);
        Assert.Contains("id=\"reset-form\"", html);
        Assert.Contains(person.Email, html);
        using (var set = await reset.PostFormAsync(page, Fields(("Token", key), ("Password", NewPassword), ("PasswordRepeat", NewPassword))))
        {
            Assert.Equal(HttpStatusCode.Redirect, set.StatusCode);
            Assert.Equal("/", set.Headers.Location?.OriginalString);
            Assert.NotNull(AccountKit.SessionCookieOf(set));
        }

        // signed in now, and the new password works on the sign-in page
        Assert.Equal(HttpStatusCode.OK, (await reset.VisitAsync("/")).Status);
        await app.LoginAsync(person.Email, NewPassword);
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.LoginAsync(person.Email, person.Password));

        // the link works once
        var again = await app.NewClient().TextAsync(page);
        Assert.Contains("id=\"reset-forgot\"", again);
        Assert.DoesNotContain("id=\"reset-form\"", again);
        using var replay = await app.NewClient().PostFormAsync("/Account/Login", Fields(("Token", key), ("Password", "Drittes-Kennwort-1"), ("PasswordRepeat", "Drittes-Kennwort-1")), page);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Null(AccountKit.SessionCookieOf(replay));
        await app.LoginAsync(person.Email, NewPassword);
    }

    [DatabaseFact]
    public async Task An_unknown_address_gets_the_same_answer_and_no_mail()
    {
        var unknown = "niemand-" + Tag() + "@example.test";
        var before = app.Transport.Sent.Count;
        using var asked = await app.NewClient().PostFormAsync("/Account/Forgot", Fields(("Email", unknown)));
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        Assert.Contains("id=\"forgot-sent\"", await AccountKit.TextOf(asked));
        Assert.Empty(await app.MailsToAsync(unknown));

        // a known address gets the very same page
        var company = await app.CreateCompanyAsync("Bekannt " + Tag());
        var person = await app.CreateAccountAsync(companies: company);
        using var known = await app.NewClient().PostFormAsync("/Account/Forgot", Fields(("Email", person.Email)));
        Assert.Equal(Sentence(await AccountKit.TextOf(asked)), Sentence(await AccountKit.TextOf(known)));
        Assert.Single(await app.MailsToAsync(person.Email));
        Assert.True(app.Transport.Sent.Count >= before + 1);
    }

    [DatabaseFact]
    public async Task A_fourth_link_within_an_hour_is_not_sent()
    {
        var company = await app.CreateCompanyAsync("Eilig " + Tag());
        var person = await app.CreateAccountAsync(companies: company);
        for (var i = 0; i < 4; i++)
        {
            await RequestResetAsync(person.Email);
            app.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(AccountMailService.MaxResetsPerHour, (await app.MailsToAsync(person.Email)).Count);

        // only the newest link works: a new one ends the one before
        var links = await LinksAsync(person.PersonId);
        Assert.Equal(3, links.Count);
        Assert.Single(links, l => l.UsedAt is null);

        // an hour later it works again
        app.Clock.Advance(TimeSpan.FromMinutes(60));
        await RequestResetAsync(person.Email);
        Assert.Equal(AccountMailService.MaxResetsPerHour + 1, (await app.MailsToAsync(person.Email)).Count);
    }

    [DatabaseFact]
    public async Task An_invited_person_chooses_the_password_and_is_signed_in()
    {
        var company = await app.CreateCompanyAsync("Einladend " + Tag());
        var admin = app.ClientAs(TestActors.Admin(company.Id));
        var email = "ida-" + Tag() + "@example.test";
        var edit = await admin.TextAsync("/Settings/Users/Edit");
        Assert.Contains("name=\"Invite\"", edit);
        Assert.DoesNotContain("name=\"Password\"", edit);

        using (var created = await admin.PostFormAsync("/Settings/Users/Edit", Fields(
                   ("Name", "Ida Eingeladen"), ("Email", email), ("Role", "User"), ("IsActive", "true"), ("Invite", "true"), ("Companies", company.AppId.ToString("D")))))
        {
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
            Assert.Equal("/Settings/Users", created.Headers.Location?.OriginalString);
        }

        var account = await app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<IAccounts>().FindByEmailAsync(email));
        Assert.NotNull(account);
        var list = await admin.TextAsync("/Settings/Users?q=" + Uri.EscapeDataString(email));
        Assert.Contains("mat-pill--info", list);
        var listed = await app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<IAccounts>().ListAsync(new AccountQuery(email)));
        Assert.True(Assert.Single(listed.Items).IsInvited);

        var mail = Assert.Single(await app.MailsToAsync(email));
        Assert.Contains("Ida Eingeladen", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("Test Admin", mail.TextBody, StringComparison.Ordinal);
        Assert.Contains("Einladend", mail.Subject, StringComparison.Ordinal);
        var key = await app.KeyOfLastMailAsync(email);

        var browser = app.NewClient();
        var page = "/Account/Reset?token=" + key;
        Assert.Contains("Willkommen, Ida Eingeladen", await browser.TextAsync(page));
        using (var set = await browser.PostFormAsync(page, Fields(("Token", key), ("Password", NewPassword), ("PasswordRepeat", NewPassword))))
        {
            Assert.Equal(HttpStatusCode.Redirect, set.StatusCode);
            Assert.Equal("/", set.Headers.Location?.OriginalString);
            Assert.NotNull(AccountKit.SessionCookieOf(set));
        }

        Assert.Equal(HttpStatusCode.OK, (await browser.VisitAsync("/")).Status);
        var after = await app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<IAccounts>().GetAsync(account!.AppId));
        Assert.True(after!.HasPassword);
        Assert.False(after.IsInvited);
        Assert.Contains(company.AppId, after.CompanyIds);
        Assert.Contains(await AuditActionsAsync(account!.AppId), a => a == "account.invited");
        Assert.Contains(await AuditActionsAsync(account.AppId), a => a == "account.password-set");
    }

    [DatabaseFact]
    public async Task An_administrator_invites_an_unknown_address_on_the_page_of_the_persons()
    {
        var company = await app.CreateCompanyAsync("Personen " + Tag());
        var admin = app.ClientAs(TestActors.Admin(company.Id));
        var email = "neu-" + Tag() + "@example.test";
        using (var unknown = await admin.PostFormAsync("/Company/People/Edit", Fields(("Email", email))))
        {
            var html = await AccountKit.TextOf(unknown);
            Assert.Contains("id=\"person-invite\"", html);
        }

        using (var invited = await admin.PostFormAsync("/Company/People/Edit", Fields(("Email", email), ("Name", "Neu Person")), "/Company/People/Edit?handler=Invite"))
        {
            Assert.Equal(HttpStatusCode.Redirect, invited.StatusCode);
            Assert.StartsWith("/Company/People/Edit?id=", invited.Headers.Location?.OriginalString, StringComparison.Ordinal);
        }

        Assert.Single(await app.MailsToAsync(email));
        var person = await app.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var found = await sp.GetRequiredService<IAccounts>().FindByEmailAsync(email);
            return await sp.GetRequiredService<PeopleService>().GetAsync(found!.Id);
        });
        Assert.NotNull(person);
        Assert.Contains(person!.Roles, r => r.Key == RoleRules.MemberRole);
    }

    [DatabaseFact]
    public async Task An_expired_or_used_link_does_nothing()
    {
        var company = await app.CreateCompanyAsync("Abgelaufen " + Tag());
        var person = await app.CreateAccountAsync(companies: company);
        await RequestResetAsync(person.Email);
        var key = await app.KeyOfLastMailAsync(person.Email);
        var page = "/Account/Reset?token=" + key;
        var browser = app.NewClient();
        var token = await browser.TokenAsync(page);

        app.Clock.Advance(AccountLinkService.ResetLifetime + TimeSpan.FromMinutes(1));
        Assert.Contains("id=\"reset-forgot\"", await browser.TextAsync(page));
        using (var late = await PostResetAsync(browser, page, token, key))
        {
            Assert.Equal(HttpStatusCode.OK, late.StatusCode);
            Assert.Null(AccountKit.SessionCookieOf(late));
        }

        Assert.Null(await app.InScopeAsync(sp => sp.GetRequiredService<AccountMailService>().SetPasswordAsync(key, NewPassword)));
        await app.LoginAsync(person.Email, person.Password);

        // a used link: the second use does nothing
        await RequestResetAsync(person.Email);
        var second = await app.KeyOfLastMailAsync(person.Email);
        Assert.NotNull(await app.InScopeAsync(sp => sp.GetRequiredService<AccountMailService>().SetPasswordAsync(second, NewPassword)));
        Assert.Null(await app.InScopeAsync(sp => sp.GetRequiredService<AccountMailService>().SetPasswordAsync(second, "Noch-ein-Kennwort-1")));
        await app.LoginAsync(person.Email, NewPassword);

        // unknown and odd keys
        Assert.Null(await app.InScopeAsync(sp => sp.GetRequiredService<AccountMailService>().FindLinkAsync("nichts")));
        Assert.Null(await app.InScopeAsync(sp => sp.GetRequiredService<AccountMailService>().FindLinkAsync(new string('a', 500))));
        Assert.Null(await app.InScopeAsync(sp => sp.GetRequiredService<AccountMailService>().FindLinkAsync(null)));
    }

    [DatabaseFact]
    public async Task A_new_password_ends_every_session_and_lifts_the_lock()
    {
        var company = await app.CreateCompanyAsync("Gesperrt " + Tag());
        var person = await app.CreateAccountAsync(companies: company);
        var signedIn = await app.LoginAsync(person.Email);
        Assert.Equal(HttpStatusCode.OK, (await signedIn.VisitAsync("/")).Status);

        var stranger = app.NewClient();
        for (var i = 0; i < SignInService.MaxFailures; i++)
        {
            using var wrong = await stranger.PostFormAsync("/Account/Login?local=1", Fields(("Email", person.Email), ("Password", "falsch-falsch-1")), "/Account/Login");
        }

        var locked = await app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<IAccounts>().GetAsync(person.AppId));
        Assert.NotNull(locked!.LockedUntil);

        await RequestResetAsync(person.Email);
        var key = await app.KeyOfLastMailAsync(person.Email);

        // a weak password is refused at its field and the link stays
        await Assert.ThrowsAsync<MatBiz.Contracts.BizException>(() => app.InScopeAsync(sp => sp.GetRequiredService<AccountMailService>().SetPasswordAsync(key, "kurz")));
        var set = await app.InScopeAsync(sp => sp.GetRequiredService<AccountMailService>().SetPasswordAsync(key, NewPassword));
        Assert.Equal(person.PersonId, set!.PersonId);

        var (status, location) = await signedIn.VisitAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.StartsWith("/Account/Login", location, StringComparison.Ordinal);
        var after = await app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<IAccounts>().GetAsync(person.AppId));
        Assert.Null(after!.LockedUntil);
        Assert.Equal(0, after.FailedSignIns);
        await app.LoginAsync(person.Email, NewPassword);
    }

    [DatabaseFact]
    public async Task A_second_step_is_still_asked_after_a_new_password()
    {
        var company = await app.CreateCompanyAsync("Zweiter Schritt " + Tag());
        var person = await app.CreateAccountAsync(companies: company);
        await app.EnableSecondStepAsync(person);
        await RequestResetAsync(person.Email);
        var key = await app.KeyOfLastMailAsync(person.Email);
        var page = "/Account/Reset?token=" + key;
        using var set = await app.NewClient().PostFormAsync(page, Fields(("Token", key), ("Password", NewPassword), ("PasswordRepeat", NewPassword)));
        Assert.Equal(HttpStatusCode.Redirect, set.StatusCode);
        Assert.Equal("/Account/TwoFactor", set.Headers.Location?.OriginalString);
        Assert.Null(AccountKit.SessionCookieOf(set));
    }

    [DatabaseFact]
    public async Task Only_the_hash_of_a_link_is_stored()
    {
        var company = await app.CreateCompanyAsync("Hash " + Tag());
        var person = await app.CreateAccountAsync(companies: company);
        await RequestResetAsync(person.Email);
        var key = await app.KeyOfLastMailAsync(person.Email);

        var link = Assert.Single(await LinksAsync(person.PersonId));
        Assert.Equal(AccountLinkService.Hash(key), link.TokenHash);
        Assert.Equal(AccountLink.HashLength, link.TokenHash.Length);
        Assert.NotEqual(key, link.TokenHash);
        Assert.DoesNotContain(key, link.TokenHash, StringComparison.Ordinal);
        Assert.True(key.Length >= 43);
        Assert.Equal(person.Email, link.Email);
        Assert.Equal(app.Clock.GetUtcNow().UtcDateTime + AccountLinkService.ResetLifetime, link.ExpiresAt, TimeSpan.FromSeconds(1));
    }

    [DatabaseFact]
    public async Task Without_mail_or_public_address_there_is_no_forgot_link_and_inviting_says_why()
    {
        var company = await app.CreateCompanyAsync("Ohne " + Tag());
        var person = await app.CreateAccountAsync(companies: company);
        var admin = app.ClientAs(TestActors.Admin(company.Id));
        try
        {
            foreach (var without in new Func<Task>[] { () => { app.Transport.IsAvailable = false; return Task.CompletedTask; }, () => app.SetPublicUrlAsync(null) })
            {
                await without();
                var browser = app.NewClient();
                Assert.DoesNotContain("login-forgot", await browser.TextAsync("/Account/Login"));
                var (status, location) = await browser.VisitAsync("/Account/Forgot");
                Assert.Equal(HttpStatusCode.Redirect, status);
                Assert.Equal("/Account/Login", location);
                using (var posted = await app.NewClient().PostFormAsync("/Account/Login", Fields(("Email", person.Email)), "/Account/Forgot"))
                {
                    Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
                }

                var edit = await admin.TextAsync("/Settings/Users/Edit");
                Assert.Contains("id=\"user-invite-unavailable\"", edit);
                Assert.DoesNotContain("name=\"Invite\"", edit);

                var email = "ohne-" + Tag() + "@example.test";
                using (var refused = await admin.PostFormAsync("/Settings/Users/Edit", Fields(("Name", "Ohne Mail"), ("Email", email), ("Role", "User"), ("IsActive", "true"), ("Invite", "true"))))
                {
                    Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
                    Assert.Contains("MatBiz seine", await AccountKit.TextOf(refused));
                }

                Assert.Null(await app.InScopeAsync(sp => sp.GetRequiredService<IAccounts>().FindByEmailAsync(email)));
                var bare = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IAccounts>().CreateAsync(new AccountInput { Name = "Ohne", Email = email }));
                var reason = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IAccountInvitations>().InviteAsync(bare.Id));
                Assert.False(string.IsNullOrWhiteSpace(reason));
                Assert.Empty(await LinksAsync(bare.PersonId));
                Assert.Empty(await app.MailsToAsync(email));

                app.Transport.IsAvailable = true;
                await app.SetPublicUrlAsync(AccountMailFactory.PublicUrl);
            }
        }
        finally
        {
            app.Transport.IsAvailable = true;
            await app.SetPublicUrlAsync(AccountMailFactory.PublicUrl);
        }
    }

    [DatabaseFact]
    public async Task An_account_linked_to_MatIdentity_without_password_gets_no_reset_link()
    {
        var company = await app.CreateCompanyAsync("Verknuepft " + Tag());
        var email = "sso-" + Tag() + "@example.test";
        var account = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IAccounts>().CreateAsync(new AccountInput { Name = "Per SSO", Email = email }));
        await app.InScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<HostDbContext>();
            var row = await db.Account.FirstAsync(a => a.Id == account.PersonId);
            row.IdentitySubject = "sub-" + Tag();
            row.IdentityLinkedAt = app.Clock.GetUtcNow().UtcDateTime;
            return await db.SaveChangesAsync();
        });
        Assert.NotNull(await app.InScopeAsync(sp => sp.GetRequiredService<IAccounts>().IdentitySubjectAsync(account.PersonId)));

        await RequestResetAsync(email);
        Assert.Empty(await app.MailsToAsync(email));
        Assert.Empty(await LinksAsync(account.PersonId));

        // and no invitation either: it signs in at MatIdentity
        await Assert.ThrowsAsync<MatBiz.Contracts.BizException>(() =>
            app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IAccountInvitations>().InviteAsync(account.Id)));
    }

    [DatabaseFact]
    public async Task The_api_sends_an_invitation_again()
    {
        var company = await app.CreateCompanyAsync("Api " + Tag());
        var email = "api-" + Tag() + "@example.test";
        var account = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IAccounts>().CreateAsync(new AccountInput { Name = "Per Api", Email = email, Invite = true }));
        Assert.Null(await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IAccountInvitations>().InviteAsync(account.Id)));
        var first = await app.KeyOfLastMailAsync(email);
        Assert.Null(await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IAccountInvitations>().InviteAsync(account.Id)));
        var second = await app.KeyOfLastMailAsync(email);
        Assert.NotEqual(first, second);
        Assert.Null(await app.InScopeAsync(sp => sp.GetRequiredService<AccountMailService>().FindLinkAsync(first)));
        Assert.True((await app.InScopeAsync(sp => sp.GetRequiredService<AccountMailService>().FindLinkAsync(second)))!.IsInvitation);

        // only an administrator
        await Assert.ThrowsAsync<MatBiz.Contracts.BizException>(() =>
            app.AsAsync(TestActors.Person(company.Id, KernelRights.RolesManage), sp => sp.GetRequiredService<IAccountInvitations>().InviteAsync(account.Id)));
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static Dictionary<string, string> Fields(params (string Name, string Value)[] fields) => fields.ToDictionary(f => f.Name, f => f.Value);

    /// <summary>The sentence of the answer of "Forgot your password?".</summary>
    private static string Sentence(string html)
    {
        var start = html.IndexOf("id=\"forgot-sent\"", StringComparison.Ordinal);
        Assert.True(start >= 0, html);
        return html[start..html.IndexOf("</div></div>", start, StringComparison.Ordinal)];
    }

    private Task RequestResetAsync(string email) => app.InScopeAsync(async sp =>
    {
        await sp.GetRequiredService<AccountMailService>().RequestResetAsync(email);
        return true;
    });

    private static async Task<HttpResponseMessage> PostResetAsync(HttpClient browser, string page, string token, string key)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Token"] = key,
            ["Password"] = NewPassword,
            ["PasswordRepeat"] = NewPassword,
            ["__RequestVerificationToken"] = token,
        });
        return await browser.PostAsync(new Uri(page, UriKind.Relative), content);
    }

    private Task<List<AccountLink>> LinksAsync(long personId) =>
        app.InScopeAsync(sp => sp.GetRequiredService<HostDbContext>().AccountLink.AsNoTracking().Where(l => l.AccountId == personId).OrderBy(l => l.Id).ToListAsync());

    /// <summary>Whether the mail log of <paramref name="companyId"/> has a mail to <paramref name="email"/> (the sending company).</summary>
    private Task<bool> MailInCompanyAsync(long companyId, string email) => app.AsAsync(TestActors.System(companyId), sp =>
        sp.GetRequiredService<MatBiz.Kernel.Data.KernelDbContext>().Set<MatBiz.Kernel.Mail.MailDelivery>().AnyAsync(d => d.To == email));

    /// <summary>The actions of the audit log about an account.</summary>
    private Task<List<string>> AuditActionsAsync(Guid accountId) => app.InScopeAsync(sp =>
        sp.GetRequiredService<MatBiz.Kernel.Data.KernelDbContext>().Set<MatBiz.Kernel.Audit.AuditLog>().AsNoTracking()
            .Where(a => a.RecordId == accountId).Select(a => a.Action).ToListAsync());
}
