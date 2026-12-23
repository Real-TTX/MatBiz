using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Items;
using MatBiz.Kernel.Hosting;
using MatBiz.Sales;
using MatBiz.Stock;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Stock;

/// <summary>The API of the stock by the rules of every module (K-16): revisions, rights, ids of the client, the stream of changes; and who sees what goods cost.</summary>
[Collection(StockCollection.Name)]
public sealed class StockApiTests(StockFactory app)
{
    private const string Api = StockFactory.Api;

    [DatabaseFact]
    public async Task The_endpoints_book_and_answer()
    {
        var (_, admin) = await app.CompanyAsync("Schnittstelle");
        var item = await app.ItemAsync(admin);
        var client = app.ClientAs(admin);

        var booked = await client.PostJsonAsync<object, MovementDto>(Api + "bookings", new { itemId = item.Id, quantity = 10m, unitCost = 4m, note = "Anfang" });
        Assert.Equal((10m, 10m, 4m, "Anfang"), (booked.Quantity, booked.Balance, booked.UnitCost, booked.Note));
        using (var refused = await client.PostJsonAsync(Api + "bookings", new { itemId = item.Id, quantity = -11m }))
        {
            Assert.Equal(nameof(BookingInput.Quantity), (await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity, "below_zero")).GetProperty("field").GetString(), ignoreCase: true);
        }

