using System.Net;
using System.Net.Http.Json;
using MatBiz.Host.Platform;
using MatBiz.Tests.Support;
using MatPlatform;
using MatUi.Razor;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Platform;

/// <summary>MatBiz's description of itself for the platform (MatPlatform 2.7.0, contract 2) and the endpoints under /api.</summary>
public sealed class PlatformDefinitionTests
{
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task The_description_is_valid(string language)
    {
        // the icons of MatUi's sprite, as the app has it in its web root (the package's file)
        await using var app = new TestApp(db: null, sample: false);
        var sprite = app.Services.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider.GetFileInfo(UiAssets.Sprite);
        Assert.True(sprite.Exists && sprite.PhysicalPath is not null, UiAssets.Sprite);
        var icons = MatPlatformValidator.ReadSprite(sprite.PhysicalPath!);
        Assert.Contains("dashboard", icons);

        var definition = MatPlatformBuilder.Build(AppPlatform.Describe, language);

        Assert.Empty(MatPlatformValidator.Validate(definition, icons));
        Assert.Equal(["overview"], definition.Pages.Select(p => p.Id));
        Assert.Equal(["version", "database"], definition.State.Select(s => s.Key));
        Assert.Equal(["admin"], definition.Roles!.Select(r => r.Key));
        Assert.Equal(language == "de" ? "Modulares ERP" : "Modular ERP", definition.App.Description);
        Assert.Equal(language == "de" ? "Übersicht" : "Overview", definition.Pages[0].Label);
        Assert.True(File.Exists(Path.Combine(SourceTree.Src, "MatBiz", "wwwroot", definition.App.Icon!.TrimStart('/'))), definition.App.Icon);
    }

    [Fact]
    public async Task The_api_answers_anonymously_with_matbiz_its_accent_and_contract_2()
    {
        await using var app = new TestApp(db: null, sample: false);

        var definition = await app.CreateClient().GetFromJsonAsync<MatApiDefinition>(new Uri("/api", UriKind.Relative), MatApiDefinition.Json);

        Assert.NotNull(definition);
        Assert.Equal("matbiz", definition.App.Id);
        Assert.Equal("MatBiz", definition.App.Name);
        Assert.Equal("#17b0a7", definition.App.Accent);
        Assert.Equal(AppPlatform.Accent, definition.App.Accent);
        Assert.Equal(2, definition.Contract);
    }

    [Fact]
    public async Task The_state_wants_the_key()
    {
        await using var app = new TestApp(db: null, sample: false);
        HttpClient client;
        using (new EnvironmentScope(new Dictionary<string, string?> { ["MAT_API_KEY"] = "test-key-of-the-state" }))
        {
            client = app.CreateClient();
        }

        using var without = await client.GetAsync(new Uri("/api/state", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, without.StatusCode);

        using var wrong = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/state", UriKind.Relative));
        wrong.Headers.Add("X-Api-Key", "another-key");
        using var refused = await client.SendAsync(wrong);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/state", UriKind.Relative));
        request.Headers.Add("X-Api-Key", "test-key-of-the-state");
        using var with = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, with.StatusCode);
        var body = await with.Content.ReadAsStringAsync();
        Assert.Contains("\"version\"", body, StringComparison.Ordinal);
        Assert.Contains("\"database\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_key_the_state_is_closed_to_everyone()
    {
        await using var app = new TestApp(db: null, sample: false);
        HttpClient client;
        using (new EnvironmentScope(PlatformVariables.Cleared))
        {
            client = app.CreateClient();
        }

        using var response = await client.GetAsync(new Uri("/api/state", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

/// <summary>The variables of the platform, all unset: the app as it starts on its own (no Mattiverse, no MatIdentity, no MatSMTP).</summary>
public static class PlatformVariables
{
    public static IReadOnlyDictionary<string, string?> Cleared { get; } = new[]
    {
        "MAT_API_KEY", "MAT_PUBLIC_URL", "MAT_INTERNAL_URL", "MAT_FRAME_ANCESTORS",
        "MATIDENTITY_AUTHORITY", "MATIDENTITY_CLIENT_ID", "MATIDENTITY_CLIENT_SECRET", "MATIDENTITY_INTERNAL_URL",
        "MATSMTP_HOST", "MATSMTP_PORT", "MATSMTP_USERNAME", "MATSMTP_PASSWORD", "MATSMTP_FROM", "MATSMTP_TLS",
    }.ToDictionary(k => k, _ => (string?)null);
}
