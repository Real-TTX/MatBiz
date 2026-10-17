using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Products;
using MatBiz.Modules.Suppliers;
using MatBiz.Modules.Suppliers.Data;
using MatBiz.Web.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>The supplier module against a real PostgreSQL: numbering, checks, the read model of the articles fed by events, prices and their right.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class SuppliersTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [DatabaseFact]
    public async Task Suppliers_are_numbered_per_tenant_and_a_block_needs_a_reason()
    {
        var tenant = await app.CreateTenantAsync("Lieferanten A");
        var key = await app.CreateKeyAsync(tenant, SuppliersModule.Permissions.Read, SuppliersModule.Permissions.Write);
        var client = app.ApiClient(key);

        var created = await client.PostAsJsonAsync("/api/v1/suppliers/suppliers", new { name = "Holz Meier KG", city = "Celle", email = "Info@Holz-Meier.de" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var supplier = await created.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("L-00001", supplier.GetProperty("number").GetString());
        Assert.Equal("DE", supplier.GetProperty("country").GetString());
        Assert.Equal(30, supplier.GetProperty("paymentTermDays").GetInt32());
        Assert.Equal("info@holz-meier.de", supplier.GetProperty("email").GetString());
        var id = supplier.GetProperty("id").GetInt64();

        var refused = await client.PutAsJsonAsync($"/api/v1/suppliers/suppliers/{id}", new { name = "Holz Meier KG", status = "Blocked" });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.True((await refused.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("errors").TryGetProperty("blockReason", out _));

        var blocked = await client.PutAsJsonAsync($"/api/v1/suppliers/suppliers/{id}", new { name = "Holz Meier KG", status = "Blocked", blockReason = "Reklamation offen" });
        Assert.Equal(HttpStatusCode.OK, blocked.StatusCode);

        // The reason is dropped as soon as the supplier is active again.
        var active = await (await client.PutAsJsonAsync($"/api/v1/suppliers/suppliers/{id}", new { name = "Holz Meier KG", status = "Active", blockReason = "alt" }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(JsonValueKind.Null, active.GetProperty("blockReason").ValueKind);

        var other = await app.CreateTenantAsync("Lieferanten B");
        var otherKey = await app.CreateKeyAsync(other, SuppliersModule.Permissions.Read);
        Assert.Equal(HttpStatusCode.NotFound, (await app.ApiClient(otherKey).GetAsync($"/api/v1/suppliers/suppliers/{id}")).StatusCode);
    }

    [DatabaseFact]
    public async Task Articles_arrive_by_events_and_get_prices_with_one_preferred_supplier()
    {
        var tenant = await app.CreateTenantAsync("Einkauf");
        var key = await app.CreateKeyAsync(tenant,
            ProductsModule.Permissions.Read, ProductsModule.Permissions.Write, ProductsModule.Permissions.Delete,
            SuppliersModule.Permissions.Read, SuppliersModule.Permissions.Write, SuppliersModule.Permissions.Prices);
        var client = app.ApiClient(key);

        var product = await (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Spanplatte 19 mm", unit = "m²" })).Content.ReadFromJsonAsync<JsonElement>(Json);
        var productId = product.GetProperty("id").GetInt64();
        var a = (await (await client.PostAsJsonAsync("/api/v1/suppliers/suppliers", new { name = "Holzhandel Nord" })).Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();
        var b = (await (await client.PostAsJsonAsync("/api/v1/suppliers/suppliers", new { name = "Plattenwerk Süd" })).Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();

        // Before the event is delivered, the supplier module does not know the article.
        var unknown = await client.PostAsJsonAsync($"/api/v1/suppliers/suppliers/{a}/prices", new { productId, price = 12.5m });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);
        var first = await client.PostAsJsonAsync($"/api/v1/suppliers/suppliers/{a}/prices", new { productId, price = 12.5m, supplierSku = "SP-19", isPreferred = true });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var price = await first.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("Spanplatte 19 mm", price.GetProperty("productName").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/suppliers/suppliers/{a}/prices", new { productId, price = 11m })).StatusCode);

        var second = await client.PostAsJsonAsync($"/api/v1/suppliers/suppliers/{b}/prices", new { productId, price = 11.9m, isPreferred = true });
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var sources = await client.GetFromJsonAsync<JsonElement>($"/api/v1/suppliers/products/{productId}/sources", Json);
        Assert.Equal(2, sources.GetArrayLength());
        Assert.Equal(b, sources[0].GetProperty("supplierId").GetInt64());
        Assert.Single(sources.EnumerateArray(), s => s.GetProperty("isPreferred").GetBoolean());

        // A renamed article is renamed in the read model; a deleted one is marked, its prices stay visible.
        await client.PutAsJsonAsync($"/api/v1/products/products/{productId}", new { name = "Spanplatte 19 mm roh", unit = "m²" });
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);
        var prices = await client.GetFromJsonAsync<JsonElement>($"/api/v1/suppliers/suppliers/{a}/prices", Json);
        Assert.Equal("Spanplatte 19 mm roh", prices[0].GetProperty("productName").GetString());

        await client.DeleteAsync($"/api/v1/products/products/{productId}");
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);
        await app.AsAdminInAsync(tenant, async sp =>
        {
            var row = await sp.GetRequiredService<SuppliersDbContext>().ProductRef.SingleAsync(p => p.ProductId == productId);
            Assert.True(row.IsDeleted);
            return 0;
        });
    }

    [DatabaseFact]
    public async Task Prices_need_their_own_right()
    {
        var tenant = await app.EnsureSetupAsync();
        var key = await app.CreateKeyAsync(tenant, SuppliersModule.Permissions.Read, SuppliersModule.Permissions.Write);
        var client = app.ApiClient(key);
        var id = (await (await client.PostAsJsonAsync("/api/v1/suppliers/suppliers", new { name = "Ohne Preise" })).Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/suppliers/suppliers/{id}/prices")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/v1/suppliers/suppliers/{id}/prices", new { productId = 1, price = 1m })).StatusCode);
    }
}
