using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Payments.Data;
using MatBiz.Tests.Client;
using MatBiz.Tests.Documents;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Integration;

/// <summary>
/// The sales chain as a client goes it (V-12): a device signs in and does everything over <c>/api/apps/v1</c> – contact, items, quote, order, two part invoices,
/// a payment in parts with a cash discount, a cancellation, a reminder, an XRechnung. Every change carries an <c>Idempotency-Key</c> and is sent twice, everything new has an
/// id the client chose and is created twice. Only the events are handed out by the test: the app of the tests has no background work.
/// </summary>
[Collection(PaymentsCollection.Name)]
public sealed class SalesChainTests(PaymentsFactory app)
{
    private const string LeitwegId = "04011000-12345-03";

    /// <summary>How far the clock goes before and after the events go out.</summary>
    private TimeSpan _step;

    [DatabaseFact]
    public async Task The_whole_chain_runs_over_the_api()
    {
        using var chain = await StartAsync();
        var me = await chain.Client.GetJsonAsync<MeDto>(ClientKit.Api + "me");
        Assert.Equal(chain.CompanyAppId, me.Company?.Id);
        Assert.Superset(new HashSet<string> { "contacts", "items", "sales", "invoicing", "payments" }, me.Modules.Select(m => m.Id).ToHashSet());
        await RunAsync(chain);

        // the quote: 19 % and 7 %, a discount on one line, 2 % for paying early
        Assert.Equal((2022.00m, 372.18m, 2394.18m), (chain.Quote.Totals.Net, chain.Quote.Totals.Tax, chain.Quote.Totals.Gross));
        Assert.Equal([(7m, 100.00m, 7.00m), (19m, 1922.00m, 365.18m)], chain.Quote.Totals.TaxLines.Select(t => (t.Percent, t.Net, t.Tax)).Order());

        // the parts are the whole order, and both know where they come from
        Assert.Equal((816.24m, 1577.94m), (chain.Part.Totals.Gross, chain.Rest.Totals.Gross));
        var links = await chain.Client.GetJsonAsync<DocumentChainDto>($"{ClientKit.Api}sales/orders/{chain.Order.Id}/chain");
        Assert.Equal([chain.Quote.Id], links.Predecessors.Select(p => p.Id));
        Assert.Equal(new[] { chain.Part.Id, chain.Rest.Id }.Order(), links.Successors.Select(s => s.Id).Order());

        // paid in two parts, the second with the cash discount; what was taken back in between is gone
        var paid = await chain.Client.GetJsonAsync<InvoiceBalanceDto>($"{Api}invoices/{chain.Part.Id}/balance");
        Assert.Equal((0m, 816.24m), (paid.Open, paid.Paid + paid.Settled));
        Assert.True(paid.Settled > 0m, "No cash discount was granted.");
        Assert.Equal(InvoiceStates.Paid, (await chain.Client.GetJsonAsync<DocumentDto>($"{Api}invoices/{chain.Part.Id}")).State);

        // cancelled: the credit note over everything, and nothing is open any more
        Assert.Equal(-1577.94m, chain.CreditNote.Totals.Gross);
        Assert.Equal(0m, (await chain.Client.GetJsonAsync<OpenItemDetailDto>($"{PaymentsFactory.PaymentsApi}open-items/of/{chain.Rest.Id}")).Open);

        // reminded: the first level, with a letter
        Assert.Equal((1, 238.00m), (chain.Notice.Level, chain.Notice.Open));
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(await BytesAsync(chain, $"{PaymentsFactory.PaymentsApi}dunning/notices/{chain.Notice.Id}/pdf"), 0, 5));
        Assert.Equal(1, (await chain.Client.GetJsonAsync<OpenItemDetailDto>($"{PaymentsFactory.PaymentsApi}open-items/of/{chain.Overdue.Id}")).Item.DunningLevel);

