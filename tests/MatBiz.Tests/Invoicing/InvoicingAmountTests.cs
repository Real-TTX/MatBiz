using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Invoicing;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Invoicing;

/// <summary>The amounts to the cent: discounts over part invoices, rates and tax cases, the rounding to five centimes, and what the events say.</summary>
[Collection(InvoicingCollection.Name)]
public sealed class InvoicingAmountTests(InvoicingFactory app)
{
    [DatabaseFact]
    public Task An_order_with_a_discount_in_percent_billed_in_three_parts_adds_up_to_the_order() => InThreePartsAsync(i => i with { DiscountPercent = 7.5m });

    [DatabaseFact]
    public Task An_order_with_a_discount_as_an_amount_billed_in_three_parts_adds_up_to_the_order() => InThreePartsAsync(i => i with { DiscountAmount = 100m });

    private async Task InThreePartsAsync(Func<DocumentInput, DocumentInput> discount)
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(
            admin,
            discount,
            Line("Lautsprecher", 9m, 100m, 10m), Line("Kabel", 6m, 50m), Line("Fachbuch", 3m, 20m, rate: "reduced"));

        // written one after the other, issued in another order
        var first = await app.PartAsync(admin, order, 2m, 1m, 0m);
        var second = await app.PartAsync(admin, order, 3m, 2m, 1m);
        var third = await app.PartAsync(admin, order);
        var parts = new List<DocumentDto> { await app.IssueAsync(admin, second), await app.IssueAsync(admin, first), await app.IssueAsync(admin, third) };
        Assert.All(parts, p => Assert.Empty(p.Problems));

        Assert.Equal(
            (order.Totals.LinesTotal, order.Totals.Discount, order.Totals.Net, order.Totals.Tax, order.Totals.Gross),
            (parts.Sum(p => p.Totals.LinesTotal), parts.Sum(p => p.Totals.Discount), parts.Sum(p => p.Totals.Net), parts.Sum(p => p.Totals.Tax), parts.Sum(p => p.Totals.Gross)));
        foreach (var rate in order.Totals.TaxLines)
        {
            var same = parts.SelectMany(p => p.Totals.TaxLines).Where(t => t.Percent == rate.Percent).ToList();
            Assert.Equal((rate.Net, rate.Tax, rate.Gross), (same.Sum(t => t.Net), same.Sum(t => t.Tax), same.Sum(t => t.Gross)));
        }

