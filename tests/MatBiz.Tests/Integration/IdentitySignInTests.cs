using System.Net;
using System.Security.Claims;
using MatBiz.Sdk.Security;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Services.Auth;
using MatPlatform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace MatBiz.Tests.Integration;

/// <summary>Without <c>MATIDENTITY_AUTHORITY</c> nothing changes: the local sign-in form, as before.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class LocalSignInTests(AppFixture app)
{
    [DatabaseFact]
    public async Task The_sign_in_page_is_the_local_form()
    {
        await app.EnsureSetupAsync();
        var response = await app.NewClient().GetAsync("/Account/Login");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("id=\"login-form\"", html);
        Assert.DoesNotContain("MatIdentity", html);
    }
}

/// <summary>With <c>MATIDENTITY_AUTHORITY</c>: the automatic sign-in at MatIdentity, the local way in with <c>?local=1</c>, the sign-out at MatIdentity.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class IdentitySignInTests(IdentityAppFixture app)
{
    [DatabaseFact]
    public async Task The_sign_in_page_goes_straight_to_matidentity_with_code_and_pkce()
    {
        await app.EnsureSetupAsync();
        var response = await app.NewClient().GetAsync("/Account/Login?returnUrl=%2FAdmin");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.StartsWith(IdentityAppFixture.Authority + "/connect/authorize", location.OriginalString);
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("matbiz", query["client_id"].ToString());
        Assert.Equal("code", query["response_type"].ToString());
        Assert.Equal("S256", query["code_challenge_method"].ToString());
        Assert.False(string.IsNullOrEmpty(query["code_challenge"].ToString()));
        Assert.EndsWith("/signin-oidc", query["redirect_uri"].ToString());
        Assert.Equal(["openid", "profile", "email", "roles", "offline_access"], query["scope"].ToString().Split(' '));
    }

    [DatabaseFact]
    public async Task A_page_that_needs_a_sign_in_ends_at_matidentity()
    {
        await app.EnsureSetupAsync();
        var client = app.NewClient();
        var first = await client.GetAsync("/Account/Profile");
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Contains("/Account/Login", first.Headers.Location!.OriginalString);

        var second = await client.GetAsync(first.Headers.Location);
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.StartsWith(IdentityAppFixture.Authority, second.Headers.Location!.OriginalString);
    }

    [DatabaseFact]
    public async Task The_local_form_stays_reachable_and_works()
    {
        await app.EnsureSetupAsync();
        var client = app.NewClient();
        var html = await client.GetStringAsync("/Account/Login?local=1");
        Assert.Contains("id=\"login-form\"", html);
        Assert.Contains("Mit MatIdentity anmelden", html);

        await AppFixture.LoginAsync(client, AppFixture.AdminEmail, AppFixture.AdminPassword);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Account/Profile")).StatusCode);
    }

    [DatabaseFact]
    public async Task After_the_sign_out_there_is_no_automatic_sign_in()
    {
        await app.EnsureSetupAsync();
        var response = await app.NewClient().GetAsync("/Account/Login?signedOut=1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Mit MatIdentity anmelden", html);
        Assert.DoesNotContain("id=\"login-form\"", html);
    }

    [DatabaseFact]
    public async Task A_sign_in_through_matidentity_opens_a_session_and_the_sign_out_ends_it_there_too()
    {
        await app.EnsureSetupAsync();
        var browser = new IdentityBrowser(app);
        var subject = "sub-" + Guid.NewGuid().ToString("N")[..8];

        var target = await browser.SignInThroughIdentityAsync(new MatIdentityPerson(subject, subject + "@example.test", "Ines Identity", null, "user", "the.id.token",
            new ClaimsPrincipal()));

        Assert.Equal("/", target);
        Assert.Equal(HttpStatusCode.OK, (await browser.Client.GetAsync("/Account/Profile")).StatusCode);
        var user = await app.WithScopeAsync(sp => sp.GetRequiredService<PlatformDbContext>().User.AsNoTracking().SingleAsync(u => u.ExternalSubject == subject));
        var session = await app.WithScopeAsync(sp => sp.GetRequiredService<PlatformDbContext>().UserSession.AsNoTracking().SingleAsync(s => s.UserId == user.Id));
        Assert.Equal("the.id.token", session.IdToken);

        var token = await AppFixture.TokenAsync(browser.Client, "/Account/Profile");
        var signOut = await browser.Client.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));

        Assert.Equal(HttpStatusCode.Redirect, signOut.StatusCode);
        var location = signOut.Headers.Location!;
        Assert.StartsWith(IdentityAppFixture.Authority + "/connect/logout", location.OriginalString);
        Assert.Equal("the.id.token", QueryHelpers.ParseQuery(location.Query)["id_token_hint"].ToString());
        Assert.Equal(HttpStatusCode.Redirect, (await browser.Client.GetAsync("/Account/Profile")).StatusCode);
    }

    [DatabaseFact]
    public async Task A_local_session_signs_out_without_matidentity_and_without_the_automatic_sign_in()
    {
        await app.EnsureSetupAsync();
        var client = app.NewClient();
        await AppFixture.LoginAsync(client, AppFixture.AdminEmail, AppFixture.AdminPassword);

        var token = await AppFixture.TokenAsync(client, "/Account/Profile");
        var signOut = await client.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }));

        Assert.Equal(HttpStatusCode.Redirect, signOut.StatusCode);
        Assert.Equal("/Account/Login?signedOut=1", signOut.Headers.Location!.OriginalString);
    }

    [DatabaseFact]
    public async Task A_refused_person_lands_on_the_access_denied_page()
    {
        await app.EnsureSetupAsync();
        var target = await new IdentityBrowser(app).SignInThroughIdentityAsync(new MatIdentityPerson(" ", null, null, null, null, null, new ClaimsPrincipal()));
        Assert.Equal("/Account/AccessDenied", target);
    }
}

