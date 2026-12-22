using System.Net;
using MatBiz.Contracts.Accounts;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Web;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace MatBiz.Tests.Accounts;

/// <summary>A session is a row; the cookie only names it (K-03).</summary>
[Collection(AppCollection.Name)]
public sealed class SessionTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_cookie_carries_only_a_token_and_a_revoked_session_is_worthless()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();
        var client = app.NewClient();
        string cookie;
        using (var signedIn = await client.PostLoginAsync(account.Email, account.Password))
        {
            cookie = AccountKit.SessionCookieOf(signedIn) ?? throw new InvalidOperationException("no session cookie");
        }

        // the ticket in the cookie holds one claim: the token of the session row
        var format = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(SessionCookie.Scheme).TicketDataFormat;
        var ticket = format.Unprotect(Uri.UnescapeDataString(cookie)) ?? throw new InvalidOperationException("The cookie cannot be read.");
        var claim = Assert.Single(ticket.Principal.Claims);
        Assert.Equal(SessionCookie.TokenClaim, claim.Type);
        Assert.True(Guid.TryParse(claim.Value, out _));

        // a copy of the cookie works while the session does ...
        var copy = app.NewClient();
        copy.DefaultRequestHeaders.Add("Cookie", $"{SessionCookie.CookieName}={cookie}");
        Assert.Equal(HttpStatusCode.OK, (await copy.VisitAsync("/Account/Profile")).Status);

        // ... and is worthless once the session ended
        using (await client.LogoutAsync())
        {
        }

        Assert.Equal(HttpStatusCode.Redirect, (await copy.VisitAsync("/Account/Profile")).Status);
    }

    [DatabaseFact]
    public async Task A_new_password_ends_every_other_session()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();
        var here = await app.LoginAsync(account.Email);
        var there = await app.LoginAsync(account.Email);

        using (var wrong = await here.PostFormAsync("/Account/Security", new Dictionary<string, string> { ["Current"] = "Falsch-12345", ["New"] = "Neues-Kennwort-1", ["Repeat"] = "Neues-Kennwort-1" }, "/Account/Security?handler=Password"))
        {
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("Das aktuelle Kennwort stimmt nicht.", await AccountKit.TextOf(wrong), StringComparison.Ordinal);
        }

        using (var changed = await here.PostFormAsync("/Account/Security", new Dictionary<string, string> { ["Current"] = account.Password, ["New"] = "Neues-Kennwort-1", ["Repeat"] = "Neues-Kennwort-1" }, "/Account/Security?handler=Password"))
        {
            Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await here.VisitAsync("/Account/Profile")).Status);
        Assert.Equal(HttpStatusCode.Redirect, (await there.VisitAsync("/Account/Profile")).Status);
        using var old = await app.NewClient().PostLoginAsync(account.Email, account.Password);
        Assert.Equal(HttpStatusCode.OK, old.StatusCode);
        await app.LoginAsync(account.Email, "Neues-Kennwort-1");

        // "end the other sessions" does the same without a new password
        var third = await app.LoginAsync(account.Email, "Neues-Kennwort-1");
        using (var ended = await here.PostFormAsync("/Account/Security", new Dictionary<string, string>(), "/Account/Security?handler=EndOthers"))
        {
            Assert.Equal(HttpStatusCode.Redirect, ended.StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await here.VisitAsync("/Account/Profile")).Status);
        Assert.Equal(HttpStatusCode.Redirect, (await third.VisitAsync("/Account/Profile")).Status);
    }

    [DatabaseFact]
    public async Task A_session_ends_after_the_days_of_the_policy()
    {
        await using var own = new BizFactory();
        await own.EnsureAdministratorAsync();
        await own.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<SecurityPolicyService>().SaveAsync(new SecurityPolicyInput(2, SecondStepPolicy.Off)));
        var account = await own.CreateAccountAsync();
        var client = await own.LoginAsync(account.Email);

        own.Clock.Advance(TimeSpan.FromDays(2) - TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, (await client.VisitAsync("/Account/Profile")).Status);

        own.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Redirect, (await client.VisitAsync("/Account/Profile")).Status);

        // the clean-up removes it 30 days after it ended
        Assert.Equal(0, await own.InScopeAsync(sp => sp.GetRequiredService<SignInService>().CleanUpAsync()));
        own.Clock.Advance(SignInService.KeepEnded + TimeSpan.FromMinutes(1));
        Assert.True(await own.InScopeAsync(sp => sp.GetRequiredService<SignInService>().CleanUpAsync()) >= 1);

        // the rules accept 1 to 90 days
        var tooLong = await Assert.ThrowsAsync<Contracts.BizException>(() => own.AsAsync(AccountKit.Administrator,
            sp => sp.GetRequiredService<SecurityPolicyService>().SaveAsync(new SecurityPolicyInput(91, SecondStepPolicy.Off))));
        Assert.Equal(("out_of_range", "SessionDays"), (tooLong.Code, tooLong.Field));
    }
}
