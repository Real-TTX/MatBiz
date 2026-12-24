using System.Text.Json;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Todos;
using MatBiz.Tests.Client;
using MatBiz.Tests.Notifications;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Home;

/// <summary>The page "Heute" (<c>/</c>, K-18) and <c>GET home</c>: head, switch, every kind of tile, the card, the period, the empty state, charts both ways.</summary>
[Collection(HomeCollection.Name)]
public sealed partial class HomePageTests(HomeFactory app)
{
    [DatabaseFact]
    public async Task The_page_shows_greeting_switch_every_kind_of_tile_and_the_card()
    {
        var company = await app.CompanyWithTilesAsync("Startseite");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ITodos>().CreateAsync(new TodoInput("Angebot nachfassen")));

        var html = await client.AssertPageAsync("/", "Heute");
        Assert.Contains("<h1 id=\"home-greeting\">Guten Morgen, Test</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<span id=\"home-date\">Montag, 15. Juni 2026</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span id=\"home-due\" data-due=\"0\">Heute ist nichts fällig</span>", html, StringComparison.Ordinal);
        Assert.Contains("<nav class=\"mat-seg\" aria-label=\"Zeitraum\" id=\"home-period\">", html, StringComparison.Ordinal);
        Assert.Contains("<a class=\"mat-seg__btn is-active\" href=\"/?period=month\" aria-current=\"page\" data-period=\"month\">Monat</a>", html, StringComparison.Ordinal);
        Assert.Contains("<a class=\"mat-seg__btn\" href=\"/?period=year\" data-period=\"year\">Jahr</a>", html, StringComparison.Ordinal);
        Assert.Contains("class=\"mat-grid mat-grid--4\" id=\"home-tiles\"", html, StringComparison.Ordinal);

        // a tile of every kind, the wide ones over two columns, in the order of the tiles
        Assert.Equal(
            ["tileone.revenue:kpi", "tiletwo.flaky:kpi", "tiletwo.latest:list", "tiletwo.stock:meter", "tileone.chart:chart", "kernel.todos:todos"],
            TileRegex().Matches(html).Select(m => m.Groups["id"].Value + ":" + m.Groups["kind"].Value).Where(t => !t.StartsWith("sample.", StringComparison.Ordinal) && !ProductModules.Owns(t)));
        Assert.Contains("<section class=\"mat-card mat-col-2\" data-tile=\"tiletwo.latest\"", html, StringComparison.Ordinal);
        Assert.Contains("<section class=\"mat-card\" data-tile=\"tileone.revenue\"", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"mat-stat__delta mat-stat__delta--up\">+12,4 %</span>", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"mat-pill mat-pill--warn\">3 offen</span>", html, StringComparison.Ordinal);
        Assert.Contains("48.920,00", html, StringComparison.Ordinal);

        // the list shows five rows of seven, each cell with its label; the meter is filled from data-value
        Assert.Contains("data-label=\"Kunde\"", html, StringComparison.Ordinal);
        Assert.Contains("RE-5", html, StringComparison.Ordinal);
        Assert.DoesNotContain("RE-6", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"mat-pill mat-pill--ok\">Bezahlt</span>", html, StringComparison.Ordinal);
        Assert.Contains("data-value=\"20\" data-tone=\"error\"", html, StringComparison.Ordinal);

        // the card "Zu erledigen" with its count, its link and the point
        Assert.Contains("data-todo-count=\"1\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/Todos\" data-tile-more>Alle Aufgaben</a>", html, StringComparison.Ordinal);
        Assert.Contains("Angebot nachfassen", html, StringComparison.Ordinal);
        Assert.Contains("action=\"/Todos?handler=Close\"", html, StringComparison.Ordinal);

