using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Host.Accounts;
using MatBiz.Kernel.Accounts;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Accounts;

/// <summary>The local sign-in with e-mail and password (K-03): the session, the lock, a switched-off account, the way back.</summary>
[Collection(AppCollection.Name)]
public sealed partial class SignInTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_local_sign_in_and_sign_out_work()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();
        var client = app.NewClient();

        // a protected page leads to the sign-in, with the way back
        Assert.Equal((HttpStatusCode.Redirect, "/Account/Login?returnUrl=%2FAccount%2FProfile"), await client.VisitAsync("/Account/Profile"));
        var login = await client.AssertPageAsync("/Account/Login?returnUrl=%2FAccount%2FProfile", "Anmelden");
        Assert.Contains("E-Mail", login, StringComparison.Ordinal);

        using (var signedIn = await client.PostLoginAsync(account.Email.ToUpperInvariant() + " ", account.Password, "/Account/Profile"))
        {
            Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
            Assert.Equal("/Account/Profile", signedIn.Headers.Location?.OriginalString);
            var cookie = Assert.Single(signedIn.Headers.GetValues("Set-Cookie"), c => c.StartsWith(".MatBiz.Session=", StringComparison.Ordinal));
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains($"value=\"Person {account.Email[..account.Email.IndexOf('@', StringComparison.Ordinal)]}\"", await client.AssertPageAsync("/Account/Profile", "Mein Konto"), StringComparison.Ordinal);

        using (var signedOut = await client.LogoutAsync())
        {
            Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);
            Assert.Equal("/Account/Login", signedOut.Headers.Location?.OriginalString);
        }

        Assert.Equal(HttpStatusCode.Redirect, (await client.VisitAsync("/Account/Profile")).Status);
    }

    [DatabaseFact]
    public async Task A_wrong_password_and_an_unknown_address_look_the_same()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();

        using var wrong = await app.NewClient().PostLoginAsync(account.Email, "Falsch-12345");
        using var unknown = await app.NewClient().PostLoginAsync("niemand-" + Guid.NewGuid().ToString("N")[..6] + "@example.test", "Falsch-12345");

        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        var a = await AccountKit.TextOf(wrong);
        var b = await AccountKit.TextOf(unknown);
        Assert.Contains("E-Mail oder Kennwort stimmen nicht.", a, StringComparison.Ordinal);

        // apart from the address typed and the antiforgery token, the pages are the same
        Assert.Equal(Neutral(a), Neutral(b));

        // an account without a password signs in as little as an unknown address
        var noPassword = await app.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<IAccounts>().CreateAsync(
            new Contracts.Accounts.AccountInput { Name = "Ohne Kennwort", Email = "ohne-" + Guid.NewGuid().ToString("N")[..6] + "@example.test" }));
        using var empty = await app.NewClient().PostLoginAsync(noPassword.Email, string.Empty + "Falsch-12345");
        Assert.Equal(Neutral(a), Neutral(await AccountKit.TextOf(empty)));
    }

    [DatabaseFact]
    public async Task Five_wrong_passwords_lock_the_account_and_the_clock_opens_it_again()
    {
        await using var own = new BizFactory();
        await own.EnsureAdministratorAsync();
        var account = await own.CreateAccountAsync();
        var client = own.NewClient();

        for (var i = 1; i <= 4; i++)
        {
            using var wrong = await client.PostLoginAsync(account.Email, "Falsch-12345");
            Assert.Contains("stimmen nicht", await AccountKit.TextOf(wrong), StringComparison.Ordinal);
        }

        using (var fifth = await client.PostLoginAsync(account.Email, "Falsch-12345"))
        {
            Assert.Contains("15 Minuten gesperrt", await AccountKit.TextOf(fifth), StringComparison.Ordinal);
        }

        // locked: the right password does not help
        using (var locked = await client.PostLoginAsync(account.Email, account.Password))
        {
            Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
            Assert.Contains("15 Minuten gesperrt", await AccountKit.TextOf(locked), StringComparison.Ordinal);
        }

        own.Clock.Advance(SignInService.LockoutTime + TimeSpan.FromSeconds(1));
        using (var open = await client.PostLoginAsync(account.Email, account.Password))
        {
            Assert.Equal(HttpStatusCode.Redirect, open.StatusCode);
        }

        // the count starts from zero after a sign-in
        var dto = await own.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<IAccounts>().GetAsync(account.AppId));
        Assert.Equal((0, null), (dto!.FailedSignIns, dto.LockedUntil));
    }

    [DatabaseFact]
    public async Task A_deactivated_account_stays_out()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();
        var client = await app.LoginAsync(account.Email);
        Assert.Equal(HttpStatusCode.OK, (await client.VisitAsync("/Account/Profile")).Status);

        await app.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<IAccounts>().SetActiveAsync(account.AppId, false));

        // the open session is gone at once, and a new sign-in says why
        Assert.Equal(HttpStatusCode.Redirect, (await client.VisitAsync("/Account/Profile")).Status);
        using var again = await app.NewClient().PostLoginAsync(account.Email, account.Password);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("Dieses Konto ist abgeschaltet.", await AccountKit.TextOf(again), StringComparison.Ordinal);

        // a wrong password of a switched-off account says nothing more than for anybody
        using var wrong = await app.NewClient().PostLoginAsync(account.Email, "Falsch-12345");
        Assert.Contains("E-Mail oder Kennwort stimmen nicht.", await AccountKit.TextOf(wrong), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_return_address_outside_the_app_is_ignored()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();

        foreach (var foreign in new[] { "https://evil.example/", "//evil.example/x", "/\\evil.example" })
        {
            using var response = await app.NewClient().PostLoginAsync(account.Email, account.Password, foreign);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/", response.Headers.Location?.OriginalString);
        }

        using var local = await app.NewClient().PostLoginAsync(account.Email, account.Password, "/Account/Security?x=1");
        Assert.Equal("/Account/Security?x=1", local.Headers.Location?.OriginalString);
    }

    private static string Neutral(string html) =>
        Address().Replace(Token().Replace(html, "token"), "address");

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"[^\"]+\"|value=\"[^\"]+\" name=\"__RequestVerificationToken\"|name=\"__RequestVerificationToken\"[^>]*>")]
    private static partial Regex Token();

    [GeneratedRegex("[A-Za-z0-9._-]+@example\\.test")]
    private static partial Regex Address();
}