/// <summary>How a person signed in by MatIdentity becomes a local user (<see cref="UserService.SignInExternalAsync"/>).</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ExternalSignInTests(IdentityAppFixture app)
{
    [DatabaseFact]
    public async Task A_new_person_becomes_a_user_with_the_role_of_the_claim()
    {
        await app.EnsureSetupAsync();
        var subject = Subject();

        var result = await SignInAsync(new ExternalIdentity(subject, "Neu." + subject + "@Example.test", "Nora Neu", "nora", "admin"));

        var user = Assert.IsType<User>(result.User);
        Assert.Equal(subject, user.ExternalSubject);
        Assert.Equal("Nora Neu", user.DisplayName);
        Assert.Equal(("neu." + subject + "@example.test").ToLowerInvariant(), user.Email);
        Assert.Equal(PlatformRole.Admin, user.Role);
        Assert.Null(user.PasswordHash);

        // The second time the same user, found by sub (another address changes nothing).
        var again = await SignInAsync(new ExternalIdentity(subject, "other@example.test", "Other", null, "admin"));
        Assert.Equal(user.Id, again.User!.Id);
    }

    [DatabaseFact]
    public async Task Without_name_and_address_the_preferred_username_and_the_subject_are_used_and_without_role_claim_the_user_is_a_user()
    {
        await app.EnsureSetupAsync();
        var subject = Subject();

        var user = (await SignInAsync(new ExternalIdentity(subject, null, null, "bert", null))).User!;

        Assert.Equal("bert", user.DisplayName);
        Assert.Equal(subject + "@matidentity", user.Email);
        Assert.Equal(PlatformRole.User, user.Role);
    }

    [DatabaseFact]
    public async Task An_existing_user_with_the_same_email_is_not_linked_but_asks_for_its_password()
    {
        await app.EnsureSetupAsync();
        var anna = await AddUserAsync(app, "Anna");
        var count = await CountUsersAsync();

        var result = await SignInAsync(new ExternalIdentity(Subject(), anna.Email.ToUpperInvariant(), "Anna Example", null, "admin"));

        Assert.Null(result.User);
        Assert.Equal(anna.Id, result.LinkUserId);
        var stored = await FindAsync(app, anna.Id);
        Assert.Null(stored.ExternalSubject);
        Assert.Equal(PlatformRole.User, stored.Role);
        Assert.Equal(count, await CountUsersAsync());
    }

    [DatabaseFact]
    public async Task A_match_that_is_linked_to_another_subject_switched_off_or_deleted_is_refused()
    {
        await app.EnsureSetupAsync();
        var linked = await AddUserAsync(app, "Linked");
        var off = await AddUserAsync(app, "Off");
        var deleted = await AddUserAsync(app, "Deleted");
        await app.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<PlatformDbContext>();
            (await db.User.SingleAsync(u => u.Id == linked.Id)).ExternalSubject = Subject();
            (await db.User.SingleAsync(u => u.Id == off.Id)).IsActive = false;
            db.User.Remove(await db.User.SingleAsync(u => u.Id == deleted.Id));
            await db.SaveChangesAsync();
        });
        var count = await CountUsersAsync();

        foreach (var match in new[] { linked, off, deleted })
        {
            var result = await SignInAsync(new ExternalIdentity(Subject(), match.Email, "X", null, null));
            Assert.Null(result.User);
            Assert.Null(result.LinkUserId);
            Assert.NotNull(result.Error);
        }

        Assert.Equal(count, await CountUsersAsync());
    }

    [DatabaseFact]
    public async Task The_role_claim_wins_at_every_sign_in_and_without_it_the_local_role_stays()
    {
        await app.EnsureSetupAsync();
        var subject = Subject();
        Assert.Equal(PlatformRole.User, (await SignInAsync(new ExternalIdentity(subject, null, "R", null, "user"))).User!.Role);
        Assert.Equal(PlatformRole.Admin, (await SignInAsync(new ExternalIdentity(subject, null, "R", null, "admin"))).User!.Role);
        Assert.Equal(PlatformRole.Admin, (await SignInAsync(new ExternalIdentity(subject, null, "R", null, null))).User!.Role);
        Assert.Equal(PlatformRole.Admin, (await SignInAsync(new ExternalIdentity(subject, null, "R", null, "something-else"))).User!.Role);
        Assert.Equal(PlatformRole.User, (await SignInAsync(new ExternalIdentity(subject, null, "R", null, "user"))).User!.Role);
    }

    [DatabaseFact]
    public async Task The_last_administrator_is_not_demoted_by_a_claim()
    {
        await app.EnsureSetupAsync();
        var subject = Subject();
        var admin = (await SignInAsync(new ExternalIdentity(subject, null, "Last", null, "admin"))).User!;
        List<long> others = [];
        try
        {
            // Every other administrator switched off for a moment: this one is the last.
            others = await app.WithScopeAsync(async sp =>
            {
                var db = sp.GetRequiredService<PlatformDbContext>();
                var active = await db.User.Where(u => u.Id != admin.Id && u.Role == PlatformRole.Admin && u.IsActive).ToListAsync();
                active.ForEach(u => u.IsActive = false);
                await db.SaveChangesAsync();
                return active.Select(u => u.Id).ToList();
            });

            Assert.Equal(PlatformRole.Admin, (await SignInAsync(new ExternalIdentity(subject, null, "Last", null, "user"))).User!.Role);
        }
        finally
        {
            await app.WithScopeAsync(async sp =>
            {
                var db = sp.GetRequiredService<PlatformDbContext>();
                await db.User.Where(u => others.Contains(u.Id)).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, true));
            });
        }
    }

    [DatabaseFact]
    public async Task A_switched_off_or_deleted_user_stays_out_and_no_subject_is_refused()
    {
        await app.EnsureSetupAsync();
        var off = Subject();
        var gone = Subject();
        var offId = (await SignInAsync(new ExternalIdentity(off, null, "Off", null, null))).User!.Id;
        var goneId = (await SignInAsync(new ExternalIdentity(gone, null, "Gone", null, null))).User!.Id;
        await app.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<PlatformDbContext>();
            (await db.User.SingleAsync(u => u.Id == offId)).IsActive = false;
            db.User.Remove(await db.User.SingleAsync(u => u.Id == goneId));
            await db.SaveChangesAsync();
        });

        Assert.NotNull((await SignInAsync(new ExternalIdentity(off, null, "Off", null, "admin"))).Error);
        Assert.NotNull((await SignInAsync(new ExternalIdentity(gone, null, "Gone", null, "admin"))).Error);
        Assert.NotNull((await SignInAsync(new ExternalIdentity(" ", "x@example.test", "X", null, null))).Error);
    }

    [DatabaseFact]
    public async Task After_its_password_the_account_is_linked_once_and_a_taken_subject_is_not_linked_again()
    {
        await app.EnsureSetupAsync();
        var anna = await AddUserAsync(app, "Anna");
        var bert = await AddUserAsync(app, "Bert");
        var subject = Subject();

        var linked = await app.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<PlatformDbContext>();
            var users = sp.GetRequiredService<UserService>();
            var first = await users.LinkExternalAsync(await db.User.SingleAsync(u => u.Id == anna.Id), new ExternalIdentity(subject, null, null, null, "admin"));
            var again = await users.LinkExternalAsync(await db.User.SingleAsync(u => u.Id == anna.Id), new ExternalIdentity(Subject(), null, null, null, null));
            var other = await users.LinkExternalAsync(await db.User.SingleAsync(u => u.Id == bert.Id), new ExternalIdentity(subject, null, null, null, null));
            Assert.Null(again);
            Assert.Null(other);
            return first;
        });

        Assert.NotNull(linked);
        Assert.Equal(subject, (await FindAsync(app, anna.Id)).ExternalSubject);
        Assert.Equal(PlatformRole.Admin, (await FindAsync(app, anna.Id)).Role);
        Assert.Null((await FindAsync(app, bert.Id)).ExternalSubject);
        Assert.Equal(anna.Id, (await SignInAsync(new ExternalIdentity(subject, null, null, null, null))).User!.Id);
    }

    private Task<ExternalSignIn> SignInAsync(ExternalIdentity identity)
        => app.WithScopeAsync(sp => sp.GetRequiredService<UserService>().SignInExternalAsync(identity));

    private Task<int> CountUsersAsync() => app.WithScopeAsync(sp => sp.GetRequiredService<PlatformDbContext>().User.IgnoreQueryFilters().CountAsync());

    private static string Subject() => "sub-" + Guid.NewGuid().ToString("N")[..10];

    /// <summary>A local user with a password (<c>{name}-Passwort-2026</c>) and an address of its own.</summary>
    internal static Task<User> AddUserAsync(AppFixture app, string name)
        => app.WithScopeAsync(sp => sp.GetRequiredService<UserService>().CreateAsync(
            $"{name.ToLowerInvariant()}.{Guid.NewGuid().ToString("N")[..6]}@example.test", name, PlatformRole.User, Password(name)));

    internal static string Password(string name) => name + "-Passwort-2026";

    internal static Task<User> FindAsync(AppFixture app, long id)
        => app.WithScopeAsync(sp => sp.GetRequiredService<PlatformDbContext>().User.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.Id == id));
}

