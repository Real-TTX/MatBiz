using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Sample;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Documents.Editing;

/// <summary>The findings of the check of the repairs of V-05 (V-05c, 22.12.2026) on the pages: each test names its finding.</summary>
[Collection(EditorCollection.Name)]
public sealed class DocumentThirdReviewTests(EditorFactory app)
{
    private const string Edit = EditorForms.Edit;
    private const string Type = SampleModule.DocumentNote;

    [DatabaseFact]
    public async Task A_new_document_posted_again_stores_what_came_second_or_keeps_it_in_the_form()
    {
        // V-05c-2: a second post under the same key opened the first draft and dropped what was typed (and said "angelegt")
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var fields = EditorForms.FormOf(await RawAsync(client, Edit));
        fields["Input.Subject"] = "Erst";
        using var first = await client.PostFormAsync(Edit, fields, Edit + "?handler=Save");
        var id = EditorForms.IdOf(first);

        // the draft is untouched since it was made: the second post is stored into it
        (fields["Input.Subject"], fields["Input.DiscountKind"], fields["Input.Discount"]) = ("Zweit", "percent", "5");
        using (var second = await client.PostFormAsync(Edit, fields, Edit + "?handler=Save"))
        {
            Assert.Equal(id, EditorForms.IdOf(second));
        }

        var stored = await StoredAsync(admin, id);
        Assert.Equal(("Zweit", (decimal?)5m), (stored.Subject, stored.DiscountPercent));

        // changed since: nothing is stored, the form stays as typed, with a link to the draft, a new key, and the leave question
        await app.DocsAsync(admin, d => d.UpdateAsync(id, DocumentInputs.From(stored) with { Subject = "Anders" }, stored.Revision));
        fields["Input.Subject"] = "Dritt";
        using var third = await client.PostFormAsync(Edit, fields, Edit + "?handler=Save");
        Assert.Equal(HttpStatusCode.OK, third.StatusCode);
        var html = await third.Content.ReadAsStringAsync();
        Assert.Contains("data-doc-taken", html, StringComparison.Ordinal);
        Assert.Contains("href=\"" + Edit + "?id=" + id + "\"", html, StringComparison.Ordinal);
        Assert.Contains("data-doc-unsaved=\"true\"", html, StringComparison.Ordinal);
        var redrawn = EditorForms.FormOf(html);
        Assert.Equal("Dritt", redrawn["Input.Subject"]);
        Assert.NotEqual(id.ToString("D"), redrawn["Input.Id"]);
        Assert.Equal("Anders", (await StoredAsync(admin, id)).Subject);

        // saving that form makes a draft of its own
        using var fourth = await client.PostFormAsync(Edit, redrawn, Edit + "?handler=Save");
        var own = EditorForms.IdOf(fourth);
        Assert.NotEqual(id, own);
        Assert.Equal("Dritt", (await StoredAsync(admin, own)).Subject);

        // the draft of the key was deleted: a new key, a new draft
        var gone = EditorForms.FormOf(await RawAsync(client, Edit));
        gone["Input.Subject"] = "Weg";
        using var made = await client.PostFormAsync(Edit, gone, Edit + "?handler=Save");
        var deleted = EditorForms.IdOf(made);
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(deleted, null);
            return 0;
        });
        gone["Input.Subject"] = "Wieder";
        using var again = await client.PostFormAsync(Edit, gone, Edit + "?handler=Save");
        var renewed = EditorForms.IdOf(again);
        Assert.NotEqual(deleted, renewed);
        Assert.Equal("Wieder", (await StoredAsync(admin, renewed)).Subject);

        // two posts at the same moment: one draft, both open it
        var race = EditorForms.FormOf(await RawAsync(client, Edit));
        race["Input.Subject"] = "Gleichzeitig";
        var posts = await Task.WhenAll(client.PostFormAsync(Edit, race, Edit + "?handler=Save"), client.PostFormAsync(Edit, race, Edit + "?handler=Save"));
        try
        {
            foreach (var post in posts.Where(p => p.StatusCode != HttpStatusCode.Redirect))
            {
                var said = System.Text.RegularExpressions.Regex.Matches(await post.Content.ReadAsStringAsync(), "(?s)<(?:li|div|p)[^>]*(?:mat-alert|mat-error|summary)[^>]*>(.*?)</")
                    .Select(m => WebUtility.HtmlDecode(m.Groups[1].Value).Trim()).Where(t => t.Length > 0);
                Assert.Fail("a post of the same moment answered " + (int)post.StatusCode + ": " + string.Join(" | ", said));
            }

            Assert.Equal(EditorForms.IdOf(posts[0]), EditorForms.IdOf(posts[1]));
            Assert.Equal("Gleichzeitig", (await StoredAsync(admin, EditorForms.IdOf(posts[0]))).Subject);
        }
        finally
        {
            foreach (var post in posts)
            {
                post.Dispose();
            }
        }
    }

    [DatabaseFact]
    public async Task A_line_with_another_item_than_its_source_has_that_item_s_price()
    {
        // V-05c-3: a line with a source kept the tier price of the item put into it (13.00 at 4 pieces instead of 15.00) as "aus dem Vorgaenger"
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (walkIn, _, foil) = Prices();
        var a = Guid.NewGuid();
        app.Probe.Items[a] = new FakeItem("A-00100", "Alt", "Stk", "standard", 20m, null);
        var forWalkIn = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, new DocumentInput(), walkIn));
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(Type, forWalkIn with
        {
            Lines = [new DocumentLineInput { ItemId = a, SourceLineId = Guid.NewGuid(), Name = "Alt", Quantity = 10m, UnitPrice = 18m, RateClass = "standard" }],
        }));
        using var client = app.ClientAs(admin);
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[0].Id;
        var html = await RawAsync(client, url);
        var fields = EditorForms.FormOf(html, "line-form");
        fields["Line.ItemId"] = foil.ToString("D");
        var (status, taken) = await client.PostForJsonAsync(url, fields, url + "&handler=Item");
        Assert.Equal(HttpStatusCode.OK, status);
        var line = taken.GetProperty("line");
        Assert.Equal("13,00", line.GetProperty("unitPrice").GetString());
        foreach (var name in new[] { "ItemOf", "ItemNumber", "Name", "Unit", "UnitPrice", "AutoPrice", "PriceSource" })
        {
            fields["Line." + name] = line.GetProperty(char.ToLowerInvariant(name[0]) + name[1..]).GetString() ?? string.Empty;
        }

        fields["Line.Quantity"] = "4";
        var (_, calculated) = await client.PostForJsonAsync(url, fields, url + "&handler=Calculate");
        Assert.Equal("15,00", calculated.GetProperty("unitPrice").GetString());
        Assert.NotEqual("aus dem Vorg\u00e4nger", calculated.GetProperty("priceHint").GetString());
    }

    [DatabaseFact]
    public async Task Opening_a_line_without_a_change_stores_nothing_and_a_conflict_keeps_what_was_typed()
    {
        // V-05c-6: a look at a line raised the revision, and the page of a line someone had open then lost its typed text on the conflict
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (walkIn, _, foil) = Prices();
        var forWalkIn = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, new DocumentInput(), walkIn));
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(Type, forWalkIn with
        {
            Lines =
            [
                new DocumentLineInput { ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 15m, RateClass = "standard" },
                new DocumentLineInput { Kind = Domain.Documents.DocumentLineKind.Text, Name = "Ein Text" },
            ],
        }));
        using var client = app.ClientAs(admin);
        var lineUrl = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[0].Id;
        var anna = await RawAsync(client, lineUrl);

        // somebody opens the other line only to read it: nothing is stored
        var head = await RawAsync(client, Edit + "?id=" + draft.Id);
        using (var opened = await client.PostFormAsync(Edit + "?id=" + draft.Id, EditorForms.FormOf(head), EditorForms.ActionOf(head, "handler=OpenLine&line=" + draft.Lines[1].Id)))
        {
            Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
            Assert.Contains(EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[1].Id, opened.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal(draft.Revision, (await StoredAsync(admin, draft.Id)).Revision);

        // the page of the first line, drawn before, saves without a conflict
        var fields = EditorForms.FormOf(anna, "line-form");
        fields["Line.Description"] = "Eine lange Beschreibung";
        using (var saved = await client.PostFormAsync(lineUrl, fields, EditorForms.ActionEnding(anna, "handler=Save")))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Equal("Eine lange Beschreibung", (await StoredAsync(admin, draft.Id)).Lines[0].Description);

        // a real conflict (the same page posted again with its old revision): what was typed stays beside the message, the next save stores it
        fields["Line.Description"] = "Noch mehr Text";
        using var conflict = await client.PostFormAsync(lineUrl, fields, EditorForms.ActionEnding(anna, "handler=Save"));
        Assert.Equal(HttpStatusCode.OK, conflict.StatusCode);
        var html = await conflict.Content.ReadAsStringAsync();
        Assert.Contains("Speichern \u00fcbernimmt, was du hier eingegeben hast.", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.Contains("data-doc-unsaved=\"true\"", html, StringComparison.Ordinal);
        var kept = EditorForms.FormOf(html, "line-form");
        Assert.Equal("Noch mehr Text", kept["Line.Description"]);
        using (var stored = await client.PostFormAsync(lineUrl, kept, EditorForms.ActionEnding(html, "handler=Save")))
        {
            Assert.Equal(HttpStatusCode.Redirect, stored.StatusCode);
        }

        Assert.Equal("Noch mehr Text", (await StoredAsync(admin, draft.Id)).Lines[0].Description);

        // a change of the head by value is stored before the line opens
        head = await RawAsync(client, Edit + "?id=" + draft.Id);
        var changed = EditorForms.FormOf(head);
        changed["Input.Subject"] = "Neu";
        using (await client.PostFormAsync(Edit + "?id=" + draft.Id, changed, EditorForms.ActionOf(head, "handler=OpenLine&line=" + draft.Lines[1].Id)))
        {
        }

        Assert.Equal("Neu", (await StoredAsync(admin, draft.Id)).Subject);
    }

    [DatabaseFact]
    public async Task Another_person_keeps_the_contact_s_own_e_mail_for_invoices()
    {
        // V-05c-7: an e-mail for invoices equal to the general one was replaced by the new person's, although the contact stores it for invoices
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (walkIn, dealer, _) = Prices();
        var tom = new ContactPersonRef(Guid.NewGuid(), "Tom Berg", null, null, "tom@a.example", null, false);
        var jana = new ContactPersonRef(Guid.NewGuid(), "Jana Wolf", null, null, null, null, true);
        app.Probe.Contacts[dealer] = app.Probe.Contacts[dealer] with { Email = "info@a.example", InvoiceEmail = "info@a.example" };
        app.Probe.Persons[dealer] = [jana, tom];
        using var client = app.ClientAs(admin);
        var fields = EditorForms.FormOf(await RawAsync(client, Edit + "?contact=" + dealer));
        Assert.Equal(("info@a.example", "info@a.example"), (fields["Input.Contact.Email"], fields["Input.Contact.InvoiceEmail"]));
        fields["Input.PersonId"] = tom.AppId.ToString("D");
        var person = EditorForms.FormOf(await PostAsync(client, Edit, fields, Edit + "?handler=Contact"));
        Assert.Equal(("tom@a.example", "info@a.example"), (person["Input.Contact.Email"], person["Input.Contact.InvoiceEmail"]));

        // a contact without an e-mail for invoices of its own: the new person's
        var ben = new ContactPersonRef(Guid.NewGuid(), "Ben Hart", null, null, "ben@b.example", null, false);
        app.Probe.Contacts[walkIn] = app.Probe.Contacts[walkIn] with { Email = "info@b.example" };
        app.Probe.Persons[walkIn] = [jana, ben];
        var plain = EditorForms.FormOf(await RawAsync(client, Edit + "?contact=" + walkIn));
        plain["Input.PersonId"] = ben.AppId.ToString("D");
        var chosen = EditorForms.FormOf(await PostAsync(client, Edit, plain, Edit + "?handler=Contact"));
        Assert.Equal("ben@b.example", chosen["Input.Contact.InvoiceEmail"]);
    }

    [DatabaseFact]
    public async Task Another_item_keeps_what_the_page_did_not_draw_and_names_an_emptied_quantity()
    {
        // V-05c-8: the item taken on the server lost the list of drawn fields: the data of a module that is off went, an empty quantity became 1
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (_, _, foil) = Prices();
        var a = Guid.NewGuid();
        app.Probe.Items[a] = new FakeItem("A-00142", "Lautsprecher", "Stk", "standard", 15m, null);
        var data = new Dictionary<string, JsonElement> { ["vtest.serial"] = JsonSerializer.SerializeToElement(new { serial = "SN-1" }) };
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(Type, EditorFactory.Mockup() with
        {
            Lines = [new DocumentLineInput { ItemId = a, ItemNumber = "A-00142", Name = "Lautsprecher", Quantity = 2m, UnitPrice = 15m, RateClass = "standard", Extensions = data }],
        }));
        using var client = app.ClientAs(admin);
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[0].Id;
        await app.WhileOffAsync(company, EditorTestModule.ModuleKey, async () =>
        {
            var html = await RawAsync(client, url);
            var fields = EditorForms.FormOf(html, "line-form");
            Assert.True(fields.ContainsKey("Line.Drawn"));

            // the item changed without the script (ItemOf still the old one), the quantity emptied: named, nothing stored
            (fields["Line.ItemId"], fields["Line.Quantity"]) = (foil.ToString("D"), string.Empty);
            using (var empty = await client.PostFormAsync(url, fields, EditorForms.ActionEnding(html, "handler=Save")))
            {
                Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
                Assert.Contains("Gib eine Menge ein.", WebUtility.HtmlDecode(await empty.Content.ReadAsStringAsync()), StringComparison.Ordinal);
            }

            Assert.Equal(a, (await StoredAsync(admin, draft.Id)).Lines[0].ItemId);

            fields["Line.Quantity"] = "3";
            using var saved = await client.PostFormAsync(url, fields, EditorForms.ActionEnding(html, "handler=Save"));
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        });

        var line = (await StoredAsync(admin, draft.Id)).Lines[0];
        Assert.Equal((foil, 3m), (line.ItemId!.Value, line.Quantity));
        Assert.Equal("SN-1", line.Extensions["vtest.serial"].GetProperty("serial").GetString());
    }

    [DatabaseFact]
    public async Task An_item_without_a_tax_rate_on_the_day_keeps_the_typed_line()
    {
        // V-05c-9: a gross draft of 2019 and an item with a net price: saving redirected to the document and the typed line was gone
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (walkIn, _, foil) = Prices();
        var forWalkIn = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, new DocumentInput(), walkIn));
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(Type, forWalkIn with { PriceMode = PriceMode.Gross, DocumentDate = new DateOnly(2019, 6, 3) }));
        using var client = app.ClientAs(admin);
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&new=item";
        var html = await RawAsync(client, url);
        var fields = EditorForms.FormOf(html, "line-form");
        (fields["Line.ItemId"], fields["Line.Description"]) = (foil.ToString("D"), "Getippte Beschreibung");
        using var response = await client.PostFormAsync(url, fields, EditorForms.ActionEnding(html, "handler=Save"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadAsStringAsync();
        Assert.Equal("Getippte Beschreibung", EditorForms.FormOf(page, "line-form")["Line.Description"]);
        Assert.Contains("Das ist keine Zahl.", WebUtility.HtmlDecode(page), StringComparison.Ordinal);
        Assert.Empty((await StoredAsync(admin, draft.Id)).Lines);

        // the script's question gets the same answer
        var (status, answer) = await client.PostForJsonAsync(url, fields, url + "&handler=Item");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "Das ist keine Zahl."), (status, answer.GetProperty("error").GetString()));
    }

    [DatabaseFact]
    public async Task The_leitweg_id_of_the_contact_before_does_not_come_back()
    {
        // V-05c-10: a ZUGFeRD draft for A with a typed Leitweg-ID: after another contact the next save took A's reference from the stored draft
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (walkIn, dealer, _) = Prices();
        var forWalkIn = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, new DocumentInput(), walkIn));
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(Type, forWalkIn with { EInvoiceFormat = EInvoiceFormat.Zugferd, BuyerReference = "991-1" }));
        Assert.Equal("991-1", draft.BuyerReference);
        using var client = app.ClientAs(admin);
        var fields = EditorForms.FormOf(await RawAsync(client, Edit + "?id=" + draft.Id));
        fields["Input.ContactId"] = dealer.ToString("D");
        var other = EditorForms.FormOf(await PostAsync(client, Edit + "?id=" + draft.Id, fields, Edit + "?handler=Contact"));
        using (var saved = await client.PostFormAsync(Edit + "?id=" + draft.Id, other, Edit + "?handler=Save"))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var stored = await StoredAsync(admin, draft.Id);
        Assert.Equal((dealer, (string?)null), (stored.ContactId!.Value, stored.BuyerReference));
    }

    [DatabaseFact]
    public async Task A_page_drawn_from_a_post_that_stored_nothing_asks_before_it_is_left()
    {
        // V-05c-5: after "Brutto" the page started as saved, so the menu left it without a question
        var admin = TestActors.Admin(await app.CompanyAsync());
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(Type, EditorFactory.Mockup()));
        using var client = app.ClientAs(admin);
        var page = await RawAsync(client, Edit + "?id=" + draft.Id);
        Assert.Contains("data-doc-unsaved=\"false\"", page, StringComparison.Ordinal);
        var gross = await PostAsync(client, Edit + "?id=" + draft.Id, EditorForms.FormOf(page), Edit + "?handler=PriceMode&to=Gross");
        Assert.Contains("data-doc-unsaved=\"true\"", gross, StringComparison.Ordinal);

        var url = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[0].Id;
        var line = await RawAsync(client, url);
        Assert.Contains("data-doc-unsaved=\"false\"", line, StringComparison.Ordinal);
        var fields = EditorForms.FormOf(line, "line-form");
        fields["Line.Quantity"] = "x";
        using var refused = await client.PostFormAsync(url, fields, EditorForms.ActionEnding(line, "handler=Save"));
        Assert.Contains("data-doc-unsaved=\"true\"", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_title_of_a_line_looks_like_a_link_and_saves_the_head()
    {
        // the title was a grey ghost button, indented against the item number below it; it is the link-like button of app.css (P-16)
        var admin = TestActors.Admin(await app.CompanyAsync());
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(Type, EditorFactory.Mockup()));
        using var client = app.ClientAs(admin);
        var page = await RawAsync(client, Edit + "?id=" + draft.Id);
        var title = System.Text.RegularExpressions.Regex.Match(page, "<button[^>]*data-doc-line-link[^>]*>");
        Assert.True(title.Success);
        Assert.Contains("class=\"biz-link\"", title.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("mat-btn", title.Value, StringComparison.Ordinal);
        Assert.Contains("handler=OpenLine", title.Value, StringComparison.Ordinal);
        Assert.Contains("type=\"submit\"", title.Value, StringComparison.Ordinal);
    }

    private (Guid WalkIn, Guid Dealer, Guid Foil) Prices()
    {
        var (walkIn, dealer, foil) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var address = new ContactAddressRef(null, null, "Lager", null, "Weg 1", "20095", "Hamburg", "DE", true);
        app.Probe.Contacts[walkIn] = new ContactSnapshot(walkIn, "K-1", "Kunde K-1", null, null, null, null, true, null, null, null, null, null, null, null, address, address);
        app.Probe.Contacts[dealer] = new ContactSnapshot(dealer, "K-3", "Kunde K-3", null, null, null, null, true, null, null, null, null, null, null, "haendler", address, address);
        app.Probe.Items[foil] = new FakeItem("A-00500", "Stretchfolie", "Rolle", "standard", 15m, 9m, (10m, 13m, null), (1m, 12m, "haendler"));
        return (walkIn, dealer, foil);
    }

    private async Task<DocumentDto> StoredAsync(BizActor admin, Guid id) => (await app.DocsAsync(admin, d => d.GetAsync(id)))!;

    private static async Task<string> RawAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(new Uri(url, UriKind.Relative));
        Assert.True(response.StatusCode == HttpStatusCode.OK, url + " answered " + (int)response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<string> PostAsync(HttpClient client, string pageUrl, IDictionary<string, string> fields, string postUrl)
    {
        using var response = await client.PostFormAsync(pageUrl, fields, postUrl);
        Assert.True(response.StatusCode == HttpStatusCode.OK, postUrl + " answered " + (int)response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }
}
