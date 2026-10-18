using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Products;

namespace MatBiz.Tests.Integration;

/// <summary>Variants against a real PostgreSQL: attributes, one article per combination (made once), limits, a main article with variants is not deleted.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ProductVariantsTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [DatabaseFact]
    public async Task Variants_are_articles_of_their_own()
    {
        var tenant = await app.CreateTenantAsync("Varianten A");
        var client = app.ApiClient(await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Read, ProductsModule.Permissions.Write, ProductsModule.Permissions.Delete));
        var shirt = (await (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Arbeitsshirt", salesPrice = 19.90m }))
            .Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/api/v1/products/products/{shirt}/variants", null)).StatusCode); // no attributes yet
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/products/products/{shirt}/variant-options",
            new { options = new[] { new { name = "Größe", values = Enumerable.Range(1, 21).Select(i => $"G{i}").ToArray() } } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/v1/products/products/{shirt}/variant-options",
            new { options = new[] { new { name = "Größe", values = new[] { "S", "M", "L" } }, new { name = "Farbe", values = new[] { "Grau", "Navy" } } } })).StatusCode);

        var made = await (await client.PostAsync($"/api/v1/products/products/{shirt}/variants", null)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(6, made.GetArrayLength());
        var first = made[0];
        Assert.Equal(shirt, first.GetProperty("parentId").GetInt64());
        Assert.Equal(19.90m, first.GetProperty("salesPrice").GetDecimal());
        Assert.StartsWith("Arbeitsshirt – ", first.GetProperty("name").GetString());

        // A further value adds only the new combinations.
        await client.PutAsJsonAsync($"/api/v1/products/products/{shirt}/variant-options",
            new { options = new[] { new { name = "Größe", values = new[] { "S", "M", "L", "XL" } }, new { name = "Farbe", values = new[] { "Grau", "Navy" } } } });
        Assert.Equal(8, (await (await client.PostAsync($"/api/v1/products/products/{shirt}/variants", null)).Content.ReadFromJsonAsync<JsonElement>(Json)).GetArrayLength());

        // A variant has no variants; the main article stays while it has variants.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/products/products/{first.GetProperty("id").GetInt64()}/variant-options",
            new { options = new[] { new { name = "Ärmel", values = new[] { "kurz" } } } })).StatusCode);
        Assert.NotEqual(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/products/products/{shirt}")).StatusCode);

        // Relations: an accessory once, never the article itself.
        var cap = (await (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Arbeitsmütze" })).Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"/api/v1/products/products/{shirt}/relations", new { relatedId = cap, kind = "Accessory" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/products/products/{shirt}/relations", new { relatedId = cap, kind = "Accessory" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/products/products/{shirt}/relations", new { relatedId = shirt, kind = "Alternative" })).StatusCode);
        var relations = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/products/{shirt}/relations", Json);
        Assert.Equal("Arbeitsmütze", Assert.Single(relations.EnumerateArray()).GetProperty("relatedName").GetString());
    }
}
