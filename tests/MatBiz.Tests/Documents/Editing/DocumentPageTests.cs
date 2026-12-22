using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents.Editing;

/// <summary>The page of a document and the page of a line (V-05) at the type <c>sample.note</c>: without the script, with old revisions, rights and the module off.</summary>
[Collection(EditorCollection.Name)]
public sealed class DocumentPageTests(EditorFactory app)
{
    private const string Edit = EditorForms.Edit;

    [DatabaseFact]
    public async Task Without_the_script_the_head_is_saved_first_then_each_line_on_its_page()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var html = await RawAsync(client, Edit);
        Assert.Contains("data-doc-editor", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Input.Lines", html, StringComparison.Ordinal); // the lines are no fields of the head

        // "Position hinzufügen" saves the head as a draft and opens the page of a new line
        var head = EditorForms.FormOf(html);
        head["Input.Subject"] = "Kneipe";
        using var added = await client.PostFormAsync(Edit, head, EditorForms.ActionOf(html, "handler=AddLine&kind=item"));
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        var id = EditorForms.IdOf(added);
        Assert.Contains(EditorForms.LinePage + "?id=" + id + "&new=item", added.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal(("Kneipe", 0), await StoredAsync(admin, id, d => (d.Subject, d.Lines.Count)));

        // "Speichern und nächste": the line is saved, an empty one follows with the focus in its first field
        var linePage = await RawAsync(client, added.Headers.Location!.ToString());
        var line = EditorForms.FormOf(linePage, "line-form");
        Assert.True(line.ContainsKey("__RequestVerificationToken") && head.ContainsKey("__RequestVerificationToken"), "both forms carry their antiforgery field");
        (line["Line.Name"], line["Line.Quantity"], line["Line.UnitPrice"], line["Line.RateClass"]) = ("Montage", "2", "12,50", "standard");
        using var next = await client.PostFormAsync(added.Headers.Location!.ToString(), line, EditorForms.ActionOf(linePage, "handler=Save&next=true"));
        Assert.Equal(HttpStatusCode.Redirect, next.StatusCode);
        Assert.Contains("&new=item", next.Headers.Location!.ToString(), StringComparison.Ordinal);
        var second = await RawAsync(client, next.Headers.Location!.ToString());
        Assert.Matches("name=\"Line\\.ItemId\"[^>]*autofocus|autofocus[^>]*name=\"Line\\.ItemId\"", second);

        // "Speichern" goes back to the document
        line = EditorForms.FormOf(second, "line-form");
        (line["Line.Name"], line["Line.Quantity"], line["Line.UnitPrice"]) = ("Anfahrt", "1", "40");
        using var saved = await client.PostFormAsync(next.Headers.Location!.ToString(), line, EditorForms.ActionEnding(second, "handler=Save"));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.StartsWith(Edit + "?id=" + id, saved.Headers.Location!.ToString(), StringComparison.Ordinal);

        // the document shows both lines to read, each a link to its page
        var page = await client.AssertPageAsync(Edit + "?id=" + id);
        Assert.Contains("Montage", page, StringComparison.Ordinal);
        Assert.Contains("25,00", page, StringComparison.Ordinal);
        Assert.Contains("77,35", page, StringComparison.Ordinal); // 25.00 + 40.00 net, 19 %
        var stored = await app.DocsAsync(admin, d => d.GetAsync(id));
        Assert.Equal(["Montage", "Anfahrt"], stored!.Lines.Select(l => l.Name));
        Assert.Contains("handler=OpenLine&line=" + stored.Lines[0].Id, page, StringComparison.Ordinal);

        // a line moves with its button (the head is saved before)
        var raw = await RawAsync(client, Edit + "?id=" + id);
        using (var moved = await client.PostFormAsync(Edit + "?id=" + id, EditorForms.FormOf(raw), EditorForms.ActionOf(raw, "line=" + stored.Lines[1].Id + "&to=0")))
        {
            Assert.Equal(HttpStatusCode.Redirect, moved.StatusCode);
        }

        stored = await app.DocsAsync(admin, d => d.GetAsync(id));
        Assert.Equal(["Anfahrt", "Montage"], stored!.Lines.Select(l => l.Name));

        // "Löschen" on the page of the line
        var montage = EditorForms.LinePage + "?id=" + id + "&line=" + stored.Lines[1].Id;
        var montagePage = await RawAsync(client, montage);
        using (var deleted = await client.PostFormAsync(montage, EditorForms.FormOf(montagePage, "line-form"), EditorForms.ActionOf(montagePage, "handler=Delete")))
        {
            Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        }

        Assert.Equal(["Anfahrt"], (await app.DocsAsync(admin, d => d.GetAsync(id)))!.Lines.Select(l => l.Name));
    }

    [DatabaseFact]
    public async Task A_line_saved_against_an_old_revision_overwrites_nothing()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup()));
        using var client = app.ClientAs(admin);
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[0].Id;
        var html = await RawAsync(client, url);
        var line = EditorForms.FormOf(html, "line-form");
        line["Line.Quantity"] = "99";

        // somebody else saves the document meanwhile
        await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Subject = "Anders" }, draft.Revision));
        using var response = await client.PostFormAsync(url, line, EditorForms.ActionOf(html, "handler=Save"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("inzwischen ge\u00e4ndert", WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(8m, (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Lines[0].Quantity);
    }

    private async Task<T> StoredAsync<T>(Kernel.Hosting.BizActor actor, Guid id, Func<DocumentDto, T> pick) =>
        pick((await app.DocsAsync(actor, d => d.GetAsync(id)))!);

    private static async Task<string> RawAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(new Uri(url, UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    [DatabaseFact]
    public async Task An_old_revision_saves_nothing_and_shows_the_current_state()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with { Subject = "Erster Stand" }));
        var changed = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Subject = "Zweiter Stand" }, draft.Revision));

        using var client = app.ClientAs(admin);
        var stale = EditorForms.Fields(DocumentInputs.From(draft) with { Subject = "Dritter Stand" });
        using var response = await client.PostFormAsync(Edit + "?id=" + draft.Id, stale, Edit + "?handler=Save");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("inzwischen ge\u00e4ndert", page, StringComparison.Ordinal);
        Assert.Contains("value=\"Zweiter Stand\"", page, StringComparison.Ordinal);
        Assert.Equal(changed.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture), EditorForms.ValueOf(page, "Input.Revision"));

        var stored = await app.DocsAsync(admin, d => d.GetAsync(draft.Id));
        Assert.Equal(("Zweiter Stand", changed.Revision), (stored!.Subject, stored.Revision));
    }

    [DatabaseFact]
    public async Task Without_the_right_to_write_403_and_with_the_module_off_404()
    {
        var company = await app.CompanyAsync();
        var draft = await app.DocsAsync(TestActors.Admin(company), d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup()));
        using var reader = app.ClientAs(TestActors.Person(company, SampleModule.NotesRead));
        using (var edit = await reader.GetAsync(new Uri(Edit, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
        }

        using (var existing = await reader.GetAsync(new Uri(Edit + "?id=" + draft.Id, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, existing.StatusCode);
        }

        using (var line = await reader.GetAsync(new Uri(EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[0].Id, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, line.StatusCode);
        }

        await reader.AssertPageAsync("/sample/Notes");
        await reader.AssertPageAsync("/sample/Notes/Details?id=" + draft.Id);

        using var nobody = app.ClientAs(TestActors.Person(company));
        using (var list = await nobody.GetAsync(new Uri("/sample/Notes", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        }

        using var admin = app.ClientAs(TestActors.Admin(company));
        await app.WhileOffAsync(company, ModuleIds.Sample, async () =>
        {
            foreach (var url in new[] { Edit, "/sample/Notes", "/sample/Notes/Details?id=" + draft.Id, EditorForms.LinePage + "?id=" + draft.Id + "&new=item" })
            {
                using var off = await admin.GetAsync(new Uri(url, UriKind.Relative));
                Assert.Equal(HttpStatusCode.NotFound, off.StatusCode);
            }
        });
    }

    [DatabaseFact]
    public async Task The_totals_of_the_mockup_show_on_the_page()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup()));

        using var german = app.ClientAs(admin);
        var page = await german.AssertPageAsync(Edit + "?id=" + draft.Id);
        foreach (var amount in new[] { "5.500,20", "5.445,38", "1.034,62", "6.480,00", "-54,82", "712,00" })
        {
            Assert.Contains(amount, page, StringComparison.Ordinal);
        }

        Assert.Contains("19 % USt auf 5.445,38", page, StringComparison.Ordinal);
        using var english = app.ClientAs(admin with { Language = "en" });
        var englishPage = await english.AssertPageAsync(Edit + "?id=" + draft.Id);
        Assert.Contains("5,500.20", englishPage, StringComparison.Ordinal);
        Assert.Contains("19 % VAT on \u20ac5,445.38", englishPage, StringComparison.Ordinal);

        // the view shows the same
        var view = await german.AssertPageAsync("/sample/Notes/Details?id=" + draft.Id);
        Assert.Contains("6.480,00", view, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Calculate_returns_what_saving_would_store()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with { DiscountAmount = null }));
        using var client = app.ClientAs(admin);
        var fields = EditorForms.FormOf(await RawAsync(client, Edit + "?id=" + draft.Id));
        (fields["Input.DiscountKind"], fields["Input.Discount"]) = ("amount", "54,82");
        var (status, answer) = await client.PostForJsonAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=Calculate");
        Assert.Equal(HttpStatusCode.OK, status);
        var calculated = answer.GetProperty("document").Deserialize<DocumentDto>(PageKit.Json)!;
        Assert.StartsWith("6.480,00", answer.GetProperty("totals").GetProperty("gross").GetString(), StringComparison.Ordinal);
        Assert.Equal(7, answer.GetProperty("lines").GetArrayLength());

        // nothing was saved; saving the same form stores the same cents
        Assert.Equal(0m, (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Totals.Discount);
        using var saved = await client.PostFormAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=Save");
        var stored = await app.DocsAsync(admin, d => d.GetAsync(draft.Id));
        Assert.Equal(stored!.Totals with { TaxLines = [] }, calculated.Totals with { TaxLines = [] });
        Assert.Equal(stored.Totals.TaxLines, calculated.Totals.TaxLines);
        Assert.Equal(stored.Lines.Select(l => l.Amount), calculated.Lines.Select(l => l.Amount));
    }

    [DatabaseFact]
    public async Task The_address_names_a_country_only_when_it_is_not_the_one_of_the_company()
    {
        // X-04: a company in Vienna reads its own customers without a country and those in Germany with one
        var company = await app.CompanyAsync("Wien");
        var admin = TestActors.Admin(company);
        await app.AsAsync(admin, async sp =>
        {
            var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await sp.GetRequiredService<CompanyService>().SaveAsync(current.Id, current.ToInput() with { Country = "AT", VatId = "ATU12345678" }, current.Revision);
        });

        using var client = app.ClientAs(admin);
        foreach (var (country, city, shown) in new[] { ("AT", "1070 Wien", "1070 Wien"), ("DE", "20457 Hamburg", "20457 Hamburg (DE)") })
        {
            var contact = Guid.NewGuid();
            var parts = city.Split(' ');
            var address = new ContactAddressRef(null, null, "Hafenkneipe", null, "Kai 1", "20457", "Hamburg", "DE", true);
            app.Probe.Contacts[contact] = new ContactSnapshot(contact, "K-1", "Studio", null, null, null, null, true, null, null, null, null, 30, null, null, address, address);
            var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, new DocumentInput
            {
                ContactId = contact,
                Contact = new DocumentPartyDto { Name = "Studio", Country = country, IsBusiness = true },
                BillingAddress = new DocumentAddressDto { Name = "Studio", Street = "Gasse 1", PostalCode = parts[0], City = parts[1], Country = country },
                Lines = [new DocumentLineInput { Name = "Beratung", Quantity = 1m, UnitPrice = 100m, RateClass = TaxRateClasses.Standard }],
            }));
            var html = await RawAsync(client, Edit + "?id=" + draft.Id);
            Assert.Contains(shown, html, StringComparison.Ordinal);
            Assert.DoesNotContain("(AT)", html, StringComparison.Ordinal);
        }
    }
}
