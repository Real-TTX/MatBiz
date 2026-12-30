using MatBiz.Contracts;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Todos;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Home;

/// <summary>"Heute" (K-18) against PostgreSQL with the test tiles: modules that are on, rights, a tile that fails, the layout of a company.</summary>
[Collection(HomeCollection.Name)]
public sealed class HomeTests(HomeFactory app)
{
    /// <summary>The test tiles and the card in the order of their <c>Order</c>, without a layout.</summary>
    private static readonly string[] DefaultOrder = ["tileone.revenue", "tiletwo.flaky", "tiletwo.latest", "tiletwo.stock", "tileone.chart", "kernel.todos"];

    [DatabaseFact]
    public async Task Only_tiles_of_modules_that_are_on_are_loaded()
    {
        var company = await app.CompanyWithTilesAsync("Kacheln an");
        var admin = TestActors.Admin(company.Id);

        var home = await app.HomeAsync(admin);
        Assert.Equal(DefaultOrder, HomeFactory.TestIds(home));
        Assert.Contains(home.Tiles, t => t.Id == "sample.notes");

        // a module that is off brings no tile and is not asked
        await app.SwitchAsync(company.Id, TileTwoModule.ModuleKey, false);
        app.Probe.Asked.TryRemove((company.Id, "tiletwo.latest"), out _);
        var without = await app.HomeAsync(admin);
        Assert.Equal(["tileone.revenue", "tileone.chart", "kernel.todos"], HomeFactory.TestIds(without));
        Assert.False(app.Probe.Asked.ContainsKey((company.Id, "tiletwo.latest")));

        // without a company there are no tiles and no points
        var none = await app.HomeAsync(TestActors.Administrator());
        Assert.Empty(none.Tiles);
        Assert.Empty(none.Todos);
        Assert.Equal(0, none.DueCount);
    }

    [DatabaseFact]
    public async Task A_tile_needs_its_permission()
    {
        var company = await app.CompanyWithTilesAsync("Kachelrecht");

        // tileone's tiles need its right; tiletwo's and the card are for every member
        var plain = await app.HomeAsync(TestActors.Person(company.Id));
        Assert.Equal(["tiletwo.flaky", "tiletwo.latest", "tiletwo.stock", "kernel.todos"], HomeFactory.TestIds(plain));
        Assert.DoesNotContain(plain.Tiles, t => t.Id == "sample.notes");

        var reader = await app.HomeAsync(TestActors.Person(company.Id, TileOneModule.Read));
        Assert.Equal(DefaultOrder, HomeFactory.TestIds(reader));
    }