        // the answer got lost and the client asks again: booked once
        var key = Guid.NewGuid().ToString();
        for (var turn = 0; turn < 2; turn++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Api + "bookings", UriKind.Relative)) { Content = JsonContent.Create(new { itemId = item.Id, quantity = -2m }) };
            request.Headers.Add(ApiHeaders.IdempotencyKey, key);
            using var answer = await client.SendAsync(request);
            Assert.Equal((HttpStatusCode.Created, turn == 1), (answer.StatusCode, answer.Headers.Contains("Idempotent-Replayed")));
            Assert.Equal(8m, (await answer.Content.ReadFromJsonAsync<MovementDto>(PageKit.Json))!.Balance);
        }

        Assert.Equal(9m, (await client.PostJsonAsync<object, MovementDto>(Api + "counts", new { itemId = item.Id, counted = 9m })).Balance);

        // a location with an id the client chose: sent again it answers the same one
        var chosen = Guid.NewGuid();
        using (var created = await client.PostJsonAsync(Api + "locations", new { id = chosen, code = "WS", name = "Werkstatt" }))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        using (var again = await client.PostJsonAsync(Api + "locations", new { id = chosen, code = "WS", name = "Werkstatt" }))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        var locations = await client.GetJsonAsync<List<LocationDto>>(Api + "locations");
        Assert.Equal(["HL", "WS"], locations.Select(l => l.Code));
        await client.PostJsonAsync<object, MovementDto>(Api + "transfers", new { itemId = item.Id, fromLocationId = locations[0].Id, toLocationId = chosen, quantity = 2m });
        var level = await client.GetJsonAsync<StockLevelDto>(Api + "levels/" + item.Id);
        Assert.Equal([("HL", 7m), ("WS", 2m)], level.Locations.Select(l => (l.Code, l.OnHand)));
        Assert.Equal((36m, 1), ((await client.GetJsonAsync<StockSummaryDto>(Api + "summary")).Value, (await client.GetJsonAsync<StockSummaryDto>(Api + "summary")).ItemsOnHand));
        Assert.Equal("WS", Assert.Single((await client.GetJsonAsync<PageResult<StockRowDto>>(Api + "levels?location=WS")).Items).LocationCode);
        Assert.Equal(5, (await client.GetJsonAsync<PageResult<MovementDto>>($"{Api}movements?item={item.Id}")).Total);
        Assert.Equal(2, (await client.GetJsonAsync<PageResult<MovementDto>>($"{Api}movements?kind=Transfer")).Matching);
        Assert.Empty((await client.GetJsonAsync<PageResult<ReservationDto>>(Api + "reservations")).Items);
        using (var missing = await client.GetAsync(new Uri(Api + "levels/" + Guid.NewGuid(), UriKind.Relative)))
        {
            await missing.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        }

        // a stocktake from the start to the end
        var take = await client.PostJsonAsync<object, StocktakeDto>(Api + "stocktakes", new { locationId = chosen });
        using (var counted = await client.PutAsJsonAsync(new Uri(Api + "stocktakes/" + take.Id, UriKind.Relative), new { counts = new[] { new { itemId = item.Id, counted = 3m } }, revision = take.Revision }))
        {
            Assert.Equal(HttpStatusCode.OK, counted.StatusCode);
        }

        using (var stale = await client.PostJsonAsync($"{Api}stocktakes/{take.Id}/post", new { revision = take.Revision }))
        {
            Assert.Equal(1, (await stale.ProblemAsync(HttpStatusCode.Conflict, "conflict")).GetProperty("current").GetProperty("counted").GetInt32());
        }

        Assert.Equal(StocktakeStatus.Posted, (await client.PostJsonAsync<object, StocktakeDto>($"{Api}stocktakes/{take.Id}/post", new { })).Status);
        using (var gone = new HttpRequestMessage(HttpMethod.Delete, new Uri(Api + "stocktakes/" + take.Id, UriKind.Relative)) { Content = JsonContent.Create(new { }) })
        using (var late = await client.SendAsync(gone))
        {
            await late.ProblemAsync(HttpStatusCode.UnprocessableEntity, "stocktake_posted");
        }

        Assert.Equal(10m, (await client.GetJsonAsync<StockLevelDto>(Api + "levels/" + item.Id)).OnHand);
    }

    [DatabaseFact]
    public async Task A_booking_whose_client_gave_up_right_after_the_commit_is_booked_once()
    {
        var (_, admin) = await app.CompanyAsync("Verbindung weg");
        var item = await app.ItemAsync(admin);
        var client = app.ClientAs(admin);
        var key = Guid.NewGuid().ToString();
        async Task<HttpResponseMessage> Send(CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Api + "bookings", UriKind.Relative)) { Content = JsonContent.Create(new { itemId = item.Id, quantity = 5m }) };
            request.Headers.Add(ApiHeaders.IdempotencyKey, key);
            return await client.SendAsync(request, ct);
        }

        using var gone = new CancellationTokenSource();
        app.Commits.Next(gone.Cancel);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Send(gone.Token));

        // the client asks again; the first call may still be on its way to its end
        var answer = await Send(CancellationToken.None);
        for (var i = 0; i < 100 && answer.StatusCode == HttpStatusCode.Conflict; i++)
        {
            answer.Dispose();
            await Task.Delay(50);
            answer = await Send(CancellationToken.None);
        }

        using (answer)
        {
            Assert.Equal(5m, (await app.LevelAsync(admin, item.Id)).OnHand);
            Assert.Equal((HttpStatusCode.Created, true), (answer.StatusCode, answer.Headers.Contains("Idempotent-Replayed")));
            Assert.Equal(5m, (await answer.Content.ReadFromJsonAsync<MovementDto>(PageKit.Json))!.Balance);
        }
    }

    [DatabaseFact]
    public async Task Order_numbers_are_seen_only_with_the_right_to_read_orders()
    {
        var (company, admin) = await app.CompanyAsync("Auftragsnummern");
        await app.IssueOnOrderAsync(company.Id);
        var (main, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 10m);
        var open = await app.ConfirmedAsync(admin, (item, 2m));
        var done = await app.ConfirmedAsync(admin, (item, 1m));
        await app.ActAsync(admin, done, OrderActions.Complete);
        await app.DispatchAsync();
        await app.StockAsync(admin, s => s.TransferAsync(new TransferInput { ItemId = item.Id, FromLocationId = main.Id, ToLocationId = north.Id, Quantity = 1m }));
        var line = open.Lines.Single().Id;
        string[] paths =
        [
            Api + "reservations", Api + "movements", Api + "levels", Api + "summary", ClientKit.Api + "home",
            "/", "/stock", "/stock?show=reserved&view=all", "/stock/Item?id=" + item.Id, "/stock/Movements?view=all",
        ];
        async Task<string> Read(HttpClient client, string path) =>
            path.StartsWith("/api", StringComparison.Ordinal) ? (await client.JsonAsync(path)).GetRawText() : await client.AssertPageAsync(path);

        var worker = app.ClientAs(TestActors.Person(company.Id, ItemsModule.Read, StockModule.Read));
        foreach (var path in paths)
        {
            var text = await Read(worker, path);
            Assert.All([open.Number!, done.Number!, open.Id.ToString("D"), done.Id.ToString("D"), line.ToString("D")], secret => Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase));
        }

        // the stream of changes too: every record of the stock, the movement of the completed order among them
        var changes = (await worker.GetJsonAsync<ChangesDto>(ClientKit.Api + "changes")).Changes.Where(c => c.Module == ModuleIds.Stock).Select(c => c.Record?.GetRawText() ?? string.Empty).ToList();
        Assert.Contains(changes, c => c.Contains("\"issue\"", StringComparison.OrdinalIgnoreCase));
        Assert.All([open.Number!, done.Number!, open.Id.ToString("D"), done.Id.ToString("D"), line.ToString("D")], secret => Assert.DoesNotContain(changes, c => c.Contains(secret, StringComparison.OrdinalIgnoreCase)));

        // what is held and what went out is there, only not for whom; neither the search nor the order of the rows says it
        var held = Assert.Single((await worker.GetJsonAsync<PageResult<ReservationDto>>(Api + "reservations")).Items);
        Assert.Equal((item.Id, 2m), (held.ItemId, held.Quantity));
        var issue = (await worker.GetJsonAsync<PageResult<MovementDto>>(Api + "movements?kind=Issue")).Items.Single();
        Assert.Equal((-1m, null, null, null), (issue.Quantity, issue.ReferenceType, issue.ReferenceId, issue.ReferenceLabel));
        Assert.Equal(0, (await worker.GetJsonAsync<PageResult<ReservationDto>>(Api + "reservations?q=" + open.Number)).Matching);
        Assert.Equal(0, (await worker.GetJsonAsync<PageResult<MovementDto>>(Api + "movements?q=" + done.Number)).Matching);
        Assert.DoesNotContain("order", (await app.StockAsync(TestActors.Person(company.Id, StockModule.Read), s => s.ReservationDefinitionAsync())).Sorts.Select(s => s.Name));

        // the other location of a transfer is no document
        Assert.Contains((await worker.GetJsonAsync<PageResult<MovementDto>>(Api + "movements?kind=Transfer")).Items, m => m.ReferenceLabel == north.Name && m.ReferenceType == StockModule.LocationType);

        var clerk = app.ClientAs(TestActors.Person(company.Id, ItemsModule.Read, StockModule.Read, SalesModule.OrdersRead));
        var tab = await clerk.AssertPageAsync("/stock/Item?id=" + item.Id);
        Assert.Contains($">{open.Number}</a>", tab, StringComparison.Ordinal);
        Assert.Contains(done.Id.ToString("D"), tab, StringComparison.Ordinal);
        Assert.Contains($"data-reservation=\"{open.Number}\"", await clerk.AssertPageAsync("/stock"), StringComparison.Ordinal);
        Assert.Equal(open.Id, Assert.Single((await clerk.GetJsonAsync<PageResult<ReservationDto>>(Api + "reservations?q=" + open.Number)).Items).OrderId);
        Assert.Equal(done.Id, Assert.Single((await clerk.GetJsonAsync<PageResult<MovementDto>>(Api + "movements?q=" + done.Number)).Items).ReferenceId);
    }

    [DatabaseFact]
    public async Task An_old_revision_is_a_conflict_with_the_current_record()
    {
        var (_, admin) = await app.CompanyAsync("Revision");
        var item = await app.ItemAsync(admin);
        var client = app.ClientAs(admin);
        await app.BookAsync(admin, item.Id, 1m);
        var reorder = new Uri($"{Api}levels/{item.Id}/reorder", UriKind.Relative);
        var seen = (await client.GetJsonAsync<StockLevelDto>(Api + "levels/" + item.Id)).Revision;
        using (var first = await client.PutAsJsonAsync(reorder, new { reorderLevel = 2m, targetLevel = 5m, revision = seen }))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        using (var stale = await client.PutAsJsonAsync(reorder, new { reorderLevel = 3m, revision = seen }))
        {
            Assert.Equal(2m, (await stale.ProblemAsync(HttpStatusCode.Conflict, "conflict")).GetProperty("current").GetProperty("reorderLevel").GetDecimal());
        }

        var main = (await client.GetJsonAsync<List<LocationDto>>(Api + "locations"))[0];
        using (var first = await client.PutAsJsonAsync(new Uri(Api + "locations/" + main.Id, UriKind.Relative), new { code = "HL", name = "Halle", revision = main.Revision }))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        using (var stale = await client.PutAsJsonAsync(new Uri(Api + "locations/" + main.Id, UriKind.Relative), new { code = "HL", name = "Keller", revision = main.Revision }))
        {
            Assert.Equal("Halle", (await stale.ProblemAsync(HttpStatusCode.Conflict, "conflict")).GetProperty("current").GetProperty("name").GetString());
        }
    }

    [DatabaseFact]
    public async Task Get_changes_names_a_booked_level_and_what_else_changed()
    {
        var (_, admin) = await app.CompanyAsync("Aenderungen");
        var item = await app.ItemAsync(admin);
        var client = app.ClientAs(admin);
        await app.BookAsync(admin, item.Id, 3m);
        var changes = (await client.JsonAsync(ClientKit.Api + "changes")).Deserialize<ChangesDto>(PageKit.Json)!;
        var level = Assert.Single(changes.Changes, c => c.Type == StockModule.LevelType);
        Assert.Equal((ModuleIds.Stock, false), (level.Module, level.Deleted));
        Assert.Equal((item.Id, 3m), (level.Record!.Value.GetProperty("itemId").GetGuid(), level.Record.Value.GetProperty("onHand").GetDecimal()));
        Assert.Contains(changes.Changes, c => c.Type == StockModule.MovementType);
        Assert.Contains(changes.Changes, c => c.Type == StockModule.LocationType);

        // a second booking and a reservation are news of the same level
        await app.BookAsync(admin, item.Id, 1m);
        await app.ConfirmedAsync(admin, (item, 2m));
        var later = (await client.JsonAsync($"{ClientKit.Api}changes?since={Uri.EscapeDataString(changes.Cursor)}")).Deserialize<ChangesDto>(PageKit.Json)!;
        var again = Assert.Single(later.Changes, c => c.Type == StockModule.LevelType);
        Assert.Equal((level.Id, 4m, 2m), (again.Id, again.Record!.Value.GetProperty("onHand").GetDecimal(), again.Record.Value.GetProperty("reserved").GetDecimal()));

        // a location that goes is named as gone
        var spare = await app.LocationsAsync(admin, l => l.SaveAsync(new LocationInput { Code = "WEG", Name = "Weg" }));
        await app.LocationsAsync(admin, async l =>
        {
            await l.DeleteAsync(spare.Id);
            return 0;
        });
        var last = (await client.JsonAsync($"{ClientKit.Api}changes?since={Uri.EscapeDataString(later.Cursor)}")).Deserialize<ChangesDto>(PageKit.Json)!;
        Assert.Contains(last.Changes, c => c.Type == StockModule.LocationType && c.Id == spare.Id && c.Deleted);
    }

    [DatabaseFact]
    public async Task Without_the_right_the_api_answers_403()
    {
        var (company, admin) = await app.CompanyAsync("Rechte");
        var item = await app.ItemAsync(admin);
        await app.BookAsync(admin, item.Id, 1m);
        var nobody = app.ClientAs(TestActors.Person(company.Id));
        foreach (var path in new[] { "summary", "levels", "levels/" + item.Id, "movements", "reservations", "locations", "stocktakes" })
        {
            using var answer = await nobody.GetAsync(new Uri(Api + path, UriKind.Relative));
            await answer.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }

        var reader = app.ClientAs(TestActors.Person(company.Id, StockModule.Read));
        foreach (var path in new[] { "bookings", "counts", "transfers", "locations", "stocktakes", $"stocktakes/{Guid.NewGuid()}/post" })
        {
            using var answer = await reader.PostJsonAsync(Api + path, new { itemId = item.Id });
            await answer.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }

        using var level = await reader.PutAsJsonAsync(new Uri($"{Api}levels/{item.Id}/reorder", UriKind.Relative), new { reorderLevel = 1m });
        await level.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
    }

    [DatabaseFact]
    public async Task What_goods_cost_is_seen_only_with_the_right_for_purchase_prices()
    {
        var (company, admin) = await app.CompanyAsync("Einkaufspreise");
        var item = await app.ItemAsync(admin, purchase: 41.17m);
        await app.BookAsync(admin, item.Id, 3m, 43.21m);
        await app.ConfirmedAsync(admin, (item, 1m));
        var paths = new[] { "summary", "levels", "levels/" + item.Id, "movements" };

        var boss = app.ClientAs(admin);
        Assert.Equal(43.21m, (await boss.GetJsonAsync<StockLevelDto>(Api + "levels/" + item.Id)).AverageCost);
        Assert.Contains("129,63", await boss.AssertPageAsync("/stock"), StringComparison.Ordinal);
        Assert.Contains("43,21", await boss.AssertPageAsync("/stock/Item?id=" + item.Id), StringComparison.Ordinal);
        Assert.Contains("129.63", await ExportAsync(boss), StringComparison.Ordinal);
        Assert.Contains("129.63", (await boss.JsonAsync(ClientKit.Api + "home")).GetRawText(), StringComparison.Ordinal);

        // the same person without the right: quantities, and nowhere what they cost (nor what could be worked out from it)
        var staff = TestActors.Person(company.Id, StockFactory.Staff);
        var client = app.ClientAs(staff);
        var seen = new List<string>();
        foreach (var path in paths)
        {
            seen.Add((await client.JsonAsync(Api + path)).GetRawText());
        }

        seen.Add((await client.JsonAsync(ClientKit.Api + "changes")).GetRawText());
        seen.Add((await client.JsonAsync(ClientKit.Api + "home")).GetRawText());
        seen.Add(await ExportAsync(client));
        seen.Add(await client.AssertPageAsync("/stock"));
        seen.Add(await client.AssertPageAsync("/stock/Item?id=" + item.Id));
        seen.Add(await client.AssertPageAsync("/stock/Movements?view=all&cols=item,cost,quantity"));
        seen.Add(await client.AssertPageAsync("/stock/Book?item=" + item.Id));
        seen.Add(await client.AssertPageAsync("/"));
        Assert.All(seen, text =>
        {
            foreach (var cost in new[] { "43.21", "43,21", "129.63", "129,63", "41.17", "41,17" })
            {
                Assert.DoesNotContain(cost, text, StringComparison.Ordinal);
            }
        });
        Assert.DoesNotContain("name=\"UnitCost\"", seen[^2], StringComparison.Ordinal);
        Assert.Equal(3m, (await client.GetJsonAsync<StockLevelDto>(Api + "levels/" + item.Id)).OnHand);

        // what they send as a cost is ignored; sorting by value does nothing
        Assert.Null((await client.PostJsonAsync<object, MovementDto>(Api + "bookings", new { itemId = item.Id, quantity = 1m, unitCost = 1m })).UnitCost);
        Assert.Equal(43.21m, (await boss.GetJsonAsync<StockLevelDto>(Api + "levels/" + item.Id)).AverageCost);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri(Api + "levels?sort=value", UriKind.Relative))).StatusCode);

        // other modules: a handler in the background gets the cost, one that works for this person does not
        Task<StockLevelDto?> Read(BizActor actor) => app.AsAsync(actor, sp => sp.GetRequiredService<IStockReader>().LevelAsync(item.Id));
        Assert.Equal(43.21m, (await Read(TestActors.System(company.Id)))?.AverageCost);
        var read = await Read(staff);
        Assert.Equal((4m, null, null), (read?.OnHand, read?.AverageCost, read?.Value));

        // no event says it: rules and webhooks read them without any right
        Assert.All(await app.EventsAsync(company.Id), e => Assert.DoesNotContain("43.21", e.Payload.GetRawText(), StringComparison.Ordinal));
    }

    private static async Task<string> ExportAsync(HttpClient client)
    {
        using var answer = await client.GetAsync(new Uri("/transfer/export?type=stock.levels", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return await answer.Content.ReadAsStringAsync();
    }
}