        // the events say the same, down to the lines
        var events = (await app.EventsAsync(company)).Select(e => e.Event).ToList();
        Assert.Equal((order.Totals.Net, order.Totals.Gross), (events.Sum(e => e.Lines.Sum(l => l.Net)), events.Sum(e => e.Payable)));
        Assert.All(events, e => Assert.Equal((order.Id, order.Number), (e.OrderAppId, e.OrderNumber)));
    }

    [DatabaseFact]
    public async Task A_cancelled_part_invoice_frees_its_share_of_the_discount()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, i => i with { DiscountAmount = 100m }, Line("Lautsprecher", 3m, 333.33m), Line("Fachbuch", 2m, 25m, rate: "reduced"));
        var first = await app.IssueAsync(admin, await app.PartAsync(admin, order, 1m, 1m));
        var second = await app.IssueAsync(admin, await app.PartAsync(admin, order, 1m, 0m));
        await app.CancelAsync(admin, first.Id);
        var credit = Assert.Single(await app.CreditNotesAsync(admin, first.Id));
        Assert.Equal((-first.Totals.Net, -first.Totals.Discount, -first.Totals.Gross), (credit.Totals.Net, credit.Totals.Discount, credit.Totals.Gross));

        // what the cancelled one had goes to the ones after it: in the end the customer has the discount once
        var third = await app.IssueAsync(admin, await app.PartAsync(admin, order, 1m, 0m));
        var last = await app.IssueAsync(admin, await app.PartAsync(admin, order));
        Assert.Equal(1m, last.Lines[0].Quantity);
        DocumentDto[] standing = [second, third, last];
        Assert.Equal((order.Totals.Discount, order.Totals.Net), (standing.Sum(d => d.Totals.Discount), standing.Sum(d => d.Totals.Net)));
        Assert.All(standing, d => Assert.Empty(d.Problems));
    }

    [DatabaseFact]
    public async Task Issuing_publishes_the_amounts_per_tax_case_and_rate()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var input = await app.InputAsync(
            admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin), Line("Lautsprecher", 3m, 33.33m), Line("Kabel", 1m, 0.05m), Line("Fachbuch", 7m, 9.99m, 5m, "reduced"));
        var invoice = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input with { DiscountPercent = 3m })));

        var issued = Assert.Single(await app.EventsAsync(company)).Event;
        Assert.Equal((invoice.Id, invoice.Number, InvoiceStates.Issued, Today, Today.AddDays(14)), (issued.AppId, issued.Number, issued.State, issued.InvoiceDate, issued.DueDate));
        Assert.Equal([(TaxCaseKeys.Taxable, 19m), (TaxCaseKeys.Taxable, 7m)], issued.Taxes.Select(t => (t.TaxCase, t.Percent)));
        Assert.Equal((issued.Net, issued.Tax, issued.Gross), (issued.Taxes.Sum(t => t.Net), issued.Taxes.Sum(t => t.Tax), issued.Taxes.Sum(t => t.Gross)));
        Assert.Equal((invoice.Totals.Net, invoice.Totals.Tax, invoice.Totals.Gross, invoice.Totals.Payable), (issued.Net, issued.Tax, issued.Gross, issued.Payable));
        Assert.All(issued.Taxes, t => Assert.Equal(t.Net, issued.Lines.Where(l => l.TaxPercent == t.Percent).Sum(l => l.Net)));

        // the cancellation has every amount with the other sign, so that adding both up leaves nothing
        await app.CancelAsync(admin, invoice.Id);
        var credit = (await app.EventsAsync(company)).Single(e => e.Type == InvoicingEvents.CreditNoteIssued).Event;
        Assert.Equal(issued.Taxes.Select(t => (t.Percent, -t.Net, -t.Tax, -t.Gross)), credit.Taxes.Select(t => (t.Percent, t.Net, t.Tax, t.Gross)));
        Assert.Equal(issued.Lines.Select(l => (-l.Quantity, -l.Net)), credit.Lines.Select(l => (l.Quantity, l.Net)));
        Assert.Equal(issued.Lines.Select(l => (Guid?)l.LineAppId), credit.Lines.Select(l => l.SourceLineAppId));
    }

    [DatabaseFact]
    public async Task Gross_prices_give_net_amounts_per_line_that_add_up()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.SetAsync(company, (InvoicingModule.PriceModeKey, "Gross"));
        var invoice = await app.InvoiceAsync(admin, Line("Lautsprecher", 1m, 9.99m), Line("Kabel", 1m, 9.99m), Line("Stecker", 1m, 9.99m), Line("Fachbuch", 1m, 9.99m, rate: "reduced"));
        Assert.Equal((Domain.PriceMode.Gross, 39.96m), (invoice.PriceMode, invoice.Totals.Gross));
        var issued = Assert.Single(await app.EventsAsync(company)).Event;
        Assert.Equal((Domain.PriceMode.Gross, issued.Net), (issued.PriceMode, issued.Lines.Sum(l => l.Net)));
        Assert.All(issued.Lines.Where(l => l.TaxPercent == 19m), l => Assert.InRange(l.Net, 8.39m, 8.40m));
    }

    [DatabaseFact]
    public async Task Reverse_charge_asks_for_no_tax_and_names_what_the_buyer_owes()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var customer = await app.CustomerAsync(admin, c => c with { Name = "Hotel Alpenblick GmbH", Street = "Herrengasse 3", PostalCode = "8010", City = "Graz", Country = "AT", VatId = "ATU87654321" });
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, customer, Line("Montage", 4m, 85m)) with { TaxCase = "reverse-charge" };
        var invoice = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input)));
        Assert.Equal((340m, 0m, 340m), (invoice.Totals.Net, invoice.Totals.Tax, invoice.Totals.Payable));
        Assert.NotEmpty(invoice.Notes);

        var tax = Assert.Single(Assert.Single(await app.EventsAsync(company)).Event.Taxes);
        Assert.Equal(("reverse-charge", 340m, 0m, 340m), (tax.TaxCase, tax.Net, tax.Tax, tax.Gross));
        await app.CancelAsync(admin, invoice.Id);
        var credit = Assert.Single(await app.CreditNotesAsync(admin, invoice.Id));
        Assert.Equal((-340m, "reverse-charge"), (credit.Totals.Gross, credit.TaxCase));
        Assert.Equal(invoice.Notes.Select(n => n.Key), credit.Notes.Select(n => n.Key));
    }

    [DatabaseFact]
    public async Task Francs_are_owed_as_they_are_paid_rounded_to_five_centimes()
    {
        var admin = TestActors.Admin(await app.CompanyAsync(country: "CH"));
        var customer = await app.CustomerAsync(admin, c => c with { Name = "Hotel Seeblick", Street = "Seestrasse 5", PostalCode = "6006", City = "Luzern", Country = "CH" });
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, customer, Line("Beratung", 1m, 100.33m), Line("Zimmer", 2m, 120m, rate: TaxRateClasses.Accommodation));
        var invoice = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input)));

        // 100.33 at 8.1 % and 240.00 at 3.8 %: 357.58, to pay 357.60; that is what is open, in the event too
        var balance = await app.BalanceAsync(admin, invoice.Id);
        Assert.Equal(("CHF", 357.58m, 357.60m, 357.60m), (balance.Currency, invoice.Totals.Gross, balance.Payable, balance.Open));

        // the paper carries the payment part over that amount
        Assert.Contains("Zahlteil", await app.PaperAsync(admin, invoice.Id), StringComparison.Ordinal);

        // the credit note is rounded for itself: 249.12 as 249.10
        var credit = await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 0m, 2m));
        Assert.Equal((-249.12m, -249.10m), (credit.Totals.Gross, credit.Totals.Payable));
        Assert.Equal(108.50m, (await app.BalanceAsync(admin, invoice.Id)).Open);

        // and so is the rest, 108.46 as 108.45: 5 centimes would stay for ever, but a cancelled invoice owes nothing
        await app.CancelAsync(admin, invoice.Id);
        Assert.Equal(-108.45m, (await app.CreditNotesAsync(admin, invoice.Id))[^1].Totals.Payable);
        Assert.Equal((0m, -357.60m), ((await app.BalanceAsync(admin, invoice.Id)).Open, (await app.BalanceAsync(admin, invoice.Id)).Credited));

        // paid with the rounded amount another one is paid
        var other = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input with { Id = null })));
        await app.InvoicesAsync(admin, i => i.ApplyBalanceAsync(other.Id, new BalanceInput(357.60m, 1)));
        Assert.Equal(InvoiceStates.Paid, (await app.GetAsync(admin, other.Id)).State);
    }

    // ------------------------------------------------------------------------------------------------- the notice about the discount of the order

    [DatabaseFact]
    public async Task More_discount_than_the_order_has_is_a_notice_and_no_block()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin, i => i with { DiscountAmount = 200m }, Line("Lautsprecher", 10m, 100m));
        var part = await app.PartAsync(admin, order, 5m);
        Assert.Equal((100m, 0), (part.DiscountAmount, part.Problems.Count));
        await app.IssueAsync(admin, part);

        var rest = await app.PartAsync(admin, order);
        Assert.Empty(rest.Problems);
        rest = await ChangeAsync(admin, rest, i => i with { DiscountAmount = 150m });
        var problem = Assert.Single(rest.Problems);
        Assert.Equal(("discount_exceeds_source", false, nameof(DocumentInput.DiscountAmount)), (problem.Code, problem.Blocking, problem.Field));
        Assert.Equal("Mehr Nachlass als im Auftrag: 250,00 \u20ac statt 200,00 \u20ac.", problem.Text.Replace('\u00a0', ' '));

        // the same while it is typed, and in English for whoever reads English
        var typed = await app.DocsAsync(admin with { Language = "en" }, d => d.CalculateAsync(InvoicingDocuments.Invoice, DocumentInputs.From(rest)));
        Assert.StartsWith("More discount than ", Assert.Single(typed.Problems).Text, StringComparison.Ordinal);

        // a person who may not read orders learns neither the amounts nor that there is one
        var blind = TestActors.Person(company, InvoicingModule.Read, InvoicingModule.Write, InvoicingModule.Issue, "contacts.read");
        Assert.Empty((await app.GetAsync(blind, rest.Id)).Problems);

        // a cent per bill is rounding, no notice
        Assert.Empty((await ChangeAsync(admin, rest, i => i with { DiscountAmount = 100.02m })).Problems);

        // it may be meant: the issue goes through
        rest = await ChangeAsync(admin, await app.GetAsync(admin, rest.Id), i => i with { DiscountAmount = 150m });
        Assert.Equal(InvoiceStates.Issued, (await app.IssueAsync(admin, rest)).State);
    }

    [DatabaseFact]
    public async Task Discount_left_over_with_the_last_pieces_is_a_notice()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin, i => i with { DiscountAmount = 200m }, Line("Lautsprecher", 10m, 100m));
        var first = await ChangeAsync(admin, await app.PartAsync(admin, order, 5m), i => i with { DiscountAmount = 50m });
        Assert.Empty(first.Problems); // pieces are left, and with them the rest of the discount
        first = await app.IssueAsync(admin, first);

        var rest = await app.PartAsync(admin, order);
        rest = await ChangeAsync(admin, rest, i => i with { DiscountAmount = 100m });
        var problem = Assert.Single(rest.Problems);
        Assert.Equal(("discount_left", false), (problem.Code, problem.Blocking));
        Assert.Equal("Vom Nachlass des Auftrags sind 50,00 \u20ac \u00fcbrig.", problem.Text.Replace('\u00a0', ' '));

        // the first one cancelled in between: its pieces are open again, so nothing is left over yet
        await app.CancelAsync(admin, first.Id);
        Assert.Empty((await app.GetAsync(admin, rest.Id)).Problems);
        rest = await app.IssueAsync(admin, await app.GetAsync(admin, rest.Id));

        // the new one takes the last pieces and gets what is left: 100, not 50 and not 200
        var again = await app.PartAsync(admin, order);
        Assert.Equal((5m, 100m, 0), (again.Lines[0].Quantity, again.DiscountAmount, again.Problems.Count));
        again = await ChangeAsync(admin, again, i => i with { DiscountAmount = 100.03m });
        Assert.Equal("discount_exceeds_source", Assert.Single(again.Problems).Code);
        var blind = TestActors.Person(company, InvoicingModule.Read, InvoicingModule.Write, "contacts.read");
        Assert.Empty((await app.GetAsync(blind, again.Id)).Problems);
    }

    private async Task<DocumentDto> ChangeAsync(BizActor actor, DocumentDto draft, Func<DocumentInput, DocumentInput> change) =>
        await app.DocsAsync(actor, d => d.UpdateAsync(draft.Id, change(DocumentInputs.From(draft)), draft.Revision));
}
