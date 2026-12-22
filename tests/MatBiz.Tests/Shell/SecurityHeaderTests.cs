using MatBiz.Host.Shell;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Shell;

/// <summary>The security headers on every answer (pages, the platform's API, files of the web root and of MatUi, not found), and MAT_FRAME_ANCESTORS.</summary>
public sealed class SecurityHeaderTests
{
    private const string Policy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; " +
        "frame-src 'none'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    public static TheoryData<string> Addresses => new()
    {
        "/", "/sample", "/Settings/Connections", "/api", "/api/health", "/api/state", "/css/app.css", "/favicon.svg", "/_content/MatUi/js/matui.js", "/no-such-page",
    };

    [Theory]
    [MemberData(nameof(Addresses))]
    public async Task Every_answer_carries_the_headers(string address)
    {
        await using var app = new TestApp(db: null, sample: true);

        // not followed: a page answers nobody with the way to the sign-in (K-03), and that answer carries the headers too
        using var response = await app.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false }).GetAsync(new Uri(address, UriKind.Relative));

        Assert.Equal(Policy, SecurityHeaders.Policy);
        Assert.Equal(Policy, Header(response, "Content-Security-Policy"));
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("same-origin", Header(response, "Referrer-Policy"));
        Assert.Equal("camera=(), microphone=(), geolocation=()", Header(response, "Permissions-Policy"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
    }

    [Fact]
    public async Task MAT_FRAME_ANCESTORS_lets_that_origin_show_the_app_in_a_frame()
    {
        await using var app = new TestApp(db: null, sample: true);
        HttpClient client;
        using (new EnvironmentScope(new Dictionary<string, string?> { ["MAT_FRAME_ANCESTORS"] = "https://home.example" }))
        {
            client = app.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        }

        foreach (var address in new[] { "/", "/sample", "/api" })
        {
            using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
            var policy = Header(response, "Content-Security-Policy");
            Assert.Contains("frame-ancestors 'self' https://home.example", policy, StringComparison.Ordinal);
            Assert.DoesNotContain("frame-ancestors 'none'", policy, StringComparison.Ordinal);
            Assert.Contains("script-src 'self'", policy, StringComparison.Ordinal);
            Assert.Null(Header(response, "X-Frame-Options"));
        }
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values)
            ? string.Join(", ", values)
            : null;
}