        // no inline style, no inline script on the page
        var main = html[html.IndexOf("<main", StringComparison.Ordinal)..html.IndexOf("</main>", StringComparison.Ordinal)];
        Assert.DoesNotContain(" style=", main, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", main, StringComparison.Ordinal);
        Assert.DoesNotContain("home-empty", main, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_period_reaches_the_tiles_is_remembered_and_an_unknown_one_is_the_month()
    {
        var company = await app.CompanyWithTilesAsync("Zeitraumseite");
        var account = await app.CreatePersonAsync(company.Id, "manager");
        var browser = await app.LoginAsync(account.Email);

        var year = await browser.AssertPageAsync("/?period=year", "Heute");
        Assert.Contains("data-period=\"year\">Jahr</a>", ActiveOf(year), StringComparison.Ordinal);
        Assert.Equal((HomePeriod.Year, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), Asked(company.Id));

        // the page remembers the choice of the person
        var again = await browser.AssertPageAsync("/", "Heute");
        Assert.Contains("data-period=\"year\"", ActiveOf(again), StringComparison.Ordinal);
        Assert.Equal(HomePeriod.Year, Asked(company.Id).Period);

        await browser.AssertPageAsync("/?period=week", "Heute");
        Assert.Equal((HomePeriod.Week, new DateOnly(2026, 6, 15), new DateOnly(2026, 6, 21)), Asked(company.Id));

        // an unknown value falls back to the month
        var unknown = await browser.AssertPageAsync("/?period=decade", "Heute");
        Assert.Contains("data-period=\"month\"", ActiveOf(unknown), StringComparison.Ordinal);
        Assert.Equal((HomePeriod.Month, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30)), Asked(company.Id));
    }

    [DatabaseFact]
    public async Task Without_mat_chart_the_series_are_a_table_with_it_a_figure()
    {
        var company = await app.CompanyWithTilesAsync("Diagramm");
        var client = app.ClientAs(TestActors.Admin(company.Id));

        // the default since MatUi 0.20.0
        Assert.True(app.View.MatChart);
        var figure = Card(await client.TextAsync("/"), "tileone.chart");
        Assert.Contains("<figure class=\"mat-chart\" data-chart=\"bar\">", figure, StringComparison.Ordinal);
        Assert.Contains("<table class=\"mat-table mat-chart__data\">", figure, StringComparison.Ordinal);
        Assert.Contains("<th scope=\"row\">Feb</th>", figure, StringComparison.Ordinal);
        Assert.Contains("<td class=\"mat-num\" data-label=\"2025\" data-value=\"150\">150,00 €</td>", figure, StringComparison.Ordinal);
        Assert.DoesNotContain("mat-meter", figure, StringComparison.Ordinal);

        // the script asks only whether the attribute is there: it stands at the running row and at no other
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(figure, "data-partial"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(figure, "data-comparison"));

        string chart;
        app.View.MatChart = false;
        try
        {
            chart = Card(await client.TextAsync("/"), "tileone.chart");
        }
        finally
        {
            app.View.MatChart = true;
        }

        Assert.Contains("data-chart-table", chart, StringComparison.Ordinal);
        Assert.DoesNotContain("class=\"mat-chart\"", chart, StringComparison.Ordinal);
        Assert.Contains("<th scope=\"col\" data-comparison=\"true\">2025</th>", chart, StringComparison.Ordinal);
        Assert.Contains("<td data-label=\"2026\" data-value=\"200\">", chart, StringComparison.Ordinal);
        Assert.Contains("<div class=\"mat-meter__fill\" data-value=\"100\"></div>", chart, StringComparison.Ordinal);
        Assert.Contains("<tr data-partial=\"true\">", chart, StringComparison.Ordinal);
        Assert.Contains("href=\"/tileone/Reports\" data-tile-more>Auswertungen</a>", chart, StringComparison.Ordinal);
        Assert.DoesNotContain("<svg", chart, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Without_a_tile_and_without_a_point_the_page_shows_its_empty_state()
    {
        var company = await app.CreateCompanyAsync("Leere Seite " + Guid.NewGuid().ToString("N")[..6]);
        await app.SwitchAsync(company.Id, "sample", false);
        foreach (var product in ProductModules.OffOrder)
        {
            await app.SwitchAsync(company.Id, product, false);
        }

        var html = await app.ClientAs(TestActors.Admin(company.Id)).AssertPageAsync("/", "Heute");
        Assert.Contains("id=\"home-empty\"", html, StringComparison.Ordinal);
        Assert.Contains("Noch nichts für heute", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/Settings/Modules\" id=\"home-empty-modules\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"home-tiles\"", html, StringComparison.Ordinal);

        // one who may not switch modules gets no link
        var plain = await app.ClientAs(TestActors.Person(company.Id)).AssertPageAsync("/", "Heute");
        Assert.Contains("id=\"home-empty\"", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("home-empty-modules", plain, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_api_answers_the_tiles_of_the_page()
    {
        var company = await app.CompanyWithTilesAsync("Schnittstelle");
        var account = await app.CreatePersonAsync(company.Id, "manager");
        var page = await (await app.LoginAsync(account.Email)).AssertPageAsync("/?period=quarter", "Heute");
        var client = app.Bearer(await app.DeviceTokenAsync(account), company.AppId);

        var home = await client.JsonAsync(ClientKit.Api + "home?period=quarter");
        var ids = home.GetProperty("tiles").EnumerateArray().Select(t => t.GetProperty("id").GetString()!).ToList();
        Assert.NotEmpty(ids);
        Assert.Equal(TileRegex().Matches(page).Select(m => m.Groups["id"].Value), ids);
        Assert.Equal("Quarter", home.GetProperty("period").GetString());
        Assert.Equal("2026-04-01", home.GetProperty("from").GetString());
        var chart = home.GetProperty("tiles").EnumerateArray().Single(t => t.GetProperty("id").GetString() == "tileone.chart");
        Assert.Equal(("Chart", "Wide"), (chart.GetProperty("kind").GetString(), chart.GetProperty("size").GetString()));
        Assert.Equal(200m, chart.GetProperty("chart").GetProperty("series")[0].GetProperty("values")[1].GetDecimal());
        Assert.Equal(JsonValueKind.Array, home.GetProperty("todos").ValueKind);

        // without a period the one remembered; an unknown one is the month
        Assert.Equal("Quarter", (await client.JsonAsync(ClientKit.Api + "home")).GetProperty("period").GetString());
        Assert.Equal("Month", (await client.JsonAsync(ClientKit.Api + "home?period=decade")).GetProperty("period").GetString());
    }

    private (HomePeriod Period, DateOnly From, DateOnly To) Asked(long company)
    {
        var context = app.Probe.Asked[(company, "tiletwo.latest")];
        return (context.Period, context.From, context.To);
    }

    /// <summary>The active button of the switch.</summary>
    private static string ActiveOf(string html) => ActiveRegex().Match(html).Value;

    /// <summary>The card of <paramref name="tile"/>.</summary>
    private static string Card(string html, string tile)
    {
        var start = html.IndexOf("data-tile=\"" + tile + "\"", StringComparison.Ordinal);
        Assert.True(start >= 0, tile + " is on the page");
        return html[start..html.IndexOf("</section>", start, StringComparison.Ordinal)];
    }

    [GeneratedRegex("data-tile=\"(?<id>[^\"]+)\" data-tile-kind=\"(?<kind>[a-z]+)\"")]
    private static partial Regex TileRegex();

    [GeneratedRegex("<a class=\"mat-seg__btn is-active\"[^>]*>[^<]*</a>")]
    private static partial Regex ActiveRegex();
}
