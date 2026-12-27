using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Events;
using MatBiz.Service;
using MatBiz.Tests.Client;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Service;

/// <summary>Maintenance and orders (E-09): the whole way over the API, and the rules around it.</summary>
[Collection(ServiceCollection.Name)]
public sealed class ServiceTests(ServiceFactory app)
{
    private const string Assets = ServiceFactory.ServiceApi + "assets";

    private const string Orders = ServiceFactory.ServiceApi + "orders";

    [DatabaseFact]
    public async Task Maintenance_and_orders_follow_the_rules()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        using var client = app.ClientAs(admin);
        var contact = await app.CustomerAsync(admin);

        var press = await SendAsync(client, HttpMethod.Post, Assets, new { name = "Presse", contactId = contact, installedOn = Today.AddMonths(-7), intervalMonths = 6 }, HttpStatusCode.Created);
        var pump = await SendAsync(client, HttpMethod.Post, Assets, new { name = "Pumpe", contactId = contact, installedOn = Today, intervalMonths = 12 }, HttpStatusCode.Created);
        Assert.Equal(("A-00001", "A-00002"), (Text(press, "number"), Text(pump, "number")));
        Assert.Equal((true, false), (press.GetProperty("isDue").GetBoolean(), pump.GetProperty("isDue").GetBoolean()));
        Assert.Equal([Text(press, "id")], await DueAsync(client));
        await RefusedAsync(client, HttpMethod.Post, Assets, new { name = "Falsch", intervalMonths = 0 }, "out_of_range");
        await RefusedAsync(client, HttpMethod.Post, Orders, new { title = "Wartung", kind = "Maintenance", contactId = contact }, "asset_required");

        // planning takes the customer from the installation, and does so once
        var plan = $"{Assets}/{Text(press, "id")}/plan-maintenance";
        var order = await SendAsync(client, HttpMethod.Post, plan, new { });
        Assert.Equal(("S-00001", "Maintenance", contact.ToString("D")), (Text(order, "number"), Text(order, "kind"), Text(order, "contactId")));
        await RefusedAsync(client, HttpMethod.Post, plan, new { }, "maintenance_open");

        // hours and material
        var url = $"{Orders}/{Text(order, "id")}";
        await SendAsync(client, HttpMethod.Post, url + "/items", new { kind = "Labor", quantity = 2.5, unitPrice = 80 });
        var booked = await SendAsync(client, HttpMethod.Post, url + "/items", new { kind = "Material", quantity = 2, unitPrice = 24.90, description = "Hydraulik\u00f6l 5 l" });
        Assert.Equal((249.80m, 2.5m), (booked.GetProperty("amount").GetDecimal(), booked.GetProperty("hours").GetDecimal()));
        await RefusedAsync(client, HttpMethod.Post, url + "/items", new { kind = "Labor", quantity = 0.1, unitPrice = 80 }, "hours");

        // done needs what was done, billed comes from the invoice alone
        await RefusedAsync(client, HttpMethod.Post, url + "/status", new { status = "Done" }, "resolution_required");
        await RefusedAsync(client, HttpMethod.Post, url + "/status", new { status = "Billed" }, "status_not_allowed");
        var done = await SendAsync(client, HttpMethod.Post, url + "/status", new { status = "Done", resolution = "\u00d6l gewechselt" });
        Assert.Equal(("Done", "2026-06-15"), (Text(done, "status"), Text(done, "doneDate")));
        await RefusedAsync(client, HttpMethod.Post, url + "/items", new { kind = "Labor", quantity = 1, unitPrice = 80 }, "order_closed");

