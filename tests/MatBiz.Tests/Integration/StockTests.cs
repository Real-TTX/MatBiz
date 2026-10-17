using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Products;
using MatBiz.Modules.Purchasing;
using MatBiz.Modules.Sales;
using MatBiz.Modules.Stock;
using MatBiz.Modules.Stock.Data;
using MatBiz.Modules.Stock.Services;
using MatBiz.Modules.Suppliers;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>
/// The stock against a real PostgreSQL, fed by the other modules: a goods receipt of purchasing comes in, a confirmed sales order reserves, a
/// completed one goes out, services are never stocked, every event books once (also when delivered again), the reorder point reports.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class StockTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<long> IdAsync(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();

    [DatabaseFact]
    public async Task Purchasing_brings_goods_in_sales_reserves_and_takes_them_out()
    {
        var tenant = await app.CreateTenantAsync("Lager A");
        var key = await app.CreateKeyAsync(tenant,
            CrmModule.Permissions.Write, ProductsModule.Permissions.Write, SuppliersModule.Permissions.Write, SuppliersModule.Permissions.Prices,
            PurchasingModule.Permissions.Write, PurchasingModule.Permissions.Receive, SalesModule.Permissions.Write,
            StockModule.Permissions.Read, StockModule.Permissions.Book);
        var client = app.ApiClient(key);
        var dispatcher = app.Services.GetRequiredService<EventDispatcher>();
        async Task DispatchAsync()
        {
            while (await dispatcher.DispatchOnceAsync(CancellationToken.None) > 0)
            {
            }
        }

        var product = await IdAsync(await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Fender 60 cm", salesPrice = 39m }));
        var service = await IdAsync(await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Montage", kind = "Service", unit = "Stunde", salesPrice = 65m }));
        var supplier = await IdAsync(await client.PostAsJsonAsync("/api/v1/suppliers/suppliers", new { name = "Bootsbedarf Ost" }));
        var customer = await IdAsync(await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Marina Möwe" }));
        await DispatchAsync();
        await client.PostAsJsonAsync($"/api/v1/suppliers/suppliers/{supplier}/prices", new { productId = product, price = 18m });
        await DispatchAsync();
        await app.AsAdminInAsync(tenant, sp => sp.GetRequiredService<StockService>().SetMinimumAsync(product, 5m));

        // Purchasing: 10 ordered and received.
        var order = await IdAsync(await client.PostAsJsonAsync("/api/v1/purchasing/orders", new { supplierId = supplier }));
        var line = (await (await client.PostAsJsonAsync($"/api/v1/purchasing/orders/{order}/lines", new { productId = product, quantity = 10m })).Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("lines")[0].GetProperty("id").GetInt64();
        await client.PostAsync($"/api/v1/purchasing/orders/{order}/place", null);
        await client.PostAsJsonAsync($"/api/v1/purchasing/orders/{order}/receipts", new { lines = new[] { new { lineId = line, quantity = 10m } } });
        await DispatchAsync();
        var level = await client.GetFromJsonAsync<JsonElement>($"/api/v1/stock/levels/{product}", Json);
        Assert.Equal(10m, level.GetProperty("onHand").GetDecimal());

        // Sales: 8 fenders and an hour of work; confirmed reserves the fenders only, completed takes them out.
        var sale = await IdAsync(await client.PostAsJsonAsync("/api/v1/sales/orders", new { customerId = customer }));
        await client.PostAsJsonAsync($"/api/v1/sales/documents/{sale}/lines", new { productId = product, quantity = 8m });
        await client.PostAsJsonAsync($"/api/v1/sales/documents/{sale}/lines", new { productId = service, quantity = 1m });
        await client.PostAsJsonAsync($"/api/v1/sales/documents/{sale}/status", new { status = "Confirmed" });
        await DispatchAsync();
        level = await client.GetFromJsonAsync<JsonElement>($"/api/v1/stock/levels/{product}", Json);
        Assert.Equal(8m, level.GetProperty("reserved").GetDecimal());
        Assert.Equal(2m, level.GetProperty("available").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/stock/levels/{service}")).StatusCode);

        await client.PostAsJsonAsync($"/api/v1/sales/documents/{sale}/status", new { status = "Completed" });
        await DispatchAsync();
        level = await client.GetFromJsonAsync<JsonElement>($"/api/v1/stock/levels/{product}", Json);
        Assert.Equal(2m, level.GetProperty("onHand").GetDecimal());
        Assert.Equal(0m, level.GetProperty("reserved").GetDecimal());
        Assert.True(level.GetProperty("isLow").GetBoolean());

        // Delivered again, nothing is booked twice.
        await app.AsAdminInAsync(tenant, sp => sp.GetRequiredService<IEventReplay>().ReplayAsync(StockModule.ModuleId, StockModule.SourceEvents));
        level = await client.GetFromJsonAsync<JsonElement>($"/api/v1/stock/levels/{product}", Json);
        Assert.Equal(2m, level.GetProperty("onHand").GetDecimal());

        await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<StockDbContext>();
            // Low when the reorder point was set (nothing in stock yet), and again after the order took the goods.
            Assert.Equal(2, await db.OutboxMessage.CountAsync(m => m.Type == StockModule.Events.LevelLow && m.TenantId == tenant));
            Assert.Equal(2, await db.StockMovement.CountAsync(m => m.ProductId == product));
            return 0;
        });

        // By hand: no more out than there is; a count books the difference.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/stock/bookings", new { productId = product, quantity = -5m })).StatusCode);
        var count = await (await client.PostAsJsonAsync("/api/v1/stock/counts", new { productId = product, counted = 3m })).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(1m, count.GetProperty("quantity").GetDecimal());
        Assert.Equal(3m, count.GetProperty("balance").GetDecimal());
    }

    [DatabaseFact]
    public async Task Goods_move_between_warehouses_and_the_source_never_goes_below_zero()
    {
        var tenant = await app.CreateTenantAsync("Lager B");
        var key = await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Write, StockModule.Permissions.Read, StockModule.Permissions.Book);
        var client = app.ApiClient(key);
        var product = await IdAsync(await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Leine 10 m" }));
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);

        var (main, second) = await app.AsAdminInAsync(tenant, async sp =>
        {
            var stock = sp.GetRequiredService<StockService>();
            var main = await stock.DefaultWarehouseAsync();
            Assert.Null(await stock.SaveWarehouseAsync(null, "nord", "Lager Nord", null, false));
            var second = (await stock.WarehousesAsync()).Single(w => w.Code == "NORD");
            Assert.True(main.IsDefault);
            return (main.Id, second.Id);
        });

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/stock/bookings", new { productId = product, quantity = 4m, note = "Anfangsbestand" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/stock/transfers", new { productId = product, fromWarehouseId = main, toWarehouseId = second, quantity = 5m })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/v1/stock/transfers", new { productId = product, fromWarehouseId = main, toWarehouseId = second, quantity = 3m })).StatusCode);

        var levels = await app.AsAdminInAsync(tenant, sp => sp.GetRequiredService<StockService>().LevelsAsync(product));
        Assert.Equal(1m, levels.Single(l => l.Warehouse.Id == main).Quantity);
        Assert.Equal(3m, levels.Single(l => l.Warehouse.Id == second).Quantity);
        Assert.Equal(4m, (await client.GetFromJsonAsync<JsonElement>($"/api/v1/stock/levels/{product}", Json)).GetProperty("onHand").GetDecimal());
    }
}