    [DatabaseFact]
    public async Task A_failing_tile_does_not_take_the_page_down()
    {
        var company = await app.CompanyWithTilesAsync("Kaputt");
        var admin = TestActors.Admin(company.Id);

        app.Probe.Failing[company.Id] = true;
        try
        {
            var home = await app.HomeAsync(admin);
            Assert.Equal(DefaultOrder, HomeFactory.TestIds(home));
            var failed = home.Tiles.Single(t => t.Id == "tiletwo.flaky");
            Assert.True(failed.Failed);
            Assert.Equal(("tiletwo.Module.Name", "Konnte nicht geladen werden."), (failed.Title, failed.Kpi!.Note));
            Assert.All(home.Tiles.Where(t => t.Id != "tiletwo.flaky"), t => Assert.False(t.Failed));
        }
        finally
        {
            app.Probe.Failing.TryRemove(company.Id, out _);
        }

        // a tile that takes longer than two seconds counts as failed; the rest is loaded after it
        app.Probe.Hanging[company.Id] = true;
        app.Probe.Waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var loading = app.HomeAsync(admin);
            await app.Probe.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(30));
            app.Clock.Advance(HomeServiceTimeout + TimeSpan.FromMilliseconds(1));
            var home = await loading.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(home.Tiles.Single(t => t.Id == "tiletwo.flaky").Failed);
            Assert.Equal(DefaultOrder, HomeFactory.TestIds(home));
        }
        finally
        {
            app.Probe.Hanging.TryRemove(company.Id, out _);
        }
    }

    [DatabaseFact]
    public async Task A_tile_that_is_given_up_does_not_disturb_the_next_ones_nor_the_page()
    {
        var company = await app.CompanyWithTilesAsync("Langsam");
        app.Probe.Reading[company.Id] = true;
        app.Probe.Waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            // it still reads with its database context when "Zu erledigen", which reads with the same one, has its turn
            var (home, after) = await app.AsAsync(TestActors.Admin(company.Id), async sp =>
            {
                var loading = sp.GetRequiredService<IHome>().LoadAsync();
                await app.Probe.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(30));
                app.Clock.Advance(HomeServiceTimeout + TimeSpan.FromMilliseconds(1));
                var loaded = await loading.WaitAsync(TimeSpan.FromSeconds(30));
                return (loaded, await sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlRawAsync("SELECT 1"));
            });
            Assert.Equal(DefaultOrder, HomeFactory.TestIds(home));
            Assert.Equal(["tiletwo.flaky"], home.Tiles.Where(t => t.Failed).Select(t => t.Id));
            Assert.Equal(-1, after);
        }
        finally
        {
            app.Probe.Reading.TryRemove(company.Id, out _);
        }
    }

    [DatabaseFact]
    public async Task Tiles_follow_the_layout_of_the_company_then_their_order()
    {
        var company = await app.CompanyWithTilesAsync("Anordnung");
        var admin = TestActors.Admin(company.Id);

        // the layout first, a hidden tile not at all, then the tiles without a line in their order
        await LayoutAsync(admin, new HomeTileSetting("tiletwo.stock", 10), new HomeTileSetting("kernel.todos", 20), new HomeTileSetting("tileone.revenue", 30), new HomeTileSetting("tiletwo.latest", 40, Hidden: true));
        var home = await app.HomeAsync(admin);
        Assert.Equal(["tiletwo.stock", "kernel.todos", "tileone.revenue", "tiletwo.flaky", "tileone.chart"], HomeFactory.TestIds(home));
        Assert.Equal(
            [new HomeTileSetting("tiletwo.stock", 10), new HomeTileSetting("kernel.todos", 20), new HomeTileSetting("tileone.revenue", 30), new HomeTileSetting("tiletwo.latest", 40, true)],
            await app.AsAsync(admin, sp => sp.GetRequiredService<IHomeLayout>().GetAsync()));

        // an empty layout: back to the order of the tiles
        await LayoutAsync(admin);
        Assert.Equal(DefaultOrder, HomeFactory.TestIds(await app.HomeAsync(admin)));

        // only with the right to change the company's settings, and every tile once
        var person = TestActors.Person(company.Id);
        var forbidden = await Assert.ThrowsAsync<BizException>(() => LayoutAsync(person, new HomeTileSetting("tileone.chart", 10)));
        Assert.Equal("forbidden", forbidden.Code);
        var twice = await Assert.ThrowsAsync<BizException>(() => LayoutAsync(admin, new HomeTileSetting("tileone.chart", 10), new HomeTileSetting("tileone.chart", 20)));
        Assert.Equal(("invalid", "home.Error.Twice"), (twice.Code, twice.TextKey));
        var tooLong = await Assert.ThrowsAsync<BizException>(() => LayoutAsync(admin, new HomeTileSetting(new string('x', 101), 10)));
        Assert.Equal("invalid", tooLong.Code);
    }

    [DatabaseFact]
    public async Task A_layout_row_of_an_unknown_tile_is_ignored()
    {
        var company = await app.CompanyWithTilesAsync("Unbekannt");
        var admin = TestActors.Admin(company.Id);
        await LayoutAsync(admin, new HomeTileSetting("gone.tile", 5), new HomeTileSetting("tileone.chart", 10), new HomeTileSetting("tiletwo.stock", 20));

        var home = await app.HomeAsync(admin);
        Assert.Equal(["tileone.chart", "tiletwo.stock", "tileone.revenue", "tiletwo.flaky", "tiletwo.latest", "kernel.todos"], HomeFactory.TestIds(home));
        Assert.DoesNotContain(home.Tiles, t => t.Id == "gone.tile");

        // a line of a module that is off is passed over as well, and neither is deleted
        await app.SwitchAsync(company.Id, TileOneModule.ModuleKey, false);
        Assert.Equal(["tiletwo.stock", "tiletwo.flaky", "tiletwo.latest", "kernel.todos"], HomeFactory.TestIds(await app.HomeAsync(admin)));
        var lines = await app.AsAsync(admin, sp => sp.GetRequiredService<IHomeLayout>().GetAsync());
        Assert.Equal(["gone.tile", "tileone.chart", "tiletwo.stock"], lines.Select(l => l.TileId));
    }

    [DatabaseFact]
    public async Task Another_company_has_its_own_layout()
    {
        var first = await app.CompanyWithTilesAsync("Erste");
        var second = await app.CompanyWithTilesAsync("Zweite");
        await LayoutAsync(TestActors.Admin(first.Id), new HomeTileSetting("tileone.chart", 10));

        Assert.Equal("tileone.chart", HomeFactory.TestIds(await app.HomeAsync(TestActors.Admin(first.Id)))[0]);
        Assert.Equal(DefaultOrder, HomeFactory.TestIds(await app.HomeAsync(TestActors.Admin(second.Id))));
        Assert.Empty(await app.AsAsync(TestActors.Admin(second.Id), sp => sp.GetRequiredService<IHomeLayout>().GetAsync()));
    }

    [DatabaseFact]
    public async Task The_tiles_get_the_period_and_the_points_come_with_their_count()
    {
        var company = await app.CompanyWithTilesAsync("Zeitraum");
        var admin = TestActors.Admin(company.Id);
        var today = DateOnly.FromDateTime(app.Clock.GetUtcNow().UtcDateTime);
        await app.AsAsync(TestActors.System(company.Id), async sp =>
        {
            var sink = sp.GetRequiredService<ITodoSink>();
            for (var i = 0; i < 6; i++)
            {
                await sink.RaiseAsync(new TodoSignal("sample.home." + i, "sample", "home.test", "sample.Todo.Empty") { Args = ["N" + i], DueDate = today.AddDays(i - 2) });
            }
        });

        // the start of the clock is 15 June 2026, 10:00 in Berlin: a Monday in the second quarter
        var home = await app.HomeAsync(admin, HomePeriod.Quarter);
        Assert.Equal((HomePeriod.Quarter, new DateOnly(2026, 4, 1), new DateOnly(2026, 6, 30), new DateOnly(2026, 6, 15)), (home.Period, home.From, home.To, home.Today));
        var asked = app.Probe.Asked[(company.Id, "tileone.revenue")];
        Assert.Equal((HomePeriod.Quarter, home.From, home.To), (asked.Period, asked.From, asked.To));
        Assert.Equal(("Europe/Berlin", "de", "EUR"), (asked.TimeZone, asked.Language, asked.Currency));
        Assert.Equal("Guten Morgen, Test", home.Greeting);
        Assert.Equal("Montag, 15. Juni 2026", home.Date);

        // five points, three of them due (two days ago, yesterday, today), and the card counts all six
        Assert.Equal(5, home.Todos.Count);
        Assert.Equal(3, home.DueCount);
        Assert.Equal(6, home.Tiles.Single(t => t.Kind == TileKind.Todos).Todos!.Open);
    }

    [DatabaseFact]
    public async Task Without_a_tile_and_without_a_point_there_is_nothing()
    {
        var company = await app.CreateCompanyAsync("Leer " + Guid.NewGuid().ToString("N")[..6]);
        await app.SwitchAsync(company.Id, "sample", false);
        foreach (var product in ProductModules.OffOrder)
        {
            await app.SwitchAsync(company.Id, product, false);
        }

        // only the card "Zu erledigen", and nothing in it: no tiles at all
        Assert.Empty((await app.HomeAsync(TestActors.Admin(company.Id))).Tiles);

        // one point makes the card
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ITodos>().CreateAsync(new TodoInput("Anrufen")));
        var home = await app.HomeAsync(TestActors.Admin(company.Id));
        Assert.Equal(["kernel.todos"], home.Tiles.Select(t => t.Id));
        Assert.Equal(["Anrufen"], home.Todos.Select(t => t.Title));
    }

    private static TimeSpan HomeServiceTimeout => TimeSpan.FromSeconds(2);

    private Task LayoutAsync(BizActor actor, params HomeTileSetting[] tiles) =>
        app.AsAsync(actor, sp => sp.GetRequiredService<IHomeLayout>().SetAsync(tiles));
}
