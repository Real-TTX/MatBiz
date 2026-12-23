using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Payments;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Payments.PaymentsFactory;

namespace MatBiz.Tests.Payments;

/// <summary>Who may do and see what: the rights, another company, the module switched off, calls that come twice, and what the rest of the app shows of payments.</summary>
[Collection(PaymentsCollection.Name)]
public sealed class PaymentAccessTests(PaymentsFactory app)
{
    private const string Invoices = "invoicing.read";

    private const string Contacts = "contacts.read";

    [DatabaseFact]
    public async Task Reading_is_not_booking_and_booking_is_not_writing_off()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item;
        var input = new PaymentInput { Date = Today, Amount = 38m, Allocations = [new AllocationInput(item.Id, 38m)] };

        using (var reader = app.ClientAs(TestActors.Person(company, PaymentsModule.Read, Invoices)))
        {
            Assert.Equal(238m, (await reader.GetJsonAsync<OpenItemDetailDto>($"{PaymentsApi}open-items/{item.Id}")).Open);
            Assert.Equal(item.Id, (await reader.GetJsonAsync<OpenItemDetailDto>($"{PaymentsApi}open-items/of/{invoice.Id}")).Item.Id);
            await ForbiddenAsync(reader.PostJsonAsync(PaymentsApi + "payments", input));
            await ForbiddenAsync(reader.PostJsonAsync(PaymentsApi + "payments/refund", new RefundInput { ItemId = item.Id }));
            await ForbiddenAsync(reader.PostJsonAsync(PaymentsApi + "open-items/offset", new OffsetInput(item.Id, item.Id)));
            await ForbiddenAsync(reader.PostJsonAsync($"{PaymentsApi}open-items/{item.Id}/write-off", new WriteOffInput(null, "x")));
        }

        using (var staff = app.ClientAs(TestActors.Person(company, PaymentsModule.Read, PaymentsModule.Record, Invoices)))
        {
            using var made = await staff.PostJsonAsync(PaymentsApi + "payments", input);
            Assert.Equal(HttpStatusCode.Created, made.StatusCode);
            var payment = JsonSerializer.Deserialize<PaymentDto>(await made.Content.ReadAsStringAsync(), PageKit.Json)!;
            Assert.Equal(payment.Id, (await staff.GetJsonAsync<PaymentDto>(made.Headers.Location!.ToString())).Id);
            await ForbiddenAsync(staff.PostJsonAsync($"{PaymentsApi}open-items/{item.Id}/write-off", new WriteOffInput(null, "x")));
            using var block = await staff.PutAsync(new Uri($"{PaymentsApi}open-items/{item.Id}/block", UriKind.Relative), JsonContent(new DunningBlockInput(true, null, "x")));
            await block.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
        }

