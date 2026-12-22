using System.Net;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Contacts;

/// <summary>The pages of contacts through the same services as the API: list, form, the page with its tabs, address, contact person, history.</summary>
[Collection(AppCollection.Name)]
public sealed class ContactPagesTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_pages_create_a_contact_its_person_address_and_note()
    {
        var company = await app.CreateCompanyAsync("Seiten " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));

        // the form of a new company: it says the next number, a rule shows at its field
        var form = await client.AssertPageAsync("/contacts/Edit", "Neue Firma");
        Assert.Contains("K-00001", form, StringComparison.Ordinal);
        using (var bad = await client.PostFormAsync("/contacts/Edit", new Dictionary<string, string> { ["Kind"] = "Company", ["Name"] = "Caf\u00e9 Elbblick", ["Email"] = "falsch" }))
        {
            Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
            Assert.Contains("Das ist keine g\u00fcltige E-Mail-Adresse.", WebUtility.HtmlDecode(await bad.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var created = await client.PostFormAsync("/contacts/Edit", new Dictionary<string, string>
               {
                   ["Kind"] = "Company", ["Status"] = "Active", ["IsCustomer"] = "true", ["Name"] = "Caf\u00e9 Elbblick", ["Street"] = "Elbchaussee 211", ["PostalCode"] = "22605",
                   ["City"] = "Hamburg", ["Group"] = "gastronomie", ["PriceGroup"] = "haendler", ["Tags"] = "Gastro, Hamburg",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        }

        var cafe = Assert.Single((await client.GetJsonAsync<PageResult<ContactListItem>>(ContactKit.Api + "?q=Elbblick")).Items);
        var full = await client.GetJsonAsync<ContactDto>($"{ContactKit.Api}/{cafe.Id}");
        Assert.Equal(("K-00001", "gastronomie", true), (cafe.Number, full.Group, full.IsCustomer));

        // the price group is chosen from the list the prices of items name
        Assert.Equal("haendler", full.PriceGroup);
        var edit = await client.AssertPageAsync($"/contacts/Edit?id={cafe.Id}");
        Assert.Matches("data-picker=\"select\"[^>]*><input[^>]*name=\"PriceGroup\" value=\"haendler\"[^>]*/><div[^>]*>(<button[^>]*>(<span[^>]*>)+[^<]*(</span>)+</button>)*<button[^>]*data-value=\"haendler\"", edit);
        Assert.Equal(["Gastro", "Hamburg"], full.Tags);
        var customers = await client.AssertPageAsync("/contacts?role=customer", "Kunden");
        Assert.Contains("Caf\u00e9 Elbblick", customers, StringComparison.Ordinal);

        // the breadcrumb names the list once: the menu entry with its filter is the page itself
        var crumbs = customers[customers.IndexOf("<nav class=\"mat-crumbs\"", StringComparison.Ordinal)..];
        crumbs = crumbs[..crumbs.IndexOf("</nav>", StringComparison.Ordinal)];
        Assert.Equal(2, crumbs.Split("Kunden").Length);

        // a new person as the contact person, a second shipping address as the default, a note
        var details = $"/contacts/Details?id={cafe.Id}";
        using (var linked = await client.PostFormAsync($"/contacts/Link?company={cafe.Id}", new Dictionary<string, string>
               {
                   ["Company"] = cafe.Id.ToString(), ["FirstName"] = "Jule", ["LastName"] = "Martens", ["Position"] = "Inhaberin", ["IsPrimary"] = "true",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, linked.StatusCode);
        }

        foreach (var (name, isDefault) in new[] { ("Hof", "false"), ("Lager", "true") })
        {
            using var address = await client.PostFormAsync($"/contacts/Address?contact={cafe.Id}", new Dictionary<string, string>
            {
                ["Contact"] = cafe.Id.ToString(), ["Kind"] = "Shipping", ["Name"] = name, ["City"] = "Hamburg", ["IsDefault"] = isDefault,
            });
            Assert.Equal(HttpStatusCode.Redirect, address.StatusCode);
        }

        using (var note = await client.PostFormAsync($"/contacts/Note?contact={cafe.Id}", new Dictionary<string, string>
               {
                   ["Contact"] = cafe.Id.ToString(), ["Kind"] = "Call", ["Text"] = "Angebot bis Freitag",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, note.StatusCode);
        }

        var overview = await client.AssertPageAsync(details, "Caf\u00e9 Elbblick");
        Assert.Contains("Elbchaussee 211", overview, StringComparison.Ordinal);
        Assert.Contains("Jule Martens", await client.AssertPageAsync(details + "&tab=persons"), StringComparison.Ordinal);
        var addresses = await client.AssertPageAsync(details + "&tab=addresses");
        Assert.Contains("Lager", addresses, StringComparison.Ordinal);
        var history = await client.AssertPageAsync(details + "&tab=history");
        Assert.Contains("Angebot bis Freitag", history, StringComparison.Ordinal);
        Assert.Contains("Anruf", history, StringComparison.Ordinal);
        Assert.Equal("Lager", Assert.Single(await client.GetJsonAsync<List<AddressDto>>($"{ContactKit.Api}/{cafe.Id}/addresses"), a => a.IsDefault).Name);

        // the forms of the address, the link and the note, and the person's page with its company
        var persons = await client.GetJsonAsync<List<ContactLinkDto>>($"{ContactKit.Api}/{cafe.Id}/persons");
        var jule = Assert.Single(persons);
        await client.AssertPageAsync($"/contacts/Link?company={cafe.Id}&person={jule.PersonId}", "Ansprechpartner bearbeiten");
        await client.AssertPageAsync($"/contacts/Address?contact={cafe.Id}", "Neue Anschrift");
        await client.AssertPageAsync($"/contacts/Note?contact={cafe.Id}", "Notiz schreiben");
        Assert.Contains("Caf\u00e9 Elbblick", await client.AssertPageAsync($"/contacts/Details?id={jule.PersonId}&tab=persons", "Jule Martens"), StringComparison.Ordinal);
        await client.AssertPageAsync($"/contacts/Edit?id={cafe.Id}", "Caf\u00e9 Elbblick");
        var person = await client.AssertPageAsync("/contacts/Edit?kind=person", "Neue Person");
        Assert.Matches("<input[^>]*name=\"Kind\" value=\"Person\"", person);

        // the picker of the forms offers persons only
        var pick = await client.TextAsync("/contacts?handler=Pick&kind=person&q=Jule");
        Assert.Contains("Jule Martens", pick, StringComparison.Ordinal);
        Assert.DoesNotContain("Elbblick", pick, StringComparison.Ordinal);

        // delete through the form
        using (var deleted = await client.PostFormAsync($"/contacts/Edit?id={cafe.Id}", new Dictionary<string, string> { ["Id"] = cafe.Id.ToString() }, $"/contacts/Edit?id={cafe.Id}&handler=Delete"))
        {
            Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        }

        using var gone = await client.GetAsync(new Uri(details, UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [DatabaseFact]
    public async Task The_pages_speak_english_when_asked()
    {
        var company = await app.CreateCompanyAsync("English " + ContactKit.Tag());
        var client = app.ClientAs(TestActors.Admin(company.Id));
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");

        Assert.Contains("No contacts yet", await client.AssertPageAsync("/contacts", "Contacts"), StringComparison.Ordinal);
        await client.AssertPageAsync("/contacts?role=supplier", "Suppliers");
        await client.AssertPageAsync("/contacts/Edit?kind=person", "New person");
    }
}
