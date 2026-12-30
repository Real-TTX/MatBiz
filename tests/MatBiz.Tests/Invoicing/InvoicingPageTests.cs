using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Invoicing;

/// <summary>The pages of invoices and credit notes, posted as a browser without the script does.</summary>
[Collection(InvoicingCollection.Name)]
public sealed class InvoicingPageTests(InvoicingFactory app)
{
    private const string List = "/invoicing/Invoices";

    [DatabaseFact]
    public async Task The_list_shows_what_is_open_and_the_counts_of_its_views()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        Assert.Contains("Nichts offen", await client.AssertPageAsync(List), StringComparison.Ordinal);

        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin), Line("Montage", 1m, 100m)) with { DocumentDate = Today.AddDays(-30) };
        var overdue = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input)));
        var open = await app.InvoiceAsync(admin);
        var draft = await app.DraftAsync(admin);

        var page = WebUtility.HtmlDecode(await client.AssertPageAsync(List)).Replace('\u00a0', ' ');
        Assert.Contains("2 offen \u00fcber 357,00 \u20ac \u00b7 davon 1 \u00fcberf\u00e4llig \u00fcber 119,00 \u20ac", page, StringComparison.Ordinal);
        Assert.Contains($"{List}/Details?id={open.Id}", page, StringComparison.Ordinal);
        Assert.Contains($"{List}/Edit?id={draft.Id}", page, StringComparison.Ordinal);
        Assert.Contains("mat-badge--error", page, StringComparison.Ordinal);

        page = await client.AssertPageAsync(List + "?status=overdue&sort=due&dir=asc&view=all");
        Assert.Contains(overdue.Number!, page, StringComparison.Ordinal);
        Assert.DoesNotContain(open.Number!, page, StringComparison.Ordinal);
        Assert.Matches("is-active\"[^>]*status=overdue|status=overdue[^>]*is-active", page);

        // the address of the credit notes is this list
        using var notes = await client.GetAsync(new Uri("/invoicing/CreditNotes", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, notes.StatusCode);
        Assert.Contains("kind=creditNote", notes.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_copy_of_a_cancelled_invoice_says_that_it_bills_nothing_of_its_order()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 2m, 100m));
        var invoice = await app.IssueAsync(admin, await app.PartAsync(admin, order));
        await app.CancelAsync(admin, invoice.Id);

        // the order is open again, so whoever copies the invoice would bill it twice
        Assert.Equal(2m, Assert.Single(await app.DocsAsync(admin, d => d.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice))).Open);
        var page = await client.AssertPageAsync(List + "/Edit?copyOf=" + invoice.Id);
        Assert.Contains("data-doc-copy-note", page, StringComparison.Ordinal);
        Assert.Contains($"ist nicht mit Auftrag {order.Number} verkn\u00fcpft", WebUtility.HtmlDecode(page), StringComparison.Ordinal);

        // whoever may not read the order hears it without its number
        using var clerk = app.ClientAs(TestActors.Person(admin.CompanyId!.Value, InvoicingModule.Read, InvoicingModule.Write, "contacts.read"));
        page = WebUtility.HtmlDecode(await clerk.AssertPageAsync(List + "/Edit?copyOf=" + invoice.Id));
        Assert.Contains("ist nicht mit den Belegen verkn\u00fcpft, aus denen das Original entstand", page, StringComparison.Ordinal);
        Assert.DoesNotContain(order.Number!, page, StringComparison.Ordinal);

        // one that was typed has nothing to say
        var typed = await app.InvoiceAsync(admin);
        Assert.DoesNotContain("data-doc-copy-note", await client.AssertPageAsync(List + "/Edit?copyOf=" + typed.Id), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_view_shows_what_is_open_and_starts_a_credit_note()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var draft = await app.DraftAsync(admin, Line("Lautsprecher", 2m, 100m), Line("Montage", 1m, 85m));
        var page = await client.AssertPageAsync(List + "/Details?id=" + draft.Id);
        Assert.DoesNotContain("data-invoice-panel", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-invoice-credit", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-doc-xml", page, StringComparison.Ordinal);

        var invoice = await app.IssueAsync(admin, draft);
        var address = List + "/Details?id=" + invoice.Id;
        page = await client.AssertPageAsync(address);
        foreach (var part in new[] { "data-invoice-panel", "data-invoice-credit", "data-doc-xml", "data-doc-paper", "data-action=\"cancel\"", "data-invoice-einvoice" })
        {
            Assert.Contains(part, page, StringComparison.Ordinal);
        }

        Assert.Contains("ZUGFeRD", page, StringComparison.Ordinal);
        Assert.Contains("339,15", page, StringComparison.Ordinal);

        // "Gutschrift": a draft over everything still open, opened in its editor
        using var made = await client.PostFormAsync(address, new Dictionary<string, string>(), address + "&handler=Credit");
        Assert.Equal(HttpStatusCode.Redirect, made.StatusCode);
        Assert.StartsWith("/invoicing/CreditNotes/Edit?id=", made.Headers.Location!.ToString(), StringComparison.Ordinal);
        var credit = await app.GetAsync(admin, EditorForms.IdOf(made));
        Assert.Equal((DocumentKind.Correction, invoice.Id, -339.15m), (credit.Kind, credit.CounterOfId!.Value, credit.Totals.Gross));
        await client.AssertPageAsync(made.Headers.Location.ToString());

        // a second press opens the draft that waits
        using var again = await client.PostFormAsync(address, new Dictionary<string, string>(), address + "&handler=Credit");
        Assert.Equal((HttpStatusCode.Redirect, credit.Id), (again.StatusCode, EditorForms.IdOf(again)));
        Assert.Single(await app.CreditNotesAsync(admin, invoice.Id));

        // of several the newest
        var second = await app.InvoiceAsync(admin, Line("Lautsprecher", 2m, 100m));
        await app.CreditAsync(admin, second, 1m);
        var newest = await app.CreditAsync(admin, second, 1m);
        var address2 = List + "/Details?id=" + second.Id;
        using var third = await client.PostFormAsync(address2, new Dictionary<string, string>(), address2 + "&handler=Credit");
        Assert.Equal((HttpStatusCode.Redirect, newest.Id), (third.StatusCode, EditorForms.IdOf(third)));

        // nothing left is said when it is so: a page that still shows an invoice cancelled meanwhile
        var gone = await app.InvoiceAsync(admin);
        await app.CancelAsync(admin, gone.Id);
        var address3 = List + "/Details?id=" + gone.Id;
        using var none = await client.PostFormAsync(address3, new Dictionary<string, string>(), address3 + "&handler=Credit");
        Assert.Equal(HttpStatusCode.OK, none.StatusCode);
        Assert.Contains("nichts mehr gutzuschreiben", WebUtility.HtmlDecode(await none.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Cancelling_on_the_page_needs_a_reason_and_shows_the_credit_note()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var invoice = await app.InvoiceAsync(admin);
        var address = List + "/Details?id=" + invoice.Id;
        using (var refused = await client.PostFormAsync(address, new Dictionary<string, string> { ["action"] = InvoiceActions.Cancel }, address + "&handler=Action"))
        {
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        }

        Assert.Equal(InvoiceStates.Issued, (await app.GetAsync(admin, invoice.Id)).State);
        using var done = await client.PostFormAsync(address, new Dictionary<string, string> { ["action"] = InvoiceActions.Cancel, ["reason"] = "Falscher Kunde" }, address + "&handler=Action");
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        var page = await client.AssertPageAsync(address);
        Assert.Contains("data-doc-state=\"cancelled\"", page, StringComparison.Ordinal);
        Assert.Contains("GS-2026-0001", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-invoice-credit", page, StringComparison.Ordinal);

        // the credit note is called what it is and offers nothing to change (sending it changes nothing, V-11)
        var credit = Assert.Single(await app.CreditNotesAsync(admin, invoice.Id));
        page = await client.AssertPageAsync("/invoicing/CreditNotes/Details?id=" + credit.Id);
        Assert.Contains("Stornorechnung GS-2026-0001", page, StringComparison.Ordinal);
        Assert.DoesNotContain("handler=Action", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-doc-copy", page, StringComparison.Ordinal);

        // it takes back and asks for nothing: neither terms nor a day
        Assert.DoesNotContain("data-doc-term", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<dt>F\u00e4llig", page, StringComparison.Ordinal);

        // "Rechnungen" above it leads to the list with all of them, also from the editor of a draft and its line
        AssertCrumb(page);
        var draft = await app.CreditAsync(admin, await app.InvoiceAsync(admin), 1m);
        AssertCrumb(await client.AssertPageAsync("/invoicing/CreditNotes/Edit?id=" + draft.Id));
        AssertCrumb(await client.AssertPageAsync($"/invoicing/CreditNotes/Line?id={draft.Id}&line={draft.Lines[0].Id}"));

        static void AssertCrumb(string html)
        {
            Assert.Matches("href=\"/invoicing/Invoices\"[^>]*>\\s*Rechnungen\\s*</a>", html);
            Assert.DoesNotContain("href=\"/invoicing/CreditNotes\"", html, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task There_is_no_page_for_a_credit_note_without_its_invoice()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        using var response = await client.GetAsync(new Uri("/invoicing/CreditNotes/Edit", UriKind.Relative));
        Assert.Equal((HttpStatusCode.Redirect, List), (response.StatusCode, response.Headers.Location?.ToString()));

        // nor does an invoice open under the address of a credit note
        var invoice = await app.InvoiceAsync(admin);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, "/invoicing/CreditNotes/Details?id=" + invoice.Id));
    }

    [DatabaseFact]
    public async Task The_pages_ask_for_their_rights()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        var address = List + "/Details?id=" + invoice.Id;
        using (var nobody = app.ClientAs(TestActors.Person(company, "contacts.read")))
        {
            foreach (var path in new[] { List, address, List + "/Edit", "/invoicing/CreditNotes", "/invoicing/Contact?id=" + invoice.ContactId })
            {
                Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(nobody, path));
            }
        }

        // writing without issuing: no cancellation, no credit note, also not by a post
        using (var writer = app.ClientAs(TestActors.Person(company, InvoicingModule.Read, InvoicingModule.Write)))
        {
            var page = await writer.AssertPageAsync(address);
            Assert.DoesNotContain("handler=Action", page, StringComparison.Ordinal);
            Assert.DoesNotContain("data-invoice-credit", page, StringComparison.Ordinal);
            using var refused = await writer.PostFormAsync(address, new Dictionary<string, string>(), address + "&handler=Credit");
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var stranger = app.ClientAs(TestActors.Admin(await app.CompanyAsync()));
        foreach (var path in new[] { address, "/invoicing/Contact?id=" + invoice.ContactId })
        {
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(stranger, path));
        }

        Assert.Empty(await app.CreditNotesAsync(admin, invoice.Id));
    }

    [DatabaseFact]
    public async Task The_tab_of_the_contact_lists_its_invoices()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var invoice = await app.InvoiceAsync(admin);
        var other = await app.InvoiceAsync(admin);
        var page = await client.AssertPageAsync("/invoicing/Contact?id=" + invoice.ContactId);
        Assert.Contains(invoice.Number!, page, StringComparison.Ordinal);
        Assert.DoesNotContain(other.Number!, page, StringComparison.Ordinal);
        Assert.Contains("/invoicing/Invoices/Edit?contact=" + invoice.ContactId, page, StringComparison.Ordinal);
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string address)
    {
        using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
        return response.StatusCode;
    }
}
