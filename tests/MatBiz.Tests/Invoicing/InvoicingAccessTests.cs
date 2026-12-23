using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Sales;
using MatBiz.Tests.Client;
using MatBiz.Tests.Contacts;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Invoicing;

/// <summary>The API of the module: who may do what, another company, the module switched off, old revisions and repeated requests, the list of both types.</summary>
[Collection(InvoicingCollection.Name)]
public sealed class InvoicingAccessTests(InvoicingFactory app)
{
    private const string Invoices = Api + "invoices";

    private const string CreditNotes = Api + "credit-notes";

    [DatabaseFact]
    public async Task Writing_is_not_issuing_and_reading_is_neither()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DraftAsync(admin);
        var invoice = await app.InvoiceAsync(admin);
        var credit = await app.CreditAsync(admin, await app.InvoiceAsync(admin), 1m);

        using (var writer = app.ClientAs(TestActors.Person(company, InvoicingModule.Read, InvoicingModule.Write)))
        {
            using (var made = await writer.PostJsonAsync(Invoices, DocumentInputs.From(draft) with { Id = null }))
            {
                Assert.Equal(HttpStatusCode.Created, made.StatusCode);
            }

            await ForbiddenAsync(writer.PostJsonAsync($"{Invoices}/{draft.Id}/actions/issue", new DocumentActionInput(draft.Revision)));
            await ForbiddenAsync(writer.PostJsonAsync($"{CreditNotes}/{credit.Id}/actions/issue", new DocumentActionInput(credit.Revision)));
            await ForbiddenAsync(writer.PostJsonAsync($"{Invoices}/{invoice.Id}/actions/cancel", new DocumentActionInput(invoice.Revision, "x")));
            await ForbiddenAsync(writer.PostJsonAsync($"{Invoices}/{invoice.Id}/counter", new CounterInput([new CounterLineInput(invoice.Lines[0].Id, 1m)])));
            Assert.Empty((await writer.GetJsonAsync<DocumentDto>($"{Invoices}/{invoice.Id}")).Actions);
        }

        using (var reader = app.ClientAs(TestActors.Person(company, InvoicingModule.Read)))
        {
            Assert.Equal(238m, (await reader.GetJsonAsync<InvoiceBalanceDto>($"{Invoices}/{invoice.Id}/balance")).Open);
            await ForbiddenAsync(reader.PostJsonAsync(Invoices, DocumentInputs.From(draft) with { Id = null }));
            await ForbiddenAsync(reader.DeleteJsonAsync($"{Invoices}/{draft.Id}", new DocumentActionInput(draft.Revision)));
        }

        using var nobody = app.ClientAs(TestActors.Person(company));
        foreach (var address in new[] { Invoices, Invoices + "/summary", $"{Invoices}/{invoice.Id}", $"{Invoices}/{invoice.Id}/balance", $"{Invoices}/{invoice.Id}/pdf", CreditNotes })
        {
            await ForbiddenAsync(nobody.GetAsync(new Uri(address, UriKind.Relative)));
        }

