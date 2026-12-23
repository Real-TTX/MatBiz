using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Stock;
using MatBiz.Items.Business;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Records;
using MatBiz.Stock;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Stock;

/// <summary>The pages of the stock (W-01): every one is drawn, the forms book, and a refusal stands at its field.</summary>
[Collection(StockCollection.Name)]
public sealed class StockPageTests(StockFactory app)
{
    [DatabaseFact]
    public async Task Every_page_is_drawn_empty_and_with_goods()
    {
        var (_, admin) = await app.CompanyAsync("Seiten");
        var client = app.ClientAs(admin);
        Assert.Contains("Noch kein Artikel mit Bestand", await client.AssertPageAsync("/stock", "Lager"), StringComparison.Ordinal);
        await client.AssertPageAsync("/stock/Movements", "Lagerjournal");
        await client.AssertPageAsync("/stock/Locations", "Lagerorte");
        await client.AssertPageAsync("/stock/Stocktakes", "Inventuren");
        await client.AssertPageAsync("/stock/Stocktakes/Edit", "Neue Inventur");
        await client.AssertPageAsync("/stock/Book", "Ware buchen");
        Assert.Contains("nur einen Lagerort", await client.AssertPageAsync("/stock/Transfer", "Umbuchen"), StringComparison.Ordinal);

        var item = await app.ItemAsync(admin, "Plattenspieler");
        var (main, _) = await app.TwoLocationsAsync(admin);
        await app.BookAsync(admin, item.Id, 5m, 10m);
        await app.StockAsync(admin, s => s.SetReorderLevelAsync(item.Id, new ReorderInput { ReorderLevel = 6m, TargetLevel = 9m }));
        var order = await app.ConfirmedAsync(admin, (item, 2m));
        var home = await client.AssertPageAsync("/stock");
        Assert.Contains("Plattenspieler", home, StringComparison.Ordinal);
        Assert.Contains("data-available>3<", home, StringComparison.Ordinal);
        Assert.Contains("/transfer/export?type=stock.levels", home, StringComparison.Ordinal);

        // the card of the latest shows the receipt and what the order holds
        Assert.Contains("data-movement=\"Receipt\"", home, StringComparison.Ordinal);
        Assert.Contains($"data-reservation=\"{order.Number}\"", home, StringComparison.Ordinal);
        Assert.DoesNotContain("Lager Nord</td>", await client.AssertPageAsync("/stock?location=HL&view=all"), StringComparison.Ordinal);

        // the tab "Bestand" of the item, with the way to the order
        var tab = await client.AssertPageAsync("/stock/Item?id=" + item.Id, "Plattenspieler");
        Assert.Contains(order.Number!, tab, StringComparison.Ordinal);
        Assert.Contains("/sales/orders", tab, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/stock/Item?id=" + item.Id, await client.AssertPageAsync("/items/Details?id=" + item.Id), StringComparison.Ordinal);
        await client.AssertPageAsync("/stock/Transfer?item=" + item.Id);
        await client.AssertPageAsync("/stock/Count?item=" + item.Id, "Bestand z");
        Assert.Contains("Unter diesem Bestand meldet sich das Lager.", await client.AssertPageAsync("/stock/Reorder?id=" + item.Id, "Meldebestand"), StringComparison.Ordinal);
        using var english = app.ClientAs(admin with { Language = "en" });
        english.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        Assert.Contains("Below this stock the item is reported.", await english.AssertPageAsync("/stock/Reorder?id=" + item.Id), StringComparison.Ordinal);
        await client.AssertPageAsync("/stock/Locations/Edit");
        await client.AssertPageAsync("/stock/Locations/Edit?id=" + main.Id, "Hauptlager");

        // a service has no tab and no page
        var service = await app.ServiceAsync(admin);
        Assert.DoesNotContain("/stock/Item?id=" + service.Id, await client.AssertPageAsync("/items/Details?id=" + service.Id), StringComparison.Ordinal);
        using var none = await client.GetAsync(new Uri("/stock/Item?id=" + service.Id, UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
    }

    [DatabaseFact]
    public async Task The_forms_book_and_a_refusal_stands_at_its_field()
    {
        var (_, admin) = await app.CompanyAsync("Formulare");
        var item = await app.ItemAsync(admin, "Boxenkabel");
        var client = app.ClientAs(admin);
        var id = item.Id.ToString("D");

        using (var booked = await client.PostFormAsync("/stock/Book", new Dictionary<string, string> { ["item"] = id, ["Kind"] = "Receipt", ["Quantity"] = "1.234,5", ["UnitCost"] = "2,50", ["next"] = "false" }))
        {
            Assert.Equal((HttpStatusCode.Redirect, "/stock/Item?id=" + id), (booked.StatusCode, booked.Headers.Location?.ToString()));
        }

        Assert.Equal((1234.5m, 2.5m), ((await app.LevelAsync(admin, item.Id)).OnHand, (await app.LevelAsync(admin, item.Id)).AverageCost));
        using (var issued = await client.PostFormAsync("/stock/Book", new Dictionary<string, string> { ["item"] = id, ["Kind"] = "Issue", ["Quantity"] = "1.230", ["next"] = "true" }))
        {
            Assert.StartsWith("/stock/Book?kind=Issue", issued.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal(4.5m, (await app.LevelAsync(admin, item.Id)).OnHand);
        Assert.Contains("nur 4,5 da", await RefusedAsync("/stock/Book", new() { ["item"] = id, ["Kind"] = "Issue", ["Quantity"] = "5" }), StringComparison.Ordinal);
        Assert.Contains("Das ist keine Zahl", await RefusedAsync("/stock/Book", new() { ["item"] = id, ["Kind"] = "Receipt", ["Quantity"] = "viel" }), StringComparison.Ordinal);
        Assert.Contains("hle einen Artikel", await RefusedAsync("/stock/Book", new() { ["Kind"] = "Receipt", ["Quantity"] = "1" }), StringComparison.Ordinal);
        Assert.Contains("Menge \u00fcber 0", await RefusedAsync("/stock/Book", new() { ["item"] = id, ["Kind"] = "Issue", ["Quantity"] = "-1" }), StringComparison.Ordinal);

        using (var level = await client.PostFormAsync("/stock/Reorder?id=" + id, new Dictionary<string, string> { ["Id"] = id, ["Revision"] = "0", ["ReorderLevel"] = "10", ["TargetLevel"] = "25" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, level.StatusCode);
        }

        var stored = await app.LevelAsync(admin, item.Id);
        Assert.Equal((10m, 25m, true), (stored.ReorderLevel, stored.TargetLevel, stored.IsLow));

        using (var place = await client.PostFormAsync("/stock/Locations/Edit", new Dictionary<string, string> { ["Code"] = "ws", ["Name"] = "Werkstatt", ["IsActive"] = "true" }))
        {
            Assert.Equal("/stock/Locations", place.Headers.Location?.ToString());
        }

        var places = await app.LocationsAsync(admin, l => l.ListAsync());
        using (var moved = await client.PostFormAsync("/stock/Transfer?item=" + id, new Dictionary<string, string> { ["item"] = id, ["from"] = places[0].Id.ToString(), ["to"] = places[1].Id.ToString(), ["Quantity"] = "1,5", ["next"] = "false" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, moved.StatusCode);
        }

        Assert.Equal([("HL", 3m), ("WS", 1.5m)], (await app.LevelAsync(admin, item.Id)).Locations.Select(l => (l.Code, l.OnHand)));
        Assert.Contains("Umbuchung", await client.AssertPageAsync("/stock/Movements"), StringComparison.Ordinal);

        async Task<string> RefusedAsync(string page, Dictionary<string, string> fields)
        {
            using var answer = await client.PostFormAsync(page, fields);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            return WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync());
        }
    }

    [DatabaseFact]
    public async Task A_count_starts_where_the_item_lies()
    {
        var (_, admin) = await app.CompanyAsync("Zaehlort");
        var (_, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 10m, location: north.Id);
        var client = app.ClientAs(admin);
        var page = "/stock/Count?item=" + item.Id;
        var chosen = Regex.Match(await client.AssertPageAsync(page), "name=\"location\" value=\"([^\"]*)\"").Groups[1].Value;
        Assert.Equal(north.Id.ToString("D"), chosen);
        using (var counted = await client.PostFormAsync(page, new Dictionary<string, string> { ["item"] = item.Id.ToString("D"), ["location"] = chosen, ["Counted"] = "9" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, counted.StatusCode);
        }

        var place = Assert.Single((await app.LevelAsync(admin, item.Id)).Locations);
        Assert.Equal(("NORD", 9m), (place.Code, place.OnHand));

        // named in the address it is that one
        Assert.Contains($"name=\"location\" value=\"{(await app.LocationsAsync(admin, l => l.ListAsync()))[0].Id:D}\"",
            await client.AssertPageAsync($"{page}&location={(await app.LocationsAsync(admin, l => l.ListAsync()))[0].Id:D}"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task All_movements_of_an_item_are_those_of_the_item_whatever_its_number()
    {
        var (company, admin) = await app.CompanyAsync("Alle Bewegungen");
        Task<ItemDto> Create(string number, string name) =>
            app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Number = number, Name = name, SalesPrice = 1m }));
        var item = await Create("100", "Kabel");
        var other = await Create("1001", "Stecker");
        await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<IStockBooking>().BookAsync(
            new StockSource("test.receipt", Guid.NewGuid(), "T-1"), "1", [.. Enumerable.Repeat(new StockBookingLine(item.Id, 1m), 51)]));
        await app.BookAsync(admin, other.Id, 1m);
        var client = app.ClientAs(admin);
        int Rows(string html, Guid id) => html.IndexOf("<tbody", StringComparison.Ordinal) is var start and >= 0 ? Regex.Count(html[start..], "/stock/Item\\?id=" + id.ToString("D")) : 0;
        string Address(string page, string pattern) => WebUtility.HtmlDecode(Regex.Match(page, "href=\"(" + pattern + ")\"").Groups[1].Value);
        async Task<string> Follow() => Address((await client.AssertPageAsync("/stock/Item?id=" + item.Id)).Split(">Alle 51<")[0].Split("<a ")[^1], "/stock/Movements\\?[^\"]*");
        var html = await client.AssertPageAsync(await Follow());
        Assert.Equal((50, 0), (Rows(html, item.Id), Rows(html, other.Id)));

        // under another number it still leads to every one of them
        await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().UpdateAsync(item.Id, new ItemInput { Number = "B-1", Name = "Kabel", SalesPrice = 1m }, null));
        await app.AsAsync(admin, sp => sp.GetRequiredService<SavedViewService>().SaveAsync(new SavedViewInput(null, "stock.movements", "Eingang", new Dictionary<string, string> { ["kind"] = "Receipt" })));
        var href = await Follow();
        html = await client.AssertPageAsync(href);
        Assert.Equal((50, 0), (Rows(html, item.Id), Rows(html, other.Id)));

        // the item stays with every address of the list: pages, search, filter, sort, saved views
        Stays(html);
        var second = Address(html, "/stock/Movements\\?[^\"]*page=2[^\"]*");
        Assert.Equal(1, Rows(await client.AssertPageAsync(second), item.Id));
        html = await client.AssertPageAsync(href + "&q=Kabel&kind=Receipt&sort=name&dir=asc");
        Assert.Equal(50, Rows(html, item.Id));
        Stays(html);
        var view = Address(html, "/stock/Movements\\?view=[0-9a-f]{8}-[^\"]*");
        Assert.Equal((50, 0), (Rows(await client.AssertPageAsync(view), item.Id), Rows(await client.AssertPageAsync(view), other.Id)));
        Stays(await client.AssertPageAsync(href + "&kind=Issue"));

        // saving what is shown as a view comes back to the same item
        var save = Address(html, "/Views/Edit\\?[^\"]*");
        using (var saved = await client.PostFormAsync(save, new Dictionary<string, string> { ["list"] = "stock.movements", ["Name"] = "Neu", ["Columns"] = "item" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.Contains("item=" + item.Id.ToString("D"), saved.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        // without the item it is the whole journal
        Assert.Equal(1, Rows(await client.AssertPageAsync("/stock/Movements?view=all"), other.Id));

        void Stays(string page)
        {
            var addresses = Regex.Matches(page[page.IndexOf("mat-list", StringComparison.Ordinal)..], "href=\"(/stock/Movements[^\"]*)\"").Select(m => m.Groups[1].Value).ToList();
            Assert.NotEmpty(addresses);
            Assert.All(addresses, a => Assert.Contains("item=" + item.Id.ToString("D"), a, StringComparison.Ordinal));
            Assert.Contains($"<input type=\"hidden\" name=\"item\" value=\"{item.Id:D}\"", page, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task The_note_of_a_transfer_stands_at_its_movement()
    {
        var (_, admin) = await app.CompanyAsync("Notizen");
        var (main, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 5m);
        var client = app.ClientAs(admin);
        using (var moved = await client.PostFormAsync("/stock/Transfer?item=" + item.Id, new Dictionary<string, string>
               {
                   ["item"] = item.Id.ToString("D"), ["from"] = main.Id.ToString("D"), ["to"] = north.Id.ToString("D"), ["Quantity"] = "2", ["Note"] = "zur Messe", ["next"] = "false",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, moved.StatusCode);
        }

        foreach (var page in new[] { "/stock/Movements", "/stock/Item?id=" + item.Id })
        {
            var html = await client.AssertPageAsync(page);
            Assert.Contains("nach " + north.Name, html, StringComparison.Ordinal);
            Assert.Equal(2, Regex.Count(html, "zur Messe"));
        }
    }

    [DatabaseFact]
    public async Task A_count_that_comes_after_the_stocktake_was_posted_says_so()
    {
        var (_, admin) = await app.CompanyAsync("Zu spaet");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 5m);
        var take = await app.StocktakesAsync(admin, t => t.StartAsync(new StocktakeStartInput()));
        await app.StocktakesAsync(admin, t => t.SetCountsAsync(take.Id, new StocktakeCountsInput { Counts = [new StocktakeCountInput(item.Id, 4m)] }));
        var client = app.ClientAs(admin);
        var line = $"/stock/Stocktakes/Line?id={take.Id:D}&item={item.Id:D}";
        var token = await client.TokenAsync(line);
        await app.StocktakesAsync(admin, t => t.PostAsync(take.Id));
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["Id"] = take.Id.ToString("D"), ["item"] = item.Id.ToString("D"), ["Counted"] = "7", ["next"] = "true",
        });
        using var late = await client.PostAsync(new Uri(line, UriKind.Relative), form);
        Assert.Equal(HttpStatusCode.Redirect, late.StatusCode);
        Assert.Contains("Die Inventur ist abgeschlossen und \u00e4ndert sich nicht mehr.", await client.AssertPageAsync(late.Headers.Location!.ToString()), StringComparison.Ordinal);

        // only looking at the line of a posted stocktake is no mistake
        using var look = await client.GetAsync(new Uri(line, UriKind.Relative));
        Assert.DoesNotContain("ndert sich nicht mehr", await client.AssertPageAsync(look.Headers.Location!.ToString()), StringComparison.Ordinal);
        Assert.Equal(4m, (await app.LevelAsync(admin, item.Id)).OnHand);
    }

    [DatabaseFact]
    public async Task A_stocktake_is_counted_item_by_item_on_a_page_of_its_own()
    {
        var (_, admin) = await app.CompanyAsync("Zaehlen");
        var a = await app.ItemAsync(admin, "Anlage");
        var b = await app.ItemAsync(admin, "Box");
        var c = await app.ItemAsync(admin, "Clip");
        foreach (var item in new[] { a, b, c })
        {
            await app.BookAsync(admin, item.Id, 5m);
        }

        var client = app.ClientAs(admin);
        string href;
        using (var started = await client.PostFormAsync("/stock/Stocktakes/Edit", new Dictionary<string, string> { ["LocationId"] = (await app.LocationsAsync(admin, l => l.ListAsync()))[0].Id.ToString() }, "/stock/Stocktakes/Edit?handler=Start"))
        {
            href = started.Headers.Location!.ToString();
        }

        var take = Assert.Single((await app.StocktakesAsync(admin, t => t.ListAsync(ListRequest.Default))).Items);
        Assert.EndsWith(take.Id.ToString("D"), href, StringComparison.Ordinal);

        // the list is only looked at: no field in it
        var list = await client.AssertPageAsync(href, "Hauptlager");
        Assert.DoesNotContain("name=\"Counted\"", list, StringComparison.Ordinal);
        string Line(Guid item) => $"/stock/Stocktakes/Line?id={take.Id:D}&item={item:D}";
        Assert.Contains(Line(b.Id), list, StringComparison.Ordinal);

        async Task<string> Count(Guid item, string counted, bool next)
        {
            using var answer = await client.PostFormAsync(Line(item), new Dictionary<string, string> { ["Id"] = take.Id.ToString("D"), ["item"] = item.ToString("D"), ["Counted"] = counted, ["next"] = next ? "true" : "false" });
            return answer.StatusCode == HttpStatusCode.Redirect ? answer.Headers.Location!.ToString() : WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync());
        }

        // from the middle: the next one nobody counted, then from the top, then back to the list
        Assert.Equal(Line(c.Id), await Count(b.Id, "4", next: true));
        Assert.Contains("wie viel du gez", await Count(c.Id, string.Empty, next: true), StringComparison.Ordinal);
        Assert.Equal(Line(a.Id), await Count(c.Id, "5", next: true));
        Assert.Equal(href, await Count(a.Id, "5", next: true));
        Assert.Equal(href, await Count(b.Id, "3", next: false));
        Assert.Contains("Box", await client.AssertPageAsync(href + "&show=different"), StringComparison.Ordinal);

        var token = new Dictionary<string, string> { ["Id"] = take.Id.ToString("D"), ["Revision"] = (await app.StocktakesAsync(admin, t => t.GetAsync(take.Id)))!.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        using (var posted = await client.PostFormAsync(href, token, href + "&handler=Post"))
        {
            Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        }

        Assert.Equal(3m, (await app.LevelAsync(admin, b.Id)).OnHand);
        Assert.DoesNotContain("stocktake-actions", await client.AssertPageAsync(href), StringComparison.Ordinal);
        using var closed = await client.GetAsync(new Uri(Line(b.Id), UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, closed.StatusCode);

        // the journal leads to it, and the search finds the location
        Assert.Contains(StockModule.StocktakeType, (await app.StockAsync(admin, s => s.MovementsAsync(ListRequest.Default))).Items.Select(m => m.ReferenceType));
        Assert.Contains(href, await client.AssertPageAsync("/stock/Movements"), StringComparison.Ordinal);
        var found = await app.AsAsync(admin, sp => sp.GetRequiredService<ISearch>().SearchAsync("Hauptlager"));
        Assert.Contains(found.Groups.SelectMany(g => g.Items), i => i.Record.Type == StockModule.LocationType);
    }

    [DatabaseFact]
    public async Task Whoever_only_reads_gets_no_button_and_no_page_that_books()
    {
        var (company, admin) = await app.CompanyAsync("Nur lesen");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 1m);
        var client = app.ClientAs(TestActors.Person(company.Id, StockModule.Read));
        var html = await client.AssertPageAsync("/stock");
        Assert.DoesNotContain("data-stock-book", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-list-export", html, StringComparison.Ordinal);

        // without the right to items the tab still says what is there
        Assert.Contains(item.Name, await client.AssertPageAsync("/stock/Item?id=" + item.Id), StringComparison.Ordinal);
        foreach (var page in new[] { "/stock/Book", "/stock/Transfer", "/stock/Count", "/stock/Reorder?id=" + item.Id, "/stock/Locations/Edit", "/stock/Stocktakes/Edit" })
        {
            using var answer = await client.GetAsync(new Uri(page, UriKind.Relative));
            Assert.True(answer.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect, $"{page} answered {(int)answer.StatusCode}");
            Assert.False(answer.StatusCode == HttpStatusCode.OK);
        }

        Assert.Null(await app.AsAsync(TestActors.Person(company.Id), sp => sp.GetRequiredService<IRecordLinks>().FindAsync(new RecordRef(StockModule.LocationType, item.Id))));
    }
}