        // the installation starts over
        Assert.Empty(await DueAsync(client));
        var after = await client.GetJsonAsync<JsonElement>($"{Assets}/{Text(press, "id")}");
        Assert.Equal(("2026-06-15", "2026-12-15", false), (Text(after, "lastMaintenance"), Text(after, "nextMaintenance"), after.GetProperty("isDue").GetBoolean()));
        var told = await app.DbAsync(admin, db => db.OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company && m.Type == ServiceEvents.Completed).Select(m => m.Payload).ToListAsync());
        Assert.Contains("Hydraulik\u00f6l", Assert.Single(told.Select(p => JsonSerializer.Deserialize<ServiceOrderEvent>(p, PageKit.Json)!)).Items.Select(i => i.Description).Last(), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Taking_a_maintenance_up_again_gives_the_installation_its_days_back()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var asset = await app.AssetAsync(admin);
        var order = await app.PlanAsync(admin, asset);
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Gewartet");
        Assert.Equal((Today, Today.AddMonths(6)), await DaysAsync());

        // done by mistake: the installation is due as before, and only one maintenance is open
        await app.StatusAsync(admin, order, ServiceOrderStatus.InProgress);
        Assert.Equal((null, asset.NextMaintenance), await DaysAsync());
        Assert.Equal("maintenance_open", await CodeAsync(() => app.PlanAsync(admin, asset)));
        app.GoTo(Today.AddDays(3));
        await app.OrdersAsync(admin, o => o.SetStatusAsync(order.Id, ServiceOrderStatus.Done, "Jetzt wirklich", doneDate: Today.AddDays(3)));
        Assert.Equal((Today.AddDays(3), Today.AddDays(3).AddMonths(6)), await DaysAsync());

        // given up, it can be planned anew
        var next = await app.PlanAsync(admin, asset);
        await app.StatusAsync(admin, next, ServiceOrderStatus.Cancelled);
        Assert.Equal("status_not_allowed", await CodeAsync(() => app.StatusAsync(admin, next, ServiceOrderStatus.New)));
        Assert.NotEqual(next.Id, (await app.PlanAsync(admin, asset)).Id);

        async Task<(DateOnly? Last, DateOnly? Next)> DaysAsync() => await app.NowAsync(admin, asset) is var a ? (a.LastMaintenance, a.NextMaintenance) : default;
    }

    [DatabaseFact]
    public async Task Two_people_plan_one_maintenance()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var asset = await app.AssetAsync(admin);
        var codes = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => CodeAsync(() => app.PlanAsync(admin, asset))));
        Assert.Single(codes, c => c is null);
        Assert.All(codes.Where(c => c is not null), c => Assert.Equal("maintenance_open", c));
        Assert.Equal(1, await app.DbAsync(admin, db => db.ServiceOrder.CountAsync()));
    }

    [DatabaseFact]
    public async Task What_is_not_known_is_said_and_never_zero()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        var order = await app.OrderAsync(admin);
        Assert.Null(Assert.Single((await app.HoursAsync(admin, order, 1m, price: null)).Items).UnitPrice);
        var stored = await app.NowAsync(admin, order);
        Assert.Equal((null, 1, 1m), (stored.Amount, stored.MissingPrices, stored.Hours));

        // the hourly rate of the settings is proposed, a price of 0 is a gift
        await app.ConfigureAsync(company, (ServiceModule.HourlyRateKey, "72.5"));
        var more = await app.HoursAsync(admin, order, 1m, price: null);
        Assert.Contains(more.Items, i => i.UnitPrice == 72.5m);
        await app.HoursAsync(admin, order, 1m, price: 0m);
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Fertig");
        Assert.Equal("price_missing", await CodeAsync(() => app.BillAsync(admin, order)));

        // a done order still takes the price that was missing, not other hours
        var item = (await app.NowAsync(admin, order)).Items.Single(i => i.UnitPrice is null);
        var input = new ServiceOrderItemInput { Revision = item.Revision, Kind = item.Kind, WorkDate = item.WorkDate, Quantity = 2m, UnitPrice = 60m, PersonId = item.PersonId };
        Assert.Equal("order_done", await CodeAsync(() => app.OrdersAsync(admin, o => o.ChangeItemAsync(order.Id, item.Id, input))));
        var priced = await app.OrdersAsync(admin, o => o.ChangeItemAsync(order.Id, item.Id, input with { Quantity = 1m }));
        Assert.Equal((132.50m, 0), (priced.Amount, priced.MissingPrices));
    }

    [DatabaseFact]
    public async Task One_booking_sent_twice_is_booked_once()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var order = await app.OrderAsync(admin);
        var input = new ServiceOrderItemInput { Id = Guid.CreateVersion7(), Kind = ServiceItemKind.Labor, Quantity = 1m, UnitPrice = 80m };
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => app.OrdersAsync(admin, o => o.AddItemAsync(order.Id, input))));
        Assert.Single((await app.NowAsync(admin, order)).Items);
    }

    [DatabaseFact]
    public async Task What_has_orders_or_bookings_stays()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var asset = await app.AssetAsync(admin);
        var order = await app.PlanAsync(admin, asset);
        Assert.Equal("asset_has_orders", await CodeAsync(() => app.AssetsAsync(admin, async a =>
        {
            await a.DeleteAsync(asset.Id, null);
            return 0;
        })));
        await app.HoursAsync(admin, order, 1m);
        Assert.Equal("order_has_items", await CodeAsync(DeleteAsync));
        var item = Assert.Single((await app.NowAsync(admin, order)).Items);
        await app.OrdersAsync(admin, o => o.RemoveItemAsync(order.Id, item.Id, item.Revision));
        await DeleteAsync();
        Assert.Null(await app.OrdersAsync(admin, o => o.FindAsync(order.Id)));

        // a retired installation is not maintained any more
        await app.AssetsAsync(admin, async a => await a.SaveAsync(new AssetInput { Revision = (await a.FindAsync(asset.Id))!.Revision, Name = "Presse", IntervalMonths = 6, InstalledOn = asset.InstalledOn, IsActive = false }, asset.Id));
        Assert.Equal("asset_inactive", await CodeAsync(() => app.PlanAsync(admin, asset)));

        Task DeleteAsync() => app.OrdersAsync(admin, async o =>
        {
            await o.DeleteAsync(order.Id, null);
            return 0;
        });
    }

    private static string Text(JsonElement json, string name) => json.GetProperty(name).GetString()!;

    private static async Task<List<string>> DueAsync(HttpClient client) =>
        [.. (await client.GetJsonAsync<JsonElement>(Assets + "?due=true")).GetProperty("items").EnumerateArray().Select(a => Text(a, "id"))];

    private static async Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string url, object body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await client.SendJsonAsync(method, url, body);
        Assert.True(expected == response.StatusCode, $"{url}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json);
    }

    private static async Task RefusedAsync(HttpClient client, HttpMethod method, string url, object body, string code)
    {
        using var response = await client.SendJsonAsync(method, url, body);
        await ClientKit.ProblemAsync(response, HttpStatusCode.UnprocessableEntity, code);
    }
}
