using System.Net;
using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Connections;
using MatBiz.Tests.Platform;
using MatBiz.Tests.Support;
using MatPlatform;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Connections;

/// <summary>The page "Verbindungen" (C-04) from the cards the packages registered. No database: opening the page needs none while nothing is connected.</summary>
public sealed class ConnectionsOverviewTests
{
    private const string Overview = "/Settings/Connections";
    private const string Page = "/Settings/Connections/MatCloud";

    [Fact]
    public async Task The_connections_page_lists_cards_from_the_registered_services()
    {
        var checks = new Counter();
        await using var app = new TestApp(db: null, sample: false);
        await using var admin = app.As(Acting.Admin);
        await using var with = admin.WithWebHostBuilder(b => b.ConfigureTestServices(services => services
            .AddSingleton(checks)
            .AddConnectionCard<LaterCard>()
            .AddConnectionCard<FirstCard>()
            .AddConnectionCard<BrokenCard>()));
        var client = with.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var html = await client.AssertPageAsync(Overview, "Verbindungen");

        // in their order around MatCloud (10), counted, at most four facts
        var places = new[] { "first", "matcloud", "later", "broken" }.Select(id => html.IndexOf($"data-connection=\"{id}\"", StringComparison.Ordinal)).ToList();
        Assert.All(places, p => Assert.True(p > 0));
        Assert.Equal(places.Order(), places);
        Assert.Contains("1 von 4 verbunden", html, StringComparison.Ordinal);
        Assert.Contains("Fakt 4", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Fakt 5", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/Settings/Connections/First\"", html, StringComparison.Ordinal);

        // "Alle prüfen": every card that has something to check, also after one that fails
        Assert.Contains(">Alle prüfen<", html, StringComparison.Ordinal);
        using var all = await client.PostFormAsync(Overview, new Dictionary<string, string>(), Overview + "?handler=Check");
        Assert.Equal(HttpStatusCode.Redirect, all.StatusCode);
        Assert.Equal(["broken", "first"], checks.Checked.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Without_any_platform_variable_the_page_says_not_connected()
    {
        var cloud = new FakeMatCloud();
        await using var app = new TestApp(db: null, sample: false);
        await using var admin = app.As(Acting.Admin);
        await using var with = admin.WithWebHostBuilder(b => b.ConfigureTestServices(services => CloudFactory.Hang(services, cloud)));
        HttpClient client;
        using (new EnvironmentScope(PlatformVariables.Cleared))
        {
            client = with.CreateClient();
        }

        var overview = await client.AssertPageAsync(Overview, "Verbindungen");
        Assert.Contains(">Nicht verbunden<", overview, StringComparison.Ordinal);
        Assert.Contains("0 von 1 verbunden", overview, StringComparison.Ordinal);
        Assert.Contains(">Mit MatCloud verbinden<", overview, StringComparison.Ordinal);
        Assert.Contains(">Weitere Anbindungen<", overview, StringComparison.Ordinal);

        // MatCloud is the card alone: no second row "Nicht verbunden" with a form that does nothing
        Assert.DoesNotContain("cloud.account", overview, StringComparison.Ordinal);
        Assert.DoesNotContain("Alle prüfen", overview, StringComparison.Ordinal);

        var page = await client.AssertPageAsync(Page, "MatCloud");
        Assert.Contains(">Mit MatCloud verbinden<", page, StringComparison.Ordinal);
        Assert.Contains("value=\"https://matcloud.info\"", page, StringComparison.Ordinal);
        Assert.Empty(cloud.Requests);
    }

    [Fact]
    public async Task Without_a_data_folder_the_page_says_so_and_connects_nobody()
    {
        var cloud = new FakeMatCloud();
        await using var app = new TestApp(db: null, sample: false);
        await using var admin = app.As(Acting.Admin);
        await using var with = admin.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            CloudFactory.Hang(services, cloud);
            services.AddSingleton(new MatCloudOptions { App = "matbiz", AppName = "MatBiz" });
        }));
        var client = with.CreateClient();

        var html = await client.AssertPageAsync(Page);
        Assert.Contains("MatBiz hat keinen Datenordner", html, StringComparison.Ordinal);
        Assert.Matches("<button[^>]*id=\"cloud-connect-button\"[^>]*disabled", html);

        using var refused = await client.PostFormAsync(Page, new Dictionary<string, string> { ["Server"] = FakeMatCloud.Server }, Page + "?handler=Connect");
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("MatBiz hat keinen Datenordner", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Empty(cloud.Requests);
    }

    private sealed class Counter
    {
        public List<string> Checked { get; } = [];
    }

    private static ConnectionCardDto Describe(string id, ConnectionState state, bool canCheck) =>
        new(id, "connections.MatCloud.Title", "connections.MatCloud.Text", "server", state, "Zustand " + id, "/Settings/Connections/First", "connections.Open")
        {
            CanCheck = canCheck,
            Facts = [.. Enumerable.Range(1, 5).Select(n => new ConnectionFactDto("clock", "Fakt " + n))],
        };

    private sealed class FirstCard(Counter counter) : IConnectionCard
    {
        public string Id => "first";

        public int Order => 5;

        public Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default) => Task.FromResult(Describe(Id, ConnectionState.Connected, canCheck: true));

        public Task<ConnectionCardDto> CheckAsync(CancellationToken ct = default)
        {
            counter.Checked.Add(Id);
            return DescribeAsync(ct);
        }
    }

    /// <summary>A card without a check of its own.</summary>
    private sealed class LaterCard : IConnectionCard
    {
        public string Id => "later";

        public int Order => 20;

        public Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default) => Task.FromResult(Describe(Id, ConnectionState.NotSetUp, canCheck: false));
    }

    private sealed class BrokenCard(Counter counter) : IConnectionCard
    {
        public string Id => "broken";

        public int Order => 30;

        public Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default) => Task.FromResult(Describe(Id, ConnectionState.Problem, canCheck: true));

        public Task<ConnectionCardDto> CheckAsync(CancellationToken ct = default)
        {
            counter.Checked.Add(Id);
            throw new InvalidOperationException("this card is broken");
        }
    }
}
