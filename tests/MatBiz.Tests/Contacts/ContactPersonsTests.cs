using System.Net;
using MatBiz.Contacts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Contacts;

/// <summary>
/// Persons, links, addresses, roles and numbers of contacts (port of generation 2's <c>CrmPersonsTests</c> to the API of V-01 and to ids instead of
/// numbers): one person works for two companies, a new name reaches both, ending a link keeps the person, one default address per kind; one contact
/// is customer and supplier at once; numbers come from the range.
/// </summary>
[Collection(AppCollection.Name)]
public sealed class ContactPersonsTests(BizFactory app)
{
    [DatabaseFact]
    public async Task One_person_works_for_two_companies()
    {
        var company = await app.CreateCompanyAsync("Personen " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Person(company.Id, ContactsModule.Read, ContactsModule.Write));
        var holding = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Nordhafen Holding", isCustomer = true });
        var logistics = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Nordhafen Logistik", isCustomer = true, parentId = holding.Id });
        Assert.Equal(holding.Id, logistics.ParentId);

        // a person, then the same person at both companies with another role and e-mail at each
        var person = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { kind = "Person", firstName = "Ines", lastName = "Brandt", email = "ines@privat.example" });
        var first = await client.PostJsonAsync<object, ContactLinkDto>($"{ContactKit.Api}/{holding.Id}/persons", new { personId = person.Id, position = "Einkauf", email = "ines.brandt@holding.example", isPrimary = true });
        await client.PostJsonAsync<object, ContactLinkDto>($"{ContactKit.Api}/{logistics.Id}/persons", new { personId = person.Id, position = "Gesch\u00e4ftsf\u00fchrung", isPrimary = true });
        Assert.Equal(("Einkauf", "ines.brandt@holding.example", true), (first.Position, first.Email, first.IsPrimary));
        var companies = await client.GetJsonAsync<List<ContactLinkDto>>($"{ContactKit.Api}/{person.Id}/companies");
        Assert.Equal(["Nordhafen Holding", "Nordhafen Logistik"], companies.Select(c => c.CompanyName).Order());

