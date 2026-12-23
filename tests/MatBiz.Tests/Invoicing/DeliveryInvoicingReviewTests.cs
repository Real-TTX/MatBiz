using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Invoicing;

/// <summary>
/// What the review of the delivery notes found on the way to the invoice (W-02): the discount of a changed delivery, what an invoice names, a dead draft, a
/// delivery whose invoice was credited, the buyer on the paper.
/// </summary>
[Collection(InvoicingCollection.Name)]
public sealed class DeliveryInvoicingReviewTests(InvoicingFactory app)
{
    private static readonly XNamespace Ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

    [DatabaseFact]
    public async Task A_changed_delivery_has_the_discount_of_the_pieces_it_has_now()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, i => i with { DiscountAmount = 50m, DiscountLabel = "Treue" }, Line("Lautsprecher", 10m, 100m));

        // everything open at first, as the button makes it, then four of ten
        var draft = await app.ChangeAsync(admin, await app.PackAsync(admin, order), 4m);
        await app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id, draft.Revision));
        var first = await BillAsync(admin, draft.Id);
        Assert.Equal((20m, "Treue", 380m), (first.DiscountAmount, first.DiscountLabel, first.Totals.Net));
        var rest = await app.ShipAsync(admin, order);
        var second = await BillAsync(admin, rest.Id);
        Assert.Equal((30m, 570m), (second.DiscountAmount, second.Totals.Net));

        // and the other way round: a draft of four that grows to all ten
        order = await app.OrderAsync(admin, i => i with { DiscountAmount = 50m }, Line("Lautsprecher", 10m, 100m));
        draft = await app.ChangeAsync(admin, await app.PackAsync(admin, order, 4m), 10m);
        await app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id, draft.Revision));
        Assert.Equal(950m, (await BillAsync(admin, draft.Id)).Totals.Net);
    }

    [DatabaseFact]
    public async Task A_line_sent_twice_is_no_line_of_the_order()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 4m, 100m));
        var draft = await app.PackAsync(admin, order);
        var line = draft.Lines.Single().Id;
        var refusal = await Assert.ThrowsAsync<BizException>(() => app.DeliveriesAsync(admin, d => d.UpdateAsync(
            draft.Id, new DeliveryInput { Lines = [new DeliveryLineInput(line, 4m), new DeliveryLineInput(line, 3m)] }, draft.Revision)));
        Assert.Equal(("invalid", "doc.Error.OnlyFromSource"), (refusal.Code, refusal.TextKey));
        Assert.Equal(4m, Assert.Single((await app.DeliveriesAsync(admin, d => d.GetAsync(draft.Id)))!.Lines).Quantity);
    }

    [DatabaseFact]
    public async Task The_e_invoice_names_the_order_behind_the_deliveries()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, i => i with { BuyerReference = "04011000-12345-67", Contact = i.Contact! with { InvoiceEmail = "rechnung@elbblick.example" } }, Line("Lautsprecher", 10m, 100m));
        var (first, second, third) = (await app.ShipAsync(admin, order, 4m), await app.ShipAsync(admin, order, 5m), await app.ShipAsync(admin, order, 1m));
        foreach (var draft in new[] { await BillAsync(admin, first.Id), await BillAsync(admin, second.Id, third.Id) })
        {
            Assert.Equal(EInvoiceFormat.XRechnung, draft.EInvoiceFormat);
            var xml = await XmlAsync(admin, (await app.IssueAsync(admin, draft)).Id);
            Assert.Equal(order.Number, xml.Descendants(Ram + "SellerOrderReferencedDocument").Single().Element(Ram + "IssuerAssignedID")?.Value);
        }
    }

    [DatabaseFact]
    public async Task A_draft_of_a_cancelled_delivery_does_not_stand_in_the_way()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var wrong = await app.ShipAsync(admin, order);
        var dead = await BillAsync(admin, wrong.Id);
        await app.TakeBackAsync(admin, wrong.Id);
        var right = await app.ShipAsync(admin, order);
        Assert.Equal((10m, 10m), (await OpenAsync(admin, right.Id), await OpenAsync(admin, order.Id)));
        Assert.Equal([right.Id], (await BillableAsync(admin, right.Id)).Select(b => b.Id));
        Assert.Equal([right.Id], await UnbilledAsync(admin));
        var bill = await BillAsync(admin, right.Id);
        Assert.Equal(10m, bill.Lines.Single().Quantity);
        Assert.NotNull(await CodeAsync(() => app.IssueAsync(admin, dead)));
        await DeleteAsync(admin, dead.Id);
        Assert.Equal((0m, 0m), (await OpenAsync(admin, right.Id), await OpenAsync(admin, order.Id)));
        await app.IssueAsync(admin, bill);

        // only a part of it was on the wrong one
        order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        wrong = await app.ShipAsync(admin, order, 4m);
        await BillAsync(admin, wrong.Id);
        await app.TakeBackAsync(admin, wrong.Id);
        right = await app.ShipAsync(admin, order);
        Assert.Equal(10m, (await BillAsync(admin, right.Id)).Lines.Single().Quantity);

        // and straight from the order
        order = await app.OrderAsync(admin, i => i with { DiscountAmount = 50m }, Line("Lautsprecher", 10m, 100m));
        wrong = await app.ShipAsync(admin, order);
        await BillAsync(admin, wrong.Id);
        await app.TakeBackAsync(admin, wrong.Id);
        Assert.Equal(950m, (await app.PartAsync(admin, order)).Totals.Net);
    }

    [DatabaseFact]
    public async Task An_invoice_names_only_the_deliveries_that_are_on_it()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (early, late) = (new DateOnly(2026, 6, 3), new DateOnly(2026, 6, 10));

        // ticked both, but nothing is left for the second one: six of the ten are on an invoice of the order
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        await app.PartAsync(admin, order, 6m);
        var (first, second) = (await ShipOnAsync(admin, order, early, 4m), await ShipOnAsync(admin, order, late, 6m));
        var draft = await BillAsync(admin, first.Id, second.Id);
        Assert.Equal((4m, early, null), (draft.Lines.Single().Quantity, draft.SupplyDate, draft.SupplyDateTo));
        Assert.Equal([first.Id], await DeliveriesOfAsync(admin, draft.Id));
        await app.IssueAsync(admin, draft);
        Assert.Equal(DeliveryStates.Cancelled, (await app.TakeBackAsync(admin, second.Id)).State);

        // one of two is cancelled, and its line leaves the draft: the invoice says when the other one was delivered
        order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        (first, second) = (await ShipOnAsync(admin, order, early, 4m), await ShipOnAsync(admin, order, late, 6m));
        draft = await BillAsync(admin, first.Id, second.Id);
        Assert.Equal((early, late), (draft.SupplyDate, draft.SupplyDateTo));
        await app.TakeBackAsync(admin, first.Id);
        var invoice = await app.IssueAsync(admin, await WithoutFirstLineAsync(admin, draft.Id, null));
        Assert.Equal((6m, late, null), (invoice.Lines.Single().Quantity, invoice.SupplyDate, invoice.SupplyDateTo));
        var paper = Squeezed(await app.PaperAsync(admin, invoice.Id));
        Assert.Contains(second.Number!, paper, StringComparison.Ordinal);
        Assert.DoesNotContain(first.Number!, paper, StringComparison.Ordinal);
        Assert.Contains("10.06.2026", paper, StringComparison.Ordinal);
        Assert.DoesNotContain("03.06.2026", paper, StringComparison.Ordinal);
        Assert.Equal([second.Id], await DeliveriesOfAsync(admin, invoice.Id));

        // a day somebody typed stays
        order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        (first, second) = (await ShipOnAsync(admin, order, early, 4m), await ShipOnAsync(admin, order, late, 6m));
        draft = await BillAsync(admin, first.Id, second.Id);
        invoice = await app.IssueAsync(admin, await WithoutFirstLineAsync(admin, draft.Id, new DateOnly(2026, 6, 12)));
        Assert.Equal((new DateOnly(2026, 6, 12), null), (invoice.SupplyDate, invoice.SupplyDateTo));
        Assert.Equal([second.Id], await DeliveriesOfAsync(admin, invoice.Id));
    }

    [DatabaseFact]
    public async Task Headings_stay_above_their_lines_when_documents_come_together()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var customer = await app.CustomerAsync(admin);
        DocumentLineInput[] lines = [Heading("Hardware"), Line("PC", 2m, 100m), Heading("Dienstleistung"), Line("Montage", 2m, 50m), Heading("Danke.")];

        // two orders: everything of both
        var orders = new List<Guid>();
        for (var i = 0; i < 2; i++)
        {
            var made = await app.DocsAsync(admin, async d => await d.CreateAsync(SalesDocuments.Order, await app.InputAsync(admin, SalesDocuments.Order, customer, lines)));
            orders.Add((await app.ActAsync(admin, made, OrderActions.Confirm)).Id);
        }

        var draft = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, orders)));
        string[] once = ["Hardware", "PC", "Dienstleistung", "Montage", "Danke."];
        Assert.Equal([.. once, .. once], draft.Lines.Select(l => l.Name));

        // two deliveries of one order: the headings above what each brought, the last sentence once
        var order = await app.OrderAsync(admin, null, lines);
        var (first, second) = (await app.ShipAsync(admin, order, 1m, 1m), await app.ShipAsync(admin, order, 0m, 1m));
        Assert.Equal([.. once, "Dienstleistung", "Montage"], (await BillAsync(admin, first.Id, second.Id)).Lines.Select(l => l.Name));
    }

    [DatabaseFact]
    public async Task A_delivery_whose_invoice_was_credited_in_full_can_be_taken_back()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var delivery = await app.ShipAsync(admin, order, 4m);
        var invoice = await app.IssueAsync(admin, await BillAsync(admin, delivery.Id));
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        Assert.Equal("has_successors", await CodeAsync(() => app.TakeBackAsync(admin, delivery.Id)));
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 3m));
        Assert.Equal(DeliveryStates.Cancelled, (await app.TakeBackAsync(admin, delivery.Id)).State);
        Assert.Equal((OrderStates.Confirmed, 10m), ((await app.GetAsync(admin, order.Id)).State, (await app.OpenAsync(admin, order.Id)).Single()));

        // one of two deliveries on the same invoice is credited: that one goes back, the other one stays billed
        var (first, second) = (await app.ShipAsync(admin, order, 4m), await app.ShipAsync(admin, order, 6m));
        invoice = await app.IssueAsync(admin, await BillAsync(admin, first.Id, second.Id));
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 4m));
        Assert.Equal(InvoiceStates.Issued, (await app.GetAsync(admin, invoice.Id)).State);
        Assert.Equal("has_successors", await CodeAsync(() => app.TakeBackAsync(admin, second.Id)));

        // whoever may cancel deliveries but not see invoices is told the same
        var packer = TestActors.Person(company, MatBiz.Sales.SalesModule.DeliveriesRead, MatBiz.Sales.SalesModule.DeliveriesIssue);
        Assert.Equal("has_successors", await CodeAsync(() => app.TakeBackAsync(packer, second.Id)));
        await app.TakeBackAsync(packer, first.Id);
        Assert.Equal((OrderStates.PartlyDelivered, 4m), ((await app.GetAsync(admin, order.Id)).State, (await app.OpenAsync(admin, order.Id)).Single()));
        Assert.Equal(4m, await OpenAsync(admin, order.Id));

        // an invoice is cancelled later: nothing of the cancelled delivery comes up again
        await app.CancelAsync(admin, invoice.Id);
        Assert.Equal((10m, 6m), (await OpenAsync(admin, order.Id), await OpenAsync(admin, second.Id)));
    }

    [DatabaseFact]
    public async Task The_day_of_supply_stays_when_own_lines_take_the_place_of_a_delivery()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (early, late) = (new DateOnly(2026, 6, 3), new DateOnly(2026, 6, 10));
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var first = await ShipOnAsync(admin, order, early, 4m);
        var draft = await BillAsync(admin, first.Id);
        var invoice = await app.IssueAsync(admin, await WithLinesAsync(admin, draft.Id, _ => [Line("Pauschale", 1m, 500m)]));
        Assert.Equal((500m, early, null), (invoice.Totals.Net, invoice.SupplyDate, invoice.SupplyDateTo));
        Assert.Contains("03.06.2026", Squeezed(await app.PaperAsync(admin, invoice.Id)), StringComparison.Ordinal);
        Assert.Equal([first.Id], await DeliveriesOfAsync(admin, invoice.Id));

        // of two the one that is cancelled goes, and the bill says when the other one came
        var (second, third) = (await ShipOnAsync(admin, order, early, 2m), await ShipOnAsync(admin, order, late, 4m));
        draft = await BillAsync(admin, second.Id, third.Id);
        await app.TakeBackAsync(admin, second.Id);
        invoice = await app.IssueAsync(admin, await WithLinesAsync(admin, draft.Id, _ => [Line("Pauschale", 1m, 500m)]));
        Assert.Equal((late, null), (invoice.SupplyDate, invoice.SupplyDateTo));
        Assert.Equal([third.Id], await DeliveriesOfAsync(admin, invoice.Id));
    }

    [DatabaseFact]
    public async Task A_delivery_with_nothing_on_the_invoice_is_not_named()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var (early, late) = (new DateOnly(2026, 6, 3), new DateOnly(2026, 6, 10));
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var (first, second) = (await ShipOnAsync(admin, order, early, 4m), await ShipOnAsync(admin, order, late, 6m));
        var draft = await BillAsync(admin, first.Id, second.Id);
        var invoice = await app.IssueAsync(admin, await WithLinesAsync(admin, draft.Id, lines => [lines[0], lines[1] with { Quantity = 0m }]));
        Assert.Equal((400m, early, null), (invoice.Totals.Net, invoice.SupplyDate, invoice.SupplyDateTo));
        Assert.Equal([first.Id], await DeliveriesOfAsync(admin, invoice.Id));
        Assert.Equal(6m, await OpenAsync(admin, second.Id));
    }

    [DatabaseFact]
    public async Task An_order_is_cancelled_when_its_only_delivery_was_credited_and_taken_back()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var delivery = await app.ShipAsync(admin, order);
        var draft = await BillAsync(admin, delivery.Id);
        var invoice = await app.IssueAsync(admin, await WithLinesAsync(admin, draft.Id, lines => [.. lines, Line("Versand", 1m, 9.90m)]));
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 10m));
        Assert.Equal("action_not_allowed", await CodeAsync(() => CancelOrderAsync(admin, order.Id)));

        // the shipping stays billed, the goods are back
        await app.TakeBackAsync(admin, delivery.Id);
        Assert.Equal(InvoiceStates.Issued, (await app.GetAsync(admin, invoice.Id)).State);
        Assert.Equal(OrderStates.Cancelled, (await CancelOrderAsync(admin, order.Id)).State);
    }

    [DatabaseFact]
    public async Task What_an_invoice_keeps_of_the_discount_is_not_given_again_with_a_new_delivery()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());

        // the shipping of the first invoice keeps 0.49 of the 50.00
        var order = await app.OrderAsync(admin, i => i with { DiscountAmount = 50m }, Line("Lautsprecher", 10m, 100m));
        await CreditedAsync(order, 9.90m, 959.90m, -950.49m);
        var bill = await BillAsync(admin, (await app.ShipAsync(admin, order)).Id);
        Assert.Equal((49.51m, 950.49m), (bill.DiscountAmount, bill.Totals.Net));

        // 16.67 of it, and the goods come anew in two parts
        order = await app.OrderAsync(admin, i => i with { DiscountAmount = 50m }, Line("Lautsprecher", 10m, 100m));
        await CreditedAsync(order, 500m, 1450m, -966.67m);
        var part = await BillAsync(admin, (await app.ShipAsync(admin, order, 4m)).Id);
        var rest = await BillAsync(admin, (await app.ShipAsync(admin, order)).Id);
        Assert.Equal((3.33m, 30m), (part.DiscountAmount, rest.DiscountAmount));

        // delivered and billed with an own line for the shipping, the goods credited, the delivery taken back
        async Task CreditedAsync(DocumentDto from, decimal shipping, decimal billed, decimal credited)
        {
            var delivery = await app.ShipAsync(admin, from);
            var draft = await BillAsync(admin, delivery.Id);
            var invoice = await app.IssueAsync(admin, await WithLinesAsync(admin, draft.Id, lines => [.. lines, Line("Versand", 1m, shipping)]));
            var credit = await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 10m));
            Assert.Equal((billed, credited), (invoice.Totals.Net, credit.Totals.Net));
            await app.TakeBackAsync(admin, delivery.Id);
        }
    }

    [DatabaseFact]
    public async Task The_paper_and_the_e_invoice_name_the_customer_before_another_name_of_the_address()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin), Line("Lautsprecher", 2m, 100m));
        Task<DocumentDto> Make(string name, string? person) => app.DocsAsync(admin, d => d.CreateAsync(
            InvoicingDocuments.Invoice, input with { EInvoiceFormat = EInvoiceFormat.Zugferd, BillingAddress = input.BillingAddress! with { Name = name, ContactPerson = person } }));

        var invoice = await app.IssueAsync(admin, await Make("Buchhaltung", "Frau Keller"));
        var paper = Squeezed(await app.PaperAsync(admin, invoice.Id));
        Assert.Contains("Caf\u00e9ElbblickBuchhaltungFrauKellerElbchaussee21122605Hamburg", paper, StringComparison.Ordinal);
        var buyer = (await XmlAsync(admin, invoice.Id)).Descendants(Ram + "BuyerTradeParty").Single();
        Assert.Equal(("Caf\u00e9 Elbblick", "Buchhaltung, Frau Keller"), (buyer.Element(Ram + "Name")?.Value, buyer.Descendants(Ram + "PersonName").Single().Value));

        // its credit note names the same one
        var credit = await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        Assert.Contains("Caf\u00e9ElbblickBuchhaltungFrauKeller", Squeezed(await app.PaperAsync(admin, credit.Id)), StringComparison.Ordinal);

        // the same name, however it is written, stands there once; so it does on a draft
        invoice = await app.IssueAsync(admin, await Make(" caf\u00e9  ELBBLICK", null));
        paper = Squeezed(await app.PaperAsync(admin, invoice.Id));
        Assert.Single(Regex.Matches(paper, "Caf\u00e9Elbblick", RegexOptions.IgnoreCase));
        Assert.Equal("Caf\u00e9 Elbblick", (await XmlAsync(admin, invoice.Id)).Descendants(Ram + "BuyerTradeParty").Single().Element(Ram + "Name")?.Value);
        Assert.Contains("Caf\u00e9ElbblickBuchhaltungElbchaussee", Squeezed(await app.PaperAsync(admin, (await Make("Buchhaltung", null)).Id)), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_buttons_of_other_modules_are_as_wide_as_the_others_beside_a_document()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var delivery = await app.ShipAsync(admin, order, 4m);
        var html = await client.AssertPageAsync("/sales/Deliveries/Details?id=" + delivery.Id);
        Assert.Matches("class=\"mat-btn mat-btn--primary mat-btn--block\"[^>]*data-action=\"invoicing.delivery\"", html);

        // a page of its own keeps its buttons side by side
        var contact = await client.AssertPageAsync("/contacts/Details?id=" + order.ContactId);
        Assert.DoesNotMatch("mat-btn--block\"[^>]*data-action=", contact);
    }

    /// <summary>
    /// Orders delivered and billed in parts, credited, cancelled and deleted, in an order nobody thought of but the same in every run: whatever happened, at
    /// most what was ordered is billed, and once nothing is open any more it is exactly that.
    /// </summary>
    [DatabaseFact]
    public async Task Whatever_is_delivered_billed_and_taken_back_every_quantity_is_billed_once()
    {
        for (var seed = 1; seed <= 3; seed++)
        {
            await ShuffleAsync(seed);
        }
    }

    private async Task ShuffleAsync(int seed)
    {
        var random = new Random(seed);
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, i => i with { DiscountAmount = seed == 2 ? 33.33m : null }, Line("Lautsprecher", 7m, 100m), Line("Kabel", 5m, 19.99m));
        List<Guid> deliveries = [], drafts = [], invoices = [];
        for (var step = 0; step < 24; step++)
        {
            switch (random.Next(9))
            {
                case 0 or 1:
                    if (await MadeAsync(async () => (await app.ShipAsync(admin, order, random.Next(1, 4), random.Next(0, 3))).Id) is { } shipped)
                    {
                        deliveries.Add(shipped);
                    }

                    break;
                case 2 or 3 when deliveries.Count > 0:
                    Add(drafts, await MadeAsync(async () => (await BillAsync(admin, deliveries[random.Next(deliveries.Count)])).Id));
                    break;
                case 4:
                    Add(drafts, await MadeAsync(async () => (await app.PartAsync(admin, order, random.Next(1, 3), random.Next(0, 2))).Id));
                    break;
                case 5 when drafts.Count > 0:
                    var issue = drafts[random.Next(drafts.Count)];
                    if (await MadeAsync(async () => (await app.IssueAsync(admin, await app.GetAsync(admin, issue))).Id) is { } issued)
                    {
                        drafts.Remove(issue);
                        invoices.Add(issued);
                    }

                    break;
                case 6 when invoices.Count > 0:
                    var credited = await app.GetAsync(admin, invoices[random.Next(invoices.Count)]);
                    await MadeAsync(async () => (await app.IssueAsync(admin, await app.CreditAsync(admin, credited, 1m))).Id);
                    break;
                case 7 when deliveries.Count > 0:
                    var back = deliveries[random.Next(deliveries.Count)];
                    if (await MadeAsync(async () => (await app.TakeBackAsync(admin, back)).Id) is not null)
                    {
                        deliveries.Remove(back);
                    }

                    break;
                case 8 when drafts.Count > 0:
                    var gone = drafts[random.Next(drafts.Count)];
                    drafts.Remove(gone);
                    await DeleteAsync(admin, gone);
                    break;
            }

            if (step % 6 == 5)
            {
                await CheckAsync($"seed {seed}, step {step}", whole: false);
            }
        }

        // the end: drafts go, everything open is delivered, every delivery is billed, and the order what is left
        foreach (var draft in drafts)
        {
            await DeleteAsync(admin, draft);
        }

        Add(deliveries, await MadeAsync(async () => (await app.ShipAsync(admin, order)).Id));
        foreach (var delivery in deliveries)
        {
            await MadeAsync(async () => (await app.IssueAsync(admin, await BillAsync(admin, delivery))).Id);
        }

        await MadeAsync(async () => (await app.IssueAsync(admin, await app.PartAsync(admin, order))).Id);
        await CheckAsync($"seed {seed}, end", whole: true);

        async Task CheckAsync(string when, bool whole)
        {
            var quantities = new Dictionary<string, decimal>(StringComparer.Ordinal) { ["Lautsprecher"] = 0m, ["Kabel"] = 0m };
            var net = 0m;
            foreach (var type in new[] { InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote })
            {
                foreach (var row in (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(type)))).Items.Where(d => d.Phase != DocumentPhase.Draft))
                {
                    var document = await app.GetAsync(admin, row.Id);
                    net += document.Totals.Net;
                    document.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList().ForEach(l => quantities[l.Name] += l.Quantity);
                }
            }

            var (speakers, cables) = (quantities["Lautsprecher"], quantities["Kabel"]);

            // a discount as an amount is shared out by the delivery and by the bill: a cent of each share may fall between them
            var exact = Math.Abs(net - order.Totals.Net) <= (order.DiscountAmount is null ? 0m : 0.05m);
            Assert.True(
                whole ? (speakers, cables, exact) == (7m, 5m, true) : speakers is >= 0m and <= 7m && cables is >= 0m and <= 5m,
                $"{when}: {speakers} and {cables} are billed for {net} of {order.Totals.Net}");
        }

        static void Add(List<Guid> list, Guid? id)
        {
            if (id is { } made)
            {
                list.Add(made);
            }
        }
    }

    /// <summary>What <paramref name="make"/> made; null when it was refused, for nothing was open or something is billed already.</summary>
    private static async Task<Guid?> MadeAsync(Func<Task<Guid>> make)
    {
        Guid? made = null;
        var code = await CodeAsync(async () => made = await make());
        Assert.True(
            code is null or DeliveryInvoicing.NothingToInvoice or "quantity_exceeds_open" or "has_successors" or "nothing_open" or "document_problems" or "action_not_allowed" or "counter_not_allowed",
            code);
        return made;
    }

    private Task<DocumentDto> BillAsync(BizActor actor, params Guid[] deliveries) => app.AsAsync(actor, sp => sp.GetRequiredService<DeliveryInvoicing>().CreateAsync(deliveries));

    private Task<IReadOnlyList<BillableDelivery>> BillableAsync(BizActor actor, Guid delivery) => app.AsAsync(actor, sp => sp.GetRequiredService<DeliveryInvoicing>().ForAsync(delivery));

    private async Task<decimal> OpenAsync(BizActor actor, Guid document) => (await app.DocsAsync(actor, d => d.OpenQuantitiesAsync(document, InvoicingDocuments.Invoice)))[0].Open;

    private async Task<List<Guid>> UnbilledAsync(BizActor actor) =>
        [.. (await app.DocsAsync(actor, d => d.ListAsync(new DocumentQuery(SalesDocuments.Delivery) { OpenFor = InvoicingDocuments.Invoice }))).Items.Select(d => d.Id)];

    private async Task<List<Guid>> DeliveriesOfAsync(BizActor actor, Guid invoice) =>
        [.. (await app.DocsAsync(actor, d => d.ChainAsync(invoice))).Predecessors.Where(p => p.TypeId == SalesDocuments.Delivery).Select(p => p.Id)];

    private Task<XDocument> XmlAsync(BizActor actor, Guid invoice) => app.AsAsync(actor, async sp =>
        XDocument.Parse(Encoding.UTF8.GetString((await sp.GetRequiredService<IDocumentOutput>().XmlAsync(invoice)).Content)));

    /// <summary>A delivery note of <paramref name="day"/>.</summary>
    private async Task<DeliveryDto> ShipOnAsync(BizActor actor, DocumentDto order, DateOnly day, decimal quantity)
    {
        var draft = await app.PackAsync(actor, order, quantity);
        draft = await app.DeliveriesAsync(actor, d => d.UpdateAsync(draft.Id, new DeliveryInput { DeliveryDate = day }, draft.Revision));
        return await app.DeliveriesAsync(actor, d => d.IssueAsync(draft.Id, draft.Revision));
    }

    /// <summary>The draft without its first line, as the editor stores it; with another date of supply when <paramref name="supply"/> is one.</summary>
    private async Task<DocumentDto> WithoutFirstLineAsync(BizActor actor, Guid draft, DateOnly? supply)
    {
        var now = await app.GetAsync(actor, draft);
        var input = DocumentInputs.From(now);
        input = input with { Lines = [.. input.Lines!.Skip(1)] };
        return await app.DocsAsync(actor, d => d.UpdateAsync(draft, supply is null ? input : input with { SupplyDate = supply, SupplyDateTo = null }, now.Revision));
    }

    /// <summary>The draft with other lines, as the editor stores it.</summary>
    private async Task<DocumentDto> WithLinesAsync(BizActor actor, Guid draft, Func<List<DocumentLineInput>, List<DocumentLineInput>> change)
    {
        var now = await app.GetAsync(actor, draft);
        var input = DocumentInputs.From(now);
        return await app.DocsAsync(actor, d => d.UpdateAsync(draft, input with { Lines = change([.. input.Lines!]) }, now.Revision));
    }

    private async Task<DocumentDto> CancelOrderAsync(BizActor actor, Guid order) => await app.ActAsync(actor, await app.GetAsync(actor, order), OrderActions.Cancel, "Weg");

    private Task<bool> DeleteAsync(BizActor actor, Guid draft) => app.DocsAsync(actor, async d =>
    {
        await d.DeleteDraftAsync(draft, (await d.GetAsync(draft))!.Revision);
        return true;
    });

    private static DocumentLineInput Heading(string text) => new() { Kind = DocumentLineKind.Text, Name = text };

    private static string Squeezed(string text) => Regex.Replace(text, @"[\s\u00a0\u202f]+", string.Empty);
}
