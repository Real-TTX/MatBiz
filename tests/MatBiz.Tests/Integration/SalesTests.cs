using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Products;
using MatBiz.Modules.Sales;
using MatBiz.Modules.Sales.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>Quotes and orders against a real PostgreSQL: customers and articles from events (also replayed), lines and totals, the way to an order.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class SalesTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task<(long Tenant, HttpClient Client, long Customer, long Product)> SetUpAsync(string name)
    {
        var tenant = await app.CreateTenantAsync(name);
        var key = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Write, ProductsModule.Permissions.Write, SalesModule.Permissions.Read, SalesModule.Permissions.Write);
        var client = app.ApiClient(key);
        var customer = await (await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Werft Kranich", street = "Kai 3", postalCode = "24103", city = "Kiel" }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        var product = await (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Tauwerk 12 mm", unit = "m", salesPrice = 3.80m, vatRate = 19m }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);
        return (tenant, client, customer.GetProperty("id").GetInt64(), product.GetProperty("id").GetInt64());
    }

    [DatabaseFact]
    public async Task A_quote_gets_lines_and_totals_and_becomes_an_order()
    {
        var (_, client, customerId, productId) = await SetUpAsync("Vertrieb A");

        var created = await client.PostAsJsonAsync("/api/v1/sales/quotes", new { customerId, customerReference = "Anfrage 7/26" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var quote = await created.Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = quote.GetProperty("id").GetInt64();
        Assert.Equal("AN-00001", quote.GetProperty("number").GetString());
        Assert.Equal("Kai 3", quote.GetProperty("street").GetString());
        Assert.Equal("Draft", quote.GetProperty("status").GetString());

        // Sending an empty quote is refused.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/sales/documents/{id}/status", new { status = "Sent" })).StatusCode);

        await client.PostAsJsonAsync($"/api/v1/sales/documents/{id}/lines", new { productId, quantity = 50m, discountPercent = 10m });
        var withLines = await (await client.PostAsJsonAsync($"/api/v1/sales/documents/{id}/lines", new { description = "Spleißen und Montage", quantity = 2m, unitPrice = 65m, vatRate = 19m }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        var lines = withLines.GetProperty("lines");
        Assert.Equal("Tauwerk 12 mm", lines[0].GetProperty("description").GetString());
        Assert.Equal("m", lines[0].GetProperty("unit").GetString());
        Assert.Equal(171m, lines[0].GetProperty("netAmount").GetDecimal());
        Assert.Equal(301m, withLines.GetProperty("netTotal").GetDecimal());
        Assert.Equal(57.19m, withLines.GetProperty("vatTotal").GetDecimal());
        Assert.Equal(358.19m, withLines.GetProperty("grossTotal").GetDecimal());

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/sales/documents/{id}/status", new { status = "Sent" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/sales/documents/{id}/lines", new { description = "Zu spät", unitPrice = 1m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/sales/documents/{id}/status", new { status = "Completed" })).StatusCode);

        var order = await (await client.PostAsync($"/api/v1/sales/quotes/{id}/order", null)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("AU-00001", order.GetProperty("number").GetString());
        Assert.Equal(id, order.GetProperty("sourceId").GetInt64());
        Assert.Equal(358.19m, order.GetProperty("grossTotal").GetDecimal());
        Assert.Equal(2, order.GetProperty("lines").GetArrayLength());
        Assert.Equal("Accepted", (await client.GetFromJsonAsync<JsonElement>($"/api/v1/sales/documents/{id}", Json)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/api/v1/sales/quotes/{id}/order", null)).StatusCode);

        var orderId = order.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/sales/documents/{orderId}/status", new { status = "Cancelled" })).StatusCode);
        var cancelled = await (await client.PostAsJsonAsync($"/api/v1/sales/documents/{orderId}/status", new { status = "Cancelled", reason = "Kunde hat abgesagt" }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());
    }

    [DatabaseFact]
    public async Task Customers_and_articles_of_before_are_read_by_replaying_their_events()
    {
        var (tenant, _, customerId, productId) = await SetUpAsync("Vertrieb B");

        // As if the module had been switched on later: its read models are empty.
        await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<SalesDbContext>();
            await db.CustomerRef.ExecuteDeleteAsync();
            await db.ProductRef.ExecuteDeleteAsync();
            return 0;
        });

        var replayed = await app.AsAdminInAsync(tenant, sp => sp.GetRequiredService<IEventReplay>().ReplayAsync(SalesModule.ModuleId, SalesModule.CatalogEvents));
        Assert.True(replayed >= 2);
        await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<SalesDbContext>();
            Assert.Equal("Kiel", (await db.CustomerRef.SingleAsync(c => c.CustomerId == customerId)).City);
            Assert.Equal(3.80m, (await db.ProductRef.SingleAsync(p => p.ProductId == productId)).SalesPrice);

            // A module cannot have the events of others replayed to it, nor types it does not listen to.
            Assert.Equal(0, await sp.GetRequiredService<IEventReplay>().ReplayAsync("crm", ["products.product.created"]));
            return 0;
        });
    }
}