        // the services say the same without any page or address before them
        Assert.Equal("forbidden", await CodeAsync(() => app.PayAsync(TestActors.Person(company, PaymentsModule.Read, Invoices), p => p.RecordAsync(input))));
        Assert.Equal("forbidden", await CodeAsync(() => app.ItemsAsync(TestActors.Person(company, PaymentsModule.Read), i => i.ListAsync(ListRequest.Default))));
        Assert.Equal(200m, (await app.AgreeAsync(admin, invoice.Id)).Open);
    }

    [DatabaseFact]
    public async Task Another_company_finds_nothing()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var stranger = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceAsync(admin);
        var payment = await app.PayAsync(admin, invoice.Id, 38m);
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item;
        using var client = app.ClientAs(stranger);
        foreach (var address in new[] { $"open-items/{item.Id}", $"open-items/of/{invoice.Id}", $"payments/{payment.Id}" })
        {
            using var response = await client.GetAsync(new Uri(PaymentsApi + address, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        async Task<string?> RefusedAsync(string address, object body)
        {
            using var response = await client.PostJsonAsync(PaymentsApi + address, body);
            Assert.False(response.IsSuccessStatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString();
        }

        Assert.Equal("item_not_found", await RefusedAsync("payments", new PaymentInput { Date = Today, Amount = 1m, Allocations = [new AllocationInput(item.Id, 1m)] }));
        Assert.Equal("item_not_found", await RefusedAsync($"open-items/{item.Id}/write-off", new WriteOffInput(1m, "x")));
        Assert.Equal("not_found", await RefusedAsync($"payments/{payment.Id}/reverse", new ReverseInput("x")));
        Assert.Equal("not_found", await RefusedAsync("payments/refund", new RefundInput { PaymentId = payment.Id }));
        Assert.Equal(0, (await client.GetJsonAsync<PageResult<OpenItemDto>>(PaymentsApi + "open-items")).Total);
        Assert.Equal(0, (await client.GetJsonAsync<PageResult<PaymentDto>>(PaymentsApi + "payments")).Total);
        Assert.Empty((await client.GetJsonAsync<OpenItemSummaryDto>(PaymentsApi + "open-items/summary")).Sums);
        foreach (var page in new[] { "/payments/Document?id=" + invoice.Id, "/payments/Payments/Details?id=" + payment.Id, "/payments/Contact?id=" + invoice.ContactId, "/payments/Payments/New?item=" + item.Id })
        {
            using var response = await client.GetAsync(new Uri(page, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        Assert.Equal(200m, (await app.AgreeAsync(admin, invoice.Id)).Open);
    }

    [DatabaseFact]
    public async Task Switched_off_the_module_answers_nothing()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        await app.PayAsync(admin, invoice.Id, 38m);
        await app.DispatchAsync();
        using var client = app.ClientAs(admin);
        await app.WhileOffAsync(company, ModuleIds.Payments, async () =>
        {
            foreach (var address in new[] { "open-items", "open-items/summary", "payments", "dunning/levels", "dunning/proposal", "dunning/notices" })
            {
                using var response = await client.GetAsync(new Uri(PaymentsApi + address, UriKind.Relative));
                await response.ProblemAsync(HttpStatusCode.NotFound, "module_off");
            }

            // the invoice stays what it was, and nobody is offered a payment
            Assert.Equal(200m, (await app.BalanceAsync(admin, invoice.Id)).Open);
            var page = await client.AssertPageAsync("/invoicing/Invoices/Details?id=" + invoice.Id);
            Assert.DoesNotContain("/payments/", page, StringComparison.Ordinal);
        });
        Assert.Contains("/payments/Payments/New?item=", await client.AssertPageAsync("/invoicing/Invoices/Details?id=" + invoice.Id), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_call_that_comes_twice_books_once()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
        using var client = app.ClientAs(admin);
        async Task<(HttpStatusCode Status, Guid Id)> PostAsync(string address, object body, string? key)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(PaymentsApi + address, UriKind.Relative)) { Content = JsonContent(body) };
            if (key is not null)
            {
                request.Headers.Add("Idempotency-Key", key);
            }

            using var response = await client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, text);
            return (response.StatusCode, JsonSerializer.Deserialize<PaymentDto>(text, PageKit.Json)!.Id);
        }

        // by the key of the request, and by the id the client chose
        var input = new PaymentInput { Date = Today, Amount = 38m, Allocations = [new AllocationInput(item, 38m)] };
        var key = Guid.NewGuid().ToString("N");
        var first = await PostAsync("payments", input, key);
        Assert.Equal(first.Id, (await PostAsync("payments", input, key)).Id);
        var id = Guid.CreateVersion7();
        Assert.Equal((HttpStatusCode.Created, id), await PostAsync("payments", input with { Id = id }, null));
        Assert.Equal((HttpStatusCode.OK, id), await PostAsync("payments", input with { Id = id }, null));
        Assert.Equal(162m, (await app.AgreeAsync(admin, invoice.Id)).Open);

        // six at the same moment
        var other = Guid.CreateVersion7();
        var made = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => PostAsync("payments", input with { Id = other }, null)));
        Assert.Equal((1, 5), (made.Count(m => m.Status == HttpStatusCode.Created), made.Count(m => m.Status == HttpStatusCode.OK)));
        Assert.Equal(124m, (await app.AgreeAsync(admin, invoice.Id)).Open);
    }

    [DatabaseFact]
    public async Task Names_and_amounts_show_only_with_the_rights_of_their_modules()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, c => c with { Name = "Zimtstern GmbH" });
        var invoice = await app.InvoiceForAsync(admin, contact, d => d with { DocumentDate = Today.AddDays(-30) });
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
        var payment = await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 38m, Reference = "Abschlag Mai", Allocations = [new AllocationInput(item, 38m)] }));

        // payments only: bookings without names and without what they settled, no items at all
        var bare = TestActors.Person(company, PaymentsModule.Read);
        var seen = (await app.PayAsync(bare, p => p.GetAsync(payment.Id)))!;
        Assert.Equal((null, 0, 38m), (seen.ContactName, seen.Allocations.Count, seen.Amount));
        Assert.Empty((await app.PayAsync(bare, p => p.ListAsync(new ListRequest { Search = "Zimtstern" }))).Items);
        Assert.Null(await TileAsync(bare));
        Assert.Empty(await FindAsync(bare, "Zimtstern"));
        using (var client = app.ClientAs(bare))
        {
            var page = await client.AssertPageAsync("/payments/Payments");
            Assert.DoesNotContain("Zimtstern", page, StringComparison.Ordinal);
            Assert.DoesNotContain(invoice.Number!, page, StringComparison.Ordinal);
            page = await client.AssertPageAsync("/payments/Payments/Details?id=" + payment.Id);
            Assert.DoesNotContain("Zimtstern", page, StringComparison.Ordinal);
            Assert.DoesNotContain(invoice.Number!, page, StringComparison.Ordinal);
            foreach (var address in new[] { "/payments/OpenItems", "/payments/Document?id=" + invoice.Id, "/transfer/export?type=payments.openItems" })
            {
                using var refused = await client.GetAsync(new Uri(address, UriKind.Relative));
                Assert.False(refused.IsSuccessStatusCode, address);
            }
        }

        // with invoices, without contacts: numbers and amounts, no names
        var half = TestActors.Person(company, PaymentsModule.Read, Invoices);
        var row = Assert.Single((await app.ItemsAsync(half, i => i.ListAsync(ListRequest.Default))).Items);
        Assert.Equal((null, null, 200m), (row.ContactName, row.ContactNumber, row.Open));
        Assert.Empty((await app.ItemsAsync(half, i => i.ListAsync(new ListRequest { Search = "Zimtstern" }))).Items);
        Assert.Equal(200m, (await TileAsync(half))!.Kpi!.RawValue);

        // the history of the booking leaves out what it says of others
        var record = new RecordRef(PaymentsNames.PaymentRecord, payment.Id);
        async Task<HashSet<string>> FieldsAsync(BizActor actor) =>
            [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(record))).Items.SelectMany(e => e.Changes).Select(c => c.Field)];
        var fields = await FieldsAsync(bare);
        Assert.Contains("PaymentDate", fields);
        Assert.DoesNotContain("ContactName", fields);
        Assert.Contains("ContactName", await FieldsAsync(TestActors.Person(company, PaymentsModule.Read, Invoices, Contacts)));

        // what the events say is about invoices: whoever may not read those sees none of it (automation, its log)
        Task<bool> ToldAsync(BizActor actor, string type) => app.AsAsync(actor, sp => Task.FromResult(sp.GetRequiredService<IEventCatalog>().MayRead(type)));
        foreach (var type in new[] { PaymentsEvents.PaymentRecorded, PaymentsEvents.PaymentReversed, PaymentsEvents.ItemChanged, PaymentsEvents.DunningSent })
        {
            Assert.Equal((false, true), (await ToldAsync(bare, type), await ToldAsync(half, type)));
        }

        // everything together
        var whole = TestActors.Person(company, PaymentsModule.Read, Invoices, Contacts);
        Assert.Equal("Zimtstern GmbH", (await app.ItemsAsync(whole, i => i.ListAsync(new ListRequest { Search = "Zimtstern" }))).Items[0].ContactName);
        Assert.Contains("Zimtstern GmbH", Assert.Single(await FindAsync(whole, "Abschlag"), r => r.Record == record).Subtitle, StringComparison.Ordinal);
        Assert.DoesNotContain("Zimtstern", Assert.Single(await FindAsync(bare, "Abschlag")).Subtitle, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_list_the_csv_and_the_tile_say_the_same()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin);
        var overdue = await app.InvoiceForAsync(admin, contact, d => d with { DocumentDate = Today.AddDays(-30) }); // due 16 days ago
        var open = await app.InvoiceForAsync(admin, contact, null);
        var paid = await app.InvoiceForAsync(admin, contact, null);
        await app.PayAsync(admin, paid.Id, 238m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, paid, 1m));
        await app.PayAsync(admin, overdue.Id, 38m);
        await app.DispatchAsync();

        using var client = app.ClientAs(admin);
        async Task<List<string?>> NumbersAsync(string query) => [.. (await client.GetJsonAsync<PageResult<OpenItemDto>>(PaymentsApi + "open-items" + query)).Items.Select(i => i.DocumentNumber)];
        var credit = (await app.ItemOfAsync(admin, paid.Id)).Family[1].DocumentNumber;
        Assert.Equal([overdue.Number, credit, open.Number], (await NumbersAsync(string.Empty)).OrderBy(n => n == open.Number).ThenBy(n => n == credit));
        Assert.Equal([overdue.Number], await NumbersAsync("?status=overdue"));
        Assert.Equal([credit], await NumbersAsync("?status=credit"));
        Assert.Equal([paid.Number], await NumbersAsync("?status=settled"));
        Assert.Equal([open.Number], await NumbersAsync("?q=" + open.Number));
        Assert.Equal(3, (await NumbersAsync("?contact=" + contact)).Count);
        Assert.Empty(await NumbersAsync("?contact=" + Guid.NewGuid()));
        foreach (var sort in new[] { "due", "date", "number", "contact", "open" })
        {
            Assert.Equal(3, (await NumbersAsync($"?sort={sort}&dir=desc")).Count);
        }

        var sum = Assert.Single((await client.GetJsonAsync<OpenItemSummaryDto>(PaymentsApi + "open-items/summary")).Sums);
        Assert.Equal((438m, 200m, 119m, 0m, 1), (sum.Receivable, sum.Overdue, sum.Credit, sum.Unallocated, sum.OverdueCount));
        var tile = await TileAsync(admin);
        Assert.Equal((200m, "1 Rechnung"), (tile!.Kpi!.RawValue, tile.Kpi.Note));

        await app.ItemsAsync(admin, i => i.SetContactBlockAsync(contact, new DunningBlockInput(true, null, "Ratenzahlung")));
        Assert.Equal(3, (await NumbersAsync("?status=blocked")).Count);
        var csv = await client.GetStringAsync(new Uri("/transfer/export?type=payments.openItems&status=overdue", UriKind.Relative));
        Assert.Contains(overdue.Number!, csv, StringComparison.Ordinal);
        Assert.Contains("200.00", csv.Replace(',', '.'), StringComparison.Ordinal);
        Assert.DoesNotContain(open.Number!, csv, StringComparison.Ordinal);

        // the invoice list follows
        var row = (await client.GetJsonAsync<PageResult<Contracts.Invoicing.InvoiceListItem>>(Api + "invoices?q=" + overdue.Number)).Items[0];
        Assert.Equal((200m, 38m), (row.Open, row.Paid));
        Assert.Equal(SettlementState.Partial, (await app.ItemOfAsync(admin, overdue.Id)).Item.State);
    }

    private static StringContent JsonContent(object body) => new(JsonSerializer.Serialize(body, body.GetType(), PageKit.Json), System.Text.Encoding.UTF8, "application/json");

    private static async Task ForbiddenAsync(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        await response.ProblemAsync(HttpStatusCode.Forbidden, "forbidden");
    }

    private async Task<Contracts.Home.TileDto?> TileAsync(BizActor actor) =>
        (await app.AsAsync(actor, sp => sp.GetRequiredService<IHome>().LoadAsync())).Tiles.SingleOrDefault(t => t.Id == "payments.overdue");

    private async Task<List<RecordSummaryDto>> FindAsync(BizActor actor, string text) =>
        [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ISearch>().SearchAsync(text))).Groups.SelectMany(g => g.Items)];
}