        // a person is never a company and a company never a person
        using (var wrong = await client.PostJsonAsync($"{ContactKit.Api}/{person.Id}/persons", new { personId = holding.Id }))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
        }

        // a new name reaches both companies
        using (var renamed = await client.PutJsonAsync($"{ContactKit.Api}/{person.Id}", new { kind = "Person", firstName = "Ines", lastName = "Brandt-K\u00fchn", salutation = "frau", revision = person.Revision }))
        {
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        }

        using (var badSalutation = await client.PutJsonAsync($"{ContactKit.Api}/{person.Id}", new { kind = "Person", lastName = "X", salutation = "majestaet" }))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, badSalutation.StatusCode);
        }

        foreach (var c in new[] { holding, logistics })
        {
            var persons = await client.GetJsonAsync<List<ContactLinkDto>>($"{ContactKit.Api}/{c.Id}/persons");
            Assert.Equal("Ines Brandt-K\u00fchn", Assert.Single(persons).PersonName);
        }

        // ending one link keeps the person and the other link
        using (var ended = await client.DeleteAsync(new Uri($"{ContactKit.Api}/{holding.Id}/persons/{person.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, ended.StatusCode);
        }

        Assert.Single(await client.GetJsonAsync<List<ContactLinkDto>>($"{ContactKit.Api}/{person.Id}/companies"));
        Assert.Equal("Ines Brandt-K\u00fchn", (await client.GetJsonAsync<ContactDto>($"{ContactKit.Api}/{person.Id}")).Name);
        Assert.Empty(await client.GetJsonAsync<List<ContactLinkDto>>($"{ContactKit.Api}/{holding.Id}/persons"));

        // groups: never the company itself, never a subsidiary as the parent
        holding = await client.GetJsonAsync<ContactDto>($"{ContactKit.Api}/{holding.Id}");
        using (var self = await client.PutJsonAsync($"{ContactKit.Api}/{holding.Id}", new { name = "Nordhafen Holding", parentId = holding.Id, revision = holding.Revision }))
        {
            Assert.Equal("parent_self", await self.CodeAsync());
        }

        using (var cycle = await client.PutJsonAsync($"{ContactKit.Api}/{holding.Id}", new { name = "Nordhafen Holding", parentId = logistics.Id, revision = holding.Revision }))
        {
            Assert.Equal("parent_descendant", await cycle.CodeAsync());
        }

        // addresses: the first of a kind is the default, a new default takes it over, a city is required
        await client.PostJsonAsync<object, AddressDto>($"{ContactKit.Api}/{logistics.Id}/addresses", new { kind = "Shipping", name = "Lager S\u00fcd", city = "Bremen" });
        var north = await client.PostJsonAsync<object, AddressDto>($"{ContactKit.Api}/{logistics.Id}/addresses", new { kind = "Shipping", name = "Lager Nord", city = "Kiel", isDefault = true });
        var billing = await client.PostJsonAsync<object, AddressDto>($"{ContactKit.Api}/{logistics.Id}/addresses", new { kind = "Billing", name = "Buchhaltung", city = "Bremen" });
        Assert.True(north.IsDefault && billing.IsDefault);
        using (var noCity = await client.PostJsonAsync($"{ContactKit.Api}/{logistics.Id}/addresses", new { kind = "Billing", city = "" }))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, noCity.StatusCode);
        }

        var addresses = await client.GetJsonAsync<List<AddressDto>>($"{ContactKit.Api}/{logistics.Id}/addresses");
        Assert.Equal("Lager Nord", Assert.Single(addresses, a => a.Kind == AddressKind.Shipping && a.IsDefault).Name);
        Assert.Equal(3, addresses.Count);

        // deleting the default makes the other address of its kind the default
        using (var gone = await client.DeleteAsync(new Uri($"{ContactKit.Api}/{logistics.Id}/addresses/{north.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, gone.StatusCode);
        }

        addresses = await client.GetJsonAsync<List<AddressDto>>($"{ContactKit.Api}/{logistics.Id}/addresses");
        Assert.Equal("Lager S\u00fcd", Assert.Single(addresses, a => a.Kind == AddressKind.Shipping && a.IsDefault).Name);
    }

    [DatabaseFact]
    public async Task A_contact_is_customer_and_supplier_at_once()
    {
        var company = await app.CreateCompanyAsync("Rollen " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var both = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Hansen F\u00f6rdertechnik", isCustomer = true, isSupplier = true });
        var customer = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Nur Kunde", isCustomer = true });
        var supplier = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Nur Lieferant", isSupplier = true });
        var lead = await client.PostJsonAsync<object, ContactDto>(ContactKit.Api, new { name = "Interessent", status = "Lead" });

        // one record, both roles, in both lists, one number
        Assert.True(both.IsCustomer && both.IsSupplier);
        var customers = await client.GetJsonAsync<PageResult<ContactListItem>>(ContactKit.Api + "?role=customer");
        var suppliers = await client.GetJsonAsync<PageResult<ContactListItem>>(ContactKit.Api + "?role=supplier");
        var leads = await client.GetJsonAsync<PageResult<ContactListItem>>(ContactKit.Api + "?role=lead");
        Assert.Equal([both.Id, customer.Id], customers.Items.Select(c => c.Id).Order());
        Assert.Equal([both.Id, supplier.Id], suppliers.Items.Select(c => c.Id).Order());
        Assert.Equal([lead.Id], leads.Items.Select(c => c.Id));
        Assert.Equal(both.Number, Assert.Single(customers.Items, c => c.Id == both.Id).Number);
        Assert.Equal(both.Number, Assert.Single(suppliers.Items, c => c.Id == both.Id).Number);

        // the pages "Kunden" and "Lieferanten" are the same list with its filter
        var customerPage = await client.AssertPageAsync("/contacts?role=customer", "Kunden");
        var supplierPage = await client.AssertPageAsync("/contacts?role=supplier", "Lieferanten");
        Assert.Contains("Hansen F\u00f6rdertechnik", System.Net.WebUtility.HtmlDecode(customerPage), StringComparison.Ordinal);
        Assert.Contains("Hansen F\u00f6rdertechnik", System.Net.WebUtility.HtmlDecode(supplierPage), StringComparison.Ordinal);
        Assert.DoesNotContain("Nur Lieferant", customerPage, StringComparison.Ordinal);

        // the reader finds it in both roles
        var asCustomer = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IContactReader>().SearchAsync("Hansen", ContactRole.Customer));
        var asSupplier = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<IContactReader>().SearchAsync("Hansen", ContactRole.Supplier));
        Assert.Equal(both.Id, Assert.Single(asCustomer).AppId);
        Assert.Equal(both.Id, Assert.Single(asSupplier).AppId);
    }

    [DatabaseFact]
    public async Task Numbers_come_from_the_range_and_a_chosen_number_must_be_free()
    {
        var company = await app.CreateCompanyAsync("Nummern " + ContactKit.Tag());
        var admin = TestActors.Admin(company.Id);

        Assert.Equal("K-00001", await app.ContactsAsync(admin, c => c.PeekNumberAsync()));
        var chosen = await app.CreateContactAsync(admin, ContactKit.Company("Eigene Nummer") with { Number = "K-00002" });
        var first = await app.CreateContactAsync(admin, ContactKit.Company("Erste"));
        var second = await app.CreateContactAsync(admin, ContactKit.Company("Zweite"));
        Assert.Equal(("K-00002", "K-00001", "K-00003"), (chosen.Number, first.Number, second.Number));
        Assert.Equal(("number_taken", "Number"), await ContactKit.RefusedAsync(() => app.CreateContactAsync(admin, ContactKit.Company("Doppelt") with { Number = "K-00001" })));

        // a deleted contact keeps its number
        await app.ContactsAsync(admin, c => c.DeleteAsync(first.Id));
        Assert.Equal(("number_taken", "Number"), await ContactKit.RefusedAsync(() => app.CreateContactAsync(admin, ContactKit.Company("Wieder") with { Number = "K-00001" })));

        // the number never changes
        var changed = await app.ContactsAsync(admin, c => c.UpdateAsync(second.Id, ContactKit.Company("Zweite neu") with { Number = "X-1" }, second.Revision));
        Assert.Equal("K-00003", changed.Number);

        // two contacts at the same moment get two numbers
        var both = await Task.WhenAll(Enumerable.Range(1, 2).Select(i => app.CreateContactAsync(admin, ContactKit.Company("Gleichzeitig " + i))));
        Assert.Equal(["K-00004", "K-00005"], both.Select(c => c.Number).Order());
    }
}
