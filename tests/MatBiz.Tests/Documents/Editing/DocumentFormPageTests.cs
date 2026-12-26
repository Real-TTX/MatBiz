using System.Net;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using MatBiz.Web.Documents;

namespace MatBiz.Tests.Documents.Editing;

/// <summary>
/// The page of a document and the page of a line as a browser uses them (V-05, the review of 22.12.): every post sends what the page drew
/// (<see cref="EditorForms.FormOf"/>), so nothing the form does not show is lost, a person or an address changes only itself, prices follow the
/// quantity, the contact and the date, another item replaces the old one, refusals stand at their field and the issue button issues what was typed.
/// </summary>
[Collection(EditorCollection.Name)]
public sealed class DocumentFormPageTests(EditorFactory app)
{
    private const string Edit = EditorForms.Edit;

    [DatabaseFact]
    public async Task A_document_of_300_lines_shows_them_all_and_saves()
    {
        // V-05-pages-2: the lines are no fields of the form any more; 300 lines are 300 rows to read and a form of the head
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var line = EditorFactory.Mockup().Lines[0];
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with { Lines = [.. Enumerable.Repeat(line, 300)] }));

        using var client = app.ClientAs(admin);
        var page = await PageAsync(client, Edit + "?id=" + draft.Id);
        Assert.Equal(300, System.Text.RegularExpressions.Regex.Matches(page, "data-doc-line-id=").Count);
        var fields = EditorForms.FormOf(page);
        Assert.True(fields.Count < 200, "the form carries " + fields.Count + " values");
        fields["Input.Subject"] = "Dreihundert";
        using var saved = await client.PostFormAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=Save");
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var stored = await app.DocsAsync(admin, d => d.GetAsync(draft.Id));
        Assert.Equal(("Dreihundert", 300), (stored!.Subject, stored.Lines.Count));

        // the page of the 300th line opens and saves
        var last = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + stored.Lines[299].Id;
        var linePage = await PageAsync(client, last);
        Assert.Contains("Position 300", WebUtility.HtmlDecode(linePage), StringComparison.Ordinal);
        using var lineSaved = await client.PostFormAsync(last, EditorForms.FormOf(linePage, "line-form"), EditorForms.ActionEnding(linePage, "handler=Save"));
        Assert.Equal(HttpStatusCode.Redirect, lineSaved.StatusCode);
    }

    [DatabaseFact]
    public async Task Enter_in_a_field_never_presses_the_price_mode()
    {
        // V-05-pages-3: the first submit button of a form is what Enter presses; on the document it was "Netto"
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var first = EditorForms.FirstButton(await PageAsync(client, Edit));
        Assert.Contains("handler=Calculate", first, StringComparison.Ordinal);
        Assert.DoesNotContain("PriceMode", first, StringComparison.Ordinal);

        // on the page of a line Enter saves and opens the next line (entering many lines with the keyboard)
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup()));
        var line = EditorForms.FirstButton(await PageAsync(client, EditorForms.LinePage + "?id=" + draft.Id + "&new=item"), "line-form");
        Assert.Contains("handler=Save&amp;next=true", line, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Another_person_or_address_changes_only_itself()
    {
        // V-05-logic-2, -5, V-05-pages-4, -5: a person or an address reset the tax case, the term and the addresses
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (contact, tom, main) = Dealer();
        using var client = app.ClientAs(admin);

        var page = await PageAsync(client, Edit + "?contact=" + contact);
        var fields = EditorForms.FormOf(page);
        Assert.Equal(("Kontorweg 1", "Bremen", "30"), (fields["Input.Billing.Street"], fields["Input.Shipping.City"], fields["Input.PaymentTermDays"]));

        fields["Input.TaxCase"] = TaxCaseKeys.Export;
        fields["Input.PaymentTerm"] = DocumentFormBinder.CustomTerm;
        (fields["Input.PaymentTermDays"], fields["Input.CashDiscountPercent"], fields["Input.CashDiscountDays"]) = ("14", "2", "7");
        fields["Input.PersonId"] = tom.ToString("D");
        var drawn = EditorForms.FormOf(await PostAsync(client, Edit, fields, Edit + "?handler=Contact"));
        Assert.Equal(("Tom Berg", TaxCaseKeys.Export), (drawn["Input.Contact.ContactPerson"], drawn["Input.TaxCase"]));
        Assert.Equal(("14", "2", "7"), (drawn["Input.PaymentTermDays"], drawn["Input.CashDiscountPercent"], drawn["Input.CashDiscountDays"]));
        Assert.Equal(("Kontorweg 1", "Bremen", tom.ToString("D")), (drawn["Input.Billing.Street"], drawn["Input.Shipping.City"], drawn["Input.PersonId"]));

        // the goods now go to the billing address; the person and the billing address stay
        drawn["Input.ShippingChoice"] = DocumentEditPage.SameChoice;
        var same = EditorForms.FormOf(await PostAsync(client, Edit, drawn, Edit + "?handler=Contact"));
        Assert.Equal(("Kontorweg 1", string.Empty, "Tom Berg"), (same["Input.Billing.Street"], same["Input.Shipping.City"], same["Input.Contact.ContactPerson"]));

        // the main address for billing; saved and opened again, the selects start at what the document has
        same["Input.BillingChoice"] = "main";
        var mainBilling = EditorForms.FormOf(await PostAsync(client, Edit, same, Edit + "?handler=Contact"));
        Assert.Equal(main.Street, mainBilling["Input.Billing.Street"]);
        using var saved = await client.PostFormAsync(Edit, mainBilling, Edit + "?handler=Save");
        var id = EditorForms.IdOf(saved);
        var again = EditorForms.FormOf(await PageAsync(client, Edit + "?id=" + id));
        Assert.Equal(("main", DocumentEditPage.SameChoice, tom.ToString("D")), (again["Input.BillingChoice"], again["Input.ShippingChoice"], again["Input.PersonId"]));
        var stored = await app.DocsAsync(admin, d => d.GetAsync(id));
        Assert.Equal((TaxCaseKeys.Export, 14, "Tom Berg"), (stored!.TaxCase, stored.PaymentTermDays, stored.Contact!.ContactPerson));
    }

    [DatabaseFact]
    public async Task A_new_document_is_not_blamed_for_having_no_lines_yet()
    {
        // choosing the contact of a new document said at once that it has no item line; nobody could have added one
        const string missing = "Der Beleg hat noch keine Artikelposition.";
        var company = await app.CompanyAsync();
        var (contact, _, _) = Dealer();
        using var client = app.ClientAs(TestActors.Admin(company));

        var fields = EditorForms.FormOf(await PageAsync(client, Edit));
        fields["Input.ContactId"] = contact.ToString("D");
        var chosen = await PostAsync(client, Edit, fields, Edit + "?handler=Contact");
        Assert.DoesNotContain(missing, WebUtility.HtmlDecode(chosen), StringComparison.Ordinal);
        var drawn = EditorForms.FormOf(chosen);
        var (_, answer) = await client.PostForJsonAsync(Edit, drawn, Edit + "?handler=Calculate");
        Assert.False(answer.GetProperty("errors").TryGetProperty("Input.Lines", out _), answer.GetProperty("errors").ToString());

        // the stored draft says it
        using var saved = await client.PostFormAsync(Edit, drawn, Edit + "?handler=Save");
        var url = Edit + "?id=" + EditorForms.IdOf(saved);
        var stored = await PageAsync(client, url);
        Assert.Contains(missing, WebUtility.HtmlDecode(stored), StringComparison.Ordinal);
        (_, answer) = await client.PostForJsonAsync(url, EditorForms.FormOf(stored), url + "&handler=Calculate");
        Assert.True(answer.GetProperty("errors").TryGetProperty("Input.Lines", out _), answer.GetProperty("errors").ToString());
    }

    [DatabaseFact]
    public async Task Another_contact_brings_its_own_terms()
    {
        // V-05-logic-8: the 30 days of the first contact stayed with the second one, which has none
        var company = await app.CompanyAsync();
        var (dealer, _, _) = Dealer();
        var plain = Guid.NewGuid();
        var address = new ContactAddressRef(null, null, "Laden", null, "Weg 1", "20095", "Hamburg", "DE", true);
        app.Probe.Contacts[plain] = new ContactSnapshot(plain, "K-20", "Laden am Weg", null, null, null, null, true, null, null, null, null, null, null, null, address, address);
        using var client = app.ClientAs(TestActors.Admin(company));

        var fields = EditorForms.FormOf(await PageAsync(client, Edit + "?contact=" + dealer));
        Assert.Equal("30", fields["Input.PaymentTermDays"]);
        fields["Input.ContactId"] = plain.ToString("D");
        var drawn = EditorForms.FormOf(await PostAsync(client, Edit, fields, Edit + "?handler=Contact"));
        Assert.Equal(("Laden am Weg", "14", "Weg 1", string.Empty), (drawn["Input.Contact.Name"], drawn["Input.PaymentTermDays"], drawn["Input.Billing.Street"], drawn["Input.Shipping.City"]));
    }

    [DatabaseFact]
    public async Task Issuing_from_the_editor_issues_what_was_typed()
    {
        // V-05-logic-9, V-05-pages-6: the button issued the stored draft (or somebody else's newer revision)
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup()));
        using var client = app.ClientAs(admin);

        var page = await PageAsync(client, Edit + "?id=" + draft.Id);
        var issue = EditorForms.ActionOf(page, "action=issue");
        var fields = EditorForms.FormOf(page);
        fields["Input.Subject"] = "Getippt";

        // somebody else saved meanwhile: a conflict, nothing is issued
        var other = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Subject = "Anders" }, draft.Revision));
        var conflict = WebUtility.HtmlDecode(await PostAsync(client, Edit + "?id=" + draft.Id, fields, issue));
        Assert.Contains("inzwischen ge\u00e4ndert", conflict, StringComparison.Ordinal);
        Assert.Equal(DocumentPhase.Draft, (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Phase);

        // from the current state: saved with 120, then issued exactly that
        page = await PageAsync(client, Edit + "?id=" + draft.Id);
        fields = EditorForms.FormOf(page);
        fields["Input.Subject"] = "Getippt";
        using var issued = await client.PostFormAsync(Edit + "?id=" + draft.Id, fields, EditorForms.ActionOf(page, "action=issue"));
        Assert.Equal(HttpStatusCode.Redirect, issued.StatusCode);
        var stored = await app.DocsAsync(admin, d => d.GetAsync(draft.Id));
        Assert.Equal((DocumentPhase.Issued, "Getippt"), (stored!.Phase, stored.Subject));
        Assert.True(stored.Revision > other.Revision);
    }

    [DatabaseFact]
    public async Task Another_item_replaces_text_number_unit_and_price_even_when_it_was_not_taken_yet()
    {
        // V-05-pages-7, V-05-pages-11 (the server's part): ItemId B with the number, text and price of A
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        app.Probe.Items[a] = new FakeItem("A-00142", "Folie A", "Rolle", "standard", 15m, null);
        app.Probe.Items[b] = new FakeItem("A-00143", "Folie B", "Karton", "reduced", 22m, null);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with { Lines = [] }));
        using var client = app.ClientAs(admin);
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&new=item";
        var page = await PageAsync(client, url);

        // without the script: "Artikel übernehmen"
        var fields = EditorForms.FormOf(page, "line-form");
        fields["Line.ItemId"] = a.ToString("D");
        var withA = EditorForms.FormOf(await PostAsync(client, url, fields, EditorForms.ActionEnding(page, "handler=Item")), "line-form");
        Assert.Equal(("A-00142", "Folie A", "15,00", "Rolle"), (withA["Line.ItemNumber"], withA["Line.Name"], withA["Line.UnitPrice"], withA["Line.Unit"]));

        // B chosen, saved before its text came: the page takes B first; the description of A goes, the quantity typed stays
        (withA["Line.ItemId"], withA["Line.Quantity"], withA["Line.Description"]) = (b.ToString("D"), "12", "weiss, 100 V");
        using var saved = await client.PostFormAsync(url, withA, EditorForms.ActionEnding(page, "handler=Save"));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var stored = (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Lines.Single();
        Assert.Equal((b, "A-00143", "Folie B", "Karton", 22m, 12m, (string?)null), (stored.ItemId, stored.ItemNumber, stored.Name, stored.Unit, stored.UnitPrice, stored.Quantity, stored.Description));

        // the item cleared and a free text written: no number of the old item is saved
        var linePage = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + stored.Id;
        var open = await PageAsync(client, linePage);
        var free = EditorForms.FormOf(open, "line-form");
        (free["Line.ItemId"], free["Line.Name"]) = (string.Empty, "Montage");
        using var freed = await client.PostFormAsync(linePage, free, EditorForms.ActionEnding(open, "handler=Save"));
        var line = (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Lines.Single();
        Assert.Equal(((Guid?)null, (string?)null, "Montage"), (line.ItemId, line.ItemNumber, line.Name));
    }

    [DatabaseFact]
    public async Task Saving_what_the_page_draws_changes_nothing()
    {
        // V-05-logic-7, V-05-pages-8: the due date always, contact link, Leitweg-ID and shipping address with the module contacts off
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var full = EditorFactory.Mockup() with
        {
            DocumentDate = new DateOnly(2026, 12, 1),
            SupplyDate = new DateOnly(2026, 11, 1),
            SupplyDateTo = new DateOnly(2026, 11, 30),
            DueDate = new DateOnly(2027, 1, 31),
            ContactId = Guid.NewGuid(),
            Contact = EditorFactory.Mockup().Contact! with { NameLine2 = "Einkauf", BuyerReference = "991-12345-67", InvoiceEmail = "rechnung@elbblick.example", TaxNumber = "12/345", Email = "info@elbblick.example", Language = "en" },
            BillingAddress = EditorFactory.Mockup().BillingAddress! with { Street2 = "Haus B", NameLine2 = "Buchhaltung" },
            ShippingAddress = new DocumentAddressDto { Name = "Lager", Street = "Hafenstrasse 4", Street2 = "Tor 3", PostalCode = "28197", City = "Bremen", Country = "DE" },
            PaymentTermDays = 14,
            Currency = "EUR",
            Language = "en",
            Reference = "PO-7",
            IntroText = "Hallo,\nwie besprochen.",
            EInvoiceFormat = EInvoiceFormat.XRechnung,
            BuyerReference = "04011000-12345-67",
        };

        foreach (var off in new[] { false, true })
        {
            app.Probe.ContactsOff = off;
            try
            {
                var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, full));
                using var client = app.ClientAs(admin);
                var fields = EditorForms.FormOf(await PageAsync(client, Edit + "?id=" + draft.Id));
                using var saved = await client.PostFormAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=Save");
                Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
                var after = await app.DocsAsync(admin, d => d.GetAsync(draft.Id));
                var (x, y) = (DocumentInputs.From(draft) with { Revision = null }, DocumentInputs.From(after!) with { Revision = null });
                Assert.Equal(x with { Lines = [], Fields = null }, y with { Lines = [], Fields = null });
                Assert.Equal(System.Text.Json.JsonSerializer.Serialize(x.Fields), System.Text.Json.JsonSerializer.Serialize(y.Fields));
                Assert.Equal(x.Lines.Select(l => l with { Fields = null, Extensions = null }), y.Lines.Select(l => l with { Fields = null, Extensions = null }));
                Assert.Equal(new DateOnly(2027, 1, 31), after!.DueDate);
                Assert.Equal((EInvoiceFormat.XRechnung, "04011000-12345-67"), (after.EInvoiceFormat, after.BuyerReference));
            }
            finally
            {
                app.Probe.ContactsOff = false;
            }
        }
    }

    [DatabaseFact]
    public async Task A_value_the_core_refuses_stands_at_its_field()
    {
        // V-05-logic-4, V-05-pages-9: each one was a 500, and the typed document was gone
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        const string Days = "Gib eine Zahl von Tagen";
        const string Percent = "Gib einen Prozentsatz";
        foreach (var (field, value, text) in new[]
        {
            ("Input.SupplyDateTo", "2026-11-01", "Das Ende des Leistungszeitraums"), ("Input.PaymentTermDays", "5000", Days),
            ("Input.CashDiscountPercent", "200", Percent), ("Input.PaymentTermDays", "99999999999", Days), ("Input.Discount", "110", Percent),
        })
        {
            await RefusedAsync(field, value, text);
        }

        async Task RefusedAsync(string field, string value, string text)
        {
            var fields = EditorForms.FormOf(await PageAsync(client, Edit));
            fields["Input.Subject"] = "Mein Betreff";
            fields["Input.SupplyDate"] = "2026-11-15";
            fields["Input.PaymentTerm"] = DocumentFormBinder.CustomTerm;
            fields[field] = value;

            using var response = await client.PostFormAsync(Edit, fields, Edit + "?handler=Save");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var page = await response.Content.ReadAsStringAsync();
            var drawn = EditorForms.FormOf(page);
            Assert.Equal(("Mein Betreff", value), (drawn["Input.Subject"], drawn[field]));
            Assert.Contains(text, WebUtility.HtmlDecode(page), StringComparison.Ordinal);
            Assert.Equal(0, (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(SampleModule.DocumentNote)))).Total);

            // the script hears it too
            var (status, answer) = await client.PostForJsonAsync(Edit, fields, Edit + "?handler=Calculate");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.True(answer.GetProperty("errors").TryGetProperty(field, out _), field + " in " + answer.GetProperty("errors"));
        }
    }

    [DatabaseFact]
    public async Task A_price_that_cannot_be_read_stays_as_typed()
    {
        // V-05-pages-10: "12,50 EUR" came back as "0,00", and the next save stored the line at 0
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with { Lines = [] }));
        using var client = app.ClientAs(admin);
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&new=item";
        var empty = await PageAsync(client, url);
        var fields = EditorForms.FormOf(empty, "line-form");
        (fields["Line.Name"], fields["Line.Quantity"], fields["Line.UnitPrice"]) = ("Montage", "10 x", "12,50 EUR");

        var page = await PostAsync(client, url, fields, EditorForms.ActionEnding(empty, "handler=Save"));
        var drawn = EditorForms.FormOf(page, "line-form");
        Assert.Equal(("10 x", "12,50 EUR"), (drawn["Line.Quantity"], drawn["Line.UnitPrice"]));
        Assert.Contains("Das ist keine Zahl.", WebUtility.HtmlDecode(page), StringComparison.Ordinal);

        // what the page drew, posted again, is still refused
        using var again = await client.PostFormAsync(url, drawn, EditorForms.ActionEnding(empty, "handler=Save"));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Empty((await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Lines);

        // the payment terms: an empty field of days is no 14
        var term = await app.AsAsync(admin, sp => Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kernel.Documents.IPaymentTerms>(sp)
            .SaveAsync(new PaymentTermInput(null, "30 Tage", 30, 0m, 0, false, null, null), null));
        var termPage = "/Settings/PaymentTerms/Edit?id=" + term.Id;
        var termFields = EditorForms.FormOf(await PageAsync(client, termPage), "term-form");
        termFields["NetDays"] = string.Empty;
        using var termSaved = await client.PostFormAsync(termPage, termFields);
        Assert.Equal(HttpStatusCode.OK, termSaved.StatusCode);
        var terms = await app.AsAsync(admin, sp => Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kernel.Documents.IPaymentTerms>(sp).ListAsync());
        Assert.Equal(30, terms.Single(t => t.Id == term.Id).NetDays);
    }

    [DatabaseFact]
    public async Task A_price_of_the_item_follows_quantity_contact_and_date_and_a_typed_one_stays()
    {
        // V-05-logic-3, V-05-pages-12: item first, then quantity 10 kept 15.00 instead of 13.00; the dealer's 12.00 never came
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (dealer, _, _) = Dealer();
        var foil = Guid.NewGuid();
        app.Probe.Items[foil] = new FakeItem("A-00500", "Stretchfolie", "Rolle", "standard", 15m, 9m, (10m, 13m, null), (1m, 12m, "haendler"));
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with { Lines = [] }));
        using var client = app.ClientAs(admin);
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&new=item";

        async Task<Dictionary<string, string>> TakeAsync()
        {
            var empty = await PageAsync(client, url);
            var fields = EditorForms.FormOf(empty, "line-form");
            fields["Line.ItemId"] = foil.ToString("D");
            return EditorForms.FormOf(await PostAsync(client, url, fields, EditorForms.ActionEnding(empty, "handler=Item")), "line-form");
        }

        // the script's way: the quantity changes, the price of the item follows
        var first = await TakeAsync();
        Assert.Equal("15,00", first["Line.UnitPrice"]);
        first["Line.Quantity"] = "10";
        var (status, answer) = await client.PostForJsonAsync(url, first, url + "&handler=Calculate");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("13,00", answer.GetProperty("unitPrice").GetString());
        Assert.StartsWith("130,00", answer.GetProperty("amount").GetString(), StringComparison.Ordinal);

        // without the script the save takes the price for the quantity; a typed one stays
        using (var saved = await client.PostFormAsync(url, first, url + "&handler=Save"))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var typed = await TakeAsync();
        (typed["Line.Quantity"], typed["Line.UnitPrice"]) = ("10", "9,50");
        using (var saved = await client.PostFormAsync(url, typed, url + "&handler=Save"))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Equal([13m, 9.5m], (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Lines.Select(l => l.UnitPrice));

        // opening a line and saving it without a change changes nothing
        var stored = await app.DocsAsync(admin, d => d.GetAsync(draft.Id));
        foreach (var line in stored!.Lines)
        {
            var linePage = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + line.Id;
            var html = await PageAsync(client, linePage);
            using var again = await client.PostFormAsync(linePage, EditorForms.FormOf(html, "line-form"), EditorForms.ActionEnding(html, "handler=Save"));
            Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        }

        var unchanged = await app.DocsAsync(admin, d => d.GetAsync(draft.Id));
        Assert.Equal(stored.Lines.Select(l => (l.UnitPrice, l.Quantity, l.Name)), unchanged!.Lines.Select(l => (l.UnitPrice, l.Quantity, l.Name)));

        // the dealer as contact: the price of the item follows for every line, the typed one stays, and the page says how many
        var head = await PageAsync(client, Edit + "?id=" + draft.Id);
        var fields = EditorForms.FormOf(head);
        fields["Input.ContactId"] = dealer.ToString("D");
        var dealt = WebUtility.HtmlDecode(await PostAsync(client, Edit + "?id=" + draft.Id, fields, Edit + "?handler=Contact"));
        Assert.Contains("1 Preis folgt Kontakt und Datum.", dealt, StringComparison.Ordinal);
        Assert.Contains("12,00\u00a0\u20ac", dealt, StringComparison.Ordinal);
        using (var saved = await client.PostFormAsync(Edit + "?id=" + draft.Id, EditorForms.FormOf(await PostAsync(client, Edit + "?id=" + draft.Id, fields, Edit + "?handler=Contact")), Edit + "?handler=Save"))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Equal([12m, 9.5m], (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Lines.Select(l => l.UnitPrice));
    }

    [DatabaseFact]
    public async Task An_item_without_a_price_asks_for_one()
    {
        // V-05-logic-10: an item without a sales price came in at 0.00 without a word, and so did a cleared price
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (free, priced) = (Guid.NewGuid(), Guid.NewGuid());
        app.Probe.Items[free] = new FakeItem("A-00700", "Ohne Preis", "Stk", "standard", null, null);
        app.Probe.Items[priced] = new FakeItem("A-00701", "Mit Preis", "Stk", "standard", 15m, null);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with { Lines = [] }));
        using var client = app.ClientAs(admin);
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&new=item";
        var empty = await PageAsync(client, url);
        var fields = EditorForms.FormOf(empty, "line-form");
        fields["Line.ItemId"] = free.ToString("D");

        var (status, answer) = await client.PostForJsonAsync(url, fields, url + "&handler=Item");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, answer.GetProperty("line").GetProperty("unitPrice").ValueKind);
        Assert.False(string.IsNullOrEmpty(answer.GetProperty("priceMissing").GetString()));

        var drawn = EditorForms.FormOf(await PostAsync(client, url, fields, url + "&handler=Item"), "line-form");
        Assert.Equal(string.Empty, drawn["Line.UnitPrice"]);
        using (var saved = await client.PostFormAsync(url, drawn, url + "&handler=Save"))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }

        // a price typed as 0 is a price
        drawn["Line.UnitPrice"] = "0";
        using (var zero = await client.PostFormAsync(url, drawn, url + "&handler=Save"))
        {
            Assert.Equal(HttpStatusCode.Redirect, zero.StatusCode);
        }

        // an item with a price whose field was cleared is not stored at 0
        var second = await PageAsync(client, url);
        fields = EditorForms.FormOf(second, "line-form");
        fields["Line.ItemId"] = priced.ToString("D");
        var withPrice = EditorForms.FormOf(await PostAsync(client, url, fields, url + "&handler=Item"), "line-form");
        withPrice["Line.UnitPrice"] = string.Empty;
        using var cleared = await client.PostFormAsync(url, withPrice, url + "&handler=Save");
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Single((await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Lines);
    }

    [DatabaseFact]
    public async Task The_price_mode_with_a_line_whose_item_is_gone_answers_the_page()
    {
        // V-05-logic-6: 404 and the form was gone
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var gone = new DocumentLineInput { ItemId = Guid.NewGuid(), ItemNumber = "A-9", Name = "Weg", Quantity = 1m, UnitPrice = 15m, RateClass = "standard" };
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with { Lines = [gone] }));
        using var client = app.ClientAs(admin);
        var fields = EditorForms.FormOf(await PageAsync(client, Edit + "?id=" + draft.Id));
        using var response = await client.PostFormAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=PriceMode&to=Gross");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal("Gross", EditorForms.FormOf(html)["Input.PriceMode"]);
        Assert.Contains("15,00\u00a0\u20ac", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.Contains("Pr\u00fcf 1 Position: Sie beh\u00e4lt ihren Preis.", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task After_saving_or_moving_a_line_the_focus_is_on_it()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup()));
        using var client = app.ClientAs(admin);

        // a new line: the focus is in its first field (the item)
        Assert.Matches("name=\"Line\\.ItemId\"[^>]*autofocus|autofocus[^>]*name=\"Line\\.ItemId\"", await PageAsync(client, EditorForms.LinePage + "?id=" + draft.Id + "&new=item"));

        // back from a line or after moving it: the link of the line has the focus
        var moved = draft.Lines[2].Id;
        var raw = await PageAsync(client, Edit + "?id=" + draft.Id);
        using var response = await client.PostFormAsync(Edit + "?id=" + draft.Id, EditorForms.FormOf(raw), EditorForms.ActionOf(raw, "line=" + moved + "&to=1"));
        var location = response.Headers.Location!.ToString();
        Assert.Contains("focus=" + moved, location, StringComparison.Ordinal);
        var page = await PageAsync(client, location.Split('#')[0]);
        Assert.Matches("formaction=\"[^\"]*line=" + moved + "\"[^>]*autofocus", page);
    }

    [DatabaseFact]
    public async Task The_e_mail_for_invoices_is_typed_in_the_head_and_stored()
    {
        // V-08 asks for it before an e-invoice is issued: the head shows it (empty: the e-mail of the contact), also with the module contacts
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (dealer, _, _) = Dealer();
        using var client = app.ClientAs(admin);
        var page = await PageAsync(client, Edit + "?contact=" + dealer);
        Assert.Matches("type=\"email\"[^>]*name=\"Input\\.Contact\\.InvoiceEmail\"|name=\"Input\\.Contact\\.InvoiceEmail\"[^>]*type=\"email\"", page);
        var fields = EditorForms.FormOf(page);
        Assert.Equal(fields["Input.Contact.Email"], fields["Input.Contact.InvoiceEmail"]);

        fields["Input.Contact.InvoiceEmail"] = "rechnung@haendler.example";
        using var saved = await client.PostFormAsync(Edit, fields, Edit + "?handler=Save");
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var stored = await app.DocsAsync(admin, d => d.GetAsync(EditorForms.IdOf(saved)));
        Assert.Equal("rechnung@haendler.example", stored!.Contact!.InvoiceEmail);
    }

    [DatabaseFact]
    public async Task Choosing_the_contact_again_takes_over_its_changed_e_mail_for_invoices()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (dealer, _, _) = Dealer();
        app.Probe.Contacts[dealer] = app.Probe.Contacts[dealer] with { InvoiceEmail = "alt@haendler.example" };
        using var client = app.ClientAs(admin);
        var first = EditorForms.FormOf(await PageAsync(client, Edit + "?contact=" + dealer));
        Assert.Equal("alt@haendler.example", first["Input.Contact.InvoiceEmail"]);
        using var created = await client.PostFormAsync(Edit, first, Edit + "?handler=Save");
        var id = EditorForms.IdOf(created);

        // the contact changes its address; choosing it again (its button without the script) takes the new one, the rest stays
        app.Probe.Contacts[dealer] = app.Probe.Contacts[dealer] with { InvoiceEmail = "buchhaltung@haendler.example" };
        var raw = await PageAsync(client, Edit + "?id=" + id);
        var fields = EditorForms.FormOf(raw);
        fields["Input.Subject"] = "Bleibt";
        var drawn = EditorForms.FormOf(await PostAsync(client, Edit + "?id=" + id, fields, EditorForms.ActionOf(raw, "handler=Contact&again=true")));
        Assert.Equal(("buchhaltung@haendler.example", "Bleibt"), (drawn["Input.Contact.InvoiceEmail"], drawn["Input.Subject"]));
        using var saved = await client.PostFormAsync(Edit + "?id=" + id, drawn, Edit + "?handler=Save");
        Assert.Equal("buchhaltung@haendler.example", (await app.DocsAsync(admin, d => d.GetAsync(id)))!.Contact!.InvoiceEmail);
    }

    [DatabaseFact]
    public async Task An_incomplete_xrechnung_stays_in_the_form_with_every_finding()
    {
        // V-08: issuing an XRechnung without Leitweg-ID is refused; the text stands at the field of the head, the rest in the list, nothing is issued
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with { EInvoiceFormat = EInvoiceFormat.XRechnung }));
        using var client = app.ClientAs(admin);
        var page = await PageAsync(client, Edit + "?id=" + draft.Id);
        Assert.Equal("XRechnung", EditorForms.FormOf(page)["Input.EInvoiceFormat"]);
        using var response = await client.PostFormAsync(Edit + "?id=" + draft.Id, EditorForms.FormOf(page), EditorForms.ActionOf(page, "action=issue"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        var html = WebUtility.HtmlDecode(raw);
        Assert.Matches("id=\"Input_BuyerReference-error\"[^>]*>Trag im Beleg die Leitweg-ID des Kunden ein\\.", html);
        Assert.Equal(DocumentPhase.Draft, (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Phase);

        // a format without Leitweg-ID hides its field; the stored one stays (the form drawn after the refusal has the saved revision)
        var fields = EditorForms.FormOf(raw);
        (fields["Input.BuyerReference"], fields["Input.EInvoiceFormat"]) = ("04011000-12345-67", "XRechnung");
        using (await client.PostFormAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=Save"))
        {
        }

        fields = EditorForms.FormOf(await PageAsync(client, Edit + "?id=" + draft.Id));
        fields["Input.EInvoiceFormat"] = "Zugferd";
        fields.Remove("Input.BuyerReference"); // hidden by the script: it posts nothing
        using (await client.PostFormAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=Save"))
        {
        }

        var stored = await app.DocsAsync(admin, d => d.GetAsync(draft.Id));
        Assert.Equal((EInvoiceFormat.Zugferd, "04011000-12345-67"), (stored!.EInvoiceFormat, stored.BuyerReference));
    }

    /// <summary>A dealer with 30 days: main address, default billing "Kontorweg 1", default shipping in Bremen, Jana (main) and Tom.</summary>
    private (Guid Contact, Guid Tom, ContactAddressRef Main) Dealer()
    {
        var id = Guid.NewGuid();
        var main = new ContactAddressRef(null, null, "H\u00e4ndler Nord", null, "Marktplatz 5", "20095", "Hamburg", "DE", true);
        var billing = new ContactAddressRef(Guid.NewGuid(), AddressKind.Billing, "Buchhaltung", null, "Kontorweg 1", "20095", "Hamburg", "DE", true);
        var shipping = new ContactAddressRef(Guid.NewGuid(), AddressKind.Shipping, "Lager S\u00fcd", null, "Hafenstra\u00dfe 4", "28197", "Bremen", "DE", true);
        var jana = new ContactPersonRef(Guid.NewGuid(), "Jana Wolf", "Einkauf", null, "wolf@haendler.example", null, true);
        var tom = new ContactPersonRef(Guid.NewGuid(), "Tom Berg", "Technik", null, "berg@haendler.example", null, false);
        app.Probe.Contacts[id] = new ContactSnapshot(id, "K-10001", "H\u00e4ndler Nord", "GmbH", null, "info@haendler.example", "de", true, null, null, null, null, 30, null, "haendler", billing, shipping);
        app.Probe.Addresses[id] = [main, billing, shipping];
        app.Probe.Persons[id] = [jana, tom];
        return (id, tom.AppId, main);
    }

    private static async Task<string> PageAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(new Uri(url, UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<string> PostAsync(HttpClient client, string pageUrl, IDictionary<string, string> fields, string postUrl)
    {
        using var response = await client.PostFormAsync(pageUrl, fields, postUrl);
        Assert.True(response.StatusCode == HttpStatusCode.OK, postUrl + " answered " + (int)response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }
}
