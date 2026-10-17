using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Products;
using MatBiz.Modules.Purchasing;
using MatBiz.Modules.Suppliers;
using MatBiz.Sdk.Data;
using MatBiz.Web.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>Purchase orders against a real PostgreSQL: suppliers and their prices from events, a blocked supplier, placing, goods received in parts.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class PurchasingTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [DatabaseFact]
    public async Task An_order_takes_the_suppliers_price_and_its_goods_arrive_in_parts()
    {
        var tenant = await app.CreateTenantAsync("Einkauf A");
        var key = await app.CreateKeyAsync(tenant,
            ProductsModule.Permissions.Write, SuppliersModule.Permissions.Write, SuppliersModule.Permissions.Prices,
            PurchasingModule.Permissions.Read, PurchasingModule.Permissions.Write, PurchasingModule.Permissions.Receive);
        var client = app.ApiClient(key);
        var dispatcher = app.Services.GetRequiredService<EventDispatcher>();

        var product = (await (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Schäkel M10", unit = "Stück", vatRate = 19m }))
            .Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();
        var supplier = (await (await client.PostAsJsonAsync("/api/v1/suppliers/suppliers", new { name = "Beschlag Nord", customerAccount = "K-4711", street = "Werftstr. 2", postalCode = "24143", city = "Kiel" }))
            .Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();
        var blocked = (await (await client.PostAsJsonAsync("/api/v1/suppliers/suppliers", new { name = "Gesperrt GmbH", status = "Blocked", blockReason = "Qualität" }))
            .Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();
        await dispatcher.DispatchOnceAsync(CancellationToken.None);
        await client.PostAsJsonAsync($"/api/v1/suppliers/suppliers/{supplier}/prices", new { productId = product, price = 1.85m, minQuantity = 10m, supplierSku = "SCH-M10" });
        await dispatcher.DispatchOnceAsync(CancellationToken.None);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/purchasing/orders", new { supplierId = blocked })).StatusCode);

        var order = await (await client.PostAsJsonAsync("/api/v1/purchasing/orders", new { supplierId = supplier })).Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = order.GetProperty("id").GetInt64();
        Assert.Equal("B-00001", order.GetProperty("number").GetString());
        Assert.Equal("K-4711", order.GetProperty("customerAccount").GetString());

        var withLine = await (await client.PostAsJsonAsync($"/api/v1/purchasing/orders/{id}/lines", new { productId = product }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        var line = withLine.GetProperty("lines")[0];
        Assert.Equal(10m, line.GetProperty("quantity").GetDecimal());
        Assert.Equal(1.85m, line.GetProperty("unitPrice").GetDecimal());
        Assert.Equal("SCH-M10", line.GetProperty("supplierSku").GetString());
        Assert.Equal(22.02m, withLine.GetProperty("grossTotal").GetDecimal());
        var lineId = line.GetProperty("id").GetInt64();

        // Receiving before ordering is refused; then 4, then too much, then the rest.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/purchasing/orders/{id}/receipts", new { lines = new[] { new { lineId, quantity = 1m } } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/purchasing/orders/{id}/place", null)).StatusCode);
        var part = await (await client.PostAsJsonAsync($"/api/v1/purchasing/orders/{id}/receipts", new { deliveryNote = "LS-1", lines = new[] { new { lineId, quantity = 4m } } }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("PartiallyReceived", part.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/purchasing/orders/{id}/receipts", new { lines = new[] { new { lineId, quantity = 7m } } })).StatusCode);
        var rest = await (await client.PostAsJsonAsync($"/api/v1/purchasing/orders/{id}/receipts", new { lines = new[] { new { lineId, quantity = 6m } } }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("Received", rest.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/purchasing/orders/{id}/cancel", new { reason = "zu spät" })).StatusCode);

        // Every delivery is an event with the article and the quantity (for the stock).
        await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<MatBiz.Modules.Purchasing.Data.PurchasingDbContext>();
            var receipts = await db.OutboxMessage.Where(m => m.Type == PurchasingModule.Events.GoodsReceived && m.TenantId == tenant).OrderBy(m => m.Id).ToListAsync();
            Assert.Equal(2, receipts.Count);
            var first = JsonDocument.Parse(receipts[0].Payload).RootElement;
            Assert.Equal(product, first.GetProperty("items")[0].GetProperty("productId").GetInt64());
            Assert.Equal(4m, first.GetProperty("items")[0].GetProperty("quantity").GetDecimal());
            Assert.False(first.GetProperty("orderComplete").GetBoolean());
            Assert.True(JsonDocument.Parse(receipts[1].Payload).RootElement.GetProperty("orderComplete").GetBoolean());
            return 0;
        });
    }

    [DatabaseFact]
    public async Task Receiving_needs_its_own_right()
    {
        var tenant = await app.EnsureSetupAsync();
        var key = await app.CreateKeyAsync(tenant, PurchasingModule.Permissions.Read, PurchasingModule.Permissions.Write);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.ApiClient(key).PostAsJsonAsync("/api/v1/purchasing/orders/1/receipts", new { lines = Array.Empty<object>() })).StatusCode);
    }
}
