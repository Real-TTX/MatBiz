using System.Net;
using MatBiz.Contracts.Accounts;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Security;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Accounts;

/// <summary>The second step (TOTP, recovery codes) and the rule that asks for it (K-03).</summary>
[Collection(AppCollection.Name)]
public sealed class TwoFactorTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_second_step_counts_only_after_the_first_code()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();
        var client = await app.LoginAsync(account.Email);

        // begun: the page shows the QR code (an image, no inline style) and the key
        string secret;
        using (var begun = await client.PostFormAsync("/Account/Security", new Dictionary<string, string>(), "/Account/Security?handler=Begin"))
        {
            var html = await AccountKit.TextOf(begun);
            Assert.Contains("id=\"totp-qr\" src=\"data:image/svg+xml;base64,", html, StringComparison.Ordinal);
            secret = AccountKit.SecretOf(html);
        }

        // not confirmed yet: the sign-in needs no code
        using (var plain = await app.NewClient().PostLoginAsync(account.Email, account.Password))
        {
            Assert.Equal("/", plain.Headers.Location?.OriginalString);
        }

        // a wrong first code changes nothing, the right one switches it on and shows the recovery codes once
        using (var wrong = await client.PostFormAsync("/Account/Security", new Dictionary<string, string> { ["Code"] = "000000" }, "/Account/Security?handler=Confirm"))
        {
            Assert.Contains("Der Code stimmt nicht.", await AccountKit.TextOf(wrong), StringComparison.Ordinal);
        }

        using (var confirmed = await client.PostFormAsync("/Account/Security", new Dictionary<string, string> { ["Code"] = app.Code(secret) }, "/Account/Security?handler=Confirm"))
        {
            var html = await AccountKit.TextOf(confirmed);
            Assert.Contains("id=\"recovery-code-list\"", html, StringComparison.Ordinal);
            Assert.Equal(RecoveryCodes.Count, System.Text.RegularExpressions.Regex.Matches(html, "<li>[A-Z2-9]{5}-[A-Z2-9]{5}</li>").Count);
        }

        Assert.DoesNotContain("recovery-code-list", await client.TextAsync("/Account/Security"), StringComparison.Ordinal);

        // now the sign-in asks for the code, and only the page of the code opens a session
        app.Clock.Advance(TimeSpan.FromSeconds(Totp.StepSeconds));
        var second = app.NewClient();
        using (var first = await second.PostLoginAsync(account.Email, account.Password))
        {
            Assert.Equal("/Account/TwoFactor", first.Headers.Location?.OriginalString);
            Assert.Null(AccountKit.SessionCookieOf(first));
        }

        Assert.Equal(HttpStatusCode.Redirect, (await second.VisitAsync("/Account/Profile")).Status);
        using (var done = await second.PostCodeAsync(app.Code(secret)))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
            Assert.NotNull(AccountKit.SessionCookieOf(done));
        }

        Assert.Equal(HttpStatusCode.OK, (await second.VisitAsync("/Account/Profile")).Status);

        // without the note of the first step the page of the code leads back to the sign-in
        Assert.Equal((HttpStatusCode.Redirect, "/Account/Login"), await app.NewClient().VisitAsync("/Account/TwoFactor"));
    }

    [DatabaseFact]
    public async Task A_code_works_once()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();
        var (secret, _) = await app.EnableSecondStepAsync(account);
        var code = app.Code(secret);

        var first = app.NewClient();
        using (await first.PostLoginAsync(account.Email, account.Password))
        using (var ok = await first.PostCodeAsync(code))
        {
            Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        }

        var second = app.NewClient();
        using (await second.PostLoginAsync(account.Email, account.Password))
        using (var again = await second.PostCodeAsync(code))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            Assert.Contains("Der Code stimmt nicht.", await AccountKit.TextOf(again), StringComparison.Ordinal);
        }

        app.Clock.Advance(TimeSpan.FromSeconds(Totp.StepSeconds));
        using (var next = await second.PostCodeAsync(app.Code(secret)))
        {
            Assert.Equal(HttpStatusCode.Redirect, next.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task A_recovery_code_works_once_and_new_codes_replace_the_old_ones()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();
        var (_, codes) = await app.EnableSecondStepAsync(account);

        Assert.Equal(HttpStatusCode.Redirect, (await SignInWithCodeAsync(account, codes[0].ToLowerInvariant())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInWithCodeAsync(account, codes[0])).StatusCode);
        var person = TestActors.Member(account.PersonId);
        Assert.Equal(RecoveryCodes.Count - 1, await app.AsAsync(person, sp => sp.GetRequiredService<TwoFactorService>().RemainingRecoveryCodesAsync()));

        var fresh = await app.AsAsync(person, sp => sp.GetRequiredService<TwoFactorService>().NewRecoveryCodesAsync());
        Assert.Equal(HttpStatusCode.OK, (await SignInWithCodeAsync(account, codes[1])).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await SignInWithCodeAsync(account, fresh[0].Replace("-", " ", StringComparison.Ordinal))).StatusCode);
        Assert.Equal(RecoveryCodes.Count - 1, await app.AsAsync(person, sp => sp.GetRequiredService<TwoFactorService>().RemainingRecoveryCodesAsync()));
    }

    [DatabaseFact]
    public async Task A_wrong_code_counts_for_the_lock()
    {
        await app.EnsureAdministratorAsync();
        var account = await app.CreateAccountAsync();
        var (secret, _) = await app.EnableSecondStepAsync(account);
        var client = app.NewClient();

        for (var i = 0; i < 4; i++)
        {
            using var wrong = await client.PostLoginAsync(account.Email, "Falsch-12345");
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        }

        // the right password, then a wrong code: the fifth failure in a row locks
        using (var password = await client.PostLoginAsync(account.Email, account.Password))
        {
            Assert.Equal("/Account/TwoFactor", password.Headers.Location?.OriginalString);
        }

        using (var code = await client.PostCodeAsync("123456"))
        {
            Assert.Contains("15 Minuten gesperrt", await AccountKit.TextOf(code), StringComparison.Ordinal);
        }

        // locked: neither the right code nor the right password helps
        using (var right = await client.PostCodeAsync(app.Code(secret)))
        {
            Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        }

        using (var again = await app.NewClient().PostLoginAsync(account.Email, account.Password))
        {
            Assert.Contains("15 Minuten gesperrt", await AccountKit.TextOf(again), StringComparison.Ordinal);
        }

        // an administrator lifts the lock
        await app.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<Kernel.Accounts.IAccounts>().UnlockAsync(account.AppId));
        using var open = await app.NewClient().PostLoginAsync(account.Email, account.Password);
        Assert.Equal("/Account/TwoFactor", open.Headers.Location?.OriginalString);
    }

    [DatabaseFact]
    public async Task The_policy_leads_a_person_without_a_second_step_to_the_security_page()
    {
        await using var own = new BizFactory();
        await own.EnsureAdministratorAsync();
        await own.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<SecurityPolicyService>().SaveAsync(new SecurityPolicyInput(14, SecondStepPolicy.All)));
        var account = await own.CreateAccountAsync();
        var client = await own.LoginAsync(account.Email);

        Assert.Equal((HttpStatusCode.Redirect, "/Account/Security"), await client.VisitAsync("/Account/Profile"));
        Assert.Equal((HttpStatusCode.Redirect, "/Account/Security"), await client.VisitAsync("/"));
        var page = await client.AssertPageAsync("/Account/Security", "Sicherheit");
        Assert.Contains("verlangt einen zweiten Schritt", page, StringComparison.Ordinal);

        using (var begun = await client.PostFormAsync("/Account/Security", new Dictionary<string, string>(), "/Account/Security?handler=Begin"))
        {
            var secret = AccountKit.SecretOf(await AccountKit.TextOf(begun));
            using var confirmed = await client.PostFormAsync("/Account/Security", new Dictionary<string, string> { ["Code"] = own.Code(secret) }, "/Account/Security?handler=Confirm");
            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await client.VisitAsync("/Account/Profile")).Status);

        // "Admins" asks only the administrators
        await own.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<SecurityPolicyService>().SaveAsync(new SecurityPolicyInput(14, SecondStepPolicy.Admins)));
        var user = await own.CreateAccountAsync();
        var admin = await own.CreateAccountAsync(role: AccountRole.Admin);
        Assert.Equal(HttpStatusCode.OK, (await (await own.LoginAsync(user.Email)).VisitAsync("/Account/Profile")).Status);
        Assert.Equal((HttpStatusCode.Redirect, "/Account/Security"), await (await own.LoginAsync(admin.Email)).VisitAsync("/Account/Profile"));
    }

    private async Task<HttpResponseMessage> SignInWithCodeAsync(TestAccount account, string code)
    {
        var client = app.NewClient();
        using (await client.PostLoginAsync(account.Email, account.Password))
        {
        }

        return await client.PostCodeAsync(code);
    }
}
