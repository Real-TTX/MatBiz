using System.Net.Http.Json;
using MatBiz.Contacts;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Contacts;

/// <summary>What the tests of the module contacts share: the services as an actor, a company of their own, the API's address.</summary>
internal static class ContactKit
{
    /// <summary>The API of the module.</summary>
    public const string Api = "/api/apps/v1/contacts";

    /// <summary>Every right of the module.</summary>
    public static readonly string[] AllRights = [ContactsModule.Read, ContactsModule.Write, ContactsModule.Delete, ContactsModule.Export];

    /// <summary>Runs <paramref name="action"/> with the contact service as <paramref name="actor"/>.</summary>
    public static Task<T> ContactsAsync<T>(this BizFactory app, BizActor actor, Func<ContactService, Task<T>> action) =>
        app.AsAsync(actor, sp => action(sp.GetRequiredService<ContactService>()));

    /// <summary>Creates a contact as <paramref name="actor"/>.</summary>
    public static Task<ContactDto> CreateContactAsync(this BizFactory app, BizActor actor, ContactInput input) =>
        app.ContactsAsync(actor, c => c.CreateAsync(input));

    /// <summary>A company (a contact) with <paramref name="name"/>.</summary>
    public static ContactInput Company(string name, bool customer = true, bool supplier = false) =>
        new() { Kind = ContactKind.Company, Name = name, IsCustomer = customer, IsSupplier = supplier };

    /// <summary>A person (a contact).</summary>
    public static ContactInput Person(string first, string last) => new() { Kind = ContactKind.Person, FirstName = first, LastName = last };

    /// <summary>The rule <paramref name="action"/> breaks: its code and field.</summary>
    public static async Task<(string Code, string? Field)> RefusedAsync(Func<Task> action)
    {
        var ex = await Assert.ThrowsAnyAsync<BizException>(action);
        return (ex.Code, ex.Field);
    }

    /// <summary>PUTs <paramref name="body"/> as JSON; the caller looks at the answer.</summary>
    public static Task<HttpResponseMessage> PutJsonAsync<TBody>(this HttpClient client, string url, TBody body) =>
        client.PutAsJsonAsync(new Uri(url, UriKind.Relative), body, PageKit.Json);

    /// <summary>DELETEs with <paramref name="body"/> as JSON (the revision the client saw); the caller looks at the answer.</summary>
    public static Task<HttpResponseMessage> DeleteJsonAsync<TBody>(this HttpClient client, string url, TBody body) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, new Uri(url, UriKind.Relative)) { Content = JsonContent.Create(body, options: PageKit.Json) });

    /// <summary>The code of a problem answer.</summary>
    public static async Task<string?> CodeAsync(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).TryGetProperty("code", out var code) ? code.GetString() : null;

    /// <summary>A short tag that keeps the names of one test apart from those of others in the shared database.</summary>
    public static string Tag() => Guid.NewGuid().ToString("N")[..6];
}
