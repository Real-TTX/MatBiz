using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Tests.Client;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Sales.DeliveryKit;

namespace MatBiz.Tests.Sales;

/// <summary>Delivery notes and partial deliveries (W-02): what is open of an order, what is fixed, what comes back, and that nobody reads a price on them.</summary>
[Collection(SalesCollection.Name)]
public sealed class DeliveryTests(SalesFactory app)
{
    private const string Api = SalesFactory.Api;

    [DatabaseFact]
    public async Task An_order_is_delivered_in_two_parts()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m));

        // the draft proposes what is open and takes it from what the next one proposes
        var first = await app.PackAsync(admin, order, 4m);
        Assert.Equal((DeliveryStates.Draft, null, 4m, order.Id, order.Number), (first.State, first.Number, first.Lines.Single().Quantity, first.OrderId, first.OrderNumber));
        Assert.Equal((order.Lines[0].Id, "Stk"), (first.Lines.Single().OrderLineId, first.Lines.Single().Unit));
        var open = Assert.Single(await app.DeliveriesAsync(admin, d => d.OpenQuantitiesAsync(order.Id)));
        Assert.Equal((10m, 0m, 4m, 6m), (open.Ordered, open.Delivered, open.Drafted, open.Open));
        Assert.Equal(OrderStates.Confirmed, (await app.NowAsync(admin, order.Id)).State);

        first = await app.DeliveriesAsync(admin, d => d.IssueAsync(first.Id, first.Revision));
        Assert.Equal(("LS-2026-0001", DeliveryStates.Issued, DocumentPhase.Issued), (first.Number, first.State, first.Phase));
        Assert.Equal([6m], await app.OpenAsync(admin, order.Id));
        Assert.Equal((OrderStates.PartlyDelivered, "Teilweise geliefert"), ((await app.NowAsync(admin, order.Id)).State, (await app.NowAsync(admin, order.Id)).StateLabel));

        // the rest: nothing is left
        var second = await app.PackAsync(admin, order);
        Assert.Equal(6m, second.Lines.Single().Quantity);
        await app.DeliveriesAsync(admin, d => d.IssueAsync(second.Id, second.Revision));
        Assert.Equal([0m], await app.OpenAsync(admin, order.Id));
        Assert.Equal(OrderStates.Delivered, (await app.NowAsync(admin, order.Id)).State);
        Assert.Equal(DeliveryService.NothingOpen, await CodeAsync(() => app.PackAsync(admin, order)));

        // the stock hears of both, and the order is still complete as it was fixed
        var events = await app.EventsAsync<DeliveryIssuedEvent>(company, SalesEvents.DeliveryIssued);
        Assert.Equal([(4m, order.Lines[0].Id, order.Id, "LS-2026-0001"), (6m, order.Lines[0].Id, order.Id, "LS-2026-0002")], events.Select(e => (e.Lines.Single().Quantity, e.Lines.Single().OrderLineId, e.OrderId, e.Number!)));
        Assert.True(await app.DocsAsync(admin, d => d.VerifyAsync(order.Id)) is { IsFixed: true, IsValid: true });
        Assert.Equal(OrderStates.Completed, (await app.ActAsync(admin, await app.NowAsync(admin, order.Id), OrderActions.Complete)).State);
    }

    [DatabaseFact]
    public async Task More_than_open_is_refused()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m), SalesFactory.Line("Kabel", 3m, 20m));
        Assert.Equal("quantity_exceeds_open", await CodeAsync(() => app.PackAsync(admin, order, 11m)));
        var draft = await app.PackAsync(admin, order, 4m);
        Assert.Equal("quantity_exceeds_open", await CodeAsync(() => app.PackAsync(admin, order, 7m)));

        // neither does a draft that grows get through, whatever it looked like when it was made
        Task<DeliveryDto> To(DeliveryDto delivery, decimal quantity) => app.DeliveriesAsync(admin, d => d.UpdateAsync(delivery.Id, new DeliveryInput { Lines = [new DeliveryLineInput(delivery.Lines[0].Id, quantity)] }, delivery.Revision));
        async Task IssueWith(decimal quantity)
        {
            var changed = await To(await Again(draft), quantity);
            await app.DeliveriesAsync(admin, d => d.IssueAsync(changed.Id, changed.Revision));
        }

        Task<DeliveryDto> Again(DeliveryDto delivery) => app.DeliveriesAsync(admin, async d => (await d.GetAsync(delivery.Id))!);
        Assert.NotNull(await CodeAsync(() => IssueWith(11m)));
        Assert.Equal((DeliveryStates.Draft, null), ((await Again(draft)).State, (await Again(draft)).Number));

        // with the setting it is allowed, and nothing is open below zero
        await app.SetAsync(company, (SalesModule.DeliveryAllowOver, "true"));
        await IssueWith(12m);
        Assert.Equal([0m, 3m], await app.OpenAsync(admin, order.Id));
        Assert.Equal(OrderStates.PartlyDelivered, (await app.NowAsync(admin, order.Id)).State);
        Assert.Equal([3m], (await app.PackAsync(admin, order)).Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.Quantity));
    }

    [DatabaseFact]
    public async Task An_issued_delivery_cannot_be_changed()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m));
        var delivery = await app.ShipAsync(admin, order, 4m);
        Assert.Equal(DocumentGuard.IssuedCode, await CodeAsync(() => app.DeliveriesAsync(admin, d => d.UpdateAsync(delivery.Id, new DeliveryInput { Subject = "Anders" }, delivery.Revision))));
        Assert.Equal(DocumentGuard.IssuedCode, await CodeAsync(() => app.DeliveriesAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(delivery.Id, delivery.Revision);
            return true;
        })));
        Assert.True(await app.DocsAsync(admin, d => d.VerifyAsync(delivery.Id)) is { IsFixed: true, IsValid: true });

        // it is taken back by cancelling, with a reason; there is no counter document
        Assert.Equal("required", await CodeAsync(() => app.TakeBackAsync(admin, delivery.Id, " ")));
        Assert.NotNull(await CodeAsync(() => app.DocsAsync(admin, d => d.CreateCounterAsync(delivery.Id, new CounterInput([new CounterLineInput(delivery.Lines[0].Id, 1m)])))));
        Assert.Equal((DeliveryStates.Cancelled, "Falsche Adresse"), ((await app.TakeBackAsync(admin, delivery.Id)).State, (await app.NowAsync(admin, delivery.Id)).StateReason));
    }

    [DatabaseFact]
    public async Task A_cancelled_or_deleted_delivery_gives_its_quantities_back_to_the_order()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m));
        var draft = await app.PackAsync(admin, order, 5m);
        await app.DeliveriesAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(draft.Id, draft.Revision);
            return true;
        });
        Assert.Equal([10m], await app.OpenAsync(admin, order.Id));

        var (first, second) = (await app.ShipAsync(admin, order, 4m), await app.ShipAsync(admin, order, 6m));
        await app.TakeBackAsync(admin, second.Id);
        Assert.Equal([6m], await app.OpenAsync(admin, order.Id));
        Assert.Equal(OrderStates.PartlyDelivered, (await app.NowAsync(admin, order.Id)).State);
        await app.TakeBackAsync(admin, first.Id);
        Assert.Equal([10m], await app.OpenAsync(admin, order.Id));
        Assert.Equal(OrderStates.Confirmed, (await app.NowAsync(admin, order.Id)).State);
        var cancelled = await app.EventsAsync<DeliveryCancelledEvent>(company, SalesEvents.DeliveryCancelled);
        Assert.Equal([(second.Id, 6m, "Falsche Adresse"), (first.Id, 4m, "Falsche Adresse")], cancelled.Select(e => (e.DeliveryId, e.Lines.Single().Quantity, e.Reason!)));
        Assert.Equal("LS-2026-0003", (await app.ShipAsync(admin, order, 10m)).Number);
    }

    [DatabaseFact]
    public async Task Nothing_more_is_delivered_from_an_order_that_is_not_open()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var draft = await app.OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m));
        Assert.Equal("source_not_issued", await CodeAsync(() => app.PackAsync(admin, draft)));
        Assert.Equal("not_found", await CodeAsync(() => app.DeliveriesAsync(admin, d => d.CreateFromOrderAsync(Guid.NewGuid()))));

        // completed with a rest: no new one; its last delivery taken back opens it again
        var order = await app.ActAsync(admin, draft, OrderActions.Confirm);
        var delivery = await app.ShipAsync(admin, order, 4m);
        await app.ActAsync(admin, await app.NowAsync(admin, order.Id), OrderActions.Complete);
        Assert.Equal(DeliveryService.OrderCompleted, await CodeAsync(() => app.PackAsync(admin, order)));
        await app.TakeBackAsync(admin, delivery.Id);
        Assert.Equal((OrderStates.Confirmed, 10m), ((await app.NowAsync(admin, order.Id)).State, (await app.PackAsync(admin, order)).Lines.Single().Quantity));

        // an order with a delivery note is not cancelled over its head
        var other = await OrderAsync(admin, SalesFactory.Line("Kabel", 2m, 5m));
        await app.ShipAsync(admin, other, 1m);
        other = await app.NowAsync(admin, other.Id);
        Assert.Equal(OrderStates.PartlyDelivered, other.State);
        Assert.Equal("action_not_allowed", await CodeAsync(() => app.ActAsync(admin, other, OrderActions.Cancel, "Weg")));
    }

    [DatabaseFact]
    public async Task Delivery_numbers_have_no_gap_when_two_are_issued_at_once()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var drafts = new List<DeliveryDto>();
        for (var i = 0; i < 4; i++)
        {
            var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m));
            drafts.Add(await app.PackAsync(admin, order, 4m));
            drafts.Add(await app.PackAsync(admin, order, 6m));
        }

        // one that fails while it is issued leaves no hole
        app.Probe.FailingIssue[company] = true;
        await Assert.ThrowsAnyAsync<Exception>(() => app.DeliveriesAsync(admin, d => d.IssueAsync(drafts[0].Id, drafts[0].Revision)));
        app.Probe.FailingIssue.TryRemove(company, out _);

        var issued = await Task.WhenAll(drafts.Select(x => Task.Run(() => app.DeliveriesAsync(admin, d => d.IssueAsync(x.Id, x.Revision)))));
        Assert.Equal(Enumerable.Range(1, 8).Select(n => $"LS-2026-{n:0000}"), issued.Select(d => d.Number!).Order(StringComparer.Ordinal));
        Assert.Equal(4, (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(SalesDocuments.Order, State: OrderStates.Delivered)))).Total);

        // the same draft twice at once: one of them issues it
        var again = await app.PackAsync(admin, await OrderAsync(admin, SalesFactory.Line("Kabel", 1m, 5m)));
        var codes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => CodeAsync(() => app.DeliveriesAsync(admin, d => d.IssueAsync(again.Id, again.Revision))))));
        Assert.Single(codes, c => c is null);
        Assert.Single(await app.EventsAsync<DeliveryIssuedEvent>(company, SalesEvents.DeliveryIssued), e => e.DeliveryId == again.Id);
    }

    [DatabaseFact]
    public async Task Two_drafts_made_at_once_share_what_is_open()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        for (var round = 0; round < 3; round++)
        {
            var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m));
            var codes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => CodeAsync(() => app.PackAsync(admin, order, 5m)))));
            Assert.Equal([null, null, "quantity_exceeds_open", "quantity_exceeds_open"], codes.Order(StringComparer.Ordinal));
            Assert.Equal([0m], await app.OpenAsync(admin, order.Id));
        }
    }

    [DatabaseFact]
    public async Task With_the_setting_a_draft_has_its_number_already()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.SetAsync(company, (SalesModule.DeliveryNumberAt, "Created"));
        var draft = await app.PackAsync(admin, await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 2m, 100m)));
        Assert.Equal(("LS-2026-0001", DeliveryStates.Draft), (draft.Number, draft.State));
        Assert.Equal("LS-2026-0001", (await app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id, draft.Revision))).Number);
    }

    [DatabaseFact]
    public async Task The_paper_has_the_address_and_the_lines_and_no_price()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await OrderAsync(admin, SalesFactory.Line("Deckenlautsprecher DL-6", 8m, 1234.56m, 10m), SalesFactory.TextLine("Montage nach Absprache."));
        var draft = await app.PackAsync(admin, order);
        draft = await app.DeliveriesAsync(admin, d => d.UpdateAsync(draft.Id, new DeliveryInput { ShippingMethod = "Spedition", TrackingNumber = "JD0146", Packages = 3m, Weight = 12.5m, DeliveryDate = new DateOnly(2026, 6, 18) }, draft.Revision));
        Assert.Contains("ENTWURF", await app.PdfTextAsync(admin, draft.Id), StringComparison.OrdinalIgnoreCase);
        var delivery = await app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id, draft.Revision));

        // the text of a page has no blanks between the words
        var text = Squeezed(await app.PdfTextAsync(admin, delivery.Id));
        Assert.All(
            ["Lieferschein", "LS-2026-0001", "Anlieferung Hof", "Elbchaussee 209", "22605 Hamburg", "Deckenlautsprecher DL-6", "8 Stk", "Montage nach Absprache.", "Spedition", "JD0146", "12,5", "18.06.2026", "Ware erhalten", "Unterschrift"],
            part => Assert.Contains(Squeezed(part), text, StringComparison.OrdinalIgnoreCase));
        Assert.All(Prices, price => Assert.DoesNotContain(price, text, StringComparison.Ordinal));
        Assert.DoesNotContain("\u20ac", text, StringComparison.Ordinal);
        Assert.DoesNotContain("EUR", text, StringComparison.Ordinal);

        // in English for a customer who reads English
        var english = await app.PackAsync(admin, await OrderAsync(admin, SalesFactory.Line("Speaker", 1m, 9m)));
        await app.DeliveriesAsync(admin, d => d.UpdateAsync(english.Id, new DeliveryInput { Language = "en" }, english.Revision));
        text = Squeezed(await app.PdfTextAsync(admin, english.Id));
        Assert.Contains("Deliverynote", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Goodsreceived", text, StringComparison.OrdinalIgnoreCase);
    }

    [DatabaseFact]
    public async Task The_paper_names_the_customer_the_items_and_their_numbers()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.ItemAsync(admin, "DL-6", "Deckenlautsprecher", 89m);
        var order = await OrderAsync(admin, SalesFactory.Line(item, 8m));
        var delivery = await app.ShipAsync(admin, order, 4m);
        var text = Squeezed(await app.PdfTextAsync(admin, delivery.Id));
        Assert.Contains("Caf\u00e9ElbblickAnlieferungHofElbchaussee20922605Hamburg", text, StringComparison.Ordinal);
        Assert.Contains("Pos.Artikel", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Leistung", text, StringComparison.Ordinal);
        Assert.Matches("DeckenlautsprecherDL-6|DL-6Deckenlautsprecher", text);

        // the order as before; both languages have their word
        text = Squeezed(await app.PdfTextAsync(admin, order.Id));
        Assert.Contains("Leistung", text, StringComparison.Ordinal);
        Assert.DoesNotContain("DL-6", text, StringComparison.Ordinal);
        var english = await app.PackAsync(admin, order, 1m);
        await app.DeliveriesAsync(admin, d => d.UpdateAsync(english.Id, new DeliveryInput { Language = "en" }, english.Revision));
        text = Squeezed(await app.PdfTextAsync(admin, english.Id));
        Assert.Contains("Item", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Description", text, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task With_more_allowed_a_line_still_goes_only_its_own_way()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.AllowOverAsync(company);
        var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m), SalesFactory.Line("Abzug", -1m, 50m));
        var draft = await app.ChangeAsync(admin, await app.PackAsync(admin, order), 10m, 1m);
        Assert.Equal([("quantity_exceeds_open", draft.Lines[1].Id)], (await app.NowAsync(admin, draft.Id)).Problems.Where(p => p.Blocking).Select(p => (p.Code, p.LineId!.Value)));
        Assert.Equal("document_problems", await CodeAsync(() => app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id, draft.Revision))));
        draft = await app.ChangeAsync(admin, draft, 10m, -2m);
        await app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id, draft.Revision));
        Assert.Equal(OrderStates.Delivered, (await app.NowAsync(admin, order.Id)).State);

        // nothing is open any more: one more deduction is still more of the same, one the other way is not
        Assert.Null(await CodeAsync(() => app.PackAsync(admin, order, 0m, -1m)));
        var again = await app.PackAsync(admin, order, 1m);
        Assert.Equal("invalid", await CodeAsync(() => app.PackAsync(admin, order, -1m)));
        Assert.Contains((await app.NowAsync(admin, (await app.ChangeAsync(admin, again, -1m)).Id)).Problems, p => p.Code == "quantity_exceeds_open");
    }

    [DatabaseFact]
    public async Task A_completed_order_makes_no_delivery_on_any_way_of_its_page()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m));
        var page = "/sales/Orders/Details?id=" + order.Id;

        // the button of the page while the order is open
        var form = page + "&handler=Successor";
        using (var made = await client.PostFormAsync(page, new Dictionary<string, string> { ["target"] = SalesDocuments.Delivery }, form))
        {
            Assert.StartsWith("/sales/Deliveries/Edit?id=", made.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        var draft = (await app.DeliveriesAsync(admin, d => d.ListAsync(new DeliveryQuery()))).Items.Single();
        var delivery = await app.ChangeAsync(admin, (await app.DeliveriesAsync(admin, d => d.GetAsync(draft.Id)))!, 4m);
        await app.DeliveriesAsync(admin, d => d.IssueAsync(delivery.Id, delivery.Revision));
        await app.ActAsync(admin, await app.NowAsync(admin, order.Id), OrderActions.Complete);
        using (var refused = await client.PostFormAsync(page, new Dictionary<string, string> { ["target"] = SalesDocuments.Delivery }, form))
        {
            var html = refused.StatusCode == HttpStatusCode.Redirect ? await client.GetStringAsync(refused.Headers.Location) : await refused.Content.ReadAsStringAsync();
            Assert.Contains("Der Auftrag ist abgeschlossen.", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        }

        Assert.Equal(1, (await app.DeliveriesAsync(admin, d => d.ListAsync(new DeliveryQuery()))).Total);
    }

    [DatabaseFact]
    public async Task An_empty_list_of_deliveries_says_so_in_plain_words()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        Assert.Contains("Noch kein Lieferschein.", Body(await client.AssertPageAsync("/sales/Deliveries")), StringComparison.Ordinal);
        using var english = app.ClientAs(admin with { Language = "en" });
        Assert.Contains("No delivery note yet.", Body(await english.AssertPageAsync("/sales/Deliveries")), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Whoever_reads_only_deliveries_never_meets_a_price()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var worker = TestActors.Person(company, SalesModule.DeliveriesRead, SalesModule.DeliveriesWrite, SalesModule.DeliveriesIssue);
        var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 8m, 1234.56m, 10m));
        var delivery = await app.ShipAsync(admin, order, 4m);
        var draft = await app.PackAsync(admin, order, 1m);
        using var client = app.ClientAs(worker);

        async Task NoPriceAsync()
        {
            foreach (var path in new[]
            {
                Api + "deliveries", Api + "deliveries/" + delivery.Id, Api + "deliveries/" + draft.Id, "/api/apps/v1/changes",
                "/sales/Deliveries", "/sales/Deliveries/Details?id=" + delivery.Id, "/sales/Deliveries/Edit?id=" + draft.Id, "/sales/Deliveries/Line?id=" + draft.Id + "&line=" + draft.Lines[0].Id,
            })
            {
                var text = path.StartsWith("/api", StringComparison.Ordinal) ? (await client.JsonAsync(path)).GetRawText() : Body(await client.AssertPageAsync(path));
                if (path.Contains(delivery.Id.ToString("D"), StringComparison.Ordinal) || path.Contains(draft.Id.ToString("D"), StringComparison.Ordinal))
                {
                    Assert.Contains("Lautsprecher", text, StringComparison.Ordinal);
                }

                Assert.All(Prices, price => Assert.False(text.Contains(price, StringComparison.Ordinal), $"{path} shows {price}"));
                Assert.False(text.Contains("unitPrice\":1", StringComparison.OrdinalIgnoreCase), path + " has a price");
            }

            foreach (var id in new[] { delivery.Id, draft.Id })
            {
                using var pdf = await client.GetAsync(new Uri($"{Api}deliveries/{id}/pdf", UriKind.Relative));
                Assert.Equal((HttpStatusCode.OK, "application/pdf"), (pdf.StatusCode, pdf.Content.Headers.ContentType?.MediaType));
                Assert.All(Prices, price => Assert.DoesNotContain(price, DeliveryKitText(pdf).GetAwaiter().GetResult(), StringComparison.Ordinal));
            }
        }

        await NoPriceAsync();

        // the core gives none either, to nobody: not in the document, the list, the chain or the history of changes
        var stored = await app.NowAsync(worker, delivery.Id);
        Assert.Equal((0m, 0m, 0m), (stored.Totals.Gross, stored.Lines[0].UnitPrice, stored.Lines[0].Amount));
        Assert.All((await app.DocsAsync(worker, d => d.ListAsync(new DocumentQuery(SalesDocuments.Delivery)))).Items, i => Assert.Equal((0m, 0m), (i.NetTotal, i.GrossTotal)));
        var changes = await app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(DocumentRecord.Type, delivery.Id)));
        Assert.NotEmpty(changes.Items);
        Assert.All(Prices, price => Assert.DoesNotContain(price, System.Text.Json.JsonSerializer.Serialize(changes), StringComparison.Ordinal));

        // the company prints prices: still not for them, only for whoever may read orders
        await app.SetAsync(company, (SalesModule.DeliveryShowPrices, "true"));
        await NoPriceAsync();
        var priced = await app.ShipAsync(admin, order, 2m);
        Assert.Contains("1.234,56", Squeezed(await app.PdfTextAsync(admin, priced.Id)), StringComparison.Ordinal);
        Assert.All(Prices, price => Assert.False(Squeezed(app.PdfTextAsync(worker, priced.Id).GetAwaiter().GetResult()).Contains(price, StringComparison.Ordinal)));
        Assert.Equal("LS-2026-0002", (await app.DeliveriesAsync(worker, d => d.GetAsync(priced.Id)))!.Number);
        Assert.Equal("forbidden", await CodeAsync(() => app.DeliveriesAsync(worker, d => d.OpenQuantitiesAsync(order.Id))));

        // nor which order it was: not in the answers, not on the pages, not through the search
        foreach (var path in new[] { Api + "deliveries", Api + "deliveries/" + delivery.Id, "/sales/Deliveries", "/sales/Deliveries/Details?id=" + delivery.Id, "/sales/Deliveries/Edit?id=" + draft.Id })
        {
            var text = await client.TextAsync(path);
            Assert.All([order.Number!, order.Id.ToString("D"), order.Lines[0].Id.ToString("D")], secret => Assert.False(text.Contains(secret, StringComparison.OrdinalIgnoreCase), $"{path} tells the order"));
        }

        Assert.Equal(0, (await app.DeliveriesAsync(worker, d => d.ListAsync(new DeliveryQuery(order.Number)))).Matching);
        Assert.Equal(3, (await app.DeliveriesAsync(admin, d => d.ListAsync(new DeliveryQuery(order.Number)))).Matching);
    }

    [DatabaseFact]
    public async Task The_api_makes_changes_issues_and_deletes_deliveries()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m));
        var line = order.Lines[0].Id;
        var open = Assert.Single(await client.GetJsonAsync<List<DocumentOpenQuantity>>($"{Api}orders/{order.Id}/open-quantities"));
        Assert.Equal((line, 10m, 10m), (open.LineId, open.Quantity, open.Open));

        // the id of the client: asked twice, one delivery note
        var id = Guid.NewGuid();
        var input = new OrderToDeliveryInput([new SuccessorLineInput(line, 4m)], id);
        using (var made = await client.PostJsonAsync($"{Api}orders/{order.Id}/deliveries", input))
        {
            Assert.Equal((HttpStatusCode.Created, "sales/deliveries/" + id), (made.StatusCode, made.Headers.Location?.ToString()));
        }

        using (var again = await client.PostJsonAsync($"{Api}orders/{order.Id}/deliveries", input))
        {
            Assert.Equal((HttpStatusCode.OK, id), (again.StatusCode, (await again.Content.ReadFromJsonAsync<DeliveryDto>(PageKit.Json))!.Id));
        }

        Assert.Equal(6m, (await client.GetJsonAsync<List<DocumentOpenQuantity>>($"{Api}orders/{order.Id}/open-quantities")).Single().Open);
        using (var over = await client.PostJsonAsync($"{Api}orders/{order.Id}/deliveries", new OrderToDeliveryInput([new SuccessorLineInput(line, 7m)])))
        {
            await over.ProblemAsync(HttpStatusCode.UnprocessableEntity, "quantity_exceeds_open");
        }

        // changed with the revision that was seen; without its lines they stay
        var draft = await client.GetJsonAsync<DeliveryDto>($"{Api}deliveries/{id}");
        using (var changed = await client.PutAsJsonAsync($"{Api}deliveries/{id}", new DeliveryInput { TrackingNumber = "JD0146", Packages = 2m, Revision = draft.Revision }, PageKit.Json))
        {
            var after = (await changed.Content.ReadFromJsonAsync<DeliveryDto>(PageKit.Json))!;
            Assert.Equal((HttpStatusCode.OK, "JD0146", 2m, 4m), (changed.StatusCode, after.TrackingNumber, after.Packages, after.Lines.Single().Quantity));
        }

        using (var late = await client.PutAsJsonAsync($"{Api}deliveries/{id}", new DeliveryInput { TrackingNumber = "X", Revision = draft.Revision }, PageKit.Json))
        {
            var problem = await late.ProblemAsync(HttpStatusCode.Conflict, "conflict");
            Assert.Equal("JD0146", problem.GetProperty("current").GetProperty("trackingNumber").GetString());
        }

        // issued and cancelled through the actions; nothing else is one
        draft = await client.GetJsonAsync<DeliveryDto>($"{Api}deliveries/{id}");
        Assert.Equal([DeliveryActions.Issue], draft.Actions.Select(a => a.Action));
        var issued = await client.PostJsonAsync<DocumentActionInput, DeliveryDto>($"{Api}deliveries/{id}/actions/issue", new DocumentActionInput(draft.Revision));
        Assert.Equal(("LS-2026-0001", "issued"), (issued.Number, issued.State));
        using (var unknown = await client.PostJsonAsync($"{Api}deliveries/{id}/actions/bill", new DocumentActionInput(issued.Revision)))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        }

        Assert.Equal([DeliveryActions.Cancel], issued.Actions.Select(a => a.Action));
        var cancelled = await client.PostJsonAsync<DocumentActionInput, DeliveryDto>($"{Api}deliveries/{id}/actions/cancel", new DocumentActionInput(issued.Revision, "Doppelt"));
        Assert.Equal(("cancelled", "Doppelt", 0), (cancelled.State, cancelled.StateReason, cancelled.Actions.Count));

        // a draft is deleted; an order has no way in here
        var other = await client.PostJsonAsync<object, DeliveryDto>($"{Api}orders/{order.Id}/deliveries", new { });
        using (var delete = new HttpRequestMessage(HttpMethod.Delete, new Uri($"{Api}deliveries/{other.Id}", UriKind.Relative)) { Content = JsonContent.Create(new DocumentActionInput(other.Revision)) })
        using (var gone = await client.SendAsync(delete))
        {
            Assert.Equal(HttpStatusCode.NoContent, gone.StatusCode);
        }

        foreach (var nothing in new[] { other.Id, order.Id })
        {
            using var missing = await client.GetAsync(new Uri($"{Api}deliveries/{nothing}", UriKind.Relative));
            await missing.ProblemAsync(HttpStatusCode.NotFound, "not_found");
        }

        // the list finds a delivery note by the number of its order
        Assert.Equal(id, Assert.Single((await client.GetJsonAsync<DocumentPage>($"{Api}deliveries?q={order.Number}")).Items).Id);
        Assert.Empty((await client.GetJsonAsync<DocumentPage>($"{Api}deliveries?q={order.Number}&state=issued")).Items);
    }

    [DatabaseFact]
    public async Task Each_step_needs_its_right_and_the_module()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m));
        var delivery = await app.PackAsync(admin, order, 4m);
        var reader = TestActors.Person(company, SalesModule.DeliveriesRead);
        var writer = TestActors.Person(company, SalesModule.DeliveriesRead, SalesModule.DeliveriesWrite, SalesModule.OrdersRead);
        Assert.Empty((await app.DeliveriesAsync(reader, d => d.GetAsync(delivery.Id)))!.Actions);
        Assert.Equal("forbidden", await CodeAsync(() => app.PackAsync(reader, order, 1m)));
        Assert.Equal("forbidden", await CodeAsync(() => app.DeliveriesAsync(reader, d => d.UpdateAsync(delivery.Id, new DeliveryInput()))));
        Assert.Equal("forbidden", await CodeAsync(() => app.DeliveriesAsync(writer, d => d.IssueAsync(delivery.Id))));
        Assert.Equal(1m, (await app.PackAsync(writer, order, 1m)).Lines.Single().Quantity);
        Assert.Equal("forbidden", await CodeAsync(() => app.DeliveriesAsync(TestActors.Person(company, SalesModule.OrdersRead), d => d.GetAsync(delivery.Id))));

        // without the right to read them there is no tab, no page and no menu
        using var client = app.ClientAs(TestActors.Person(company, SalesModule.OrdersRead));
        Assert.DoesNotContain("/sales/OrderDeliveries", await client.AssertPageAsync("/sales/Orders/Details?id=" + order.Id), StringComparison.Ordinal);
        foreach (var path in new[] { "/sales/OrderDeliveries?id=" + order.Id, "/sales/Deliveries", "/sales/Deliveries/Details?id=" + delivery.Id })
        {
            using var page = await client.GetAsync(new Uri(path, UriKind.Relative));
            Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        }

        // another company never sees it
        var stranger = TestActors.Admin(await app.CompanyAsync("Fremd"));
        Assert.Null(await app.DeliveriesAsync(stranger, d => d.GetAsync(delivery.Id)));
        await app.WhileOffAsync(company, async () =>
        {
            using var off = await app.ClientAs(admin).GetAsync(new Uri(Api + "deliveries/" + delivery.Id, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, off.StatusCode);
        });
    }

    [DatabaseFact]
    public async Task Search_finds_a_delivery_and_the_order_has_a_tab_with_its_deliveries()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 1000.5m, 100m));
        using var client = app.ClientAs(admin);
        var tab = "/sales/OrderDeliveries?id=" + order.Id;
        Assert.Contains(tab, await client.AssertPageAsync("/sales/Orders/Details?id=" + order.Id), StringComparison.Ordinal);
        var html = Body(await client.AssertPageAsync(tab, order.Number));
        Assert.Contains("data-delivery-new", html, StringComparison.Ordinal);
        Assert.Contains("1.000,5\u00a0Stk", html, StringComparison.Ordinal);

        // the button makes a draft with everything open, and says so there
        using (var made = await client.PostFormAsync(tab, new Dictionary<string, string>(), "/sales/OrderDeliveries?handler=Create&id=" + order.Id))
        {
            Assert.Equal(HttpStatusCode.Redirect, made.StatusCode);
            Assert.StartsWith("/sales/Deliveries/Edit?id=", made.Headers.Location!.ToString(), StringComparison.Ordinal);
            Assert.Contains("Der Lieferschein ist angelegt.", await client.AssertPageAsync(made.Headers.Location.ToString()), StringComparison.Ordinal);
        }

        html = Body(await client.AssertPageAsync(tab));
        Assert.DoesNotContain("data-delivery-new", html, StringComparison.Ordinal);
        Assert.Contains("Im Entwurf", html, StringComparison.Ordinal);

        // the address of the button once more: nothing is open, said on the tab
        using (var none = await client.PostFormAsync("/sales/Orders/Details?id=" + order.Id, new Dictionary<string, string>(), "/sales/OrderDeliveries?handler=Create&id=" + order.Id))
        {
            Assert.Contains("Alles aus diesem Auftrag steht schon auf Lieferscheinen.", WebUtility.HtmlDecode(await none.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        var draft = (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(SalesDocuments.Delivery)))).Items.Single();
        var delivery = await app.DeliveriesAsync(admin, d => d.IssueAsync(draft.Id));
        var found = Assert.Single((await app.AsAsync(admin, sp => sp.GetRequiredService<ISearch>().SearchAsync(delivery.Number!))).Groups.SelectMany(g => g.Items));
        Assert.Equal((SalesDocuments.Delivery, delivery.Id, "Lieferschein LS-2026-0001"), (found.Record.Type, found.Record.Id, found.Title));
        Assert.Contains("LS-2026-0001", Body(await client.AssertPageAsync("/sales/Deliveries?q=" + order.Number)), StringComparison.Ordinal);

        // English reads the same numbers its own way
        using var english = app.ClientAs(admin with { Language = "en" });
        Assert.Contains("1,000.5\u00a0Stk", Body(await english.AssertPageAsync(tab)), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_editor_takes_quantities_and_the_address_and_keeps_what_was_typed()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var order = await OrderAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 100m), SalesFactory.Line("Kabel", 3m, 20m));
        var draft = await app.PackAsync(admin, order);
        var edit = "/sales/Deliveries/Edit?id=" + draft.Id;
        var html = Body(await client.AssertPageAsync(edit));
        Assert.All(["Elbchaussee 209", "Lieferdatum", "Versandart", "Lautsprecher"], part => Assert.Contains(part, html, StringComparison.Ordinal));
        Assert.All(["kind=item", "data-doc-totals", "Einzelpreis", "Zahlungsziel"], part => Assert.DoesNotContain(part, html, StringComparison.Ordinal));

        // a new one starts at an order
        using (var direct = await client.GetAsync(new Uri("/sales/Deliveries/Edit", UriKind.Relative)))
        {
            Assert.Equal((HttpStatusCode.Redirect, "/sales/Deliveries"), (direct.StatusCode, direct.Headers.Location?.ToString()));
        }

        Assert.Contains("Dieser Beleg entsteht aus einem Auftrag.", await client.AssertPageAsync("/sales/Deliveries"), StringComparison.Ordinal);

        // a number that is none: nothing is stored, everything typed is still there
        var fields = EditorForms.FormOf(await client.GetStringAsync(new Uri(edit, UriKind.Relative)));
        fields["Input.Fields[weight]"] = "schwer";
        fields["Input.Fields[trackingNumber]"] = "JD0146";
        fields["Input.Shipping.Street"] = "Hafenstr. 7";
        using (var wrong = await client.PostFormAsync(edit, fields, edit + "&handler=Save"))
        {
            html = WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.All(["schwer", "JD0146", "Hafenstr. 7"], part => Assert.Contains(part, html, StringComparison.Ordinal));
        }

        fields["Input.Fields[weight]"] = "12,5";
        using (var saved = await client.PostFormAsync(edit, fields, edit + "&handler=Save"))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var now = (await app.DeliveriesAsync(admin, d => d.GetAsync(draft.Id)))!;
        Assert.Equal(("JD0146", 12.5m, "Hafenstr. 7", 2, order.ContactId), (now.TrackingNumber, now.Weight, now.ShippingAddress?.Street, now.Lines.Count, now.ContactId));

        // a line: quantity on its own page, then the next one, then back
        var page = $"/sales/Deliveries/Line?id={draft.Id}&line={now.Lines[0].Id}";
        html = Body(await client.AssertPageAsync(page));
        Assert.Contains("data-line-next", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Line.UnitPrice", html, StringComparison.Ordinal);
        var line = EditorForms.FormOf(await client.GetStringAsync(new Uri(page, UriKind.Relative)), "line-form");
        line["Line.Quantity"] = "4";
        using (var next = await client.PostFormAsync(page, line, page + "&handler=Save&next=true"))
        {
            Assert.Equal($"/sales/Deliveries/Line?id={draft.Id}&line={now.Lines[1].Id}", next.Headers.Location?.ToString());
        }

        // a quantity that is none: it is still there, and so is the unit beside it
        line = EditorForms.FormOf(await client.GetStringAsync(new Uri(page, UriKind.Relative)), "line-form");
        line["Line.Quantity"] = "vier";
        using (var unread = await client.PostFormAsync(page, line, page + "&handler=Save"))
        {
            html = WebUtility.HtmlDecode(await unread.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, unread.StatusCode);
            Assert.Contains("value=\"vier\"", html, StringComparison.Ordinal);
            Assert.Matches("data-doc-fixed-unit[^>]*>\\s*Stk", html);
        }

        Assert.DoesNotContain("data-line-next", Body(await client.AssertPageAsync($"/sales/Deliveries/Line?id={draft.Id}&line={now.Lines[1].Id}")), StringComparison.Ordinal);
        Assert.Equal([4m, 3m], (await app.DeliveriesAsync(admin, d => d.GetAsync(draft.Id)))!.Lines.Select(l => l.Quantity));
        Assert.Equal([6m, 0m], await app.OpenAsync(admin, order.Id));

        // the prices of the order are still under it: the invoice will need them
        Assert.Equal(100m, (await app.NowAsync(admin, order.Id)).Lines[0].UnitPrice);
    }

    /// <summary>What a price of the order looks like, in either language or in JSON.</summary>
    private static readonly string[] Prices = ["1.234,56", "1,234.56", "1234.56", "1234,56", "4.444,42", "4444.42", "1.111,10", "1111.1"];

    private async Task<DocumentDto> OrderAsync(BizActor actor, params DocumentLineInput[] lines) => await app.ActAsync(actor, await app.OrderAsync(actor, lines), OrderActions.Confirm);

    private static async Task<string> DeliveryKitText(HttpResponseMessage response)
    {
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(await response.Content.ReadAsByteArrayAsync());
        return Squeezed(string.Join('\n', pdf.GetPages().Select(p => p.Text)));
    }

    private static string Squeezed(string text) => Regex.Replace(text, @"[\s\u00a0\u202f]+", string.Empty);

    /// <summary>The page without its frame.</summary>
    private static string Body(string html) => html[html.IndexOf("<main", StringComparison.Ordinal)..];
}
