using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Channels;
using MatBiz.Modules.Channels.Data;
using MatBiz.Modules.Channels.Services;
using MatBiz.Modules.Products;
using MatBiz.Modules.Products.Services;
using MatBiz.Modules.Stock;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>
/// The article page as a shop back office: pictures in the order of the list, stock set on the article, variants with price and EAN, and an article
/// with variants on Shopify as one product with options (the other channels take the variants one by one).
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class ProductPageTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [DatabaseFact]
    public async Task Pictures_follow_the_order_of_the_list_and_the_first_is_the_main_one()
    {
        var tenant = await app.CreateTenantAsync("Artikelseite A");
        var (ordered, b, main) = await app.AsAdminInAsync(tenant, async sp =>
        {
            var products = sp.GetRequiredService<ProductService>();
            var product = (await products.CreateAsync(new ProductInput { Name = "Tonarm" })).Value!;
            var a = (await products.AddImageAsync(product.Id, new MemoryStream(Png), "a.png", null)).Value!.Id;
            var b = (await products.AddImageAsync(product.Id, new MemoryStream(Png), "b.png", null)).Value!.Id;
            await products.SetImageOrderAsync(product.Id, [b, a]);
            return (product.Id, b);
        }) is var (productId, bId) ? await app.AsAdminInAsync(tenant, async sp =>
        {
            var images = (await sp.GetRequiredService<ProductService>().FindAsync(productId))!.Images;
            return (images.Select(i => i.Id).ToList(), bId, images.Single(i => i.IsMain).Id);
        }) : default;

        // b was put first: it leads the list and is the main picture.
        Assert.Equal(b, ordered[0]);
        Assert.Equal(b, main);
        Assert.Equal(2, ordered.Count);
    }

    [DatabaseFact]
    public async Task Stock_is_set_on_the_article_and_variants_get_price_and_ean_in_the_table()
    {
        var tenant = await app.CreateTenantAsync("Artikelseite B");
        var client = app.ApiClient(await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Write, ProductsModule.Permissions.Read));
        var product = await (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Lautsprecherkabel", salesPrice = 10m }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = product.GetProperty("id").GetInt64();
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);

        var (level, refused) = await app.AsAdminInAsync(tenant, async sp =>
        {
            var stock = sp.GetRequiredService<IProductStock>();
            Assert.True(stock.CanBook);
            Assert.Null(await stock.CountAsync(id, 12m, null));
            Assert.Null(await stock.CountAsync(id, 12m, null)); // the same again: nothing to book, no failure
            return (await stock.OfAsync(id), await sp.GetRequiredService<ProductService>().SetVariantFieldsAsync(id, 5m, null));
        });
        Assert.Equal(12m, level!.Available);
        Assert.Equal("Die Variante gibt es nicht (mehr).", refused);

        var variantId = await app.AsAdminInAsync(tenant, async sp =>
        {
            var variants = sp.GetRequiredService<VariantService>();
            Assert.Null(await variants.SetOptionsAsync(id, [new VariantOption("Länge", ["2 m", "5 m"])]));
            Assert.Equal(2, (await variants.GenerateAsync(id)).Created);
            var v = (await variants.VariantsAsync(id))[0];
            Assert.Contains("keine gültige", await sp.GetRequiredService<ProductService>().SetVariantFieldsAsync(v.Id, 12m, "123"), StringComparison.Ordinal);
            Assert.Null(await sp.GetRequiredService<ProductService>().SetVariantFieldsAsync(v.Id, 12m, "4006381333931"));
            return v.Id;
        });
        var variant = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/products/{variantId}", Json);
        Assert.Equal(12m, variant.GetProperty("salesPrice").GetDecimal());
        Assert.Equal("4006381333931", variant.GetProperty("gtin").GetString());
    }

    [DatabaseFact]
    public async Task An_article_with_variants_is_one_product_on_Shopify_and_refused_as_a_whole_elsewhere()
    {
        var tenant = await app.CreateTenantAsync("Artikelseite C");
        await app.AsAdminInAsync(tenant, async sp =>
        {
            Assert.Empty(await sp.GetRequiredService<SettingsService>().SaveAsync(ChannelsModule.ModuleId, tenant,
                new Dictionary<string, string?> { ["shopify.enabled"] = "true", ["kleinanzeigen.enabled"] = "true" }, new HashSet<string>()));
            return 0;
        });
        var (mainId, variantIds) = await app.AsAdminInAsync(tenant, async sp =>
        {
            var products = sp.GetRequiredService<ProductService>();
            var main = (await products.CreateAsync(new ProductInput { Name = "Cinch-Kabel", SalesPrice = 20m, VatRate = 19m })).Value!;
            var variants = sp.GetRequiredService<VariantService>();
            await variants.SetOptionsAsync(main.Id, [new VariantOption("Länge", ["1 m", "3 m"])]);
            await variants.GenerateAsync(main.Id);
            return (main.Id, (await variants.VariantsAsync(main.Id)).Select(v => v.Id).ToList());
        });
        while (await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None) > 0)
        {
        }

        await app.AsAdminInAsync(tenant, async sp =>
        {
            var choice = sp.GetRequiredService<IProductChannels>();
            var problems = await choice.SaveAsync(mainId, [new("Shopify", true), new("Kleinanzeigen", true)], publish: true);
            Assert.False(problems.ContainsKey("Shopify"));
            Assert.Contains("einzeln", problems["Kleinanzeigen"], StringComparison.Ordinal);
            Assert.Contains("Hauptartikel", (await choice.SaveAsync(variantIds[0], [new("Shopify", true)], publish: true))["Shopify"], StringComparison.Ordinal);
            Assert.Empty(await choice.SaveAsync(variantIds[0], [new("Kleinanzeigen", true)], publish: true));

            var channels = sp.GetRequiredService<ChannelService>();
            var ad = await channels.ComposeAsync((await channels.ProductAsync(mainId))!, ChannelKind.Shopify, null, CancellationToken.None);
            Assert.Equal("Länge", Assert.Single(ad.Options).Name);
            Assert.Equal(2, ad.Variants.Count);
            Assert.Equal(23.80m, ad.Variants[0].Price);
            return 0;
        });
    }
}
