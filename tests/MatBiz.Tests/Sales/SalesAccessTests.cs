using System.Net;
using System.Net.Http.Json;
using MatBiz.Contacts;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Sales;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Sales;
using MatBiz.Tests.Client;
using MatBiz.Tests.Contacts;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Sales;

/// <summary>Who may do what with quotes and orders: the rights of each type, another company, the module switched off, an old revision.</summary>
[Collection(SalesCollection.Name)]
public sealed class SalesAccessTests(SalesFactory app)
{
    private const string Quotes = SalesFactory.Api + "quotes";

    private const string Orders = SalesFactory.Api + "orders";

    [DatabaseFact]
    public async Task The_saved_views_leave_out_the_lists_the_person_may_not_read()
    {
        var company = await app.CompanyAsync();
        var (quotes, orders) = (DocumentLists.ListId(SalesDocuments.Quote), DocumentLists.ListId(SalesDocuments.Order));
        var before = TestActors.Person(company, ContactsModule.Read, SalesModule.QuotesRead);
        Task<SavedViewDto> SaveAsync(string list, string name) => app.AsAsync(before, sp => sp.GetRequiredService<SavedViewService>().SaveAsync(new SavedViewInput(null, list, name)));
        var customers = await SaveAsync(ContactService.ListId, "Meine Kunden");
        var mine = await SaveAsync(quotes, "Meine Angebote");
        using (var reader = app.ClientAs(before))
        {
            Assert.Contains("Meine Angebote", await reader.AssertPageAsync("/Views"), StringComparison.Ordinal);
        }

        // the same person after the right to read quotes was taken away: their other views are still there
        using (var client = app.ClientAs(before with { Rights = new HashSet<string> { ContactsModule.Read } }))
        {
            foreach (var address in new[] { "/Views", "/Views?list=" + ContactService.ListId, "/Views?list=" + quotes })
            {
                var page = await client.AssertPageAsync(address);
                Assert.Contains("Meine Kunden", page, StringComparison.Ordinal);
                Assert.DoesNotContain("Meine Angebote", page, StringComparison.Ordinal);
            }

            Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "/Views/Edit?id=" + customers.Id));
            foreach (var address in new[] { "/Views/Edit?list=" + quotes, "/Views/Edit?list=" + orders, "/Views/Edit?id=" + mine.Id })
            {
                Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(client, address));
            }

            // the API knows a view by its person alone and describes no list
            Assert.Equal(2, (await client.GetJsonAsync<List<SavedViewDto>>("/api/apps/v1/views")).Count);
        }

        // each type for its own right
        using var clerk = app.ClientAs(TestActors.Person(company, SalesModule.OrdersRead));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(clerk, "/Views"));
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.NotFound), (await StatusAsync(clerk, "/Views/Edit?list=" + orders), await StatusAsync(clerk, "/Views/Edit?list=" + quotes)));

        static async Task<HttpStatusCode> StatusAsync(HttpClient client, string address)
        {
            using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
            return response.StatusCode;
        }
    }

    [DatabaseFact]
    public async Task Each_right_opens_its_own_type_and_nothing_else()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var quote = await app.QuoteAsync(admin);
        var order = await app.OrderAsync(admin);
        var input = DocumentInputs.From(quote);

        // reading quotes shows no order, writes nothing and sends nothing
        using (var reader = app.ClientAs(TestActors.Person(company, SalesModule.QuotesRead)))
        {
            Assert.Equal(quote.Id, (await reader.GetJsonAsync<DocumentDto>($"{Quotes}/{quote.Id}")).Id);
            foreach (var address in new[] { Orders, $"{Orders}/{order.Id}", $"{Orders}/{order.Id}/chain", $"{Orders}/{order.Id}/pdf" })
            {
                using var refused = await reader.GetAsync(new Uri(address, UriKind.Relative));
                await refused.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            }

            // also not through the address of the other type
            using (var crossed = await reader.GetAsync(new Uri($"{Quotes}/{order.Id}", UriKind.Relative)))
            {
                await crossed.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            }

            await ForbiddenAsync(reader.PostJsonAsync(Quotes, input));
            await ForbiddenAsync(reader.PostJsonAsync($"{Quotes}/{quote.Id}/actions/send", new DocumentActionInput(quote.Revision)));
            await ForbiddenAsync(reader.PostJsonAsync($"{Quotes}/{quote.Id}/order", new { }));
            await ForbiddenAsync(reader.DeleteJsonAsync($"{Quotes}/{quote.Id}", new DocumentActionInput(quote.Revision)));
        }

        // who may read both finds each at its own address only
        using (var both = app.ClientAs(TestActors.Person(company, SalesModule.QuotesRead, SalesModule.OrdersRead)))
        using (var crossed = await both.GetAsync(new Uri($"{Quotes}/{order.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, crossed.StatusCode);
        }

        // writing without issuing: a draft, but it is not sent and no order is confirmed
        using (var writer = app.ClientAs(TestActors.Person(company, SalesModule.QuotesRead, SalesModule.QuotesWrite, SalesModule.OrdersRead, SalesModule.OrdersWrite)))
        {
            using (var made = await writer.PostJsonAsync(Quotes, input with { Id = null }))
            {
                Assert.Equal(HttpStatusCode.Created, made.StatusCode);
            }

            await ForbiddenAsync(writer.PostJsonAsync($"{Quotes}/{quote.Id}/actions/send", new DocumentActionInput(quote.Revision)));
            await ForbiddenAsync(writer.PostJsonAsync($"{Orders}/{order.Id}/actions/confirm", new DocumentActionInput(order.Revision)));
            Assert.DoesNotContain((await writer.GetJsonAsync<DocumentDto>($"{Orders}/{order.Id}")).Actions, a => a.Action == OrderActions.Confirm);
        }

        // nobody's rights: nothing
        using (var nobody = app.ClientAs(TestActors.Person(company)))
        {
            foreach (var address in new[] { Quotes, Orders })
            {
                using var refused = await nobody.GetAsync(new Uri(address, UriKind.Relative));
                await refused.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
            }
        }

        Assert.Equal(("draft", "open"), ((await app.DocsAsync(admin, d => d.GetAsync(quote.Id)))!.State, (await app.DocsAsync(admin, d => d.GetAsync(order.Id)))!.State));
    }

    [DatabaseFact]
    public async Task Who_may_not_write_quotes_makes_an_order_from_an_accepted_one_only()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var clerk = TestActors.Person(company, SalesModule.QuotesRead, SalesModule.OrdersRead, SalesModule.OrdersWrite);
        var quote = await app.SentQuoteAsync(admin);

        // accepting is part of it, and it needs the right to write quotes: refused, and the quote stays as it was
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() => app.SalesAsync(clerk, s => s.ToOrderAsync(quote.Id)))).Code);
        Assert.Equal((quote.State, quote.Revision), await StateAsync(admin, quote.Id));
        Assert.Equal(0, (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(SalesDocuments.Order)))).Total);

        await app.ActAsync(admin, quote, QuoteActions.Accept);
        Assert.Equal("open", (await app.SalesAsync(clerk, s => s.ToOrderAsync(quote.Id))).State);

        // without reading the quote there is no order from it either
        var blind = TestActors.Person(company, SalesModule.OrdersRead, SalesModule.OrdersWrite);
        var other = await app.ActAsync(admin, await app.SentQuoteAsync(admin), QuoteActions.Accept);
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() => app.SalesAsync(blind, s => s.ToOrderAsync(other.Id)))).Code);
    }

    [DatabaseFact]
    public async Task Another_company_sees_and_changes_nothing()
    {
        var admin = TestActors.Admin(await app.CompanyAsync("Eigene"));
        var stranger = TestActors.Admin(await app.CompanyAsync("Fremde"));
        var quote = await app.SentQuoteAsync(admin);
        var order = await app.OrderAsync(admin);
        using var client = app.ClientAs(stranger);
        foreach (var address in new[] { $"{Quotes}/{quote.Id}", $"{Orders}/{order.Id}", $"{Quotes}/{quote.Id}/chain", $"{Quotes}/{quote.Id}/pdf" })
        {
            using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        foreach (var (address, body) in new (string, object)[]
        {
            ($"{Quotes}/{quote.Id}/order", new { }),
            ($"{Quotes}/{quote.Id}/actions/accept", new DocumentActionInput(quote.Revision)),
            ($"{Orders}/from", new SuccessorInput(SalesDocuments.Order, [quote.Id])),
        })
        {
            using var response = await client.PostJsonAsync(address, body);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        Assert.Equal((0, 0), ((await client.GetJsonAsync<DocumentPage>(Quotes)).Total, (await client.GetJsonAsync<DocumentPage>(Orders)).Total));
        Assert.Equal(0, (await app.SalesAsync(stranger, s => s.OpenQuotesAsync())).Count);
        Assert.Equal((quote.State, quote.Revision), await StateAsync(admin, quote.Id));

        // each company counts its own numbers
        Assert.Equal("AN-2026-0001", (await app.QuoteAsync(stranger)).Number);
    }

    [DatabaseFact]
    public async Task Switched_off_the_module_answers_nothing_and_keeps_its_documents()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var quote = await app.SentQuoteAsync(admin);
        using var client = app.ClientAs(admin);
        await app.WhileOffAsync(company, async () =>
        {
            foreach (var address in new[] { Quotes, $"{Quotes}/{quote.Id}", Orders })
            {
                using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
                await response.ProblemAsync(HttpStatusCode.NotFound, "module_off");
            }

            using var order = await client.PostJsonAsync($"{Quotes}/{quote.Id}/order", new { });
            await order.ProblemAsync(HttpStatusCode.NotFound, "module_off");
        });
        Assert.Equal((quote.State, quote.Revision), await StateAsync(admin, quote.Id));
    }

    [DatabaseFact]
    public async Task An_old_revision_is_a_conflict_and_changes_nothing()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var quote = await app.QuoteAsync(admin);
        var newer = await app.DocsAsync(admin, d => d.UpdateAsync(quote.Id, DocumentInputs.From(quote) with { Subject = "Neuer" }, quote.Revision));
        using (var stale = await client.PutAsJsonAsync($"{Quotes}/{quote.Id}", DocumentInputs.From(quote) with { Subject = "\u00c4lter", Revision = quote.Revision }, PageKit.Json))
        {
            await stale.ProblemAsync(HttpStatusCode.Conflict, "conflict");
        }

        using (var stale = await client.PostJsonAsync($"{Quotes}/{quote.Id}/actions/send", new DocumentActionInput(quote.Revision)))
        {
            await stale.ProblemAsync(HttpStatusCode.Conflict, "conflict");
        }

        var stored = (await app.DocsAsync(admin, d => d.GetAsync(quote.Id)))!;
        Assert.Equal(("Neuer", "draft", newer.Revision), (stored.Subject, stored.State, stored.Revision));
    }

    [DatabaseFact]
    public async Task Get_changes_names_the_document_for_whoever_may_read_it()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var start = await client.GetJsonAsync<ChangesDto>(ClientKit.Api + "changes");
        var quote = await app.SentQuoteAsync(admin);

        var since = ClientKit.Api + "changes?since=" + Uri.EscapeDataString(start.Cursor);
        var change = Assert.Single((await client.GetJsonAsync<ChangesDto>(since)).Changes, c => c.Id == quote.Id);
        Assert.Equal(quote.Revision, change.Revision);
        Assert.Equal((DocumentRecord.Type, false), (change.Type, change.Deleted));

        // the stream names it, the content comes from its own address: somebody who only reads orders gets nothing of it
        Assert.Null(change.Record);
        using var orders = app.ClientAs(TestActors.Person(company, SalesModule.OrdersRead));
        Assert.DoesNotContain((await orders.GetJsonAsync<ChangesDto>(since)).Changes, c => c.Id == quote.Id && c.Record is not null);
        await ForbiddenAsync(orders.GetAsync(new Uri($"{Quotes}/{quote.Id}", UriKind.Relative)));
    }

    private async Task<(string State, long Revision)> StateAsync(BizActor actor, Guid id)
    {
        var document = (await app.DocsAsync(actor, d => d.GetAsync(id)))!;
        return (document.State, document.Revision);
    }

    private static async Task ForbiddenAsync(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
    }
}
