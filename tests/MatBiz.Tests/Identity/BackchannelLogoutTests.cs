using System.Net;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace MatBiz.Tests.Identity;

/// <summary>
/// The back-channel logout (C-02, port of MatDo): MatIdentity posts a signed logout token to <c>POST /signout-backchannel</c>, MatBiz ends the sessions it
/// names, and the next request of such a session is signed out.
/// </summary>
[Collection(IdentityCollection.Name)]
public sealed class BackchannelLogoutTests(IdentityFactory app)
{
    [DatabaseFact]
    public async Task A_valid_token_ends_the_session_it_names_and_its_next_request_is_signed_out()
    {
        await app.EnsureAdministratorAsync();
        var subject = IdentityFactory.Subject();
        var first = await SignedInAsync(subject, "sid-1-" + subject);
        var second = await SignedInAsync(subject, "sid-2-" + subject);

        using var response = await app.PostLogoutTokenAsync(app.LogoutToken(subject, "sid-1-" + subject));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var signedOut = await first.VisitAsync("/Account/Profile");
        Assert.Equal(HttpStatusCode.Redirect, signedOut.Status);
        Assert.StartsWith("/Account/Login", signedOut.Location, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await second.VisitAsync("/Account/Profile")).Status);
    }

    [DatabaseFact]
    public async Task A_token_with_the_subject_alone_ends_every_session_of_the_linked_account()
    {
        await app.EnsureAdministratorAsync();
        var subject = IdentityFactory.Subject();
        var otherSubject = IdentityFactory.Subject();
        var first = await SignedInAsync(subject, "sid-a-" + subject);
        var second = await SignedInAsync(subject, "sid-b-" + subject);
        var other = await SignedInAsync(otherSubject, "sid-" + otherSubject);

        using var response = await app.PostLogoutTokenAsync(app.LogoutToken(subject, null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await first.VisitAsync("/Account/Profile")).Status);
        Assert.Equal(HttpStatusCode.Redirect, (await second.VisitAsync("/Account/Profile")).Status);
        Assert.Equal(HttpStatusCode.OK, (await other.VisitAsync("/Account/Profile")).Status);

        // the next sign-in through MatIdentity opens a new session without a password
        var again = await SignedInAsync(subject, "sid-c-" + subject);
        Assert.Equal(HttpStatusCode.OK, (await again.VisitAsync("/Account/Profile")).Status);
    }

    [DatabaseFact]
    public async Task An_unknown_subject_or_session_ends_nothing_and_is_no_error()
    {
        await app.EnsureAdministratorAsync();
        var subject = IdentityFactory.Subject();
        var browser = await SignedInAsync(subject, "sid-" + subject);

        Assert.Equal(HttpStatusCode.OK, (await app.PostLogoutTokenAsync(app.LogoutToken("sub-unknown-" + subject, null))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.PostLogoutTokenAsync(app.LogoutToken(null, "sid-unknown-" + subject))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.PostLogoutTokenAsync(app.LogoutToken("sub-unknown-" + subject, "sid-" + subject))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await browser.VisitAsync("/Account/Profile")).Status);
    }

    [DatabaseFact]
    public async Task A_token_of_another_key_or_one_used_twice_is_400_and_ends_nothing()
    {
        await app.EnsureAdministratorAsync();
        var subject = IdentityFactory.Subject();
        var browser = await SignedInAsync(subject, "sid-" + subject);
        var other = new SigningCredentials(new RsaSecurityKey(System.Security.Cryptography.RSA.Create(2048)) { KeyId = "test-key" }, SecurityAlgorithms.RsaSha256);

        Assert.Equal(HttpStatusCode.BadRequest, (await app.PostLogoutTokenAsync(app.LogoutToken(subject, "sid-" + subject, other))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.PostLogoutTokenAsync("not-a-token")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.VisitAsync("/Account/Profile")).Status);

        var once = app.LogoutToken("sub-unknown-" + subject, null);
        Assert.Equal(HttpStatusCode.OK, (await app.PostLogoutTokenAsync(once)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.PostLogoutTokenAsync(once)).StatusCode);
    }

    /// <summary>A browser signed in through MatIdentity with the session <paramref name="sessionId"/>.</summary>
    private async Task<IdentityBrowser> SignedInAsync(string subject, string sessionId)
    {
        var browser = new IdentityBrowser(app);
        Assert.Equal("/", await browser.SignInThroughIdentityAsync(IdentitySignInTests.Person(subject, subject + "@example.test", "user", sid: sessionId)));
        Assert.True(browser.HasSession);
        return browser;
    }
}

/// <summary>Without <c>MATIDENTITY_AUTHORITY</c> there is no back-channel logout.</summary>
[Collection(AppCollection.Name)]
public sealed class BackchannelLogoutWithoutIdentityTests(BizFactory app)
{
    [DatabaseFact]
    public async Task Without_matidentity_there_is_no_endpoint()
    {
        var endpoints = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        Assert.DoesNotContain(endpoints, e => e.RoutePattern.RawText?.TrimStart('/') == "signout-backchannel");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["logout_token"] = "a.b.c" });
        using var response = await app.ApiClient().PostAsync(new Uri("/signout-backchannel", UriKind.Relative), form);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