        // the files: ZUGFeRD with its XML inside, XRechnung on its own; the CI sends both XML through the validator of the KoSIT
        var pdf = await BytesAsync(chain, $"{Api}invoices/{chain.Part.Id}/pdf");
        var xml = await BytesAsync(chain, $"{Api}invoices/{chain.Part.Id}/xml");
        using (var document = PdfDocument.Open(pdf))
        {
            Assert.True(document.Advanced.TryGetEmbeddedFiles(out var files));
            Assert.Equal(xml, Assert.Single(files, f => f.Name == "factur-x.xml").Bytes.ToArray());
        }

        var text = Encoding.UTF8.GetString(xml);
        foreach (var expected in new[] { "urn:cen.eu:en16931:2017", chain.Part.Number!, "816.24", "696.00" })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }

        var standard = await BytesAsync(chain, $"{Api}invoices/{chain.XRechnung.Id}/xml");
        Assert.Contains("xrechnung", Encoding.UTF8.GetString(standard), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(LeitwegId, Encoding.UTF8.GetString(standard), StringComparison.Ordinal);
        EInvoiceIssueTests.Keep("chain-zugferd", xml);
        EInvoiceIssueTests.Keep("chain-xrechnung", standard);
    }

    [DatabaseFact]
    public async Task Changes_name_every_record_of_the_chain()
    {
        using var chain = await StartAsync();
        var start = await ChangesAsync(chain, null);
        await RunAsync(chain);

        var later = await ChangesAsync(chain, start.Cursor);
        Assert.False(later.Full);
        foreach (var (what, id) in chain.Records)
        {
            var change = Assert.Single(later.Changes, c => c.Id == id);
            Assert.False(change.Deleted, what);
        }

        // and nothing again to a client that has seen it
        Assert.Empty((await ChangesAsync(chain, later.Cursor)).Changes);
    }

    [DatabaseFact]
    public async Task The_events_of_the_chain_arrive_in_order()
    {
        // every module keeps an outbox of its own (documents that of the kernel): the time puts them in one row, so the clock of an app of its own goes on
        await using var own = new PaymentsFactory();
        var run = new SalesChainTests(own) { _step = TimeSpan.FromSeconds(1) };
        using var chain = await run.StartAsync();
        await run.RunAsync(chain);
        var events = await own.AsAsync(TestActors.Admin(chain.CompanyId), async sp =>
        {
            var documents = sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == chain.CompanyId);
            var payments = sp.GetRequiredService<PaymentsDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == chain.CompanyId);
            return (await documents.ToListAsync()).Concat(await payments.ToListAsync()).OrderBy(m => m.OccurredDate).Select(m => m.Type).ToList();
        });
        string[] expected =
        [
            SalesEvents.OrderConfirmed, InvoicingEvents.InvoiceIssued, PaymentsEvents.PaymentRecorded, InvoicingEvents.InvoicePaid, PaymentsEvents.DunningSent,
        ];
        Assert.Equal(expected, events.Where(expected.Contains).Distinct());

        // each as often as it happened: four invoices, three payments (one of them taken back), one paid, one reminded
        Assert.Equal([1, 4, 3, 1, 1], expected.Select(e => events.Count(x => x == e)));
        Assert.Equal((1, 1), (events.Count(e => e == PaymentsEvents.PaymentReversed), events.Count(e => e == InvoicingEvents.InvoiceCancelled)));
    }

    [DatabaseFact]
    public async Task Numbers_have_no_gaps_after_the_chain()
    {
        using var chain = await StartAsync();
        await RunAsync(chain);

        // an issue that is refused, and a draft that is thrown away, cost no number
        var draft = await CreateAsync<DocumentDto>(chain, Api + "invoices", InvoiceInput(await PrepareAsync(chain, "invoicing/invoices", chain.Customer), "Entwurf", 100m));
        using (var refused = await chain.Client.PostJsonAsync($"{Api}invoices/{draft.Id}/actions/issue", new DocumentActionInput(draft.Revision + 5)))
        {
            await refused.ProblemAsync(HttpStatusCode.Conflict, "conflict");
        }

        var after = await CreateAsync<DocumentDto>(chain, Api + "invoices", InvoiceInput(await PrepareAsync(chain, "invoicing/invoices", chain.Customer), "Danach", 100m));
        after = await ActAsync(chain, "invoicing/invoices", after, InvoiceActions.Issue);
        Assert.Equal("RE-2026-0005", after.Number);

        var invoices = await chain.Client.GetJsonAsync<PageResult<InvoiceListItem>>(Api + "invoices?pageSize=100");
        string[] Numbers(string type) => [.. invoices.Items.Where(i => i.TypeId == type && i.Number is not null).Select(i => i.Number!).Order(StringComparer.Ordinal)];
        Assert.Equal(["RE-2026-0001", "RE-2026-0002", "RE-2026-0003", "RE-2026-0004", "RE-2026-0005"], Numbers(InvoicingDocuments.Invoice));
        Assert.Equal(["GS-2026-0001"], Numbers(InvoicingDocuments.CreditNote));
        Assert.Equal(draft.Id, Assert.Single(invoices.Items, i => i.Number is null).Id);
    }

    // ------------------------------------------------------------------------------------------------------------- the chain

    /// <summary>Hands out the events, as the running app does by itself.</summary>
    private async Task DispatchAsync()
    {
        app.Clock.Advance(_step);
        await app.DispatchAsync();
        app.Clock.Advance(_step);
    }

    /// <summary>A company of its own, and the device of one of its managers.</summary>
    private async Task<Chain> StartAsync()
    {
        var company = await app.CompanyAsync("Kette");
        var account = await app.CreatePersonAsync(company, "manager");
        var token = await app.DeviceTokenAsync(account, "KETTE-PC");
        using var first = app.Bearer(token);
        var mine = Assert.Single(await first.GetJsonAsync<List<CompanyChoiceDto>>(ClientKit.Api + "companies"));
        return new Chain(company, mine.Id, app.Bearer(token, mine.Id));
    }

    private async Task RunAsync(Chain chain)
    {
        const string quotes = "sales/quotes";
        const string orders = "sales/orders";
        const string invoices = "invoicing/invoices";
        chain.Customer = chain.Add("contact", (await CreateAsync<ContactDto>(chain, ClientKit.Api + "contacts", new ContactInput
        {
            Id = Guid.CreateVersion7(), Kind = ContactKind.Company, Name = "Hotel Hafenblick KG", IsCustomer = true, IsBusiness = true, Street = "Am Sandtorkai 7", PostalCode = "20457", City = "Hamburg",
            Country = "DE", VatId = "DE811204735", Email = "rechnung@hafenblick.example", PaymentTermDays = 14,
        })).Id);
        async Task<Guid> ItemAsync(ItemKind kind, string name, decimal price, string rate) => chain.Add(name, (await CreateAsync<ItemDto>(
            chain, ClientKit.Api + "items", new ItemInput { Id = Guid.CreateVersion7(), Kind = kind, Name = name, SalesPrice = price, RateClass = rate })).Id);
        var speaker = await ItemAsync(ItemKind.Goods, "Deckenlautsprecher", 149m, TaxRateClasses.Standard);
        var book = await ItemAsync(ItemKind.Goods, "Handbuch Raumakustik", 25m, TaxRateClasses.Reduced);
        var work = await ItemAsync(ItemKind.Service, "Montage", 80m, TaxRateClasses.Standard);

        // the quote: the server fills the document and its lines, the client changes what it wants
        var input = await PrepareAsync(chain, quotes, chain.Customer) with { CashDiscountPercent = 2m, CashDiscountDays = 10 };
        foreach (var (item, quantity) in new[] { (speaker, 10m), (book, 4m), (work, 6m) })
        {
            var line = await PostAsync<DocumentLineInput>(chain, $"{ClientKit.Api}{quotes}/line", new LineRequest(input, item, quantity));
            input = input with { Lines = [.. input.Lines, item == work ? line with { DiscountPercent = 10m } : line] };
        }

        var quote = await CreateAsync<DocumentDto>(chain, ClientKit.Api + quotes, input with { Id = Guid.CreateVersion7() });
        chain.Quote = await ActAsync(chain, quotes, quote, QuoteActions.Send);
        chain.Add("quote", quote.Id);
        await ActAsync(chain, quotes, chain.Quote, QuoteActions.Accept);

        var order = await CreateAsync<DocumentDto>(chain, $"{ClientKit.Api}{quotes}/{quote.Id}/order", new QuoteToOrderInput(null, Guid.CreateVersion7()));
        chain.Order = await ActAsync(chain, orders, order, OrderActions.Confirm);
        chain.Add("order", order.Id);
        await DispatchAsync();

        // a part, then the rest; more than is open is refused
        var open = await chain.Client.GetJsonAsync<List<DocumentOpenQuantity>>($"{ClientKit.Api}{orders}/{order.Id}/open-quantities?target={InvoicingDocuments.Invoice}");
        Assert.Equal([10m, 4m, 6m], open.Select(o => o.Open));
        SuccessorInput From(params decimal[] quantities) => new(
            InvoicingDocuments.Invoice, [order.Id], [.. quantities.Select((q, i) => new SuccessorLineInput(open[i].LineId, q)).Where(l => l.Quantity > 0m)], Guid.CreateVersion7());
        chain.Part = await ActAsync(chain, invoices, await CreateAsync<DocumentDto>(chain, $"{Api}invoices/from", From(4m, 4m, 0m)), InvoiceActions.Issue);
        chain.Add("part invoice", chain.Part.Id);
        using (var refused = await chain.Client.PostJsonAsync($"{Api}invoices/from", From(7m, 0m, 6m)))
        {
            await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity, "quantity_exceeds_open");
        }

        chain.Rest = await ActAsync(chain, invoices, await CreateAsync<DocumentDto>(chain, $"{Api}invoices/from", From(6m, 0m, 6m)), InvoiceActions.Issue);
        chain.Add("rest invoice", chain.Rest.Id);
        await DispatchAsync();

        // paid in parts: a booking taken back, booked anew, then the rest with the cash discount
        var part = await PayAsync(chain, chain.Part.Id, 300m);
        await PostAsync<PaymentDto>(chain, $"{PaymentsFactory.PaymentsApi}payments/{part.Id}/reverse", new ReverseInput("Falsche Rechnung"));
        await DispatchAsync();
        Assert.Equal(816.24m, (await chain.Client.GetJsonAsync<InvoiceBalanceDto>($"{Api}invoices/{chain.Part.Id}/balance")).Open);
        await PayAsync(chain, chain.Part.Id, 300m);
        Assert.Equal(InvoiceStates.PartiallyPaid, (await chain.Client.GetJsonAsync<DocumentDto>($"{Api}invoices/{chain.Part.Id}")).State);
        await PayAsync(chain, chain.Part.Id, null);

        // an invoice taken back
        await ActAsync(chain, invoices, await chain.Client.GetJsonAsync<DocumentDto>($"{Api}invoices/{chain.Rest.Id}"), InvoiceActions.Cancel, "Doppelt berechnet");
        await DispatchAsync();
        var counter = Assert.Single((await chain.Client.GetJsonAsync<DocumentChainDto>($"{Api}invoices/{chain.Rest.Id}/chain")).Counters);
        chain.CreditNote = await chain.Client.GetJsonAsync<DocumentDto>($"{Api}credit-notes/{chain.Add("credit note", counter.Id)}");

        // one of 40 days ago: overdue, proposed, reminded
        var old = InvoiceInput(await PrepareAsync(chain, invoices, chain.Customer), "Wartung", 200m) with { DocumentDate = Today.AddDays(-40) };
        chain.Overdue = await ActAsync(chain, invoices, await CreateAsync<DocumentDto>(chain, Api + "invoices", old), InvoiceActions.Issue);
        chain.Add("overdue invoice", chain.Overdue.Id);
        await DispatchAsync();
        var candidate = Assert.Single((await chain.Client.GetJsonAsync<DunningProposalDto>(PaymentsFactory.PaymentsApi + "dunning/proposal")).Contacts);
        var due = Assert.Single(candidate.Items);
        Assert.Equal(chain.Overdue.Id, due.DocumentAppId);
        var run = await PostAsync<DunningRunDto>(chain, PaymentsFactory.PaymentsApi + "dunning/runs", new DunningSelection([due.ItemId], Today));
        chain.Notice = Assert.Single(run.Notices);
        chain.Add("reminder", chain.Notice.Id);

        // an authority with a Leitweg-ID gets an XRechnung
        var office = chain.Add("authority", (await CreateAsync<ContactDto>(chain, ClientKit.Api + "contacts", new ContactInput
        {
            Id = Guid.CreateVersion7(), Kind = ContactKind.Company, Name = "Stadtbibliothek Musterhafen", IsCustomer = true, IsBusiness = true, Street = "Marktplatz 1", PostalCode = "20095", City = "Hamburg",
            Country = "DE", Email = "eingang@bibliothek.example", BuyerReference = LeitwegId, PaymentTermDays = 30,
        })).Id);
        var standard = InvoiceInput(await PrepareAsync(chain, invoices, office), "Beschallung Lesesaal", 500m) with { EInvoiceFormat = EInvoiceFormat.XRechnung };
        chain.XRechnung = await ActAsync(chain, invoices, await CreateAsync<DocumentDto>(chain, Api + "invoices", standard), InvoiceActions.Issue);
        chain.Add("XRechnung", chain.XRechnung.Id);
        await DispatchAsync();
    }

    private static DocumentInput InvoiceInput(DocumentInput prepared, string name, decimal net) =>
        prepared with { Id = Guid.CreateVersion7(), Lines = [Line(name, 1m, net)] };

    /// <summary>A new document for <paramref name="contact"/>, as the server starts it.</summary>
    private static Task<DocumentInput> PrepareAsync(Chain chain, string documents, Guid contact) =>
        PostAsync<DocumentInput>(chain, $"{ClientKit.Api}{documents}/prepare", new PrepareInput(contact));

    /// <summary>A payment as the server proposes it: <paramref name="amount"/>, or everything still open less the cash discount.</summary>
    private async Task<PaymentDto> PayAsync(Chain chain, Guid invoice, decimal? amount)
    {
        var item = (await chain.Client.GetJsonAsync<OpenItemDetailDto>($"{PaymentsFactory.PaymentsApi}open-items/of/{invoice}")).Item;
        var given = amount is { } a ? "&amount=" + a.ToString(CultureInfo.InvariantCulture) : string.Empty;
        var proposal = await chain.Client.GetJsonAsync<PaymentProposalDto>($"{PaymentsFactory.PaymentsApi}payments/proposal?item={item.Id}{given}");
        var made = await CreateAsync<PaymentDto>(chain, PaymentsFactory.PaymentsApi + "payments", new PaymentInput
        {
            Id = Guid.CreateVersion7(), Date = Today, Amount = proposal.Amount, Allocations = proposal.ToAllocations(),
        });
        chain.Add("payment", made.Id);
        await DispatchAsync();
        return made;
    }

    private static Task<DocumentDto> ActAsync(Chain chain, string documents, DocumentDto document, string action, string? reason = null) =>
        PostAsync<DocumentDto>(chain, $"{ClientKit.Api}{documents}/{document.Id}/actions/{action}", new DocumentActionInput(document.Revision, reason));

    /// <summary>Creates something with an id of the client: asked again, with a key of its own, the server answers with what is there.</summary>
    private static async Task<T> CreateAsync<T>(Chain chain, string address, object body)
    {
        var (status, _, text) = await SendAsync(chain, address, body, Guid.NewGuid().ToString("N"));
        Assert.True(status == HttpStatusCode.Created, $"{address} answered {(int)status}: {text}");
        var (again, _, there) = await SendAsync(chain, address, body, Guid.NewGuid().ToString("N"));
        Assert.True(again == HttpStatusCode.OK, $"{address} answered {(int)again} the second time: {there}");
        Assert.Equal(IdOf(text), IdOf(there));
        return JsonSerializer.Deserialize<T>(text, PageKit.Json)!;
    }

    /// <summary>A change with an <c>Idempotency-Key</c>, sent twice as after a lost answer: the second is the first one's answer.</summary>
    private static async Task<T> PostAsync<T>(Chain chain, string address, object body)
    {
        var key = Guid.NewGuid().ToString("N");
        var (status, replayed, text) = await SendAsync(chain, address, body, key);
        Assert.True((int)status is >= 200 and < 300 && !replayed, $"{address} answered {(int)status}: {text}");
        var again = await SendAsync(chain, address, body, key);
        Assert.Equal((status, true), (again.Status, again.Replayed));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(text), JsonNode.Parse(again.Text)), $"{address} answered something else the second time: {again.Text}");
        return JsonSerializer.Deserialize<T>(text, PageKit.Json)!;
    }

    private static async Task<(HttpStatusCode Status, bool Replayed, string Text)> SendAsync(Chain chain, string address, object body, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, UriKind.Relative))
        {
            Content = new StringContent(JsonSerializer.Serialize(body, body.GetType(), PageKit.Json), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", key);
        using var response = await chain.Client.SendAsync(request);
        return (response.StatusCode, response.Headers.Contains("Idempotent-Replayed"), await response.Content.ReadAsStringAsync());
    }

    private static Guid IdOf(string json) => JsonDocument.Parse(json).RootElement.GetProperty("id").GetGuid();

    private static Task<ChangesDto> ChangesAsync(Chain chain, string? since) =>
        chain.Client.GetJsonAsync<ChangesDto>(ClientKit.Api + "changes" + (since is null ? string.Empty : "?since=" + Uri.EscapeDataString(since)));

    private static async Task<byte[]> BytesAsync(Chain chain, string address)
    {
        using var response = await chain.Client.GetAsync(new Uri(address, UriKind.Relative));
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}.");
        return await response.Content.ReadAsByteArrayAsync();
    }

    /// <summary>What a run made, and the client that made it.</summary>
    private sealed class Chain(long companyId, Guid companyAppId, HttpClient client) : IDisposable
    {
        public long CompanyId { get; } = companyId;

        public Guid CompanyAppId { get; } = companyAppId;

        public HttpClient Client { get; } = client;

        /// <summary>Every record of the chain, with a name for the message of a test.</summary>
        public List<(string What, Guid Id)> Records { get; } = [];

        public Guid Customer { get; set; }

        public DocumentDto Quote { get; set; } = null!;

        public DocumentDto Order { get; set; } = null!;

        public DocumentDto Part { get; set; } = null!;

        public DocumentDto Rest { get; set; } = null!;

        public DocumentDto Overdue { get; set; } = null!;

        public DocumentDto XRechnung { get; set; } = null!;

        public DocumentDto CreditNote { get; set; } = null!;

        public DunningNoticeDto Notice { get; set; } = null!;

        public Guid Add(string what, Guid id)
        {
            Records.Add((what, id));
            return id;
        }

        public void Dispose() => Client.Dispose();
    }
}
