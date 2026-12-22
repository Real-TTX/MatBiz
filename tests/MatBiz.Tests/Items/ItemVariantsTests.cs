using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Items;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Items.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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

    [DatabaseFact]
    public async Task Renaming_an_attribute_makes_no_second_variants()
    {
        var (_, admin) = await app.CompanyAsync("Umbenannt");
        var client = app.ClientAs(admin);
        var shirt = await ItemsFactory.PostAsync(client, new { name = "Hemd", salesPrice = 29.90m });
        await SetAsync(client, shirt.Id, new { name = "Grösse", values = new[] { "S", "M", "L" } });
        Assert.Equal(3, (await GenerateAsync(client, shirt.Id)).Count);

        await SetAsync(client, shirt.Id, new { name = "Größe", values = new[] { "S", "M", "L" } });
        Assert.Empty(await GenerateAsync(client, shirt.Id));
        Assert.Equal(3, (await client.GetJsonAsync<ItemDto>($"{Api}/{shirt.Id}")).VariantCount);
        var listed = await client.GetJsonAsync<List<ItemListItem>>($"{Api}/{shirt.Id}/variants");
        Assert.Equal(["L", "M", "S"], listed.Select(v => v.Variant).Order());
        Assert.Equal(["Größe"], (await client.GetJsonAsync<ItemDto>($"{Api}/{listed[0].Id}")).VariantValues.Keys);

        // two attributes change their places: each variant keeps its values
        await SetAsync(client, shirt.Id, new { name = "Größe", values = new[] { "S", "M", "L" } }, new { name = "Farbe", values = new[] { "Grau" } });
        Assert.Equal(3, (await GenerateAsync(client, shirt.Id)).Count);
        await SetAsync(client, shirt.Id, new { name = "Farbe", values = new[] { "Grau" } }, new { name = "Größe", values = new[] { "S", "M", "L" } });
        Assert.Empty(await GenerateAsync(client, shirt.Id));
    }

    [DatabaseFact]
    public async Task An_attribute_renamed_while_variants_are_made_is_renamed_in_them_too()
    {
        var (_, admin) = await app.CompanyAsync("Umbenannt dabei");
        var client = app.ClientAs(admin);
        var shirt = await ItemsFactory.PostAsync(client, new { name = "Hemd", salesPrice = 29.90m });
        await SetAsync(client, shirt.Id, new { name = "Grösse", values = new[] { "S", "M", "L" } });

        // a run has made its first variant and is not through yet when the name is put right
        await app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<ItemsDbContext>();
            var items = sp.GetRequiredService<ItemService>();
            var main = await items.FindAsync(shirt.Id, default);
            await using var run = await db.Database.BeginTransactionAsync();
            await db.LockAsync(main);
            await items.CreateAsync(new ItemInput { Name = "Hemd \u2013 S" }, main, """{"Grösse":"S"}""", default);
            var rename = SetAsync(client, shirt.Id, new { name = "Größe", values = new[] { "S", "M", "L" } });
            await SomebodyWaitsAsync(db, rename);
            await run.CommitAsync();
            await rename;
        });

        Assert.Equal(["L", "M"], (await GenerateAsync(client, shirt.Id)).Select(v => v.VariantValues["Größe"]).Order());
        var listed = await client.GetJsonAsync<List<ItemListItem>>($"{Api}/{shirt.Id}/variants");
        Assert.Equal(["L", "M", "S"], listed.Select(v => v.Variant).Order());
    }

    [DatabaseFact]
    public async Task Variants_asked_for_while_an_attribute_is_renamed_are_not_made_again()
    {
        var (_, admin) = await app.CompanyAsync("Erzeugt dabei");
        var client = app.ClientAs(admin);
        var shirt = await ItemsFactory.PostAsync(client, new { name = "Hemd", salesPrice = 29.90m });
        await SetAsync(client, shirt.Id, new { name = "Grösse", values = new[] { "S", "M" } });
        Assert.Equal(2, (await GenerateAsync(client, shirt.Id)).Count);

        // the new name is written, but not saved for good, when somebody asks for the variants
        var made = await app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<ItemsDbContext>();
            var main = await sp.GetRequiredService<ItemService>().FindAsync(shirt.Id, default);
            await using var rename = await db.Database.BeginTransactionAsync();
            await db.LockAsync(main);
            main.VariantOptions = JsonSerializer.Serialize<VariantOption[]>([new("Größe", ["S", "M"])], VariantJson.Json);
            foreach (var variant in await db.Item.Where(i => i.ParentId == main.Id).ToListAsync())
            {
                variant.VariantValues = variant.VariantValues!.Replace("Grösse", "Größe", StringComparison.Ordinal);
            }

            await db.SaveChangesAsync();
            var run = GenerateAsync(client, shirt.Id);
            await SomebodyWaitsAsync(db, run);
            await rename.CommitAsync();
            return await run;
        });

        Assert.Empty(made);
        Assert.Equal(2, (await client.GetJsonAsync<ItemDto>($"{Api}/{shirt.Id}")).VariantCount);
    }

    [DatabaseFact]
    public async Task Variants_take_the_custom_values_of_their_main_item()
    {
        var (_, admin) = await app.CompanyAsync("Pflichtfeld");
        await app.AsAsync(admin, sp => sp.GetRequiredService<CustomFieldService>().SaveAsync(new CustomFieldInput
        {
            RecordType = ItemsModule.ItemType, Key = "lagerort", Label = "Lagerort", Type = CustomFieldType.Text, Required = true,
        }));
        var client = app.ClientAs(admin);
        var shirt = await ItemsFactory.PostAsync(client, new { name = "Jacke", salesPrice = 59m, customFields = new { lagerort = "Regal 4" } });
        await SetAsync(client, shirt.Id, new { name = "Größe", values = new[] { "S", "M" } });

        var variants = await GenerateAsync(client, shirt.Id);

        Assert.Equal(2, variants.Count);
        foreach (var variant in variants)
        {
            var stored = await client.GetJsonAsync<System.Text.Json.JsonElement>($"{Api}/{variant.Id}");
            Assert.Equal("Regal 4", stored.GetProperty("customFields").GetProperty("lagerort").GetString());
        }
    }

    /// <summary>Until another connection waits for what the transaction of <paramref name="db"/> holds; <paramref name="call"/> is the one that should.</summary>
    private static async Task SomebodyWaitsAsync(ItemsDbContext db, Task call)
    {
        var rounds = 0;
        while (await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE NOT granted AND pg_backend_pid() = ANY(pg_blocking_pids(pid))").SingleAsync() == 0)
        {
            Assert.False(call.IsCompleted, "The call went through without waiting.");
            Assert.True(++rounds < 600, "Nobody waits for the main item."); // 600 rounds of 50 ms, half a minute
            await Task.Delay(50);
        }
    }

    private static async Task SetAsync(HttpClient client, Guid item, params object[] options)
    {
        using var set = await client.PutAsJsonAsync(new Uri($"{Api}/{item}/variant-options", UriKind.Relative), new { options });
        Assert.True(set.StatusCode == HttpStatusCode.OK, $"PUT variant-options answered {(int)set.StatusCode}: {await set.Content.ReadAsStringAsync()}");
    }

    private static async Task<List<ItemDto>> GenerateAsync(HttpClient client, Guid item)
    {
        using var made = await client.PostAsync(new Uri($"{Api}/{item}/variants", UriKind.Relative), null);
        Assert.True(made.IsSuccessStatusCode, $"POST variants answered {(int)made.StatusCode}: {await made.Content.ReadAsStringAsync()}");
        return (await made.Content.ReadFromJsonAsync<List<ItemDto>>(PageKit.Json))!;
    }
}
