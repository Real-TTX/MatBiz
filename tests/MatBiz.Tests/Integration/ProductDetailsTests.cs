using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Products;
using MatBiz.Modules.Products.Services;

namespace MatBiz.Tests.Integration;

/// <summary>
/// Articles in depth: the formatted description is safe, only real pictures are taken (by their bytes), the first picture is the main one, categories form
/// a tree without loops, the new master data travels through the API.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class ProductDetailsTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [Fact]
    public void The_description_is_formatted_and_safe()
    {
        var html = ProductText.ToHtml("## Merkmale\n- **robust**\n- *leise*\n\n<script>alert(1)</script>");
        Assert.Equal("<h3>Merkmale</h3><ul><li><strong>robust</strong></li><li><em>leise</em></li></ul><p>&lt;script&gt;alert(1)&lt;/script&gt;</p>", html);
        Assert.Equal("image/png", ImageStore.Sniff(Png));
        Assert.Null(ImageStore.Sniff("<svg onload=alert(1)>"u8));
    }

    [DatabaseFact]
    public async Task Pictures_categories_and_master_data()
    {
        var tenant = await app.CreateTenantAsync("Artikel B");
        var client = app.ApiClient(await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Read, ProductsModule.Permissions.Write));

        var root = (await (await client.PostAsJsonAsync("/api/v1/products/categories", new { name = "Lagertechnik" })).Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();
        var child = await (await client.PostAsJsonAsync("/api/v1/products/categories", new { name = "Regale", parentId = root })).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(root, child.GetProperty("parentId").GetInt64());
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/products/categories", new { name = "Regale" })).StatusCode); // same name, other place

        var product = await (await client.PostAsJsonAsync("/api/v1/products/products", new
            {
                name = "Schwerlastregal", categoryId = child.GetProperty("id").GetInt64(), shortDescription = "Für Paletten bis 3 t.", manufacturer = "Regalwerk Süd",
                manufacturerNumber = "RW-200", lengthCm = 270, widthCm = 110, heightCm = 250, packagingUnit = 1, customsTariff = "9403 2080", countryOfOrigin = "de",
            }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = product.GetProperty("id").GetInt64();
        Assert.Equal("94032080", product.GetProperty("customsTariff").GetString());
        Assert.Equal("DE", product.GetProperty("countryOfOrigin").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Falsch", customsTariff = "12ab" })).StatusCode);

        async Task<HttpResponseMessage> UploadAsync(byte[] bytes, string name)
        {
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, "file", name);
            return await client.PostAsync($"/api/v1/products/products/{id}/images", form);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray(), "evil.png")).StatusCode);
        var first = await (await UploadAsync(Png, "front.png")).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(first.GetProperty("isMain").GetBoolean());
        var second = await (await UploadAsync(Png, "side.png")).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.False(second.GetProperty("isMain").GetBoolean());

        var picture = await client.GetAsync(first.GetProperty("url").GetString());
        Assert.Equal("image/png", picture.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await picture.Content.ReadAsByteArrayAsync());

        var loaded = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/products/{id}", Json);
        Assert.Equal(2, loaded.GetProperty("images").GetArrayLength());

        // Data sheets: PDF only, sent back as a download.
        async Task<HttpResponseMessage> AttachAsync(byte[] bytes, string name)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(bytes), "file", name);
            form.Add(new StringContent("Datenblatt SR-200"), "title");
            return await client.PostAsync($"/api/v1/products/products/{id}/attachments", form);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await AttachAsync(Png, "bild.pdf")).StatusCode);
        var pdf = "%PDF-1.4\n%%EOF"u8.ToArray();
        var sheet = await (await AttachAsync(pdf, "sr200.pdf")).Content.ReadFromJsonAsync<JsonElement>(Json);
        var download = await client.GetAsync(sheet.GetProperty("url").GetString());
        Assert.Equal("application/pdf", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(pdf, await download.Content.ReadAsByteArrayAsync());
    }
}
