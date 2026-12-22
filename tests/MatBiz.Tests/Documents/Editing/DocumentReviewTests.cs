using System.Diagnostics;
using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using MatBiz.Web.Documents;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace MatBiz.Tests.Documents.Editing;

/// <summary>The findings of the second review of V-05 (22.12.2026) on the pages: each test names its finding.</summary>
[Collection(EditorCollection.Name)]
public sealed class DocumentReviewTests(EditorFactory app, ITestOutputHelper output)
{
    private const string Edit = EditorForms.Edit;

    [DatabaseFact]
    public async Task Opening_a_line_saves_the_head_first()
    {
        // V-05-pages-15: the title of a line was a link; the discount typed in the head and a switch to gross were lost
        var (admin, client, draft) = await DraftAsync();
        var raw = await RawAsync(client, Edit + "?id=" + draft.Id);
        var fields = EditorForms.FormOf(raw);
        (fields["Input.DiscountKind"], fields["Input.Discount"]) = ("percent", "5");
        using (var opened = await client.PostFormAsync(Edit + "?id=" + draft.Id, fields, EditorForms.ActionOf(raw, "handler=OpenLine&line=" + draft.Lines[0].Id)))
        {
            Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
            Assert.Contains(EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[0].Id, opened.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal(5m, (await StoredAsync(admin, draft.Id)).DiscountPercent);

        // a switch to gross is saved before the line opens too
        raw = await RawAsync(client, Edit + "?id=" + draft.Id);
        var gross = await PostAsync(client, Edit + "?id=" + draft.Id, EditorForms.FormOf(raw), Edit + "?handler=PriceMode&to=Gross");
        using (await client.PostFormAsync(Edit + "?id=" + draft.Id, EditorForms.FormOf(gross), EditorForms.ActionOf(gross, "handler=OpenLine&line=" + draft.Lines[0].Id)))
        {
        }

        Assert.Equal(PriceMode.Gross, (await StoredAsync(admin, draft.Id)).PriceMode);
    }

    [DatabaseFact]
    public async Task A_line_page_saved_without_a_change_changes_nothing()
    {
        // V-05-kernel-2, -pages-19, -pages-21: items off, an extension off, keys the page does not draw, a text with a description, many places
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var item = Guid.NewGuid();
        app.Probe.Items[item] = new FakeItem("A-00142", "Lautsprecher", "Stk", "standard", 15m, null);
        var data = new Dictionary<string, JsonElement>
        {
            ["vtest.serial"] = JsonSerializer.SerializeToElement(new { serial = "SN-1", lot = "L7" }),
            ["other.data"] = JsonSerializer.SerializeToElement(new { x = 1 }),
        };
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with
        {
            Lines =
            [
                new DocumentLineInput { ItemId = item, ItemNumber = "A-00142", Name = "Lautsprecher", Description = "weiss", Quantity = 2.12345m, UnitPrice = 1.123456m, DiscountPercent = 2.125m, RateClass = "standard", Extensions = data },
                new DocumentLineInput { Kind = DocumentLineKind.Text, Name = "Ein Text", Description = "Ein Absatz darunter." },
            ],
        }));
        string Snapshot(DocumentDto d) => JsonSerializer.Serialize(d.Lines.Select(l => new { l.ItemId, l.ItemNumber, l.Name, l.Description, Quantity = N(l.Quantity), UnitPrice = N(l.UnitPrice), DiscountPercent = N(l.DiscountPercent), Extensions = l.Extensions.OrderBy(e => e.Key, StringComparer.Ordinal).ToList() }));
        static string N(decimal value) => value.ToString("0.############################", System.Globalization.CultureInfo.InvariantCulture);
        var before = Snapshot(draft);

        using var client = app.ClientAs(admin);
        app.Probe.ItemsOff = true;
        app.Probe.ContactsOff = true;
        try
        {
            await app.WhileOffAsync(company, EditorTestModule.ModuleKey, async () =>
            {
                foreach (var line in draft.Lines)
                {
                    var url = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + line.Id;
                    var html = await RawAsync(client, url);
                    using var saved = await client.PostFormAsync(url, EditorForms.FormOf(html, "line-form"), EditorForms.ActionEnding(html, "handler=Save"));
                    Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
                }
            });
        }
        finally
        {
            (app.Probe.ItemsOff, app.Probe.ContactsOff) = (false, false);
        }

        Assert.Equal(before, Snapshot(await StoredAsync(admin, draft.Id)));
    }

