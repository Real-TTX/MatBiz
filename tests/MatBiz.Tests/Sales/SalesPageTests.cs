using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Sales;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Sales;

/// <summary>The pages of quotes and orders, posted as a browser without the script does.</summary>
[Collection(SalesCollection.Name)]
public sealed class SalesPageTests(SalesFactory app)
{
    [DatabaseFact]
    public async Task The_view_of_a_sent_quote_makes_the_order_and_opens_it()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var draft = await app.QuoteAsync(admin);

        // a draft offers to send it, not yet to take it over
        var page = await client.AssertPageAsync("/sales/Quotes/Details?id=" + draft.Id);
        Assert.Contains("data-action=\"send\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-successor", page, StringComparison.Ordinal);

        var quote = await app.ActAsync(admin, draft, QuoteActions.Send);
        var address = "/sales/Quotes/Details?id=" + quote.Id;
        page = await client.AssertPageAsync(address);
        Assert.Contains("data-successor=\"sales.order\"", page, StringComparison.Ordinal);
        Assert.Contains("Als Auftrag \u00fcbernehmen", page, StringComparison.Ordinal);

        using var made = await client.PostFormAsync(address, new Dictionary<string, string> { ["target"] = SalesDocuments.Order }, address + "&handler=ToOrder");
        Assert.Equal(HttpStatusCode.Redirect, made.StatusCode);
        Assert.StartsWith("/sales/Orders/Edit?id=", made.Headers.Location!.ToString(), StringComparison.Ordinal);
        var order = (await app.DocsAsync(admin, d => d.GetAsync(EditorForms.IdOf(made))))!;
        Assert.Equal((quote.Totals.Gross, "open"), (order.Totals.Gross, order.State));
        Assert.Contains("AU-2026-0001", await client.AssertPageAsync(made.Headers.Location.ToString()), StringComparison.Ordinal);

        // the quote is accepted, names its order and offers it no more; the click of a second window says why
        page = await client.AssertPageAsync(address);
        Assert.Contains("data-doc-state=\"accepted\"", page, StringComparison.Ordinal);
        Assert.Contains("AU-2026-0001", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-successor", page, StringComparison.Ordinal);
        using var again = await client.PostFormAsync(address, new Dictionary<string, string> { ["target"] = SalesDocuments.Order }, address + "&handler=ToOrder");
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Contains("steht schon in einem Auftrag", WebUtility.HtmlDecode(await again.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(1, (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(SalesDocuments.Order)))).Total);
    }

    [DatabaseFact]
    public async Task The_pages_ask_for_the_rights_of_their_type()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var quote = await app.SentQuoteAsync(admin);
        var order = await app.OrderAsync(admin);
        var view = "/sales/Quotes/Details?id=" + quote.Id;

        using (var orders = app.ClientAs(TestActors.Person(company, SalesModule.OrdersRead)))
        {
            foreach (var page in new[] { "/sales/Quotes", "/sales/Quotes/Edit", view, "/sales/Orders/Edit", "/sales/Orders/Edit?id=" + order.Id, "/sales/Orders/Line?id=" + order.Id + "&new=item" })
            {
                Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(orders, page));
            }

