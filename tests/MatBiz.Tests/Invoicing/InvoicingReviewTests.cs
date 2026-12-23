using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Xml.Linq;
using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Client;
using MatBiz.Tests.Documents;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Invoicing;

/// <summary>What the review of V-09 found: deductions in credit notes, names and addresses, the kind of a credit note, long reasons, invoices without a quantity.</summary>
[Collection(InvoicingCollection.Name)]
public sealed class InvoicingReviewTests(InvoicingFactory app)
{
    private const string CreditNotes = Api + "credit-notes";

    private const string LinePage = "/invoicing/CreditNotes/Line";

    /// <summary>1 x 100.00 less a deduction of 10.00: 107.10.</summary>
    private static DocumentLineInput[] WithDeduction => [Line("Lautsprecher", 1m, 100m), Line("Abzug", -1m, 10m)];

    [DatabaseFact]
    public async Task A_cancellation_that_ends_above_zero_says_in_the_xml_how_it_is_settled()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var authority = await app.CustomerAsync(admin, c => c with { Name = "Stadt Hamburg", BuyerReference = "04011000-12345-03", Email = "rechnung@hamburg.example" });
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, authority, WithDeduction);
        var invoice = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input)));
        Assert.Equal((EInvoiceFormat.XRechnung, 107.10m), (invoice.EInvoiceFormat, invoice.Totals.Payable));

        // the goods went back alone, so the deduction is all the cancellation takes back
        var goods = await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m, 0m));
        await app.CancelAsync(admin, invoice.Id);
        var rest = (await app.CreditNotesAsync(admin, invoice.Id))[^1];
        Assert.Equal((DocumentKind.Cancellation, 11.90m), (rest.Kind, rest.Totals.Payable));
        Assert.Equal((0m, -107.10m), ((await app.BalanceAsync(admin, invoice.Id)).Open, (await app.BalanceAsync(admin, invoice.Id)).Credited));

        // something is to be paid: BT-9 or BT-20 has to be there (BR-CO-25). It has no day, so it says what it is settled with
        var xml = await XmlAsync(admin, rest.Id);
        EInvoiceIssueTests.Keep("invoicing-cancellation-above-zero", xml);
        var terms = Terms(xml);
        Assert.Contains(invoice.Number!, Assert.Single(terms), StringComparison.Ordinal);

        // one below zero asks for nothing
        Assert.Empty(Terms(await XmlAsync(admin, goods.Id)));
    }

    [DatabaseFact]
    public async Task A_credit_note_never_raises_what_the_invoice_asks_for()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin, WithDeduction);
        var deduction = await app.CreditAsync(admin, invoice, 0m, 1m);
        Assert.Equal(11.90m, deduction.Totals.Gross);

        Assert.Equal("credit_note_positive", await CodeAsync(() => app.IssueAsync(admin, deduction)));
        var balance = await app.BalanceAsync(admin, invoice.Id);
        Assert.Equal((0m, 107.10m), (balance.Credited, balance.Open));
        Assert.Equal((InvoiceStates.Issued, invoice.Revision), ((await app.GetAsync(admin, invoice.Id)).State, (await app.GetAsync(admin, invoice.Id)).Revision));
        var still = await app.GetAsync(admin, deduction.Id);
        Assert.Equal((DocumentPhase.Draft, null), (still.Phase, still.Number));
        Assert.DoesNotContain(await app.EventsAsync(company), e => e.Type == InvoicingEvents.CreditNoteIssued);

        // after the goods the deduction goes back too, with the first two numbers: none was lost
        Assert.Equal("GS-2026-0001", (await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m))).Number);
        Assert.Equal(-11.90m, (await app.BalanceAsync(admin, invoice.Id)).Open);
        Assert.Equal("GS-2026-0002", (await app.IssueAsync(admin, still)).Number);
        Assert.Equal(InvoiceStates.Cancelled, (await app.GetAsync(admin, invoice.Id)).State);
        Assert.Equal(-107.10m, (await app.BalanceAsync(admin, invoice.Id)).Credited);

        // and everything at once, as ever
        var whole = await app.InvoiceAsync(admin, WithDeduction);
        await app.CancelAsync(admin, whole.Id);
        Assert.Equal(-107.10m, Assert.Single(await app.CreditNotesAsync(admin, whole.Id)).Totals.Payable);
    }

    [DatabaseFact]
    public async Task Paper_and_xml_name_the_customer_also_when_the_billing_address_has_no_name()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var input = new DocumentInput
        {
            Contact = new DocumentPartyDto { Name = "Klangwerkstatt", NameLine2 = "Altona", Country = "DE", IsBusiness = true },
            BillingAddress = new DocumentAddressDto { Street = "Kaistrasse 7", PostalCode = "22767", City = "Hamburg" },
            Lines = [Line("Montage", 1m, 85m)],
        };
        var invoice = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input)));
        var paper = await app.PaperAsync(admin, invoice.Id);
        Assert.Contains("Klangwerkstatt", paper, StringComparison.Ordinal);
        Assert.Contains("Altona", paper, StringComparison.Ordinal);
        Assert.Contains("Klangwerkstatt", Encoding.UTF8.GetString(await XmlAsync(admin, invoice.Id)), StringComparison.Ordinal);

        // the country of the contact as well, which the XML names too
        var abroad = input with { Contact = new DocumentPartyDto { Name = "Jonas Weber", Country = "AT" }, BillingAddress = new DocumentAddressDto { Street = "Ring 2", PostalCode = "1010", City = "Wien" } };
        invoice = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, abroad)));
        Assert.Contains("AUSTRIA", await app.PaperAsync(admin, invoice.Id), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Without_any_name_nothing_is_issued()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var customer = await app.CustomerAsync(admin);
        var nameless = new DocumentInput { ContactId = customer, BillingAddress = new DocumentAddressDto { City = "Hamburg" }, Lines = [Line("Montage", 1m, 85m)] };
        foreach (var (type, action) in new[] { (InvoicingDocuments.Invoice, InvoiceActions.Issue), (SalesDocuments.Order, OrderActions.Confirm), (SalesDocuments.Quote, QuoteActions.Send) })
        {
            var draft = await app.DocsAsync(admin, d => d.CreateAsync(type, nameless));
            Assert.Contains(draft.Problems, p => p is { Code: "contact_missing", Blocking: true });
            var refused = await Assert.ThrowsAsync<DocumentProblemsException>(() => app.ActAsync(admin, draft, action));
            Assert.Contains(refused.Problems, p => p.Code == "contact_missing");

            // the name of the address is enough, as before
            var named = await app.DocsAsync(admin, d => d.CreateAsync(type, nameless with { BillingAddress = new DocumentAddressDto { Name = "Jana Okafor", City = "Hamburg" } }));
            Assert.DoesNotContain(named.Problems, p => p.Code == "contact_missing");
        }
    }

    [DatabaseFact]
    public async Task A_company_without_an_address_gets_a_notice_and_may_issue()
    {
        var company = await app.CompanyAsync(complete: false);
        var admin = TestActors.Admin(company);
        var person = await app.CustomerAsync(admin, c => c with { Kind = ContactKind.Person, Name = null, LastName = "Okafor" });
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, person, Line("Montage", 1m, 85m));
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input));
        Assert.Contains(draft.Problems, p => p is { Code: "seller_address_missing", Blocking: false });

        // each part of it counts
        await AddressAsync("Speicherstrasse 12", "20457", null);
        Assert.Contains((await app.GetAsync(admin, draft.Id)).Problems, p => p.Code == "seller_address_missing");
        await AddressAsync("Speicherstrasse 12", "20457", "Hamburg");
        Assert.DoesNotContain((await app.GetAsync(admin, draft.Id)).Problems, p => p.Code == "seller_address_missing");
        await AddressAsync(null, null, null);
        Assert.Equal(InvoiceStates.Issued, (await app.IssueAsync(admin, draft)).State);

        Task AddressAsync(string? street, string? postalCode, string? city) => app.AsAsync(admin, async sp =>
        {
            var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await sp.GetRequiredService<CompanyService>().SaveAsync(master.Id, master.ToInput() with { Street = street, PostalCode = postalCode, City = city }, master.Revision);
        });
    }

    [DatabaseFact]
    public async Task A_cancellation_cut_down_to_a_part_is_issued_as_a_correction()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin, Line("Lautsprecher", 10m, 100m));
        var draft = await app.DocsAsync(admin, d => d.CreateCounterAsync(invoice.Id, new CounterInput()));
        Assert.Equal(DocumentKind.Cancellation, draft.Kind);
        var one = await app.IssueAsync(admin, await QuantityAsync(admin, draft, -1m));

        Assert.Equal((DocumentKind.Correction, -119m), (one.Kind, one.Totals.Gross));
        Assert.True((await app.DocsAsync(admin, d => d.VerifyAsync(one.Id))).IsValid);
        Assert.Contains("Rechnungskorrektur", await app.PaperAsync(admin, one.Id), StringComparison.Ordinal);
        Assert.Equal(DocumentKind.Correction, (await app.EventsAsync(company)).Single(e => e.Type == InvoicingEvents.CreditNoteIssued).Event.Kind);
        Assert.Equal([one.Id], (await ListAsync("creditNote")).Select(i => i.Id));
        Assert.Empty(await ListAsync("cancellation"));

        // the button takes back all that is left, so it stays a cancellation; so does a draft over everything nobody touched
        await app.CancelAsync(admin, invoice.Id);
        var rest = (await app.CreditNotesAsync(admin, invoice.Id))[^1];
        Assert.Equal((DocumentKind.Cancellation, -9m), (rest.Kind, rest.Lines[0].Quantity));
        Assert.Contains("Stornorechnung", await app.PaperAsync(admin, rest.Id), StringComparison.Ordinal);
        var other = await app.InvoiceAsync(admin);
        Assert.Equal(DocumentKind.Cancellation, (await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateCounterAsync(other.Id, new CounterInput())))).Kind);

        async Task<IReadOnlyList<InvoiceListItem>> ListAsync(string kind)
        {
            using var client = app.ClientAs(admin);
            return (await client.GetJsonAsync<PageResult<InvoiceListItem>>(Api + "invoices?kind=" + kind)).Items;
        }
    }

    [DatabaseFact]
    public async Task A_credit_note_keeps_the_date_of_supply_when_the_client_leaves_it_out()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (from, to) = (new DateOnly(2026, 5, 18), new DateOnly(2026, 5, 20));
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin), Line("Montage", 5m, 85m)) with { SupplyDate = from, SupplyDateTo = to };
        var invoice = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input)));

        var credit = await app.CreditAsync(admin, invoice, 5m);
        credit = await PutAsync(credit, i => i with { SupplyDate = null, SupplyDateTo = null });
        Assert.Equal((from, to), (credit.SupplyDate!.Value, credit.SupplyDateTo!.Value));

        // the two belong together: an end alone never meets the beginning of the original
        credit = await PutAsync(credit, i => i with { SupplyDate = null, SupplyDateTo = Today });
        Assert.Equal((from, to), (credit.SupplyDate!.Value, credit.SupplyDateTo!.Value));
        var issued = await app.IssueAsync(admin, credit);
        Assert.Equal((from, to), (issued.SupplyDate!.Value, issued.SupplyDateTo!.Value));

        // a day that is sent is taken, without the old end
        var other = await PutAsync(await app.CreditAsync(admin, await app.InvoiceAsync(admin), 1m), i => i with { SupplyDate = Today.AddDays(-1), SupplyDateTo = null });
        Assert.Equal((Today.AddDays(-1), null), (other.SupplyDate!.Value, other.SupplyDateTo));

        Task<DocumentDto> PutAsync(DocumentDto draft, Func<DocumentInput, DocumentInput> change) =>
            app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, change(DocumentInputs.From(draft)), draft.Revision));
    }

    [DatabaseFact]
    public async Task A_reason_too_long_is_refused_at_its_field()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var invoice = await app.InvoiceAsync(admin);
        var address = $"{Api}invoices/{invoice.Id}/actions/cancel";
        using (var refused = await client.PostJsonAsync(address, new DocumentActionInput(invoice.Revision, new string('x', 1001))))
        {
            var problem = await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity, "too_long");
            Assert.Equal("reason", problem.GetProperty("field").GetString());
            Assert.Contains("1000", problem.GetProperty("detail").GetString()!.Replace(".", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        }

        Assert.Equal(InvoiceStates.Issued, (await app.GetAsync(admin, invoice.Id)).State);
        Assert.Empty(await app.CreditNotesAsync(admin, invoice.Id));
        using (var taken = await client.PostJsonAsync(address, new DocumentActionInput(invoice.Revision, new string('x', 1000))))
        {
            Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
        }

        Assert.Equal(1000, (await app.GetAsync(admin, invoice.Id)).StateReason!.Length);

        // an order and a quote answer the same way, also where the reason is only offered
        var order = await app.OrderAsync(admin, null, Line("Montage", 1m, 85m));
        Assert.Equal("too_long", await CodeAsync(() => app.ActAsync(admin, order, OrderActions.Cancel, new string('x', 1001))));
        var quote = await app.DocsAsync(admin, d => d.CreateAsync(SalesDocuments.Quote, DocumentInputs.From(order) with { Id = null }));
        quote = await app.ActAsync(admin, quote, QuoteActions.Send);
        Assert.Equal("too_long", await CodeAsync(() => app.ActAsync(admin, quote, QuoteActions.Reject, new string('x', 1001))));
    }

    [DatabaseFact]
    public async Task An_invoice_over_no_quantity_at_all_is_not_issued()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var empty = await app.DraftAsync(admin, Line("Lautsprecher", 0m, 100m), Line("Montage", 0m, 85m));
        Assert.Contains(empty.Problems, p => p is { Code: "invoice_without_quantity", Blocking: true });
        Assert.NotNull(await CodeAsync(() => app.IssueAsync(admin, empty)));

        // given for free is something else: it is issued, with the first number, and can be cancelled
        var free = await app.InvoiceAsync(admin, Line("Ersatzteil", 1m, 50m, 100m), Line("Montage", 0m, 85m));
        Assert.Equal(("RE-2026-0001", 0m), (free.Number, free.Totals.Payable));
        await app.CancelAsync(admin, free.Id);
        Assert.Equal(InvoiceStates.Cancelled, (await app.GetAsync(admin, free.Id)).State);

        // nor does a credit note take back nothing
        var credit = await QuantityAsync(admin, await app.CreditAsync(admin, await app.InvoiceAsync(admin), 1m), 0m);
        Assert.Contains(credit.Problems, p => p is { Code: "invoice_without_quantity", Blocking: true });
    }

    [DatabaseFact]
    public async Task The_page_of_a_line_takes_the_sign_from_the_invoice()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var invoice = await app.InvoiceAsync(admin, Line("Lautsprecher", 5m, 100m), Line("Abzug", -1m, 10m));
        var credit = await app.CreditAsync(admin, invoice, 5m, 1m);
        foreach (var (typed, stored) in new[] { ("2", -2m), ("-2", -2m), ("0", 0m), ("2", -2m), ("0", 0m), ("-3", -3m) })
        {
            var saved = await TypeAsync(0, typed);
            Assert.Equal((stored, stored * 100m), (saved.Lines[0].Quantity, saved.Lines[0].Amount));
            Assert.DoesNotContain(saved.Problems, p => p.LineId == saved.Lines[0].Id);
        }

        // a draft that has the wrong sign already is repaired by saving
        await QuantityAsync(admin, await app.GetAsync(admin, credit.Id), 2m);
        Assert.Equal(-2m, (await TypeAsync(0, "-2")).Lines[0].Quantity);

        // a deduction goes back with a plus
        Assert.Equal(1m, (await TypeAsync(1, "1")).Lines[1].Quantity);
        Assert.Equal(1m, (await TypeAsync(1, "-1")).Lines[1].Quantity);

        async Task<DocumentDto> TypeAsync(int index, string quantity)
        {
            var draft = await app.GetAsync(admin, credit.Id);
            var url = $"{LinePage}?id={credit.Id}&line={draft.Lines[index].Id}";
            var html = await client.GetStringAsync(new Uri(url, UriKind.Relative));
            var form = EditorForms.FormOf(html, "line-form");
            form["Line.Quantity"] = quantity;

            // the amount beside the title, as the script asks for it, is what saving stores
            var (status, answer) = await client.PostForJsonAsync(url, form, url + "&handler=Calculate");
            Assert.Equal(HttpStatusCode.OK, status);
            using var posted = await client.PostFormAsync(url, form, EditorForms.ActionEnding(html, "handler=Save"));
            Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
            var saved = await app.GetAsync(admin, credit.Id);
            Assert.Equal(DocumentFormatOf(saved.Lines[index].Amount), answer.GetProperty("amount").GetString());
            return saved;
        }

        static string DocumentFormatOf(decimal amount) => MatBiz.Web.Documents.DocumentFormat.Money(amount, "EUR", "de");
    }

    [DatabaseFact]
    public async Task A_quantity_with_the_wrong_sign_is_named_as_such()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var invoice = await app.InvoiceAsync(admin, Line("Lautsprecher", 5m, 100m), Line("Abzug", -1m, 10m));
        var credit = await app.CreditAsync(admin, invoice, 5m, 1m);
        var input = DocumentInputs.From(credit) with { Revision = credit.Revision };
        input = input with { Lines = [input.Lines[0] with { Quantity = 2m }, input.Lines[1] with { Quantity = -1m }] };
        using var answer = await client.PutAsJsonAsync($"{CreditNotes}/{credit.Id}", input, PageKit.Json);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var saved = (await answer.Content.ReadFromJsonAsync<DocumentDto>(PageKit.Json))!;
        Assert.Equal(["counter_quantity_sign", "counter_quantity_sign"], saved.Problems.Select(p => p.Code));
        Assert.Contains("-5", saved.Problems[0].Text, StringComparison.Ordinal);
        Assert.NotNull(await CodeAsync(() => app.IssueAsync(admin, saved)));
    }

    [DatabaseFact]
    public async Task What_was_paid_for_a_cancelled_invoice_stays_open_for_the_payments()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceAsync(admin);
        await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(invoice.Id, new BalanceInput(238m, 1, Today)));
        Assert.Empty(await OpenAsync());
        await app.CancelAsync(admin, invoice.Id);

        var open = Assert.Single(await OpenAsync());
        Assert.Equal((invoice.Id, DocumentPhase.Cancelled, -238m), (open.Invoice.AppId, open.Phase, open.Balance!.Open));

        // given back: nothing is left
        await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(invoice.Id, new BalanceInput(0m, 2)));
        Assert.Empty(await OpenAsync());
        Assert.Equal(InvoiceStates.Cancelled, (await app.GetAsync(admin, invoice.Id)).State);

        Task<IReadOnlyList<IssuedInvoiceDto>> OpenAsync() => app.AsAsync(admin, sp => sp.GetRequiredService<IInvoiceReader>().OpenAsync());
    }

    /// <summary>Saves <paramref name="draft"/> over the API of the core with <paramref name="quantity"/> in its first line.</summary>
    private Task<DocumentDto> QuantityAsync(BizActor actor, DocumentDto draft, decimal quantity)
    {
        var input = DocumentInputs.From(draft);
        return app.DocsAsync(actor, d => d.UpdateAsync(draft.Id, input with { Lines = [input.Lines[0] with { Quantity = quantity }, .. input.Lines.Skip(1)] }, draft.Revision));
    }

    private Task<byte[]> XmlAsync(BizActor actor, Guid id) => app.AsAsync(actor, async sp =>
        (await sp.GetRequiredService<Kernel.Documents.Output.IDocumentOutput>().XmlAsync(id)).Content);

    /// <summary>The payment terms of an e-invoice (BT-20).</summary>
    private static List<string> Terms(byte[] xml)
    {
        using var stream = new MemoryStream(xml);
        return [.. XDocument.Load(stream).Descendants().Where(e => e.Name.LocalName == "SpecifiedTradePaymentTerms").Select(e => e.Value)];
    }
}
