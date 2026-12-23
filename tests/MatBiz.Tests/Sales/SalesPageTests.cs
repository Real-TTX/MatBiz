using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Sales;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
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
        page = await refused.Content.ReadAsStringAsync();
        Assert.Contains("data-doc-state=\"confirmed\"", page, StringComparison.Ordinal);
        Assert.Matches(ReasonMissing, page);
    }

    [DatabaseFact]
    public async Task An_open_order_is_cancelled_in_its_editor_and_the_reason_stays_typed()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var order = await app.OrderAsync(admin);
        var edit = "/sales/Orders/Edit?id=" + order.Id;
        var cancel = edit + "&handler=Action&action=" + OrderActions.Cancel;
        var html = await RawAsync(client, edit);
        Assert.Matches("id=\"reason-cancel\"[^>]*required|required[^>]*id=\"reason-cancel\"", html);

        // without a reason: said at the field
        html = await PostAsync(EditorForms.FormOf(html));
        Assert.Matches(ReasonMissing, html);

        // a number in the head that cannot be read, or somebody who was faster: the reason is not typed twice
        var form = EditorForms.FormOf(html);
        form["reason"] = "Kunde hat abgesagt";
        form["Input.DiscountKind"] = "percent";
        form["Input.Discount"] = "abc";
        Assert.Equal("Kunde hat abgesagt", EditorForms.FormOf(await PostAsync(form)).GetValueOrDefault("reason"));
        form = EditorForms.FormOf(await RawAsync(client, edit));
        form["reason"] = "Kunde hat abgesagt";
        var now = (await app.DocsAsync(admin, d => d.GetAsync(order.Id)))!;
        await app.DocsAsync(admin, d => d.UpdateAsync(order.Id, DocumentInputs.From(now) with { Subject = "Schneller" }, now.Revision));
        html = await PostAsync(form);
        Assert.Contains("inzwischen ge\u00e4ndert", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        form = EditorForms.FormOf(html);
        Assert.Equal("Kunde hat abgesagt", form.GetValueOrDefault("reason"));
        Assert.Equal("open", (await app.DocsAsync(admin, d => d.GetAsync(order.Id)))!.State);

        using var done = await client.PostFormAsync(edit, form, cancel);
        Assert.Equal("/sales/Orders/Details?id=" + order.Id, done.Headers.Location?.ToString());
        var cancelled = (await app.DocsAsync(admin, d => d.GetAsync(order.Id)))!;
        Assert.Equal(("cancelled", "Kunde hat abgesagt"), (cancelled.State, cancelled.StateReason));

        // a reason typed and then "Auftrag bestätigen" pressed: confirmed, without a reason
        var other = await app.OrderAsync(admin);
        var otherEdit = "/sales/Orders/Edit?id=" + other.Id;
        form = EditorForms.FormOf(await RawAsync(client, otherEdit));
        form["reason"] = "Kunde springt ab";
        using var confirmed = await client.PostFormAsync(otherEdit, form, otherEdit + "&handler=Action&action=" + OrderActions.Confirm);
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        var stored = (await app.DocsAsync(admin, d => d.GetAsync(other.Id)))!;
        Assert.Equal(("confirmed", null), (stored.State, stored.StateReason));

        async Task<string> PostAsync(Dictionary<string, string> fields)
        {
            using var response = await client.PostFormAsync(edit, fields, cancel);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }
    }

    [DatabaseFact]
    public async Task A_quote_sent_in_another_window_opens_its_view_and_says_that_nothing_was_saved()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var draft = await app.QuoteAsync(admin);
        var edit = "/sales/Quotes/Edit?id=" + draft.Id;
        var linePage = $"/sales/Quotes/Line?id={draft.Id}&line={draft.Lines[0].Id}";
        var form = EditorForms.FormOf(await RawAsync(client, edit));
        form["Input.Subject"] = "Zu sp\u00e4t";
        var line = EditorForms.FormOf(await RawAsync(client, linePage), "line-form");
        line["Line.Quantity"] = "99";
        var sent = await app.ActAsync(admin, draft, QuoteActions.Send);

        var view = "/sales/Quotes/Details?id=" + draft.Id;
        foreach (var (fields, address) in new[]
        {
            (form, edit + "&handler=Save"), (form, edit + "&handler=Action&action=" + QuoteActions.Accept), (form, edit + "&handler=AddLine&kind=item"), (form, edit + "&handler=Delete"),
            (line, linePage + "&handler=Save"), (line, linePage + "&handler=Delete"),
        })
        {
            using var response = await client.PostFormAsync("/sales/Quotes/Edit", fields, address);
            Assert.Equal((HttpStatusCode.Redirect, view), (response.StatusCode, response.Headers.Location?.ToString()));
            Assert.Contains("deine \u00c4nderung wurde nicht gespeichert", await client.AssertPageAsync(view), StringComparison.Ordinal);
        }

        // said once, and nothing was stored; a link to the editor leads to the view without a word
        using var opened = await client.GetAsync(new Uri(linePage, UriKind.Relative));
        Assert.Equal(view, opened.Headers.Location?.ToString());
        Assert.DoesNotContain("nicht gespeichert", await client.AssertPageAsync(view), StringComparison.Ordinal);
        var stored = (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!;
        Assert.Equal(("sent", sent.Revision, sent.Subject, 2m), (stored.State, stored.Revision, stored.Subject, stored.Lines[0].Quantity));
    }

    [DatabaseFact]
    public async Task A_post_that_waits_while_the_quote_is_sent_opens_its_view_too()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        foreach (var (page, handler) in new[] { ("Edit", "Save"), ("Edit", "Action&action=" + QuoteActions.Send), ("Edit", "Delete"), ("Line", "Save"), ("Line", "Delete") })
        {
            var draft = await app.QuoteAsync(admin);
            var isLine = page == "Line";
            var address = $"/sales/Quotes/{page}?id={draft.Id}" + (isLine ? "&line=" + draft.Lines[0].Id : string.Empty);
            var form = EditorForms.FormOf(await RawAsync(client, address), isLine ? "line-form" : "doc-form");
            form[isLine ? "Line.Quantity" : "Input.Subject"] = "99";

            // another connection holds the row; the one who sends waits for it, then the post, which has read a draft
            var (sent, response) = await app.AsAsync(admin, async sp =>
            {
                var db = sp.GetRequiredService<KernelDbContext>();
                await using var holding = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"kernel\".\"Document\" WHERE \"AppId\" = {draft.Id} FOR UPDATE");
                var sending = app.ActAsync(admin, draft, QuoteActions.Send);
                await WaitingAsync(db, 1, sending);
                var posting = client.PostFormAsync("/sales/Quotes/Edit", form, address + "&handler=" + handler);
                await WaitingAsync(db, 2, posting);
                await holding.RollbackAsync();
                return (await sending, await posting);
            });
            using (response)
            {
                var view = "/sales/Quotes/Details?id=" + draft.Id;
                Assert.Equal((page, handler, HttpStatusCode.Redirect, view), (page, handler, response.StatusCode, response.Headers.Location?.ToString()));
                Assert.Contains("deine \u00c4nderung wurde nicht gespeichert", await client.AssertPageAsync(view), StringComparison.Ordinal);
                var stored = (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!;
                Assert.Equal(("sent", sent.Revision, draft.Subject, 2m), (stored.State, stored.Revision, stored.Subject, stored.Lines.Single().Quantity));
            }
        }
    }

    /// <summary>Until <paramref name="count"/> connections to the database of the tests wait for a lock, <paramref name="last"/> being the last of them.</summary>
    private static async Task WaitingAsync(KernelDbContext db, int count, Task last)
    {
        for (var round = 0; round < 600; round++)
        {
            Assert.False(last.IsCompleted, "The call went through without waiting.");

            // inside a transaction the list of the connections stays as it was first read, without the ones opened since
            await db.Database.ExecuteSqlRawAsync("SELECT pg_stat_clear_snapshot()");
            if (await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND cardinality(pg_blocking_pids(pid)) > 0").SingleAsync() >= count)
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.Fail("Nobody waits, and the call does not end.");
    }

    [DatabaseFact]
    public async Task The_page_of_a_line_names_a_quote_only_to_somebody_who_may_read_it()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.ItemAsync(admin, "A-00100", "Subwoofer", 100m);
        var quote = await app.SentQuoteAsync(admin, SalesFactory.Line(item, 2m) with { UnitPrice = 90m });
        var order = await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id));
        var address = $"/sales/Orders/Line?id={order.Id}&line={order.Lines[0].Id}";
        const string Hint = "aus dem Vorg\u00e4nger";
        foreach (var (actor, named) in new[] { (admin, true), (TestActors.Person(company, SalesModule.OrdersRead, SalesModule.OrdersWrite), false) })
        {
            using var client = app.ClientAs(actor);
            var html = await RawAsync(client, address);
            Assert.Equal(named, WebUtility.HtmlDecode(html).Contains(Hint, StringComparison.Ordinal));
            var form = EditorForms.FormOf(html, "line-form");
            form["Line.Quantity"] = "1";
            var (status, answer) = await client.PostForJsonAsync(address, form, address + "&handler=Calculate");
            Assert.Equal((HttpStatusCode.OK, "90,00"), (status, answer.GetProperty("unitPrice").GetString()));
            Assert.Equal((named ? Hint : null, named ? Hint : string.Empty), (answer.GetProperty("priceHint").GetString(), answer.GetProperty("priceSource").GetString()));
        }
    }

    /// <summary>The message at the field of the reason of a cancellation.</summary>
    private const string ReasonMissing = "id=\"reason-cancel-error\"[^>]*>Gib einen Grund an\\.";

    private static async Task<string> RawAsync(HttpClient client, string page)
    {
        using var response = await client.GetAsync(new Uri(page, UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string page)
    {
        using var response = await client.GetAsync(new Uri(page, UriKind.Relative));
        return response.StatusCode;
    }
}
