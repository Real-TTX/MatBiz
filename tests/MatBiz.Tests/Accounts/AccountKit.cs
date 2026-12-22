using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Host.Accounts;
using MatBiz.Host.Accounts.Security;
using MatBiz.Host.Accounts.Web;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Accounts;

/// <summary>Signing in through the pages, the codes of the second step, the cookie of a session.</summary>
internal static partial class AccountKit
{
    /// <summary>Posts the sign-in form of <c>/Account/Login</c>.</summary>
    public static Task<HttpResponseMessage> PostLoginAsync(this HttpClient client, string email, string password, string? returnUrl = null)
    {
        var fields = new Dictionary<string, string> { ["Email"] = email, ["Password"] = password };
        if (returnUrl is not null)
        {
            fields["ReturnUrl"] = returnUrl;
        }

        return client.PostFormAsync("/Account/Login", fields);
    }

    /// <summary>Posts a code to <c>/Account/TwoFactor</c>.</summary>
    public static Task<HttpResponseMessage> PostCodeAsync(this HttpClient client, string code) =>
        client.PostFormAsync("/Account/TwoFactor", new Dictionary<string, string> { ["Code"] = code });

    /// <summary>Signs out with the form of the profile page.</summary>
    public static Task<HttpResponseMessage> LogoutAsync(this HttpClient client) =>
        client.PostFormAsync("/Account/Profile", new Dictionary<string, string>(), "/Account/Logout");

    /// <summary>The status of <paramref name="url"/> and where it leads (null without a redirect).</summary>
    public static async Task<(HttpStatusCode Status, string? Location)> VisitAsync(this HttpClient client, string url)
    {
        using var response = await client.GetAsync(new Uri(url, UriKind.Relative));
        return (response.StatusCode, response.Headers.Location?.OriginalString);
    }

    /// <summary>The value of the session cookie a response sets; null when it sets none.</summary>
    public static string? SessionCookieOf(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.Where(c => c.StartsWith(SessionCookie.CookieName + "=", StringComparison.Ordinal))
                .Select(c => c[(SessionCookie.CookieName.Length + 1)..c.IndexOf(';', StringComparison.Ordinal)])
                .FirstOrDefault(v => v.Length > 0)
            : null;

    /// <summary>The page's text of an answer, entities decoded.</summary>
    public static async Task<string> TextOf(HttpResponseMessage response) => WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    /// <summary>The code of the authenticator app for <paramref name="secret"/> at the fixture's time.</summary>
    public static string Code(this BizFactory app, string secret) => Totp.Code(secret, Totp.StepOf(app.Clock.GetUtcNow()));

    /// <summary>The key of the second step the security page shows while it is set up.</summary>
    public static string SecretOf(string html) => SecretField().Match(html) is { Success: true } m ? m.Groups[1].Value : throw new InvalidOperationException("No key on the page.");

    /// <summary>Switches the second step of <paramref name="account"/> on through its service; returns the secret and the recovery codes.</summary>
    public static async Task<(string Secret, IReadOnlyList<string> Codes)> EnableSecondStepAsync(this BizFactory app, TestAccount account)
    {
        var person = TestActors.Member(account.PersonId);
        var enrollment = await app.AsAsync(person, sp => sp.GetRequiredService<TwoFactorService>().BeginEnrollmentAsync());
        var codes = await app.AsAsync(person, sp => sp.GetRequiredService<TwoFactorService>().ConfirmEnrollmentAsync(app.Code(enrollment.Secret)));

        // the code of the confirmation is used: the next one is due in the next step
        app.Clock.Advance(TimeSpan.FromSeconds(Totp.StepSeconds));
        return (enrollment.Secret, codes ?? throw new InvalidOperationException("The first code was refused."));
    }

    /// <summary>An actor who administers the installation for the services (a person id that is no account).</summary>
    public static BizActor Administrator => TestActors.Administrator(987_654_321);

    [GeneratedRegex("id=\"totp-secret\">([A-Z2-7]+)<")]
    private static partial Regex SecretField();
}
