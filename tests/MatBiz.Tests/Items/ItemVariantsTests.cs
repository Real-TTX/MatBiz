using System.Net;
using System.Net.Http.Json;
using MatBiz.Contracts.Items;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Items;

/// <summary>Variants against a real PostgreSQL (port of generation 2's <c>ProductVariantsTests</c>, without relations): one item per combination, made once.</summary>
[Collection(ItemsCollection.Name)]
public sealed class ItemVariantsTests(ItemsFactory app)
{
    private const string Api = "/api/apps/v1/items";

    [DatabaseFact]
    public async Task Variants_are_items_of_their_own()
    {
        var (_, admin) = await app.CompanyAsync("Varianten");
        var client = app.ClientAs(admin);
        var shirt = await ItemsFactory.PostAsync(client, new { name = "Arbeitsshirt", salesPrice = 19.90m });

        using (var none = await client.PostAsync(new Uri($"{Api}/{shirt.Id}/variants", UriKind.Relative), null))
        {
            await none.ProblemAsync(HttpStatusCode.UnprocessableEntity, "no_options");
        }

        using (var tooMany = await client.PutAsJsonAsync(
                   new Uri($"{Api}/{shirt.Id}/variant-options", UriKind.Relative),
                   new { options = new[] { new { name = "Größe", values = Enumerable.Range(1, 21).Select(i => $"G{i}").ToArray() } } }))
        {
            await tooMany.ProblemAsync(HttpStatusCode.UnprocessableEntity, "invalid");
        }

        using (var set = await client.PutAsJsonAsync(
                   new Uri($"{Api}/{shirt.Id}/variant-options", UriKind.Relative),
                   new { options = new[] { new { name = "Größe", values = new[] { "S", "M", "L" } }, new { name = "Farbe", values = new[] { "Grau", "Navy" } } } }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        using var made = await client.PostAsync(new Uri($"{Api}/{shirt.Id}/variants", UriKind.Relative), null);
        var variants = (await made.Content.ReadFromJsonAsync<List<ItemDto>>(PageKit.Json))!;
        Assert.Equal(6, variants.Count);
        var first = variants[0];
        Assert.Equal(shirt.Id, first.ParentId);
        Assert.Equal(19.90m, first.SalesPrice);
        Assert.Equal("Arbeitsshirt \u2013 S / Grau", first.Name);
        Assert.Equal("S", first.VariantValues["Größe"]);
        Assert.Equal(6, variants.Select(v => v.Number).Distinct().Count());

        // a further value adds only the new combinations
        using (var more = await client.PutAsJsonAsync(
                   new Uri($"{Api}/{shirt.Id}/variant-options", UriKind.Relative),
                   new { options = new[] { new { name = "Größe", values = new[] { "S", "M", "L", "XL" } }, new { name = "Farbe", values = new[] { "Grau", "Navy" } } } }))
        {
            Assert.Equal(HttpStatusCode.OK, more.StatusCode);
        }

        using var again = await client.PostAsync(new Uri($"{Api}/{shirt.Id}/variants", UriKind.Relative), null);
        Assert.Equal(2, (await again.Content.ReadFromJsonAsync<List<ItemDto>>(PageKit.Json))!.Count);
        var listed = await client.GetJsonAsync<List<ItemListItem>>($"{Api}/{shirt.Id}/variants");
        Assert.Equal(8, listed.Count);
        Assert.Contains(listed, v => v.Variant == "XL / Navy");
        Assert.Equal(8, (await client.GetJsonAsync<ItemDto>($"{Api}/{shirt.Id}")).VariantCount);

        // a variant has no variants; the main item stays while it has variants
        using (var deeper = await client.PutAsJsonAsync(
                   new Uri($"{Api}/{first.Id}/variant-options", UriKind.Relative),
                   new { options = new[] { new { name = "Ärmel", values = new[] { "kurz" } } } }))
        {
            await deeper.ProblemAsync(HttpStatusCode.UnprocessableEntity, "is_variant");
        }

        using (var delete = await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, new Uri($"{Api}/{shirt.Id}", UriKind.Relative))))
        {
            await delete.ProblemAsync(HttpStatusCode.UnprocessableEntity, "has_variants");
        }

        Assert.Equal("Arbeitsshirt", (await client.GetJsonAsync<ItemDto>($"{Api}/{shirt.Id}")).Name);
    }
}
