using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Devices;
using MatBiz.Host.Data;
using MatBiz.Host.Devices;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Devices;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Client;

/// <summary>
/// The sign-in of a device (K-16; port of MatDo's <c>AppSignInTests</c>): every person allows a device for its own account in the browser, the
/// device gets its key once, disconnecting ends it at once.
/// </summary>
[Collection(AppCollection.Name)]
public sealed class DeviceSignInTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_device_waits_is_allowed_gets_its_token_once_and_the_token_works()
    {
        var account = await app.CreateAccountAsync();
        var start = await app.StartAsync("ANNA-PC");
        Assert.Matches("^[A-HJKMNP-Z]{4}-[0-9]{4}$", start.UserCode);
        Assert.EndsWith("/Account/Devices/Link?code=" + start.UserCode, start.VerificationUrl, StringComparison.Ordinal);
        Assert.Equal((3, 600), (start.Interval, start.ExpiresIn));

        using (var pending = await app.PollAsync(start.DeviceCode))
        {
            var problem = await pending.ProblemAsync((HttpStatusCode)428, ApiCodes.AuthorizationPending);
            Assert.Equal(ApiCodes.AuthorizationPending, problem.GetProperty("error").GetString());
            Assert.False(string.IsNullOrEmpty(problem.GetProperty("message").GetString()));
        }

        var browser = await app.LoginAsync(account.Email);
        var page = await browser.AssertPageAsync("/Account/Devices/Link?code=" + start.UserCode.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant());
        Assert.Contains(start.UserCode, page, StringComparison.Ordinal);
        Assert.Contains("ANNA-PC", page, StringComparison.Ordinal);
        using (var allow = await browser.PostFormAsync("/Account/Devices/Link?code=" + start.UserCode, new Dictionary<string, string> { ["Code"] = start.UserCode }, "/Account/Devices/Link?handler=Allow"))
        {
            Assert.Equal(HttpStatusCode.Redirect, allow.StatusCode);
            Assert.Equal("/Account/Devices", allow.Headers.Location?.OriginalString);
        }

        string token;
        using (var poll = await app.PollAsync(start.DeviceCode))
        {
            Assert.Equal(HttpStatusCode.OK, poll.StatusCode);
            var answer = (await poll.Content.ReadFromJsonAsync<DeviceTokenDto>(PageKit.Json))!;
            Assert.StartsWith("mbz_", answer.Token, StringComparison.Ordinal);
            Assert.Equal("Person " + account.Email[..account.Email.IndexOf('@', StringComparison.Ordinal)], answer.AccountName);
            token = answer.Token;
        }

        // once only
        using (var again = await app.PollAsync(start.DeviceCode))
        {
            await again.ProblemAsync(HttpStatusCode.BadRequest, ApiCodes.ExpiredToken);
        }

        var me = await app.Bearer(token).JsonAsync(ClientKit.Api + "me");
        Assert.Equal(account.Email, me.GetProperty("person").GetProperty("email").GetString());
        Assert.Equal("ANNA-PC", me.GetProperty("device").GetProperty("name").GetString());
        Assert.Equal(DeviceClients.Desktop, me.GetProperty("device").GetProperty("client").GetString());

        var list = await browser.AssertPageAsync("/Account/Devices");
        Assert.Contains("ANNA-PC", list, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_denied_device_gets_access_denied()
    {
        var account = await app.CreateAccountAsync();
        var start = await app.StartAsync("BERT-PC");
        var browser = await app.LoginAsync(account.Email);
        using (var deny = await browser.PostFormAsync("/Account/Devices/Link?code=" + start.UserCode, new Dictionary<string, string> { ["Code"] = start.UserCode }, "/Account/Devices/Link?handler=Deny"))
        {
            Assert.Equal(HttpStatusCode.Redirect, deny.StatusCode);
        }

        using var poll = await app.PollAsync(start.DeviceCode);
        var problem = await poll.ProblemAsync(HttpStatusCode.BadRequest, ApiCodes.AccessDenied);
        Assert.Equal(ApiCodes.AccessDenied, problem.GetProperty("error").GetString());
        Assert.DoesNotContain(await browser.TextAsync("/Account/Devices"), "BERT-PC", StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_expired_or_unknown_code_is_expired_and_the_page_asks_for_the_code()
    {
        var account = await app.CreateAccountAsync();
        using (var unknown = await app.PollAsync("nothing-like-it"))
        {
            await unknown.ProblemAsync(HttpStatusCode.BadRequest, ApiCodes.ExpiredToken);
        }

        var start = await app.StartAsync("CARL-PC");
        app.Clock.Advance(TimeSpan.FromMinutes(11));
        using (var expired = await app.PollAsync(start.DeviceCode))
        {
            await expired.ProblemAsync(HttpStatusCode.BadRequest, ApiCodes.ExpiredToken);
        }

        var browser = await app.LoginAsync(account.Email);
        var old = await browser.AssertPageAsync("/Account/Devices/Link?code=" + start.UserCode);
        Assert.Contains("id=\"device-code-form\"", old, StringComparison.Ordinal);
        Assert.Contains("abgelaufen", old, StringComparison.Ordinal);

        var empty = await browser.AssertPageAsync("/Account/Devices/Link");
        Assert.Contains("id=\"device-code-form\"", empty, StringComparison.Ordinal);
        Assert.DoesNotContain("abgelaufen", empty, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_same_device_signing_in_again_replaces_the_old_one_and_disconnecting_ends_it()
    {
        var account = await app.CreateAccountAsync();
        var first = await app.DeviceTokenAsync(account, "DORA-PC");
        var second = await app.DeviceTokenAsync(account, "DORA-PC");

        using (var old = await app.Bearer(first).GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative)))
        {
            await old.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
        }

        await app.Bearer(second).JsonAsync(ClientKit.Api + "me");
        var devices = await app.AsAsync(TestActors.Member(account.PersonId), sp => sp.GetRequiredService<IDevices>().ListMineAsync());
        var device = Assert.Single(devices);

        var browser = await app.LoginAsync(account.Email);
        using (var disconnect = await browser.PostFormAsync("/Account/Devices", new Dictionary<string, string>(), "/Account/Devices?handler=Disconnect&id=" + device.Id))
        {
            Assert.Equal(HttpStatusCode.Redirect, disconnect.StatusCode);
        }

        using var gone = await app.Bearer(second).GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative));
        await gone.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
    }

    [DatabaseFact]
    public async Task The_link_page_comes_back_after_the_sign_in()
    {
        var account = await app.CreateAccountAsync();
        await app.EnsureAdministratorAsync();
        var start = await app.StartAsync("EMIL-PC");
        var link = "/Account/Devices/Link?code=" + start.UserCode;

        var browser = app.NewClient();
        using (var away = await browser.GetAsync(new Uri(link, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Redirect, away.StatusCode);
            Assert.Equal("/Account/Login?returnUrl=" + Uri.EscapeDataString(link), away.Headers.Location?.OriginalString);
        }

        using (var login = await browser.PostFormAsync(
                   "/Account/Login?local=1",
                   new Dictionary<string, string> { ["Email"] = account.Email, ["Password"] = account.Password, ["ReturnUrl"] = link },
                   "/Account/Login?local=1"))
        {
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            Assert.Equal(link, login.Headers.Location?.OriginalString);
        }

        Assert.Contains(start.UserCode, await browser.AssertPageAsync(link), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task No_token_a_wrong_token_a_cookie_or_a_locked_account_answer_401()
    {
        var account = await app.CreateAccountAsync();
        var token = await app.DeviceTokenAsync(account, "FRIDA-PC");

        using (var none = await app.ApiClient().GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative)))
        {
            await none.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
            Assert.Equal("Bearer", none.Headers.WwwAuthenticate.ToString());
        }

        using (var wrong = await app.Bearer("mbz_wrong").GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative)))
        {
            await wrong.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
        }

        using (var foreign = await app.Bearer("abc").GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative)))
        {
            await foreign.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
        }

        // the browser's cookie never counts in the client API
        var browser = await app.LoginAsync(account.Email);
        using (var cookie = await browser.GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative)))
        {
            await cookie.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
        }

        await app.Bearer(token).JsonAsync(ClientKit.Api + "me");
        await app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<IAccounts>().SetActiveAsync(account.AppId, false));
        using var locked = await app.Bearer(token).GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative));
        await locked.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
    }

    [DatabaseFact]
    public async Task A_device_disconnects_itself()
    {
        var account = await app.CreateAccountAsync();
        var token = await app.DeviceTokenAsync(account, "GRETA-PC");
        var client = app.Bearer(token);

        using (var off = await client.DeleteAsync(new Uri(ClientKit.Api + "device", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, off.StatusCode);
        }

        using var after = await client.GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative));
        await after.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
        Assert.Empty(await app.AsAsync(TestActors.Member(account.PersonId), sp => sp.GetRequiredService<IDevices>().ListMineAsync()));
    }

    [DatabaseFact]
    public async Task Without_a_device_there_is_nothing_to_disconnect_and_the_answer_names_the_scheme()
    {
        var company = await app.CreateCompanyAsync("Geraet");
        using var refused = await app.ClientAs(TestActors.Admin(company.Id)).DeleteAsync(new Uri(ClientKit.Api + "device", UriKind.Relative));
        await refused.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
        Assert.Equal("Bearer", Assert.Single(refused.Headers.WwwAuthenticate).Scheme);
    }

    [DatabaseFact]
    public async Task Neither_a_token_nor_a_device_code_is_stored_in_plain_text()
    {
        var account = await app.CreateAccountAsync();
        var start = await app.StartAsync("HANS-PC");
        await app.AsAsync(TestActors.Member(account.PersonId), sp => sp.GetRequiredService<IDevices>().DecideAsync(start.UserCode, allow: true));
        using var poll = await app.PollAsync(start.DeviceCode);
        var token = (await poll.Content.ReadFromJsonAsync<DeviceTokenDto>(PageKit.Json))!.Token;

        var (codes, devices, audit) = await app.InScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<HostDbContext>();
            var kernel = sp.GetRequiredService<KernelDbContext>();
            return (
                await db.DeviceCode.AsNoTracking().Where(d => d.UserCode == start.UserCode).ToListAsync(),
                await db.Device.AsNoTracking().Where(d => d.AccountId == account.PersonId).ToListAsync(),
                await kernel.Set<AuditLog>().AsNoTracking().ToListAsync());
        });

        var code = Assert.Single(codes);
        Assert.Equal(DeviceService.Hash(start.DeviceCode), code.DeviceCodeHash);
        var device = Assert.Single(devices);
        Assert.Equal(DeviceService.Hash(token), device.TokenHash);
        Assert.Matches("^[0-9a-f]{64}$", device.TokenHash);
        Assert.DoesNotContain(audit, a => (a.Summary + " " + a.Changes).Contains(token, StringComparison.Ordinal)
                                          || (a.Summary + " " + a.Changes).Contains(device.TokenHash, StringComparison.Ordinal)
                                          || (a.Summary + " " + a.Changes).Contains(start.DeviceCode, StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task An_administrator_revokes_a_device_of_another_person_with_an_audit_entry()
    {
        var owner = await app.CreateAccountAsync();
        var other = await app.CreateAccountAsync();
        var admin = await app.CreateAccountAsync(role: AccountRole.Admin);
        var token = await app.DeviceTokenAsync(owner, "IDA-PC");
        var device = Assert.Single(await app.AsAsync(TestActors.Member(owner.PersonId), sp => sp.GetRequiredService<IDevices>().ListMineAsync()));

        // somebody else neither revokes it as its own nor as an administrator
        Assert.Null(await app.AsAsync(TestActors.Member(other.PersonId), sp => sp.GetRequiredService<IDevices>().RevokeAsync(device.Id)));
        var refused = await Assert.ThrowsAsync<Contracts.BizException>(() =>
            app.AsAsync(TestActors.Member(other.PersonId), sp => sp.GetRequiredService<IDevices>().RevokeAnyAsync(device.Id)));
        Assert.Equal("forbidden", refused.Code);
        await app.Bearer(token).JsonAsync(ClientKit.Api + "me");

        var all = await app.AsAsync(TestActors.Member(admin.PersonId) with { IsAdmin = true }, sp => sp.GetRequiredService<IDevices>().ListAllAsync());
        Assert.Contains(all, d => d.Id == device.Id && d.PersonId == owner.PersonId);
        var revoked = await app.AsAsync(TestActors.Member(admin.PersonId) with { IsAdmin = true }, sp => sp.GetRequiredService<IDevices>().RevokeAnyAsync(device.Id));
        Assert.Equal("IDA-PC", revoked?.DeviceName);

        using var after = await app.Bearer(token).GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative));
        await after.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
        Assert.True(await app.InScopeAsync(sp => sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking()
            .AnyAsync(a => a.Action == "connections.device.revoked" && a.RecordId == device.Id)));
    }

    [DatabaseFact]
    public async Task A_device_reads_the_api_in_the_language_of_its_account()
    {
        var account = await app.CreateAccountAsync();
        await app.AsAsync(TestActors.Member(account.PersonId), sp => sp.GetRequiredService<IAccounts>().SaveOwnProfileAsync(new ProfileInput { Name = "Jan", Language = "en", TimeZone = "Europe/Berlin", Theme = "system" }));
        var token = await app.DeviceTokenAsync(account, "JAN-PC");
        var client = app.Bearer(token);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de");
        using var missing = await client.GetAsync(new Uri(ClientKit.Api + "nothing/here", UriKind.Relative));
        var problem = await missing.ProblemAsync(HttpStatusCode.NotFound, ApiCodes.NotFound);
        Assert.Equal("There is no such thing here.", problem.GetProperty("detail").GetString());
    }
}
