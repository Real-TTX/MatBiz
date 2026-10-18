using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Crm;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>
/// Persons, links and addresses of the CRM against a real PostgreSQL: the contacts API v1 creates a person behind each contact, one person works for two
/// companies, a new name reaches both, a company is never its own parent (also not through a subsidiary), one default address per kind.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class CrmPersonsTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Json);

    [DatabaseFact]
    public async Task One_person_works_for_two_companies()
    {
        var tenant = await app.CreateTenantAsync("Personen A");
        var client = app.ApiClient(await app.CreateKeyAsync(tenant, CrmModule.Permissions.Read, CrmModule.Permissions.Write));
        var holding = (await ReadAsync(await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Nordhafen Holding" }))).GetProperty("id").GetInt64();
        var logistics = (await ReadAsync(await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Nordhafen Logistik", parentId = holding }))).GetProperty("id").GetInt64();

        // The API v1 of contacts as before; a person is created behind it.
        var contact = await ReadAsync(await client.PostAsJsonAsync($"/api/v1/crm/customers/{holding}/contacts",
            new { firstName = "Ines", lastName = "Brandt", position = "Einkauf", email = "ines.brandt@holding.example", isPrimary = true }));
        var person = contact.GetProperty("personId").GetInt64();

        // The same person also works for the subsidiary, with another role and e-mail there.
        var linked = await ReadAsync(await client.PostAsJsonAsync($"/api/v1/crm/persons/{person}/companies",
            new { customerId = logistics, position = "Geschäftsführung", email = "brandt@logistik.example", isPrimary = true }));
        Assert.Equal(2, linked.GetProperty("companies").GetArrayLength());

        // A new name reaches both companies.
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/v1/crm/persons/{person}", new { firstName = "Ines", lastName = "Brandt-Kühn", salutation = "frau" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/crm/persons/{person}", new { lastName = "X", salutation = "majestaet" })).StatusCode);
        foreach (var company in new[] { holding, logistics })
        {
            var contacts = await client.GetFromJsonAsync<JsonElement>($"/api/v1/crm/customers/{company}/contacts", Json);
            Assert.Equal("Brandt-Kühn", Assert.Single(contacts.EnumerateArray()).GetProperty("lastName").GetString());
        }

        // Ending one link keeps the person and the other link.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/crm/persons/{person}/companies/{holding}")).StatusCode);
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>($"/api/v1/crm/persons/{person}", Json)).GetProperty("companies").GetArrayLength());

        // Groups: never the company itself, never a subsidiary as the parent.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/crm/customers/{holding}", new { name = "Nordhafen Holding", parentId = holding })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/crm/customers/{holding}", new { name = "Nordhafen Holding", parentId = logistics })).StatusCode);

        // Addresses: the first of a kind is the default, a new default takes it over.
        await client.PostAsJsonAsync($"/api/v1/crm/customers/{logistics}/addresses", new { kind = "Shipping", name = "Lager Süd", city = "Bremen" });
        await client.PostAsJsonAsync($"/api/v1/crm/customers/{logistics}/addresses", new { kind = "Shipping", name = "Lager Nord", city = "Kiel", isDefault = true });
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/crm/customers/{logistics}/addresses", new { kind = "Billing", city = "" })).StatusCode);
        var addresses = await client.GetFromJsonAsync<JsonElement>($"/api/v1/crm/customers/{logistics}/addresses", Json);
        Assert.Equal("Lager Nord", Assert.Single(addresses.EnumerateArray(), a => a.GetProperty("isDefault").GetBoolean()).GetProperty("name").GetString());
    }

    [DatabaseFact]
    public async Task A_supplier_can_be_the_same_company_as_a_customer()
    {
        var tenant = await app.CreateTenantAsync("Rollen A");
        var client = app.ApiClient(await app.CreateKeyAsync(tenant, CrmModule.Permissions.Read, CrmModule.Permissions.Write,
            MatBiz.Modules.Suppliers.SuppliersModule.Permissions.Read, MatBiz.Modules.Suppliers.SuppliersModule.Permissions.Write));
        var company = (await ReadAsync(await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Hansen Fördertechnik" }))).GetProperty("id").GetInt64();
        var supplier = await ReadAsync(await client.PostAsJsonAsync("/api/v1/suppliers/suppliers", new { name = "Hansen Fördertechnik", companyId = company, companyName = "Hansen Fördertechnik" }));
        Assert.Equal(company, supplier.GetProperty("companyId").GetInt64());

        var dispatcher = app.Services.GetRequiredService<MatBiz.Web.Platform.EventDispatcher>();
        while (await dispatcher.DispatchOnceAsync(CancellationToken.None) > 0)
        {
        }

        var roles = await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<MatBiz.Modules.Crm.Data.CrmDbContext>();
            return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(db.SupplierRole.Where(r => r.CustomerId == company));
        });
        Assert.Equal(supplier.GetProperty("number").GetString(), Assert.Single(roles).Number);
    }
}
