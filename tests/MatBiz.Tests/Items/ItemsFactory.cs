using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Items;
using MatBiz.Items;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Items;

/// <summary>
/// The app of the tests of the module items (V-02): the module as it ships, with the module contacts (V-01) and its value list of price groups
/// (<c>contacts.group</c> with <c>haendler</c>), so group prices can be tried.
/// </summary>
public sealed class ItemsFactory : BizFactory
{
    /// <summary>The price group of dealers.</summary>
    public const string Dealer = "haendler";

    /// <summary>The rights of a person who works with items, without the purchase prices.</summary>
    public static readonly string[] Staff = [ItemsModule.Read, ItemsModule.Write, ItemsModule.Delete];

    /// <summary>A company of its own (every core module on) and an administrator of it.</summary>
    public async Task<(TestCompany Company, BizActor Admin)> CompanyAsync(string name)
    {
        var company = await CreateCompanyAsync(name + " " + Guid.NewGuid().ToString("N")[..6]);
        return (company, TestActors.Admin(company.Id));
    }

    /// <summary>Creates an item through the API and reads it.</summary>
    public static async Task<ItemDto> PostAsync(HttpClient client, object body)
    {
        using var response = await client.PostAsJsonAsync(new Uri("/api/apps/v1/items", UriKind.Relative), body, PageKit.Json);
        Assert.True(response.IsSuccessStatusCode, $"POST items answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<ItemDto>(PageKit.Json))!;
    }

    /// <summary>The JSON of an answer.</summary>
    public static async Task<JsonElement> JsonOf(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();
}

/// <summary>The test classes that share one <see cref="ItemsFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class ItemsCollection : ICollectionFixture<ItemsFactory>
{
    public const string Name = "items";
}