/// <summary>
/// The attack this guards against: someone puts the address of another person into their own MatBiz account; at that person's first sign-in through
/// MatIdentity they would land in the attacker's account. The account is linked only after its own password (and second factor).
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class PendingLinkTests(IdentityAppFixture app)
{
    private const string LinkTarget = "/Account/Login?local=1&link=1";

    [DatabaseFact]
    public async Task A_pre_claimed_address_does_not_let_the_person_into_that_account()
    {
        await app.EnsureSetupAsync();
        var mallory = await ExternalSignInTests.AddUserAsync(app, "Mallory");
        var browser = new IdentityBrowser(app);

        var target = await browser.SignInThroughIdentityAsync(Person("sub-victim-" + mallory.Id, mallory.Email, null));

        Assert.Equal(LinkTarget, target);
        Assert.Null((await ExternalSignInTests.FindAsync(app, mallory.Id)).ExternalSubject);
        Assert.False(await AnyWithSubjectAsync("sub-victim-" + mallory.Id));
        // Not signed in as anybody.
        Assert.Equal(HttpStatusCode.Redirect, (await browser.Client.GetAsync("/Account/Profile")).StatusCode);

        var page = await browser.Client.GetStringAsync(LinkTarget);
        Assert.Contains("id=\"login-link\"", page);
        Assert.Contains(mallory.Email, page);
        Assert.Contains("id=\"login-form\"", page);
    }

    [DatabaseFact]
    public async Task The_local_sign_in_of_the_matched_account_links_it()
    {
        await app.EnsureSetupAsync();
        var vera = await ExternalSignInTests.AddUserAsync(app, "Vera");
        var subject = "sub-vera-" + vera.Id;
        var browser = new IdentityBrowser(app);
        Assert.Equal(LinkTarget, await browser.SignInThroughIdentityAsync(Person(subject, vera.Email, "admin")));

        var response = await browser.SignInLocallyAsync(vera.Email, ExternalSignInTests.Password("Vera"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var linked = await ExternalSignInTests.FindAsync(app, vera.Id);
        Assert.Equal(subject, linked.ExternalSubject);
        Assert.Equal(PlatformRole.Admin, linked.Role);
        Assert.False(browser.HasPendingLink);
        Assert.Equal(HttpStatusCode.OK, (await browser.Client.GetAsync("/Account/Profile")).StatusCode);
        Assert.True(await app.WithScopeAsync(sp => sp.GetRequiredService<PlatformDbContext>().AuditLog
            .AnyAsync(a => a.Action == "user.link.matidentity" && a.EntityId == vera.Id)));
        // The session keeps the ID token for the sign-out at MatIdentity.
        Assert.Equal(subject + ".id.token", await app.WithScopeAsync(sp => sp.GetRequiredService<PlatformDbContext>().UserSession
            .Where(s => s.UserId == vera.Id).Select(s => s.IdToken).SingleAsync()));

        // The next sign-in through MatIdentity goes straight into the account.
        Assert.Equal("/", await new IdentityBrowser(app).SignInThroughIdentityAsync(Person(subject, vera.Email, null)));
    }

    [DatabaseFact]
    public async Task With_a_second_factor_the_account_is_linked_only_after_the_code()
    {
        await app.EnsureSetupAsync();
        var tara = await ExternalSignInTests.AddUserAsync(app, "Tara");
        var secret = await app.WithScopeAsync(async sp =>
        {
            var user = await sp.GetRequiredService<PlatformDbContext>().User.SingleAsync(u => u.Id == tara.Id);
            var twoFactor = sp.GetRequiredService<TwoFactorService>();
            var enrollment = await twoFactor.BeginEnrollmentAsync(user);
            Assert.NotNull(await twoFactor.ConfirmEnrollmentAsync(user, MatBiz.Core.Security.Totp.Code(enrollment.Secret, MatBiz.Core.Security.Totp.StepOf(DateTimeOffset.UtcNow) - 1)));
            return enrollment.Secret;
        });
        var subject = "sub-tara-" + tara.Id;
        var browser = new IdentityBrowser(app);
        Assert.Equal(LinkTarget, await browser.SignInThroughIdentityAsync(Person(subject, tara.Email, null)));

        var first = await browser.SignInLocallyAsync(tara.Email, ExternalSignInTests.Password("Tara"));
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Contains("/Account/TwoFactor", first.Headers.Location!.OriginalString);
        Assert.Null((await ExternalSignInTests.FindAsync(app, tara.Id)).ExternalSubject);

        var code = MatBiz.Core.Security.Totp.Code(secret, MatBiz.Core.Security.Totp.StepOf(DateTimeOffset.UtcNow));
        var second = await AppFixture.PostFormAsync(browser.Client, "/Account/TwoFactor", new Dictionary<string, string> { ["Code"] = code });

        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Equal(subject, (await ExternalSignInTests.FindAsync(app, tara.Id)).ExternalSubject);
        Assert.False(browser.HasPendingLink);
    }

    [DatabaseFact]
    public async Task Another_account_signing_in_links_nothing()
    {
        await app.EnsureSetupAsync();
        var walter = await ExternalSignInTests.AddUserAsync(app, "Walter");
        var subject = "sub-walter-" + walter.Id;
        var browser = new IdentityBrowser(app);
        Assert.Equal(LinkTarget, await browser.SignInThroughIdentityAsync(Person(subject, walter.Email, "admin")));

        var response = await browser.SignInLocallyAsync(AppFixture.AdminEmail, AppFixture.AdminPassword);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Null((await ExternalSignInTests.FindAsync(app, walter.Id)).ExternalSubject);
        Assert.False(await AnyWithSubjectAsync(subject));
        Assert.False(browser.HasPendingLink);

        // The link is gone: Walter's own sign-in afterwards links nothing either.
        await new IdentityBrowser(app).SignInLocallyAsync(walter.Email, ExternalSignInTests.Password("Walter"));
        Assert.Null((await ExternalSignInTests.FindAsync(app, walter.Id)).ExternalSubject);
    }

    [DatabaseFact]
    public async Task Cancel_deletes_the_pending_link()
    {
        await app.EnsureSetupAsync();
        var clara = await ExternalSignInTests.AddUserAsync(app, "Clara");
        var browser = new IdentityBrowser(app);
        Assert.Equal(LinkTarget, await browser.SignInThroughIdentityAsync(Person("sub-clara-" + clara.Id, clara.Email, null)));

        var cancel = await AppFixture.PostFormAsync(browser.Client, LinkTarget, new Dictionary<string, string>(), "/Account/Login?handler=CancelLink");

        Assert.Equal(HttpStatusCode.Redirect, cancel.StatusCode);
        Assert.Equal("/Account/Login?local=1", cancel.Headers.Location!.OriginalString);
        Assert.False(browser.HasPendingLink);
        var page = await browser.Client.GetStringAsync(LinkTarget);
        Assert.DoesNotContain("id=\"login-link\"", page);
        Assert.Contains("id=\"login-link-expired\"", page);

        await browser.SignInLocallyAsync(clara.Email, ExternalSignInTests.Password("Clara"));
        Assert.Null((await ExternalSignInTests.FindAsync(app, clara.Id)).ExternalSubject);
    }

    [DatabaseFact]
    public async Task An_expired_or_forged_pending_link_is_ignored()
    {
        await app.EnsureSetupAsync();
        var erik = await ExternalSignInTests.AddUserAsync(app, "Erik");
        var subject = "sub-erik-" + erik.Id;
        var link = new MatIdentityPendingLink(subject, erik.Email, "Erik", null, "admin", null, erik.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var json = System.Text.Json.JsonSerializer.Serialize(link, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        var provider = app.Services.GetRequiredService<IDataProtectionProvider>();
        var protector = provider.CreateProtector(MatIdentityPendingLink.Purpose).ToTimeLimitedDataProtector();
        var otherPurpose = provider.CreateProtector("Another.Purpose").ToTimeLimitedDataProtector();

        string[] values =
        [
            protector.Protect(json, DateTimeOffset.UtcNow.AddSeconds(-1)),
            "CfDJ8forged-" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)),
            otherPurpose.Protect(json, TimeSpan.FromMinutes(5)),
        ];

        foreach (var value in values)
        {
            var browser = new IdentityBrowser(app);
            browser.SetPendingLink(value);

            var page = await browser.Client.GetStringAsync(LinkTarget);
            Assert.DoesNotContain("id=\"login-link\"", page);
            Assert.Contains("id=\"login-link-expired\"", page);

            Assert.Equal(HttpStatusCode.Redirect, (await browser.SignInLocallyAsync(erik.Email, ExternalSignInTests.Password("Erik"))).StatusCode);
            Assert.Null((await ExternalSignInTests.FindAsync(app, erik.Id)).ExternalSubject);
            Assert.Equal(PlatformRole.User, (await ExternalSignInTests.FindAsync(app, erik.Id)).Role);
        }

        // The same link with time left does link: the values above failed for their age, forgery or purpose only.
        var fresh = new IdentityBrowser(app);
        fresh.SetPendingLink(protector.Protect(json, DateTimeOffset.UtcNow.AddMinutes(5)));
        await fresh.SignInLocallyAsync(erik.Email, ExternalSignInTests.Password("Erik"));
        Assert.Equal(subject, (await ExternalSignInTests.FindAsync(app, erik.Id)).ExternalSubject);
    }

    private static MatIdentityPerson Person(string subject, string email, string? role)
        => new(subject, email, subject, null, role, subject + ".id.token", new ClaimsPrincipal());

    private Task<bool> AnyWithSubjectAsync(string subject)
        => app.WithScopeAsync(sp => sp.GetRequiredService<PlatformDbContext>().User.IgnoreQueryFilters().AnyAsync(u => u.ExternalSubject == subject));
}

/// <summary>A browser with its own cookies; the callback of MatIdentity (<c>/signin-oidc</c>) is run in the application's services and its cookies are handed over.</summary>
internal sealed class IdentityBrowser
{
    private static readonly Uri Base = new("http://localhost");
    private readonly AppFixture _app;
    private readonly CookieContainer _cookies = new();

    public IdentityBrowser(AppFixture app)
    {
        _app = app;
        Client = app.CreateDefaultClient(Base, new CookieContainerHandler(_cookies));
    }

    public HttpClient Client { get; }

    public bool HasPendingLink => _cookies.GetCookies(Base)[MatIdentityPendingLink.CookieName] is { Expired: false } cookie && cookie.Value.Length > 0;

    public void SetPendingLink(string value) => _cookies.Add(Base, new Cookie(MatIdentityPendingLink.CookieName, value, "/"));

    /// <summary>What <c>/signin-oidc</c> does after MatIdentity signed the person in; the cookies it sets go into this browser.</summary>
    public async Task<string> SignInThroughIdentityAsync(MatIdentityPerson person)
    {
        using var scope = _app.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Scheme = "http";
        http.Request.Host = new HostString("localhost");
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = http;
        try
        {
            var target = await MatIdentitySignIn.CompleteSignInAsync(http, person);
            foreach (var cookie in SetCookieHeaderValue.ParseList(http.Response.Headers.SetCookie.Select(x => x ?? string.Empty).ToList()))
            {
                _cookies.Add(Base, new Cookie(cookie.Name.Value!, cookie.Value.Value, "/"));
            }

            return target;
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    public Task<HttpResponseMessage> SignInLocallyAsync(string email, string password)
        => AppFixture.PostFormAsync(Client, "/Account/Login?local=1", new Dictionary<string, string> { ["Input.Email"] = email, ["Input.Password"] = password });
}
