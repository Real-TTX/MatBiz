using System.Net;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Platform;

/// <summary>The page "Verbindungen" (/Settings/Connections): MatPlatform's Connections area, for administrators only; and the app without any platform variable.</summary>
public sealed class ConnectionsPageTests
{
    [Fact]
    public async Task Someone_who_is_no_administrator_gets_403()
    {
        await using var app = new TestApp(db: null, sample: false);
        await using var person = app.As(Acting.Person);

        using var response = await person.CreateClient().GetAsync(new Uri("/Settings/Connections", UriKind.Relative));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task An_administrator_sees_the_connections_area()
    {
        await using var app = new TestApp(db: null, sample: false);
        await using var admin = app.As(Acting.Admin);

        var html = await admin.CreateClient().GetStringAsync(new Uri("/Settings/Connections", UriKind.Relative));

        Assert.Contains("<title>Verbindungen · MatBiz</title>", html, StringComparison.Ordinal);
        // MatPlatform's area (it draws nothing for someone ConnectionsAccess refuses); MatBiz uses nothing of other apps yet, so it has no form
        Assert.Contains("data-connections", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<mat-connections", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Without_any_platform_variable_the_app_signs_in_and_describes_itself()
    {
        // BizFactory takes every MAT_*, MATIDENTITY_* and MATSMTP_* variable away
        await using var app = new BizFactory();
        var admin = await app.CreateAccountAsync(role: Contracts.Accounts.AccountRole.Admin);
        var browser = await app.LoginAsync(admin.Email);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(new Uri("/Settings/Connections", UriKind.Relative))).StatusCode);

        using var response = await app.ApiClient().GetAsync(new Uri("/api", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Empty(MatPlatform.MatPlatformValidator.Validate(text, PlatformIcons.Of(app.Services)));
        Assert.Contains("\"apiKey\":false", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_app_starts_without_any_platform_variable()
    {
        await using var app = new TestApp(db: null, sample: true);
        await using var admin = app.As(Acting.Admin);
        HttpClient client;
        using (new EnvironmentScope(PlatformVariables.Cleared))
        {
            client = admin.CreateClient();
        }

        foreach (var address in new[] { "/", "/sample", "/api" })
        {
            using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{address}: {(int)response.StatusCode}");
        }
    }
}
