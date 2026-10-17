using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Products;
using MatBiz.Modules.Products.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>The article module against a real PostgreSQL: numbering per tenant, checks, the right to purchase prices, categories and events.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ProductsTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [DatabaseFact]
    public async Task Articles_are_numbered_per_tenant_and_invisible_to_another()
    {
        await app.EnsureSetupAsync();
        var a = await app.CreateTenantAsync("Artikel A");
        var b = await app.CreateTenantAsync("Artikel B");
        var keyA = await app.CreateKeyAsync(a, ProductsModule.Permissions.Read, ProductsModule.Permissions.Write);
        var keyB = await app.CreateKeyAsync(b, ProductsModule.Permissions.Read, ProductsModule.Permissions.Write);

        var created = await app.ApiClient(keyA).PostAsJsonAsync("/api/v1/products/products", new { name = "Schraube M6", salesPrice = 0.12m, gtin = "4006381333931" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var product = await created.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("A-00001", product.GetProperty("number").GetString());
        Assert.Equal("Stück", product.GetProperty("unit").GetString());
        Assert.Equal(19m, product.GetProperty("vatRate").GetDecimal());
        var id = product.GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.NotFound, (await app.ApiClient(keyB).GetAsync($"/api/v1/products/products/{id}")).StatusCode);
        var inB = await (await app.ApiClient(keyB).PostAsJsonAsync("/api/v1/products/products", new { name = "Nur in B", kind = "Service" })).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("A-00001", inB.GetProperty("number").GetString());
    }

    [DatabaseFact]
    public async Task Wrong_input_is_refused_with_the_field_names()
    {
        var tenant = await app.EnsureSetupAsync();
        var key = await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Read, ProductsModule.Permissions.Write);
        var response = await app.ApiClient(key).PostAsJsonAsync("/api/v1/products/products",
            new { name = "", salesPrice = -1m, vatRate = 16m, unit = "Fass", gtin = "4006381333932" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("errors");
        foreach (var field in new[] { "name", "salesPrice", "vatRate", "unit", "gtin" })
        {
            Assert.True(errors.TryGetProperty(field, out _), $"no error for {field}");
        }
    }

    [DatabaseFact]
    public async Task The_purchase_price_needs_its_own_right()
    {
        var tenant = await app.EnsureSetupAsync();
        var buyer = await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Read, ProductsModule.Permissions.Write, ProductsModule.Permissions.PurchasePrices);
        var seller = await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Read, ProductsModule.Permissions.Write);

        var created = await (await app.ApiClient(buyer).PostAsJsonAsync("/api/v1/products/products", new { name = "Kabel 3 m", salesPrice = 10m, purchasePrice = 6m }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = created.GetProperty("id").GetInt64();
        Assert.Equal(6m, created.GetProperty("purchasePrice").GetDecimal());
        Assert.Equal(40m, created.GetProperty("margin").GetDecimal());

        var seen = await app.ApiClient(seller).GetFromJsonAsync<JsonElement>($"/api/v1/products/products/{id}", Json);
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("purchasePrice").ValueKind);
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("margin").ValueKind);

        // Without the right the purchase price can neither be read nor changed: a change of the name keeps it.
        var changed = await app.ApiClient(seller).PutAsJsonAsync($"/api/v1/products/products/{id}", new { name = "Kabel 3 m schwarz", salesPrice = 11m, purchasePrice = 0m });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var again = await app.ApiClient(buyer).GetFromJsonAsync<JsonElement>($"/api/v1/products/products/{id}", Json);
        Assert.Equal(6m, again.GetProperty("purchasePrice").GetDecimal());
        Assert.Equal("Kabel 3 m schwarz", again.GetProperty("name").GetString());
    }

    [DatabaseFact]
    public async Task Categories_filter_the_list_and_deleting_one_keeps_the_articles()
    {
        var tenant = await app.CreateTenantAsync("Artikel Kategorien");
        var key = await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Read, ProductsModule.Permissions.Write, ProductsModule.Permissions.Delete);
        var client = app.ApiClient(key);
        var category = await (await client.PostAsJsonAsync("/api/v1/products/categories", new { name = "Werkzeug" })).Content.ReadFromJsonAsync<JsonElement>(Json);
        var categoryId = category.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/products/categories", new { name = "Werkzeug" })).StatusCode);

        var hammer = await (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Hammer", categoryId })).Content.ReadFromJsonAsync<JsonElement>(Json);
        await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Beratung", kind = "Service", unit = "Stunde" });
        var filtered = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/products?categoryId={categoryId}", Json);
        Assert.Equal(1, filtered.GetProperty("total").GetInt32());
        Assert.Equal("Werkzeug", filtered.GetProperty("items")[0].GetProperty("category").GetString());

        var hammerId = hammer.GetProperty("id").GetInt64();
        await app.AsAdminInAsync(tenant, async sp =>
        {
            Assert.True(await sp.GetRequiredService<MatBiz.Modules.Products.Services.ProductService>().DeleteCategoryAsync(categoryId));
            var db = sp.GetRequiredService<ProductsDbContext>();
            var kept = await db.Product.SingleAsync(p => p.Id == hammerId);
            Assert.Null(kept.CategoryId);
            return 0;
        });

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/products/products/{hammerId}")).StatusCode);
        await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<ProductsDbContext>();
            var events = await db.OutboxMessage.Select(m => m.Type).ToListAsync();
            Assert.Contains(ProductsModule.Events.ProductCreated, events);
            Assert.Contains(ProductsModule.Events.ProductDeleted, events);
            return 0;
        });
    }

    [DatabaseFact]
    public async Task Gtin_and_weight_are_dropped_for_services()
    {
        var tenant = await app.EnsureSetupAsync();
        var key = await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Read, ProductsModule.Permissions.Write);
        var created = await (await app.ApiClient(key).PostAsJsonAsync("/api/v1/products/products",
            new { name = "Wartung", kind = "Service", unit = "Stunde", gtin = "4006381333931", weightKg = 2m })).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(JsonValueKind.Null, created.GetProperty("gtin").ValueKind);
        Assert.Equal(JsonValueKind.Null, created.GetProperty("weightKg").ValueKind);
    }
}