        Assert.Equal((InvoiceStates.Draft, InvoiceStates.Issued), ((await app.GetAsync(admin, draft.Id)).State, (await app.GetAsync(admin, invoice.Id)).State));
    }

    [DatabaseFact]
    public async Task Who_may_not_read_orders_makes_no_invoice_from_one_and_does_not_see_it()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 4m, 100m));
        var invoice = await app.IssueAsync(admin, await app.PartAsync(admin, order, 1m));

        string[] own = [InvoicingModule.Read, InvoicingModule.Write, InvoicingModule.Issue];
        using (var blind = app.ClientAs(TestActors.Person(company, own)))
        {
            await ForbiddenAsync(blind.PostJsonAsync(Invoices + "/from", new SuccessorInput(InvoicingDocuments.Invoice, [order.Id])));
            Assert.Empty((await blind.GetJsonAsync<DocumentChainDto>($"{Invoices}/{invoice.Id}/chain")).Predecessors);
        }

        // reading orders is enough to bill them
        using var clerk = app.ClientAs(TestActors.Person(company, [.. own, SalesModule.OrdersRead]));
        var made = await clerk.PostJsonAsync<SuccessorInput, DocumentDto>(Invoices + "/from", new SuccessorInput(InvoicingDocuments.Invoice, [order.Id]));
        Assert.Equal((3m, InvoicingDocuments.Invoice), (made.Lines[0].Quantity, made.TypeId));
        Assert.Equal(order.Id, Assert.Single((await clerk.GetJsonAsync<DocumentChainDto>($"{Invoices}/{made.Id}/chain")).Predecessors).Id);
    }

    [DatabaseFact]
    public async Task Another_company_sees_and_changes_nothing()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var stranger = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 1m, 100m));
        var invoice = await app.InvoiceAsync(admin);
        using var client = app.ClientAs(stranger);
        foreach (var address in new[] { $"{Invoices}/{invoice.Id}", $"{Invoices}/{invoice.Id}/balance", $"{Invoices}/{invoice.Id}/chain", $"{Invoices}/{invoice.Id}/pdf", $"{Invoices}/{invoice.Id}/xml" })
        {
            using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        foreach (var (address, body) in new (string, object)[]
        {
            ($"{Invoices}/{invoice.Id}/actions/cancel", new DocumentActionInput(invoice.Revision, "x")),
            ($"{Invoices}/{invoice.Id}/counter", new CounterInput()),
            (Invoices + "/from", new SuccessorInput(InvoicingDocuments.Invoice, [order.Id])),
        })
        {
            using var response = await client.PostJsonAsync(address, body);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        Assert.Equal(0, (await client.GetJsonAsync<PageResult<InvoiceListItem>>(Invoices)).Total);
        Assert.Equal((0, 0), ((await client.GetJsonAsync<InvoiceSummaryDto>(Invoices + "/summary")).All, (await client.GetJsonAsync<InvoiceSummaryDto>(Invoices + "/summary")).Open));
        Assert.Equal((invoice.State, invoice.Revision), ((await app.GetAsync(admin, invoice.Id)).State, (await app.GetAsync(admin, invoice.Id)).Revision));

        // each company counts its own numbers
        Assert.Equal("RE-2026-0001", (await app.InvoiceAsync(stranger)).Number);
    }

    [DatabaseFact]
    public async Task Switched_off_the_module_answers_nothing_and_keeps_its_documents()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        using var client = app.ClientAs(admin);
        await app.WhileOffAsync(company, ModuleIds.Invoicing, async () =>
        {
            foreach (var address in new[] { Invoices, Invoices + "/summary", $"{Invoices}/{invoice.Id}", $"{Invoices}/{invoice.Id}/balance", CreditNotes })
            {
                using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
                await response.ProblemAsync(HttpStatusCode.NotFound, "module_off");
            }
        });
        Assert.Equal((invoice.State, invoice.Revision), ((await app.GetAsync(admin, invoice.Id)).State, (await app.GetAsync(admin, invoice.Id)).Revision));

        // without orders: the way from one answers that the module is off, everything else works
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 1m, 100m));
        await app.WhileOffAsync(company, ModuleIds.Sales, async () =>
        {
            using var from = await client.PostJsonAsync(Invoices + "/from", new SuccessorInput(InvoicingDocuments.Invoice, [order.Id]));
            await from.ProblemAsync(HttpStatusCode.NotFound, "module_off");
            Assert.Equal(1, (await client.GetJsonAsync<PageResult<InvoiceListItem>>(Invoices)).Total);
        });
    }

    [DatabaseFact]
    public async Task An_old_revision_is_a_conflict_that_shows_the_state_of_now()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var draft = await app.DraftAsync(admin);
        var newer = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Subject = "Neuer" }, draft.Revision));
        using (var stale = await client.PutAsJsonAsync($"{Invoices}/{draft.Id}", DocumentInputs.From(draft) with { Subject = "Aelter", Revision = draft.Revision }, PageKit.Json))
        {
            var problem = await stale.ProblemAsync(HttpStatusCode.Conflict, "conflict");
            Assert.Contains("Neuer", problem.GetRawText(), StringComparison.Ordinal);
        }

        using (var stale = await client.PostJsonAsync($"{Invoices}/{draft.Id}/actions/issue", new DocumentActionInput(draft.Revision)))
        {
            await stale.ProblemAsync(HttpStatusCode.Conflict, "conflict");
        }

        Assert.Equal(("Neuer", InvoiceStates.Draft, newer.Revision), await StateAsync(admin, draft.Id));

        // a payment that came in meanwhile is a newer state of the invoice too
        var invoice = await app.InvoiceAsync(admin);
        await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(invoice.Id, new BalanceInput(10m, 1)));
        using var cancel = await client.PostJsonAsync($"{Invoices}/{invoice.Id}/actions/cancel", new DocumentActionInput(invoice.Revision, "x"));
        await cancel.ProblemAsync(HttpStatusCode.Conflict, "conflict");
    }

    [DatabaseFact]
    public async Task The_same_request_twice_makes_one_invoice_and_one_credit_note()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin), Line("Montage", 2m, 85m));
        async Task<(HttpStatusCode Status, Guid Id)> PostAsync(string address, object body, string? key)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, UriKind.Relative)) { Content = JsonContent.Create(body, options: PageKit.Json) };
            if (key is not null)
            {
                request.Headers.Add("Idempotency-Key", key);
            }

            using var response = await client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, text);
            return (response.StatusCode, JsonSerializer.Deserialize<DocumentDto>(text, PageKit.Json)!.Id);
        }

        // by the key of the request
        var key = Guid.NewGuid().ToString("N");
        var first = await PostAsync(Invoices, input with { Id = null }, key);
        Assert.Equal(first.Id, (await PostAsync(Invoices, input with { Id = null }, key)).Id);

        // by the id the client chose
        var id = Guid.CreateVersion7();
        Assert.Equal((HttpStatusCode.Created, id), await PostAsync(Invoices, input with { Id = id }, null));
        Assert.Equal((HttpStatusCode.OK, id), await PostAsync(Invoices, input with { Id = id }, null));
        Assert.Equal(2, (await client.GetJsonAsync<PageResult<InvoiceListItem>>(Invoices)).Total);

        // issued twice with the same key: one number
        var draft = await app.GetAsync(admin, id);
        await PostAsync($"{Invoices}/{id}/actions/issue", new DocumentActionInput(draft.Revision), "issue-" + key);
        await PostAsync($"{Invoices}/{id}/actions/issue", new DocumentActionInput(draft.Revision), "issue-" + key);
        Assert.Equal("RE-2026-0001", (await app.GetAsync(admin, id)).Number);

        var credit = new CounterInput([new CounterLineInput(draft.Lines[0].Id, 1m)], Guid.CreateVersion7());
        Assert.Equal((HttpStatusCode.Created, credit.Id!.Value), await PostAsync($"{Invoices}/{id}/counter", credit, null));
        Assert.Equal((HttpStatusCode.OK, credit.Id.Value), await PostAsync($"{Invoices}/{id}/counter", credit, null));
        Assert.Single(await app.CreditNotesAsync(admin, id));
    }

    [DatabaseFact]
    public async Task A_credit_note_is_not_written_by_hand()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var input = await app.InputAsync(admin, InvoicingDocuments.CreditNote, await app.CustomerAsync(admin), Line("Gutschrift", 1m, 10m));
        using var refused = await client.PostJsonAsync(CreditNotes, input);
        await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity, "credit_note_alone");
        Assert.Equal(0, (await client.GetJsonAsync<DocumentPage>(CreditNotes)).Total);

        // the one of an invoice is changed there as every draft
        var invoice = await app.InvoiceAsync(admin);
        var draft = await app.CreditAsync(admin, invoice, 2m);
        var change = DocumentInputs.From(draft) with { Lines = [.. DocumentInputs.From(draft).Lines.Select(l => l with { Quantity = -1m })] };
        using var changed = await client.PutAsJsonAsync($"{CreditNotes}/{draft.Id}", change, PageKit.Json);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(-119m, (await app.GetAsync(admin, draft.Id)).Totals.Gross);
    }

    [DatabaseFact]
    public async Task Get_changes_names_the_invoice()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var start = await client.GetJsonAsync<ChangesDto>(ClientKit.Api + "changes");
        var invoice = await app.InvoiceAsync(admin);
        var change = Assert.Single((await client.GetJsonAsync<ChangesDto>(ClientKit.Api + "changes?since=" + Uri.EscapeDataString(start.Cursor))).Changes, c => c.Id == invoice.Id);
        Assert.Equal((DocumentRecord.Type, invoice.Revision, false), (change.Type, change.Revision, change.Deleted));

        // a payment is a change of the invoice for every client
        await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(invoice.Id, new BalanceInput(238m, 1)));
        change = Assert.Single((await client.GetJsonAsync<ChangesDto>(ClientKit.Api + "changes?since=" + Uri.EscapeDataString(start.Cursor))).Changes, c => c.Id == invoice.Id);
        Assert.True(change.Revision > invoice.Revision);
    }

    [DatabaseFact]
    public async Task One_list_has_both_types_and_the_counts_of_its_views()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        async Task<DocumentDto> OnAsync(DateOnly date, string name, params DocumentLineInput[] lines)
        {
            var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin, c => c with { Name = name }), lines) with { DocumentDate = date };
            return await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input)));
        }

        var draft = await app.DraftAsync(admin);
        var overdue = await OnAsync(Today.AddDays(-30), "Atelier", Line("Montage", 1m, 100m)); // due 14 days ago
        var today = await OnAsync(Today.AddDays(-14), "Bahnhof", Line("Montage", 2m, 100m)); // due today: in time
        var paid = await OnAsync(Today.AddDays(-20), "Chor", Line("Montage", 3m, 100m));
        await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(paid.Id, new BalanceInput(357m, 1)));
        var cancelled = await OnAsync(Today.AddDays(-40), "Dock", Line("Montage", 4m, 100m));
        await app.CancelAsync(admin, cancelled.Id);
        var reversal = Assert.Single(await app.CreditNotesAsync(admin, cancelled.Id));
        var credit = await app.CreditAsync(admin, today, 1m);
        await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(overdue.Id, new BalanceInput(19m, 1, DunningLevel: 2)));

        using var client = app.ClientAs(admin);
        async Task<Guid[]> IdsAsync(string query) => [.. (await client.GetJsonAsync<PageResult<InvoiceListItem>>(Invoices + query)).Items.Select(i => i.Id)];
        Assert.Equal(7, (await IdsAsync(string.Empty)).Length);
        Assert.Equal([overdue.Id, today.Id], await IdsAsync("?status=open&sort=due&dir=asc"));
        Assert.Equal([overdue.Id], await IdsAsync("?status=overdue"));
        Assert.Equal(new[] { draft.Id, credit.Id }.Order(), (await IdsAsync("?status=draft")).Order());
        Assert.Equal([paid.Id], await IdsAsync("?status=paid"));
        Assert.Equal([cancelled.Id], await IdsAsync("?status=cancelled"));
        Assert.Equal([credit.Id], await IdsAsync("?kind=creditNote"));
        Assert.Equal([reversal.Id], await IdsAsync("?kind=cancellation"));
        Assert.Equal(5, (await IdsAsync("?kind=invoice")).Length);
        Assert.Equal([cancelled.Id, reversal.Id], (await IdsAsync("?q=Dock")).OrderBy(i => i == reversal.Id));
        Assert.Equal([paid.Id], await IdsAsync("?contact=" + paid.ContactId));
        Assert.Equal(2, (await client.GetJsonAsync<PageResult<InvoiceListItem>>(Invoices + "?pageSize=2")).Items.Count);

        // a row says what is open of it
        var row = (await client.GetJsonAsync<PageResult<InvoiceListItem>>(Invoices + "?status=overdue")).Items[0];
        Assert.Equal((100m, 19m, true, 2, InvoiceStates.PartiallyPaid), (row.Open, row.Paid, row.Overdue, row.DunningLevel, row.State));

        var summary = await client.GetJsonAsync<InvoiceSummaryDto>(Invoices + "/summary");
        Assert.Equal((7, 2, 1, 2, 1), (summary.All, summary.Open, summary.Overdue, summary.Drafts, summary.Paid));
        Assert.Equal(new InvoiceSumDto("EUR", 2, 338m, 1, 100m), Assert.Single(summary.Sums));

        // the counts are those of the lists behind them
        foreach (var (query, count) in new[] { ("?status=open", summary.Open), ("?status=overdue", summary.Overdue), ("?status=draft", summary.Drafts), ("?status=paid", summary.Paid) })
        {
            var page = await client.GetJsonAsync<PageResult<InvoiceListItem>>(Invoices + query);
            Assert.Equal((count, summary.All), (page.Matching, page.Total));
        }
    }

    private async Task<(string? Subject, string State, long Revision)> StateAsync(BizActor actor, Guid id)
    {
        var document = await app.GetAsync(actor, id);
        return (document.Subject, document.State, document.Revision);
    }

    private static async Task ForbiddenAsync(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
    }
}