    [DatabaseFact]
    public async Task A_corrected_name_without_contacts_reaches_the_address()
    {
        // V-05-pages-13, V-05-kernel-6: the address kept the old name and the person never reached it
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        app.Probe.ContactsOff = true;
        try
        {
            var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with
            {
                Contact = new DocumentPartyDto { Name = "M\u00fcller GmbH", Country = "DE", IsBusiness = true },
                BillingAddress = new DocumentAddressDto { Name = "M\u00fcller GmbH", Street = "Weg 1", PostalCode = "20095", City = "Hamburg", Country = "DE" },
            }));
            using var client = app.ClientAs(admin);
            var fields = EditorForms.FormOf(await RawAsync(client, Edit + "?id=" + draft.Id));
            (fields["Input.Contact.Name"], fields["Input.Contact.ContactPerson"]) = ("Meier GmbH", "Tom Berg");
            using (await client.PostFormAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=Save"))
            {
            }

            var stored = await StoredAsync(admin, draft.Id);
            Assert.Equal(("Meier GmbH", "Tom Berg"), (stored.BillingAddress!.Name, stored.BillingAddress.ContactPerson));
        }
        finally
        {
            app.Probe.ContactsOff = false;
        }
    }

    [DatabaseFact]
    public async Task A_due_date_typed_with_another_term_stays_and_is_issued()
    {
        // V-05-pages-14: the date typed after a new term was dropped without a word, also when issuing
        var (admin, client, draft) = await DraftAsync();
        var thirty = await app.AsAsync(admin, sp => sp.GetRequiredService<Kernel.Documents.IPaymentTerms>().SaveAsync(new PaymentTermInput(null, "30 Tage", 30, 0m, 0, false, null, null), null));
        var raw = await RawAsync(client, Edit + "?id=" + draft.Id);
        var fields = EditorForms.FormOf(raw);
        (fields["Input.PaymentTerm"], fields["Input.DueDate"]) = (thirty.Id.ToString("D"), "2027-01-31");
        using var issued = await client.PostFormAsync(Edit + "?id=" + draft.Id, fields, EditorForms.ActionOf(raw, "action=issue"));
        Assert.Equal(HttpStatusCode.Redirect, issued.StatusCode);
        var stored = await StoredAsync(admin, draft.Id);
        Assert.Equal((DocumentPhase.Issued, new DateOnly(2027, 1, 31)), (stored.Phase, stored.DueDate!.Value));
    }

    [DatabaseFact]
    public async Task Issuing_never_fixes_prices_the_page_did_not_show()
    {
        // V-05-kernel-3: after another contact the switch to gross drew 12,00 gross and the action issued 17,85
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, foil) = Prices();
        var forDealer = await app.EditorAsync(admin, e => e.ApplyContactAsync(SampleModule.DocumentNote, new DocumentInput(), dealer));
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, forDealer with
        {
            Lines = [new DocumentLineInput { ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 12m, RateClass = "standard" }],
        }));
        using var client = app.ClientAs(admin);
        var fields = EditorForms.FormOf(await RawAsync(client, Edit + "?id=" + draft.Id));
        fields["Input.ContactId"] = walkIn.ToString("D");
        var contact = await PostAsync(client, Edit + "?id=" + draft.Id, fields, Edit + "?handler=Contact");
        var gross = await PostAsync(client, Edit + "?id=" + draft.Id, EditorForms.FormOf(contact), Edit + "?handler=PriceMode&to=Gross");
        Assert.Contains("17,85\u00a0\u20ac", WebUtility.HtmlDecode(gross), StringComparison.Ordinal);
        using (var issued = await client.PostFormAsync(Edit + "?id=" + draft.Id, EditorForms.FormOf(gross), EditorForms.ActionOf(gross, "action=issue")))
        {
            Assert.Equal(HttpStatusCode.Redirect, issued.StatusCode);
        }

        Assert.Equal((DocumentPhase.Issued, 17.85m), ((await StoredAsync(admin, draft.Id)).Phase, (await StoredAsync(admin, draft.Id)).Lines[0].UnitPrice));

        // without the script: another contact posted straight to the action follows the prices, but nothing unseen is issued
        var second = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, forDealer with
        {
            Lines = [new DocumentLineInput { ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 12m, RateClass = "standard" }],
        }));
        var raw = await RawAsync(client, Edit + "?id=" + second.Id);
        var direct = EditorForms.FormOf(raw);
        direct["Input.ContactId"] = walkIn.ToString("D");
        using var refused = await client.PostFormAsync(Edit + "?id=" + second.Id, direct, EditorForms.ActionOf(raw, "action=issue"));
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("Pr\u00fcf die ge\u00e4nderten Werte", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(DocumentPhase.Draft, (await StoredAsync(admin, second.Id)).Phase);
    }

    [DatabaseFact]
    public async Task Only_another_contact_brings_new_terms_and_e_mail_for_invoices()
    {
        // V-05-logic-8 (picker cleared first; due date of the contact before), V-05-kernel-8, V-05-pages-20 (a person or an address took the typed e-mail)
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, _) = Prices();
        app.Probe.Contacts[dealer] = app.Probe.Contacts[dealer] with { PaymentTermDays = 60, InvoiceEmail = "rechnung@haendler.example" };
        var tom = new Contracts.Contacts.ContactPersonRef(Guid.NewGuid(), "Tom Berg", null, null, "berg@haendler.example", null, false);
        var jana = new Contracts.Contacts.ContactPersonRef(Guid.NewGuid(), "Jana Wolf", null, null, "wolf@haendler.example", null, true);
        app.Probe.Persons[dealer] = [jana, tom];
        using var client = app.ClientAs(admin);

        // the picker cleared, then another contact: the company's 14 days, not the 60 of the first
        var fields = EditorForms.FormOf(await RawAsync(client, Edit + "?contact=" + dealer));
        Assert.Equal("60", fields["Input.PaymentTermDays"]);
        fields["Input.ContactId"] = string.Empty;
        var cleared = EditorForms.FormOf(await PostAsync(client, Edit, fields, Edit + "?handler=Contact"));
        cleared["Input.ContactId"] = walkIn.ToString("D");
        Assert.Equal("14", EditorForms.FormOf(await PostAsync(client, Edit, cleared, Edit + "?handler=Contact"))["Input.PaymentTermDays"]);

        // a typed e-mail for invoices stays when only an address or a person is chosen; "again" brings the contact's
        var dealt = EditorForms.FormOf(await RawAsync(client, Edit + "?contact=" + dealer));
        dealt["Input.Contact.InvoiceEmail"] = "projekt@kunde.example";
        dealt["Input.ShippingChoice"] = DocumentEditPage.SameChoice;
        var address = EditorForms.FormOf(await PostAsync(client, Edit, dealt, Edit + "?handler=Contact"));
        Assert.Equal(("projekt@kunde.example", dealt["Input.Contact.Email"]), (address["Input.Contact.InvoiceEmail"], address["Input.Contact.Email"]));
        address["Input.PersonId"] = tom.AppId.ToString("D");
        var person = EditorForms.FormOf(await PostAsync(client, Edit, address, Edit + "?handler=Contact"));
        Assert.Equal(("projekt@kunde.example", "Tom Berg"), (person["Input.Contact.InvoiceEmail"], person["Input.Contact.ContactPerson"]));
        var again = EditorForms.FormOf(await PostAsync(client, Edit, person, Edit + "?handler=Contact&again=true"));
        Assert.Equal("rechnung@haendler.example", again["Input.Contact.InvoiceEmail"]);

        // a stored draft with a due date of its own: another contact with terms of its own drops it
        var walkInFields = EditorForms.FormOf(await RawAsync(client, Edit + "?contact=" + walkIn));
        walkInFields["Input.DueDate"] = "2027-01-31";
        using var saved = await client.PostFormAsync(Edit, walkInFields, Edit + "?handler=Save");
        var id = EditorForms.IdOf(saved);
        Assert.Equal(new DateOnly(2027, 1, 31), (await StoredAsync(admin, id)).DueDate);
        var head = EditorForms.FormOf(await RawAsync(client, Edit + "?id=" + id));
        head["Input.ContactId"] = dealer.ToString("D");
        using (await client.PostFormAsync(Edit + "?id=" + id, EditorForms.FormOf(await PostAsync(client, Edit + "?id=" + id, head, Edit + "?handler=Contact")), Edit + "?handler=Save"))
        {
        }

        var stored = await StoredAsync(admin, id);
        Assert.Equal((60, stored.DocumentDate.AddDays(60)), (stored.PaymentTermDays, stored.DueDate!.Value));
    }

    [DatabaseFact]
    public async Task An_unsaved_copy_keeps_its_lines_and_its_prices_follow()
    {
        // V-05-pages-17, V-05-kernel-4: a copy lost its lines on every post and stored net prices as gross
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, _, foil) = Prices();
        var forWalkIn = await app.EditorAsync(admin, e => e.ApplyContactAsync(SampleModule.DocumentNote, new DocumentInput(), walkIn));
        var original = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, forWalkIn with
        {
            Lines = [new DocumentLineInput { ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 15m, RateClass = "standard" }],
        }));
        using var client = app.ClientAs(admin);
        var url = Edit + "?copyOf=" + original.Id;
        var fields = EditorForms.FormOf(await RawAsync(client, url));
        var (status, answer) = await client.PostForJsonAsync(url, fields, Edit + "?handler=Calculate");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.StartsWith("17,85", answer.GetProperty("totals").GetProperty("gross").GetString(), StringComparison.Ordinal);

        var gross = await PostAsync(client, url, fields, Edit + "?handler=PriceMode&to=Gross");
        Assert.Contains("17,85\u00a0\u20ac", WebUtility.HtmlDecode(gross), StringComparison.Ordinal);
        using var saved = await client.PostFormAsync(url, EditorForms.FormOf(gross), Edit + "?handler=Save");
        var stored = await StoredAsync(admin, EditorForms.IdOf(saved));
        Assert.Equal((PriceMode.Gross, 17.85m), (stored.PriceMode, stored.Lines.Single().UnitPrice));
    }

    [DatabaseFact]
    public async Task A_new_document_posted_twice_is_one_draft()
    {
        // a double click without the script made two drafts
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var fields = EditorForms.FormOf(await RawAsync(client, Edit));
        fields["Input.Subject"] = "Einmal";
        using var first = await client.PostFormAsync(Edit, fields, Edit + "?handler=Save");
        using var second = await client.PostFormAsync(Edit, fields, Edit + "?handler=Save");
        Assert.Equal(EditorForms.IdOf(first), EditorForms.IdOf(second));
        Assert.Equal(1, (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(SampleModule.DocumentNote)))).Total);
    }

    [DatabaseFact]
    public async Task A_day_without_a_tax_rate_keeps_the_form_and_the_line_page_opens()
    {
        // V-05-kernel-7: a date before 2021 in a gross draft ended in a 500, and the page of the line did not open
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, _, foil) = Prices();
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, new DocumentInput
        {
            ContactId = walkIn,
            Contact = new DocumentPartyDto { Name = "Kunde", Country = "DE" },
            BillingAddress = new DocumentAddressDto { Name = "Kunde", City = "Hamburg", Country = "DE" },
            PriceMode = PriceMode.Gross,
            Lines = [new DocumentLineInput { ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 17.85m, RateClass = "standard" }],
        }));
        using var client = app.ClientAs(admin);
        var fields = EditorForms.FormOf(await RawAsync(client, Edit + "?id=" + draft.Id));
        (fields["Input.DocumentDate"], fields["Input.Subject"]) = ("2020-12-01", "Getippt");
        var (status, _) = await client.PostForJsonAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=Calculate");
        Assert.NotEqual(HttpStatusCode.InternalServerError, status);
        using (var saved = await client.PostFormAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=Save"))
        {
            Assert.NotEqual(HttpStatusCode.InternalServerError, saved.StatusCode);
        }

        Assert.Equal("Getippt", (await StoredAsync(admin, draft.Id)).Subject);
        await RawAsync(client, EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[0].Id);

        // and back to a day with a rate
        var again = EditorForms.FormOf(await RawAsync(client, Edit + "?id=" + draft.Id));
        again["Input.DocumentDate"] = "2026-12-01";
        using var back = await client.PostFormAsync(Edit + "?id=" + draft.Id, again, Edit + "?handler=Save");
        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
    }

    [DatabaseFact]
    public async Task Without_the_script_a_typed_item_number_is_taken_or_refused()
    {
        // V-05-pages-22: a typed number was ignored on saving and the line had no item and price 0
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var item = Guid.NewGuid();
        app.Probe.Items[item] = new FakeItem("KAB-" + item.ToString("N")[..6], "Kabel", "m", "standard", 15m, null);
        var (_, client, draft) = await DraftAsync(admin);
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&new=item";
        var html = await RawAsync(client, url);
        var fields = EditorForms.FormOf(html, "line-form");
        fields["Line.ItemId"] = app.Probe.Items[item].Number;
        using (var saved = await client.PostFormAsync(url, fields, EditorForms.ActionEnding(html, "handler=Save")))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var line = (await StoredAsync(admin, draft.Id)).Lines.Last();
        Assert.Equal((item, "Kabel", 15m), (line.ItemId!.Value, line.Name, line.UnitPrice));

        fields["Line.ItemId"] = "GIBT-ES-NICHT";
        using var refused = await client.PostFormAsync(url, fields, EditorForms.ActionEnding(html, "handler=Save"));
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("Diesen Artikel gibt es nicht.", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_emptied_quantity_is_no_1()
    {
        // V-05-pages-10 (rest): an emptied quantity was stored as 1
        var (admin, client, draft) = await DraftAsync();
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[0].Id;
        var html = await RawAsync(client, url);
        var fields = EditorForms.FormOf(html, "line-form");
        fields["Line.Quantity"] = string.Empty;
        using var response = await client.PostFormAsync(url, fields, EditorForms.ActionEnding(html, "handler=Save"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(draft.Lines[0].Quantity, (await StoredAsync(admin, draft.Id)).Lines[0].Quantity);
    }

    [DatabaseFact]
    public async Task An_error_of_an_extension_field_has_the_key_of_its_span()
    {
        // V-05-pages-23: the script built the id with "_" for the brackets too and so never found the span of such a field
        var (_, client, draft) = await DraftAsync();
        var url = EditorForms.LinePage + "?id=" + draft.Id + "&line=" + draft.Lines[0].Id;
        var html = await RawAsync(client, url);
        var fields = EditorForms.FormOf(html, "line-form");
        fields["Line.Ext[vtest.serial.serial]"] = "bad";
        var (status, answer) = await client.PostForJsonAsync(url, fields, url + "&handler=Calculate");
        Assert.Equal(HttpStatusCode.OK, status);
        var key = answer.GetProperty("errors").EnumerateObject().Select(p => p.Name).Single(n => n.Contains("Ext[", StringComparison.Ordinal));
        Assert.Contains("id=\"" + key.Replace('.', '_') + "-error\"", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Prices_of_300_lines_follow_another_contact_in_time()
    {
        // the reviewers' point: with an unsaved change every Calculate asks up to two prices per line one after the other
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, foil) = Prices();
        var forWalkIn = await app.EditorAsync(admin, e => e.ApplyContactAsync(SampleModule.DocumentNote, new DocumentInput(), walkIn));
        var line = new DocumentLineInput { ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 15m, RateClass = "standard" };
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, forWalkIn with { Lines = [.. Enumerable.Repeat(line, 300)] }));
        using var client = app.ClientAs(admin);
        var fields = EditorForms.FormOf(await RawAsync(client, Edit + "?id=" + draft.Id));
        fields["Input.ContactId"] = dealer.ToString("D");
        await client.PostForJsonAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=Calculate");
        var watch = Stopwatch.StartNew();
        var (status, answer) = await client.PostForJsonAsync(Edit + "?id=" + draft.Id, fields, Edit + "?handler=Calculate");
        watch.Stop();
        output.WriteLine($"Calculate with 300 lines and another contact: {watch.ElapsedMilliseconds} ms (fake reader of items)");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("300 Preise folgen Kontakt und Datum.", answer.GetProperty("notice").GetString());
    }

    private async Task<(Kernel.Hosting.BizActor Admin, HttpClient Client, DocumentDto Draft)> DraftAsync(Kernel.Hosting.BizActor? actor = null)
    {
        var admin = actor ?? TestActors.Admin(await app.CompanyAsync());
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup()));
        return (admin, app.ClientAs(admin), draft);
    }

    private (Guid WalkIn, Guid Dealer, Guid Foil) Prices()
    {
        var (walkIn, dealer, foil) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var address = new Contracts.Contacts.ContactAddressRef(null, null, "Lager", null, "Weg 1", "20095", "Hamburg", "DE", true);
        app.Probe.Contacts[walkIn] = new Contracts.Contacts.ContactSnapshot(walkIn, "K-1", "Kunde K-1", null, null, null, null, true, null, null, null, null, null, null, null, address, address);
        app.Probe.Contacts[dealer] = new Contracts.Contacts.ContactSnapshot(dealer, "K-3", "Kunde K-3", null, null, null, null, true, null, null, null, null, null, null, "haendler", address, address);
        app.Probe.Items[foil] = new FakeItem("A-00500", "Stretchfolie", "Rolle", "standard", 15m, 9m, (10m, 13m, null), (1m, 12m, "haendler"));
        return (walkIn, dealer, foil);
    }

    private async Task<DocumentDto> StoredAsync(Kernel.Hosting.BizActor admin, Guid id) => (await app.DocsAsync(admin, d => d.GetAsync(id)))!;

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
