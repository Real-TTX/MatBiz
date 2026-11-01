using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Production;
using MatBiz.Modules.Products;
using MatBiz.Modules.Stock;
using MatBiz.Web.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>
/// Production against a real PostgreSQL: a bill of materials (no article in its own tree), an order copies the components times the quantity, a
/// completed order takes the components out of the stock and books the article in; nothing after completion.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class ProductionTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<long> IdAsync(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();

    [DatabaseFact]
    public async Task An_order_consumes_components_and_makes_the_article()
    {
        var tenant = await app.CreateTenantAsync("Fertigung A");
        var key = await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Write, ProductionModule.Permissions.Read, ProductionModule.Permissions.Write,
            ProductionModule.Permissions.Boms, StockModule.Permissions.Read, StockModule.Permissions.Book);
        var client = app.ApiClient(key);
        var dispatcher = app.Services.GetRequiredService<EventDispatcher>();
        async Task DispatchAsync()
        {
            while (await dispatcher.DispatchOnceAsync(CancellationToken.None) > 0)
            {
            }
        }

        var table = await IdAsync(await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Werkbank", salesPrice = 290m }));
        var plate = await IdAsync(await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Arbeitsplatte", salesPrice = 80m }));
        var leg = await IdAsync(await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Stahlbein", salesPrice = 15m }));
        var service = await IdAsync(await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Montage", kind = "Service", unit = "Stunde", salesPrice = 65m }));
        await DispatchAsync();
        await client.PostAsJsonAsync("/api/v1/stock/bookings", new { productId = plate, quantity = 10m });
        await client.PostAsJsonAsync("/api/v1/stock/bookings", new { productId = leg, quantity = 40m });

        // No order without a bill; services are not made; an article never sits in its own tree.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/production/orders", new { productId = table, quantity = 2m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/production/boms/{service}", new { lines = new[] { new { componentId = leg, quantity = 1m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/v1/production/boms/{table}",
            new { lines = new[] { new { componentId = plate, quantity = 1m }, new { componentId = leg, quantity = 4m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/production/boms/{leg}", new { lines = new[] { new { componentId = table, quantity = 1m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/production/boms/{plate}", new { lines = new[] { new { componentId = plate, quantity = 1m } } })).StatusCode);

        var order = await (await client.PostAsJsonAsync("/api/v1/production/orders", new { productId = table, quantity = 3m, dueDate = "2026-12-01" })).Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = order.GetProperty("id").GetInt64();
        Assert.Equal("FA-00001", order.GetProperty("number").GetString());
        Assert.Equal(12m, order.GetProperty("components").EnumerateArray().Single(c => c.GetProperty("componentId").GetInt64() == leg).GetProperty("quantity").GetDecimal());

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/production/orders/{id}/start", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/production/orders/{id}/cancel", new { reason = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/production/orders/{id}/complete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/api/v1/production/orders/{id}/complete", null)).StatusCode);
        await DispatchAsync();

        async Task<decimal> OnHandAsync(long product) => (await client.GetFromJsonAsync<JsonElement>($"/api/v1/stock/levels/{product}", Json)).GetProperty("onHand").GetDecimal();
        Assert.Equal(3m, await OnHandAsync(table));
        Assert.Equal(7m, await OnHandAsync(plate));
        Assert.Equal(28m, await OnHandAsync(leg));
    }
}
