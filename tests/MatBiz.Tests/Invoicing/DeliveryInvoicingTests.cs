using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Sales;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Invoicing;

/// <summary>
/// "In Rechnung stellen" at a delivery note (W-02). The rule: a quantity counts against the line of the delivery note and against the line of its order, and
/// what is open is the smaller rest; drafts count like issued invoices, a cancelled invoice, a deleted draft and an issued credit note give it back.
/// Whoever makes or issues a document holds its whole chain, so two at once see each other.
/// </summary>
[Collection(InvoicingCollection.Name)]
public sealed class DeliveryInvoicingTests(InvoicingFactory app)
{
    [DatabaseFact]
    public async Task Delivered_quantities_are_invoiced_once()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, i => i with { DiscountPercent = 10m, Reference = "Bestellung 4711" }, Line("Lautsprecher", 10m, 100m), Line("Kabel", 3m, 20m, 5m));
        var delivery = await app.ShipAsync(admin, order, 4m);

        // the draft has what was delivered, at the price, the discount and the terms of the order
        var fromDelivery = await BillAsync(admin, delivery.Id);
        Assert.Equal([("Lautsprecher", 4m, 100m)], Items(fromDelivery));
        Assert.Equal((10m, 14, "Bestellung 4711", 360m, 428.40m), (fromDelivery.DiscountPercent, fromDelivery.PaymentTermDays, fromDelivery.Reference, fromDelivery.Totals.Net, fromDelivery.Totals.Gross));
        Assert.Equal(delivery.DocumentDate, fromDelivery.SupplyDate);

        // the draft from the order has only the rest, and then nothing is left on either way
        var fromOrder = await app.PartAsync(admin, order);
        Assert.Equal([("Lautsprecher", 6m, 100m), ("Kabel", 3m, 20m)], Items(fromOrder));
        Assert.Equal("quantity_exceeds_open", await CodeAsync(() => app.PartAsync(admin, order)));
        Assert.Equal(DeliveryInvoicing.NothingToInvoice, await CodeAsync(() => BillAsync(admin, delivery.Id)));

        // the rest is delivered later: it is billed already, so there is nothing to bill of it
        var rest = await app.ShipAsync(admin, order);
        Assert.Equal(DeliveryInvoicing.NothingToInvoice, await CodeAsync(() => BillAsync(admin, rest.Id)));
        Assert.Empty(await BillableAsync(admin, rest.Id));

        // both are issued: what was ordered, once, to the cent
        var (one, two) = (await app.IssueAsync(admin, fromDelivery), await app.IssueAsync(admin, fromOrder));
        Assert.Equal(order.Totals.Net, one.Totals.Net + two.Totals.Net);
        Assert.Equal((InvoiceStates.Issued, InvoiceStates.Issued), (one.State, two.State));

        // the invoice knows the order behind the delivery
        var chain = await app.DocsAsync(admin, d => d.ChainAsync(one.Id));
        Assert.Equal([(SalesDocuments.Delivery, delivery.Id), (SalesDocuments.Order, order.Id)], chain.Predecessors.Select(p => (p.TypeId, p.Id)).OrderBy(p => p.TypeId, StringComparer.Ordinal));
    }

    [DatabaseFact]
    public async Task Drafts_made_at_the_same_moment_never_take_a_quantity_twice()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        for (var round = 0; round < 4; round++)
        {
            // the same delivery note three times, the other one, and the order itself, all at once
            var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
            var (first, second) = (await app.ShipAsync(admin, order, 4m), await app.ShipAsync(admin, order, 6m));
            var made = await Task.WhenAll(
                Task.Run(() => TryAsync(() => BillAsync(admin, first.Id))),
                Task.Run(() => TryAsync(() => app.PartAsync(admin, order))),
                Task.Run(() => TryAsync(() => BillAsync(admin, first.Id))),
                Task.Run(() => TryAsync(() => BillAsync(admin, second.Id))),
                Task.Run(() => TryAsync(() => BillAsync(admin, first.Id, second.Id)))).WaitAsync(TimeSpan.FromSeconds(60));
            var drafts = made.OfType<DocumentDto>().ToList();
            Assert.Equal(10m, drafts.Sum(d => d.Lines.Sum(l => l.Quantity)));

            // and issued at once: every one of them passes, the sum stays
            var issued = await Task.WhenAll(drafts.Select(d => Task.Run(() => app.IssueAsync(admin, d)))).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.Equal(1000m, issued.Sum(d => d.Totals.Net));
        }
    }

    [DatabaseFact]
    public async Task Two_drafts_that_grow_at_once_end_within_what_was_delivered()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var delivery = await app.ShipAsync(admin, order, 4m);
        var (a, b) = (await PartOfAsync(admin, delivery, 2m), await PartOfAsync(admin, delivery, 2m));

        // each of them wants all four; at most one may be issued so
        async Task<string?> GrowAndIssueAsync(DocumentDto draft) => await CodeAsync(async () =>
        {
            var grown = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Lines = [DocumentInputs.From(draft).Lines![0] with { Quantity = 4m }] }, draft.Revision));
            await app.IssueAsync(admin, grown);
        });
        var codes = await Task.WhenAll(Task.Run(() => GrowAndIssueAsync(a)), Task.Run(() => GrowAndIssueAsync(b))).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.All(codes, c => Assert.NotNull(c));
        Assert.Equal([InvoiceStates.Draft, InvoiceStates.Draft], [(await app.GetAsync(admin, a.Id)).State, (await app.GetAsync(admin, b.Id)).State]);

        // one of them goes: now the other one may have it all
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(b.Id, (await d.GetAsync(b.Id))!.Revision);
            return true;
        });
        Assert.Null(await GrowAndIssueAsync(await app.GetAsync(admin, a.Id)));
    }

    [DatabaseFact]
    public async Task After_a_credit_note_or_a_cancelled_invoice_the_quantity_is_billed_again_once()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var delivery = await app.ShipAsync(admin, order, 4m);
        var invoice = await app.IssueAsync(admin, await BillAsync(admin, delivery.Id));

        // one of four is credited: one is open again, on the delivery and on the order, for one of two at the same moment
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        Assert.Equal((1m, 7m), (await OpenAsync(admin, delivery.Id), await OpenAsync(admin, order.Id)));
        var made = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() => TryAsync(() => BillAsync(admin, delivery.Id))))).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(1m, Assert.Single(made.OfType<DocumentDto>()).Lines.Single().Quantity);
        Assert.Equal((0m, 6m), (await OpenAsync(admin, delivery.Id), await OpenAsync(admin, order.Id)));

        // the first invoice is cancelled: its other three come back, never the one credited before
        await app.CancelAsync(admin, invoice.Id);
        Assert.Equal((3m, 9m), (await OpenAsync(admin, delivery.Id), await OpenAsync(admin, order.Id)));
        Assert.Equal(9m, (await app.PartAsync(admin, order)).Lines.Single().Quantity);
        Assert.Equal((0m, 0m), (await OpenAsync(admin, delivery.Id), await OpenAsync(admin, order.Id)));
    }

    [DatabaseFact]
    public async Task A_cancelled_delivery_is_not_billed_and_a_billed_one_is_not_cancelled()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var first = await app.ShipAsync(admin, order, 4m);

        // a draft does not stop the cancellation, but it is never issued after it
        var draft = await BillAsync(admin, first.Id);
        await app.TakeBackAsync(admin, first.Id);
        Assert.NotNull(await CodeAsync(() => app.IssueAsync(admin, draft)));
        Assert.Equal((InvoiceStates.Draft, null), ((await app.GetAsync(admin, draft.Id)).State, (await app.GetAsync(admin, draft.Id)).Number));
        Assert.Equal("source_not_issued", await CodeAsync(() => BillAsync(admin, first.Id)));
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(draft.Id, (await d.GetAsync(draft.Id))!.Revision);
            return true;
        });

        // delivered again, billed once; the delivery behind an issued invoice stays until the invoice is taken back
        var second = await app.ShipAsync(admin, order, 4m);
        var invoice = await app.IssueAsync(admin, await BillAsync(admin, second.Id));
        Assert.Equal(6m, await OpenAsync(admin, order.Id));
        Assert.Equal("has_successors", await CodeAsync(() => app.TakeBackAsync(admin, second.Id)));
        await app.CancelAsync(admin, invoice.Id);
        Assert.Equal(DeliveryStates.Cancelled, (await app.TakeBackAsync(admin, second.Id)).State);
        Assert.Equal(10m, await OpenAsync(admin, order.Id));

        // the invoice and the cancellation at the same moment: only one of them happens
        for (var round = 0; round < 3; round++)
        {
            var delivery = await app.ShipAsync(admin, order, 1m);
            var bill = await BillAsync(admin, delivery.Id);
            var codes = await Task.WhenAll(
                Task.Run(() => CodeAsync(() => app.IssueAsync(admin, bill))), Task.Run(() => CodeAsync(() => app.TakeBackAsync(admin, delivery.Id)))).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.Single(codes, c => c is null);
        }
    }

    [DatabaseFact]
    public async Task More_delivered_than_ordered_is_billed_as_ordered()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AsAsync(admin, sp => sp.GetRequiredService<Kernel.Settings.SettingsService>().SaveAsync(
            ModuleIds.Sales, Contracts.Settings.SettingScope.Company, new Contracts.Settings.SettingsInput(new Dictionary<string, string?> { [SalesModule.DeliveryAllowOver] = "true" })));
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var delivery = await app.ShipAsync(admin, order, 12m);
        Assert.Equal(10m, (await BillAsync(admin, delivery.Id)).Lines.Single().Quantity);
        Assert.Equal(DeliveryInvoicing.NothingToInvoice, await CodeAsync(() => BillAsync(admin, delivery.Id)));
    }

    [DatabaseFact]
    public async Task Deliveries_of_one_order_go_into_one_draft_and_their_texts_are_there_once()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m), new DocumentLineInput { Kind = DocumentLineKind.Text, Name = "Montage nach Absprache." });
        var (first, second) = (await app.ShipAsync(admin, order, 4m), await app.ShipAsync(admin, order, 6m));
        Assert.Equal([second.Number!, first.Number!], (await BillableAsync(admin, second.Id)).Select(b => b.Number!));
        var draft = await BillAsync(admin, first.Id, second.Id);
        Assert.Equal([4m, 6m], draft.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.Quantity));
        Assert.True(draft.Lines.Count(l => l.Kind == DocumentLineKind.Text && l.Name == "Montage nach Absprache.") <= 1);
        Assert.Equal(1000m, draft.Totals.Net);
        var invoice = await app.IssueAsync(admin, draft);

        // the chain of the order has both deliveries and one invoice
        var chain = (await app.DocsAsync(admin, d => d.ChainAsync(order.Id))).Successors;
        Assert.Equal([SalesDocuments.Delivery, SalesDocuments.Delivery, InvoicingDocuments.Invoice], chain.Select(c => c.TypeId).OrderByDescending(t => t, StringComparer.Ordinal));
        Assert.Contains(chain, c => c.Id == invoice.Id);

        // another order for another customer does not fit in
        var other = await app.ShipAsync(admin, await app.OrderAsync(admin, null, Line("Kabel", 1m, 10m)));
        var third = await app.ShipAsync(admin, await app.OrderAsync(admin, null, Line("Kabel", 1m, 10m)));
        Assert.Equal("sources_differ", await CodeAsync(() => BillAsync(admin, other.Id, third.Id)));
    }

    [DatabaseFact]
    public async Task The_button_makes_the_draft_at_once_or_asks_which_deliveries()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var first = await app.ShipAsync(admin, order, 4m);
        var page = "/sales/Deliveries/Details?id=" + first.Id;
        var start = $"/invoicing/Delivery?handler=Start&id={first.Id:D}";
        var html = await client.AssertPageAsync(page);
        Assert.Contains(start, html, StringComparison.Ordinal);

        // one button for it, not a second one of the core
        Assert.DoesNotContain("data-successor=\"invoicing.invoice\"", html, StringComparison.Ordinal);
        using (var one = await client.PostFormAsync(page, new Dictionary<string, string>(), start))
        {
            Assert.StartsWith("/invoicing/Invoices/Edit?id=", one.Headers.Location?.ToString(), StringComparison.Ordinal);
            Assert.Contains("Der Entwurf der Rechnung ist angelegt.", await client.AssertPageAsync(one.Headers.Location!.ToString()), StringComparison.Ordinal);
        }

        // everything of it is on the draft: the button is gone, its address says so at the delivery note
        Assert.DoesNotContain(start, await client.AssertPageAsync(page), StringComparison.Ordinal);
        using (var none = await client.PostFormAsync(page, new Dictionary<string, string>(), start))
        {
            Assert.Equal(HttpStatusCode.Redirect, none.StatusCode);
        }

        Assert.Contains("Alles davon steht schon auf einer Rechnung.", await client.AssertPageAsync(page), StringComparison.Ordinal);

        // two that are not billed: the choice, this one ticked
        var (second, third) = (await app.ShipAsync(admin, order, 2m), await app.ShipAsync(admin, order, 4m));
        var choice = $"/invoicing/Delivery?id={second.Id:D}";
        using (var many = await client.PostFormAsync(page, new Dictionary<string, string>(), $"/invoicing/Delivery?handler=Start&id={second.Id:D}"))
        {
            Assert.Equal(choice, many.Headers.Location?.ToString());
        }

        html = await client.AssertPageAsync(choice);
        Assert.Contains($"value=\"{second.Id}\" checked", html, StringComparison.Ordinal);
        Assert.Contains($"value=\"{third.Id}\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain(first.Number!, html[html.IndexOf("data-invoice-deliveries", StringComparison.Ordinal)..], StringComparison.Ordinal);
        using (var nothing = await client.PostFormAsync(choice, new Dictionary<string, string> { ["Id"] = second.Id.ToString("D") }, "/invoicing/Delivery"))
        {
            Assert.Contains("W\u00e4hle mindestens einen Lieferschein.", WebUtility.HtmlDecode(await nothing.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var both = await PostTicksAsync(client, choice, second.Id, second.Id, third.Id))
        {
            var id = Guid.Parse(both.Headers.Location!.ToString().Split("id=")[1]);
            Assert.Equal([2m, 4m], (await app.GetAsync(admin, id)).Lines.Select(l => l.Quantity));
        }
    }

    [DatabaseFact]
    public async Task What_does_not_fit_together_is_said_on_the_choice_and_the_ticks_stay()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var order = await app.OrderAsync(admin, i => i with { DiscountAmount = 50m }, Line("Lautsprecher", 10m, 100m));
        var (first, second) = (await app.ShipAsync(admin, order, 4m), await app.ShipAsync(admin, order, 6m));
        using (var refused = await PostTicksAsync(client, $"/invoicing/Delivery?id={first.Id:D}", first.Id, first.Id, second.Id))
        {
            var html = WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("einen Rabatt als Betrag", html, StringComparison.Ordinal);
            Assert.All([first.Id, second.Id], id => Assert.Contains($"value=\"{id}\" checked", html, StringComparison.Ordinal));
        }

        // one by one they have the whole discount, to the cent
        var (one, two) = (await BillAsync(admin, first.Id), await BillAsync(admin, second.Id));
        Assert.Equal((50m, 950m), (one.DiscountAmount + two.DiscountAmount, one.Totals.Net + two.Totals.Net));
    }

    [DatabaseFact]
    public async Task Without_the_right_or_the_module_there_is_no_way_to_an_invoice()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 100m));
        var delivery = await app.ShipAsync(admin, order, 4m);
        var page = "/sales/Deliveries/Details?id=" + delivery.Id;
        var bill = "/invoicing/Delivery";
        using (var packer = app.ClientAs(TestActors.Person(company, SalesModule.DeliveriesRead, SalesModule.DeliveriesIssue, SalesModule.DeliveriesWrite)))
        {
            Assert.DoesNotContain("/invoicing", await packer.AssertPageAsync(page), StringComparison.Ordinal);
            Assert.DoesNotContain("Nicht berechnet", await packer.AssertPageAsync("/sales/Deliveries"), StringComparison.Ordinal);
            using var forbidden = await packer.GetAsync(new Uri(bill + "?id=" + delivery.Id, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

            // nor does the list tell with the filter what is billed
            using var asked = await packer.GetAsync(new Uri("/api/apps/v1/sales/deliveries?openFor=" + InvoicingDocuments.Invoice, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Forbidden, asked.StatusCode);
        }

        // the filter "Nicht berechnet": the delivery note is in it until it is billed
        using var client = app.ClientAs(admin);
        Assert.Contains("Nicht berechnet", await client.AssertPageAsync("/sales/Deliveries"), StringComparison.Ordinal);
        var open = "/sales/Deliveries?open=" + InvoicingDocuments.Invoice;
        Assert.Contains(delivery.Number!, Table(await client.AssertPageAsync(open)), StringComparison.Ordinal);

        // somebody who bills but may not read orders bills this one alone
        var biller = TestActors.Person(company, SalesModule.DeliveriesRead, InvoicingModule.Read, InvoicingModule.Write);
        await app.ShipAsync(admin, order, 1m);
        Assert.Equal([delivery.Id], (await BillableAsync(biller, delivery.Id)).Select(b => b.Id));
        await BillAsync(biller, delivery.Id);
        Assert.DoesNotContain(delivery.Number!, Table(await client.AssertPageAsync(open)), StringComparison.Ordinal);

        // the module off: nothing leads to it, everything else works
        await app.WhileOffAsync(company, ModuleIds.Invoicing, async () =>
        {
            Assert.DoesNotContain("/invoicing", await client.AssertPageAsync(page), StringComparison.Ordinal);
            Assert.DoesNotContain("Nicht berechnet", await client.AssertPageAsync("/sales/Deliveries"), StringComparison.Ordinal);
            Assert.Equal(DeliveryStates.Issued, (await app.ShipAsync(admin, order, 2m)).State);
            using var gone = await client.GetAsync(new Uri(bill + "?id=" + delivery.Id, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        });

        // sales off: the action of invoicing has nothing to stand at
        await app.WhileOffAsync(company, ModuleIds.Sales, async () =>
        {
            using var gone = await client.GetAsync(new Uri(bill + "?id=" + delivery.Id, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
            await client.AssertPageAsync("/invoicing/Invoices");
        });
    }

    private Task<DocumentDto> BillAsync(BizActor actor, params Guid[] deliveries) => app.AsAsync(actor, sp => sp.GetRequiredService<DeliveryInvoicing>().CreateAsync(deliveries));

    private Task<IReadOnlyList<BillableDelivery>> BillableAsync(BizActor actor, Guid delivery) => app.AsAsync(actor, sp => sp.GetRequiredService<DeliveryInvoicing>().ForAsync(delivery));

    private Task<DocumentDto> PartOfAsync(BizActor actor, DeliveryDto delivery, decimal quantity) =>
        app.DocsAsync(actor, d => d.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [delivery.Id], [new SuccessorLineInput(delivery.Lines[0].Id, quantity)])));

    /// <summary>What is open for an invoice of the first line of a delivery note or an order.</summary>
    private async Task<decimal> OpenAsync(BizActor actor, Guid document) => (await app.DocsAsync(actor, d => d.OpenQuantitiesAsync(document, InvoicingDocuments.Invoice)))[0].Open;

    private static IEnumerable<(string Name, decimal Quantity, decimal Price)> Items(DocumentDto document) =>
        document.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => (l.Name, l.Quantity, l.UnitPrice));

    private static async Task<DocumentDto?> TryAsync(Func<Task<DocumentDto>> make)
    {
        DocumentDto? made = null;
        var code = await CodeAsync(async () => made = await make());
        Assert.True(code is null or DeliveryInvoicing.NothingToInvoice or "quantity_exceeds_open", code);
        return made;
    }

    private static async Task<HttpResponseMessage> PostTicksAsync(HttpClient client, string page, Guid delivery, params Guid[] picked)
    {
        using var content = new FormUrlEncodedContent(
            [new("__RequestVerificationToken", await client.TokenAsync(page)), new("Id", delivery.ToString("D")), .. picked.Select(p => new KeyValuePair<string, string>("Picked", p.ToString("D")))]);
        return await client.PostAsync(new Uri("/invoicing/Delivery", UriKind.Relative), content);
    }

    private static string Table(string html) => html[html.IndexOf("data-doc-list", StringComparison.Ordinal)..];
}
