using System.Net;
using System.Net.Http.Json;
using MatBiz.Contracts.Devices;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Identity;

/// <summary>The sign-in of a device (K-16) when the person signs in through MatIdentity (C-02): the code survives the round trip.</summary>
[Collection(IdentityCollection.Name)]
public sealed class DeviceLinkTests(IdentityFactory app)
{
    [DatabaseFact]
    public async Task The_link_page_works_after_a_sign_in_through_matidentity()
    {
        await app.EnsureAdministratorAsync();
        var start = await app.StartAsync("MAX-PC");
        var link = "/Account/Devices/Link?code=" + start.UserCode;
        var browser = new IdentityBrowser(app);

        // the page asks for the sign-in, which goes on to MatIdentity and keeps the way back
        var (status, location) = await browser.VisitAsync(link);
        Assert.Equal(HttpStatusCode.Redirect, status);
        Assert.Contains(Uri.EscapeDataString(link), location, StringComparison.Ordinal);

        var subject = IdentityFactory.Subject();
        var target = await browser.SignInThroughIdentityAsync(IdentitySignInTests.Person(subject, subject + "@example.test", "user"), link);
        Assert.Equal(link, target);
        Assert.Contains(start.UserCode, await browser.Client.AssertPageAsync(target), StringComparison.Ordinal);

        using (var allow = await browser.Client.PostFormAsync(link, new Dictionary<string, string> { ["Code"] = start.UserCode }, "/Account/Devices/Link?handler=Allow"))
        {
            Assert.Equal(HttpStatusCode.Redirect, allow.StatusCode);
        }

        using var poll = await app.PollAsync(start.DeviceCode);
        Assert.Equal(HttpStatusCode.OK, poll.StatusCode);
        var token = (await poll.Content.ReadFromJsonAsync<DeviceTokenDto>(PageKit.Json))!.Token;
        var me = await app.Bearer(token).JsonAsync(ClientKit.Api + "me");
        Assert.Equal(subject + "@example.test", me.GetProperty("person").GetProperty("email").GetString());
    }
}