            // the view of an order is open to them, without a way to change it; the other type stays out
            var shown = await orders.AssertPageAsync("/sales/Orders/Details?id=" + order.Id);
            Assert.DoesNotContain("data-action=", shown, StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(orders, "/sales/Orders/Details?id=" + quote.Id));
        }

        // who may read both finds each on its own page only
        using (var both = app.ClientAs(TestActors.Person(company, SalesModule.QuotesRead, SalesModule.OrdersRead)))
        {
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(both, "/sales/Orders/Details?id=" + quote.Id));
        }

        // reading and making orders, but not writing quotes: a quote that is only sent offers no order, and the post is refused
        using (var clerk = app.ClientAs(TestActors.Person(company, SalesModule.QuotesRead, SalesModule.OrdersRead, SalesModule.OrdersWrite)))
        {
            var shown = await clerk.AssertPageAsync(view);
            Assert.DoesNotContain("data-successor", shown, StringComparison.Ordinal);
            Assert.DoesNotContain("data-doc-copy", shown, StringComparison.Ordinal);
            using var refused = await clerk.PostFormAsync(view, new Dictionary<string, string> { ["target"] = SalesDocuments.Order }, view + "&handler=ToOrder");
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        // another company finds neither
        using var stranger = app.ClientAs(TestActors.Admin(await app.CompanyAsync()));
        foreach (var page in new[] { view, "/sales/Orders/Edit?id=" + order.Id, "/sales/Contact?id=" + quote.ContactId })
        {
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(stranger, page));
        }

        Assert.Equal("sent", (await app.DocsAsync(admin, d => d.GetAsync(quote.Id)))!.State);
    }

    [DatabaseFact]
    public async Task The_tab_of_the_contact_lists_what_the_person_may_read()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var quote = await app.SentQuoteAsync(admin);
        await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id));
        var address = "/sales/Contact?id=" + quote.ContactId;

        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync(address);
        Assert.Contains("AN-2026-0001", page, StringComparison.Ordinal);
        Assert.Contains("AU-2026-0001", page, StringComparison.Ordinal);
        Assert.Contains("/sales/Quotes/Edit?contact=" + quote.ContactId, page, StringComparison.Ordinal);

        using (var reader = app.ClientAs(TestActors.Person(company, "contacts.read", SalesModule.OrdersRead)))
        {
            page = await reader.AssertPageAsync(address);
            Assert.DoesNotContain("AN-2026-0001", page, StringComparison.Ordinal);
            Assert.Contains("AU-2026-0001", page, StringComparison.Ordinal);
            Assert.DoesNotContain("data-doc-new", page, StringComparison.Ordinal);
        }

        using var nobody = app.ClientAs(TestActors.Person(company, "contacts.read"));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(nobody, address));
    }

    [DatabaseFact]
    public async Task A_new_quote_for_a_contact_knows_the_contact_and_the_settings()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var customer = await app.CustomerAsync(admin);
        using var client = app.ClientAs(admin);
        using var response = await client.GetAsync(new Uri("/sales/Quotes/Edit?contact=" + customer.Id, UriKind.Relative));
        var html = await response.Content.ReadAsStringAsync();
        var form = EditorForms.FormOf(html);
        Assert.Equal(("Elbchaussee 211", "2026-06-15", "2026-07-15"), (form["Input.Billing.Street"], form["Input.DocumentDate"], form["Input.ValidUntil"]));

        // a quote has no day of supply and nothing to pay; an order has the day the customer wants it instead
        Assert.False(form.ContainsKey("Input.SupplyDate") || form.ContainsKey("Input.DueDate"));
        using var saved = await client.PostFormAsync("/sales/Quotes/Edit", form, "/sales/Quotes/Edit?handler=Save");
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var stored = (await app.DocsAsync(admin, d => d.GetAsync(EditorForms.IdOf(saved))))!;
        Assert.Equal((SalesDocuments.Quote, customer.Id, new DateOnly(2026, 7, 15)), (stored.TypeId, stored.ContactId, stored.ValidUntil));

        using var order = await client.GetAsync(new Uri("/sales/Orders/Edit", UriKind.Relative));
        var orderForm = EditorForms.FormOf(await order.Content.ReadAsStringAsync());
        Assert.False(orderForm.ContainsKey("Input.ValidUntil") || orderForm.ContainsKey("Input.SupplyDate") || orderForm.ContainsKey("Input.DueDate"));
        Assert.Contains(orderForm.Keys, k => k.Contains(SalesDocuments.DeliveryDate, StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task A_copy_is_a_new_quote_and_says_where_it_comes_from()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var quote = await app.SentQuoteAsync(admin, SalesFactory.Line("Lautsprecher", 2m, 100m, 5m), SalesFactory.TextLine("Hinweis"));
        using var client = app.ClientAs(admin);
        Assert.Contains("copyOf=" + quote.Id, await client.AssertPageAsync("/sales/Quotes/Details?id=" + quote.Id), StringComparison.Ordinal);

        var start = "/sales/Quotes/Edit?copyOf=" + quote.Id;
        using var response = await client.GetAsync(new Uri(start, UriKind.Relative));
        var form = EditorForms.FormOf(await response.Content.ReadAsStringAsync());
        using var saved = await client.PostFormAsync(start, form, "/sales/Quotes/Edit?handler=Save");
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var copy = (await app.DocsAsync(admin, d => d.GetAsync(EditorForms.IdOf(saved))))!;
        Assert.Equal(("AN-2026-0002", DocumentPhase.Draft, "draft"), (copy.Number, copy.Phase, copy.State));
        Assert.Equal(quote.Totals.Gross, copy.Totals.Gross);
        Assert.Equal(quote.Lines.Select(l => (l.Name, l.Quantity, l.UnitPrice, l.DiscountPercent)), copy.Lines.Select(l => (l.Name, l.Quantity, l.UnitPrice, l.DiscountPercent)));

        // no successor of the quote: it stays open in full, and the history of the copy names it
        Assert.Empty((await app.DocsAsync(admin, d => d.ChainAsync(quote.Id))).Successors);
        var history = await app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(DocumentRecord.Type, copy.Id)));
        Assert.Contains(history.Items, e => e.Action == "copied" && e.Summary is { } text && text.Contains(quote.Number!, StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task The_reason_of_a_rejection_is_offered_and_the_one_of_a_cancellation_is_needed()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var quote = await app.SentQuoteAsync(admin);
        var page = await client.AssertPageAsync("/sales/Quotes/Details?id=" + quote.Id);
        Assert.Contains("id=\"reason-reject\"", page, StringComparison.Ordinal);
        Assert.DoesNotMatch("id=\"reason-reject\"[^>]*\\srequired", page);

        var address = "/sales/Orders/Details?id=" + (await app.ActAsync(admin, await app.OrderAsync(admin), OrderActions.Confirm)).Id;
        page = await client.AssertPageAsync(address);
        Assert.Matches("id=\"reason-cancel\"[^>]*required|required[^>]*id=\"reason-cancel\"", page);
        using var refused = await client.PostFormAsync(address, new Dictionary<string, string> { ["action"] = OrderActions.Cancel }, address + "&handler=Action");
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("data-doc-state=\"confirmed\"", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string page)
    {
        using var response = await client.GetAsync(new Uri(page, UriKind.Relative));
        return response.StatusCode;
    }
}
