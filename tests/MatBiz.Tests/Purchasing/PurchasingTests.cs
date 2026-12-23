using System.Net;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Events;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatBiz.Tests.Purchasing;

/// <summary>Conditions, orders and their goods receipts (W-03).</summary>
[Collection(PurchasingCollection.Name)]
public sealed class PurchasingTests(PurchasingFactory app)
{
    private const string Api = PurchasingFactory.Api;

    [DatabaseFact]
    public async Task An_order_takes_the_suppliers_price_and_its_goods_arrive_in_parts()
    {
        var (company, admin) = await app.CompanyAsync();
        var supplier = await app.SupplierAsync(admin);
        var (cable, player) = (await app.ItemAsync(admin, "Kabel", purchase: 1m), await app.ItemAsync(admin, "Plattenspieler"));
        await app.ConditionAsync(admin, supplier, cable, 31.4567m, sku: "HVS-2250");
        await app.ConditionAsync(admin, supplier, player, 860m);

        // the supplier's price and number stand in the lines, net, never the sales price
        var draft = await app.DraftAsync(admin, supplier, (cable, 12m), (player, 4m));
        Assert.Equal((PurchaseOrderStates.Draft, (string?)null, PriceModeNet), (draft.State, draft.Number, draft.PriceMode.ToString()));
        Assert.Equal([31.4567m, 860m], draft.Lines.Select(l => l.UnitPrice));
        Assert.Equal("HVS-2250", draft.Lines[0].Fields[PurchasingDocuments.SupplierSku].GetString());
        Assert.Equal(Rounding(12m * 31.4567m) + 3440m, draft.Totals.Net);

        var order = await app.ActAsync(admin, draft, PurchaseOrderActions.Place);
        Assert.Equal((PurchaseOrderStates.Ordered, "B-2026-0001"), (order.State, order.Number));
        var placed = Assert.Single(await app.EventsAsync<PurchaseOrderEvent>(company.Id, PurchasingEvents.OrderPlaced));
        Assert.Equal((order.Id, order.Totals.Net, "HVS-2250"), (placed.OrderId, placed.Net, placed.Lines[0].SupplierSku));

        // a part of one line
        var first = await app.ReceiveAsync(admin, order, 5m, 0m);
        Assert.Equal((ReceiptStates.Booked, "WE-2026-0001", order.Number), (first.State, first.Number, first.OrderNumber));
        Assert.Equal(PurchaseOrderStates.PartiallyReceived, await app.StateAsync(admin, order.Id));
        Assert.Equal([7m, 4m], await app.OpenAsync(admin, order.Id));
        Assert.Contains(await app.ReceiptsAsync(admin, r => r.ExpectedAsync()), o => o.OrderId == order.Id && o.Lines.Sum(l => l.Open) == 11m);

        // the rest with one call: nothing is expected any more
        var second = await app.ReceiveAsync(admin, order);
        Assert.Equal([7m, 4m], second.Lines.Select(l => l.Quantity));
        Assert.Equal(PurchaseOrderStates.Received, await app.StateAsync(admin, order.Id));
        Assert.DoesNotContain(await app.ReceiptsAsync(admin, r => r.ExpectedAsync()), o => o.OrderId == order.Id);
        Assert.Equal("nothing_open", await DeliveryKit.CodeAsync(() => app.ReceiveAsync(admin, order)));
        Assert.Equal([false, true], (await app.EventsAsync<GoodsReceivedEvent>(company.Id, PurchasingEvents.GoodsReceived)).Select(e => e.Complete));
    }

    [DatabaseFact]
    public async Task Order_numbers_have_no_gap_and_a_placed_order_is_fixed()
    {
        var (_, admin) = await app.CompanyAsync();
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 10m);

        // drafts take no number, whatever becomes of them
        var gone = await app.DraftAsync(admin, supplier, (item, 1m));
        var drafts = new List<DocumentDto>();
        for (var i = 0; i < 4; i++)
        {
            drafts.Add(await app.DraftAsync(admin, supplier, (item, 1m)));
        }

        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(gone.Id, gone.Revision);
            return true;
        });
        var placed = await Task.WhenAll(drafts.Select(d => Task.Run(() => app.ActAsync(admin, d, PurchaseOrderActions.Place))));
        Assert.Equal(["B-2026-0001", "B-2026-0002", "B-2026-0003", "B-2026-0004"], placed.Select(p => p.Number).Order(StringComparer.Ordinal));

        var order = placed[0];
        var input = MatBiz.Kernel.Documents.Editing.DocumentInputs.From(order);
        Assert.NotNull(await DeliveryKit.CodeAsync(() => app.DocsAsync(admin, d => d.UpdateAsync(order.Id, input with { Subject = "Anders" }, order.Revision))));
        Assert.Equal(order.Subject, (await app.NowAsync(admin, order.Id)).Subject);
    }

    [DatabaseFact]
    public async Task More_than_open_is_refused_unless_the_company_allows_it()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 10m);
        var order = await app.PlacedAsync(admin, supplier, (item, 10m));
        Assert.Equal("quantity_exceeds_open", await DeliveryKit.CodeAsync(() => app.ReceiveAsync(admin, order, 11m)));

        // nothing was left behind by the refusal
        Assert.Equal([10m], await app.OpenAsync(admin, order.Id));
        Assert.Empty(await app.ReceiptsAsync(admin, r => r.ListAsync(order.Id)));

        // two people book six of the ten at once: one of them gets it
        var codes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => DeliveryKit.CodeAsync(() => app.ReceiveAsync(admin, order, 6m)))));
        Assert.Equal(["quantity_exceeds_open"], codes.OfType<string>());
        Assert.Equal([4m], await app.OpenAsync(admin, order.Id));

        await app.SetAsync(company.Id, ModuleIds.Purchasing, PurchasingModule.AllowOverDelivery, "true");
        await app.ReceiveAsync(admin, order, 5m);
        Assert.Equal((PurchaseOrderStates.Received, 0m), (await app.StateAsync(admin, order.Id), (await app.OpenAsync(admin, order.Id))[0]));
    }

    [DatabaseFact]
    public async Task Taking_receipts_back_opens_the_order_again_and_cancelling_closes_only_the_rest()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 10m);
        var order = await app.PlacedAsync(admin, supplier, (item, 10m));
        var (first, second) = (await app.ReceiveAsync(admin, order, 4m), await app.ReceiveAsync(admin, order));
        Assert.Equal(PurchaseOrderStates.Received, await app.StateAsync(admin, order.Id));

        // a reason is needed
        Assert.NotNull(await DeliveryKit.CodeAsync(() => app.ReceiptsAsync(admin, r => r.ReverseAsync(second.Id, null))));
        var back = await app.ReceiptsAsync(admin, r => r.ReverseAsync(second.Id, "Falsch gezaehlt"));
        Assert.Equal((ReceiptStates.Reversed, "Falsch gezaehlt"), (back.State, back.StateReason));
        Assert.Equal((PurchaseOrderStates.PartiallyReceived, 6m), (await app.StateAsync(admin, order.Id), (await app.OpenAsync(admin, order.Id))[0]));

        // the rest is cancelled: what came stays, nothing more is expected or taken
        var now = await app.NowAsync(admin, order.Id);
        Assert.NotNull(await DeliveryKit.CodeAsync(() => app.ActAsync(admin, now, PurchaseOrderActions.Cancel)));
        await app.ActAsync(admin, now, PurchaseOrderActions.Cancel, "Nicht lieferbar");
        Assert.Equal(PurchaseOrderStates.Cancelled, await app.StateAsync(admin, order.Id));
        Assert.Equal(ReceiptStates.Booked, (await app.ReceiptsAsync(admin, r => r.GetAsync(first.Id)))!.State);
        Assert.Equal([0m], await app.OpenAsync(admin, order.Id));
        Assert.NotNull(await DeliveryKit.CodeAsync(() => app.ReceiveAsync(admin, order, 1m)));

        // taking back what came of a cancelled order opens nothing
        await app.ReceiptsAsync(admin, r => r.ReverseAsync(first.Id, "Zurueck"));
        Assert.Equal((PurchaseOrderStates.Cancelled, 0m), (await app.StateAsync(admin, order.Id), (await app.OpenAsync(admin, order.Id))[0]));
        var cancelled = Assert.Single(await app.EventsAsync<PurchaseOrderEvent>(company.Id, PurchasingEvents.OrderCancelled));
        Assert.Equal((PurchaseOrderStates.PartiallyReceived, "Nicht lieferbar"), (cancelled.State, cancelled.Reason));

        // all of another one taken back: ordered again
        var other = await app.PlacedAsync(admin, supplier, (item, 2m));
        var all = await app.ReceiveAsync(admin, other);
        await app.ReceiptsAsync(admin, r => r.ReverseAsync(all.Id, "Falsche Ware"));
        Assert.Equal(PurchaseOrderStates.Ordered, await app.StateAsync(admin, other.Id));
    }

    [DatabaseFact]
    public async Task A_blocked_supplier_gets_no_new_order_and_old_ones_go_on()
    {
        var (_, admin) = await app.CompanyAsync();
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 10m);
        var (placed, draft) = (await app.PlacedAsync(admin, supplier, (item, 2m)), await app.DraftAsync(admin, supplier, (item, 2m)));
        await app.ConditionsAsync(admin, c => c.SaveProfileAsync(supplier.Id, new SupplierProfileInput { IsBlocked = true, BlockReason = "Insolvent" }));
        Assert.Contains((await app.NowAsync(admin, draft.Id)).Problems, p => p.Code == PurchasingValidator.SupplierBlocked && p.Text.Contains("Insolvent", StringComparison.Ordinal));
        Assert.NotNull(await DeliveryKit.CodeAsync(() => app.ActAsync(admin, draft, PurchaseOrderActions.Place)));
        Assert.Equal(PurchaseOrderStates.Draft, await app.StateAsync(admin, draft.Id));
        await app.ReceiveAsync(admin, placed);
        Assert.Equal(PurchaseOrderStates.Received, await app.StateAsync(admin, placed.Id));
    }

    [DatabaseFact]
    public async Task Receiving_needs_its_own_right()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 10m);
        var order = await app.PlacedAsync(admin, supplier, (item, 10m));

        // whoever orders does not book goods in
        var buyer = TestActors.Person(company.Id, PurchasingModule.Read, PurchasingModule.Write);
        Assert.Equal("forbidden", await DeliveryKit.CodeAsync(() => app.ReceiveAsync(buyer, order)));
        using (var client = app.ClientAs(buyer))
        {
            using var refused = await client.PostJsonAsync($"{Api}orders/{order.Id}/receipts", new ReceiptInput());
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            using var page = await client.GetAsync(new Uri("/purchasing/Receive", UriKind.Relative));
            Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        }

        Assert.Equal([10m], await app.OpenAsync(admin, order.Id));

        // whoever books goods in need not read orders: one call, and sent twice it is booked once
        var packer = TestActors.Person(company.Id, PurchasingModule.Receive);
        using var worker = app.ClientAs(packer);
        var input = new ReceiptInput { Id = Guid.NewGuid(), DeliveryNote = "LS-1", Lines = [new ReceiptLineInput(order.Lines[0].Id, 4m)] };
        using (var made = await worker.PostJsonAsync($"{Api}orders/{order.Id}/receipts", input))
        {
            Assert.Equal((HttpStatusCode.Created, "purchasing/receipts/" + input.Id), (made.StatusCode, made.Headers.Location?.ToString()));
        }

        using (var again = await worker.PostJsonAsync($"{Api}orders/{order.Id}/receipts", input))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        Assert.Equal([6m], await app.OpenAsync(admin, order.Id));
        var receipt = await worker.GetJsonAsync<ReceiptDto>($"{Api}receipts/{input.Id}");
        Assert.Equal(("LS-1", ReceiptStates.Booked, 4m), (receipt.DeliveryNote, receipt.State, receipt.Lines.Single().Quantity));
        Assert.Equal(order.Id, Assert.Single(await worker.GetJsonAsync<List<ExpectedOrderDto>>($"{Api}receipts/expected")).OrderId);
        var back = await worker.PostJsonAsync<ReceiptReverseInput, ReceiptDto>($"{Api}receipts/{input.Id}/reverse", new ReceiptReverseInput("Falsch", receipt.Revision));
        Assert.Equal(ReceiptStates.Reversed, back.State);
        using var forbidden = await worker.GetAsync(new Uri($"{Api}orders/{order.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [DatabaseFact]
    public async Task Whoever_only_receives_never_meets_a_price()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 1234.56m, sku: "HVS-1");
        var order = await app.PlacedAsync(admin, supplier, (item, 8m));
        var receipt = await app.ReceiveAsync(admin, order, 3m);
        var draft = await app.ReceiptsAsync(admin, r => r.CreateDraftAsync(order.Id));
        await app.ReceiptsAsync(admin, async r => await r.ReverseAsync((await r.ReceiveAsync((await app.PlacedAsync(admin, supplier, (item, 1m))).Id)).Id, "Zurueck"));
        string[] prices = ["1234.56", "1.234,56", "1234,56", "1,234.56", "3703.68", "3.703,68", "9876.48", "9.876,48", "unitCost", "\u20ac"];
        var packer = TestActors.Person(company.Id, PurchasingModule.Receive);
        using var client = app.ClientAs(packer);
        foreach (var path in new[]
                 {
                     "/purchasing/Receive", "/purchasing/Receive?id=" + order.Id, "/purchasing/Receipts", "/purchasing/Receipts/Details?id=" + receipt.Id, "/purchasing/Receipts/Edit?id=" + draft.Id,
                     $"/purchasing/Receipts/Line?id={draft.Id}&line={draft.Lines[0].Id}", Api + "receipts/expected", Api + "receipts/" + receipt.Id, Api + "receipts/" + draft.Id,
                     Api + $"orders/{order.Id}/receipts", "/api/apps/v1/changes", "/", "/Todos",
                 })
        {
            var text = await client.TextAsync(path);
            Assert.All(prices, price => Assert.False(text.Contains(price, StringComparison.Ordinal), $"{path} shows {price}"));
            Assert.True(!path.Contains(receipt.Id.ToString("D"), StringComparison.Ordinal) || text.Contains("Lautsprecher", StringComparison.Ordinal), path + " shows the goods");
        }

        // no order, no condition, no proposal, no link to them and no file
        foreach (var path in new[]
                 {
                     "/purchasing", "/purchasing/Details?id=" + order.Id, "/purchasing/Conditions", "/purchasing/Reorder", Api + "orders", Api + "orders/" + order.Id, Api + $"orders/{order.Id}/pdf",
                     Api + "conditions", Api + "reorder-proposal", Api + "suppliers/" + supplier.Id, Api + $"orders/{order.Id}/chain",
                 })
        {
            using var refused = await client.GetAsync(new Uri(path, UriKind.Relative));
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, refused.StatusCode));
        }

        Assert.DoesNotContain("/purchasing/Details", await client.TextAsync("/purchasing/Receipts/Details?id=" + receipt.Id), StringComparison.Ordinal);
        Assert.All(prices, price => Assert.DoesNotContain(price, app.PdfTextAsync(packer, receipt.Id).GetAwaiter().GetResult(), StringComparison.Ordinal));

        // the core has none to give, and the event with the costs names the right to read them
        var stored = await app.NowAsync(packer, receipt.Id);
        Assert.Equal((0m, 0m, 0m), (stored.Totals.Gross, stored.Lines[0].UnitPrice, stored.Lines[0].Amount));
        var changes = await app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(DocumentRecord.Type, receipt.Id)));
        Assert.All(prices, price => Assert.DoesNotContain(price, JsonSerializer.Serialize(changes), StringComparison.Ordinal));
        var rights = app.Services.GetRequiredService<IEventTopology>().Events.Where(e => e.Type.StartsWith("purchasing.", StringComparison.Ordinal)).ToDictionary(e => e.Type, e => e.Right);
        Assert.Equal(PurchasingRights.Read, rights[PurchasingEvents.GoodsReceived]);
        Assert.Equal(PurchasingRights.Receive, rights[PurchasingEvents.GoodsReversed]);
        Assert.All(await app.EventsAsync<GoodsReversedEvent>(company.Id, PurchasingEvents.GoodsReversed), e => Assert.All(e.Lines, l => Assert.Null(l.UnitCost)));
        Assert.Equal(1234.56m, (await app.EventsAsync<GoodsReceivedEvent>(company.Id, PurchasingEvents.GoodsReceived))[0].Lines[0].UnitCost);
    }

    [DatabaseFact]
    public async Task An_item_gets_conditions_with_one_preferred_supplier()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin);
        var (first, second, third) = (await app.SupplierAsync(admin, "Eins"), await app.SupplierAsync(admin, "Zwei"), await app.SupplierAsync(admin, "Drei"));
        async Task<string[]> PreferredAsync() => [.. (await app.ConditionsAsync(admin, c => c.SourcesAsync(item.Id))).Where(c => c.IsPreferred).Select(c => c.SupplierName!)];

        // the first one is the preferred one without being asked; another one takes its place only when somebody says so
        await app.ConditionAsync(admin, first, item, 12m);
        var cheap = await app.ConditionAsync(admin, second, item, 10m);
        Assert.Equal(["Eins"], await PreferredAsync());
        var dear = await app.ConditionAsync(admin, third, item, 15m, preferred: true);
        Assert.Equal(["Drei"], await PreferredAsync());

        // one condition for each pair; the preferred one does not stop being it without another one
        Assert.Equal("condition_exists", await DeliveryKit.CodeAsync(() => app.ConditionAsync(admin, second, item, 9m)));
        await app.ConditionsAsync(admin, c => c.SaveAsync(new SupplierConditionInput { Id = dear.Id, Price = 14m, IsPreferred = false }));
        Assert.Equal(["Drei"], await PreferredAsync());

        // deleted: the cheapest of the others takes its place
        await app.ConditionsAsync(admin, async c =>
        {
            await c.DeleteAsync(dear.Id);
            return true;
        });
        Assert.Equal(["Zwei"], await PreferredAsync());
        Assert.Equal(cheap.Id, (await app.AsAsync(admin, sp => sp.GetRequiredService<PurchaseReader>().PreferredSourceAsync(item.Id)))!.Id);
    }

    [DatabaseFact]
    public async Task Two_people_who_prefer_a_supplier_at_once_leave_one()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin);
        var conditions = new List<SupplierConditionDto>();
        for (var i = 0; i < 6; i++)
        {
            conditions.Add(await app.ConditionAsync(admin, await app.SupplierAsync(admin, "Lieferant " + i), item, 10m + i));
        }

        for (var round = 0; round < 3; round++)
        {
            await Task.WhenAll(conditions.Select(c => Task.Run(() => app.ConditionsAsync(admin, s => s.SaveAsync(new SupplierConditionInput { Id = c.Id, Price = c.Price, IsPreferred = true })))))
                .WaitAsync(TimeSpan.FromSeconds(60));
            Assert.Single(await app.ConditionsAsync(admin, c => c.SourcesAsync(item.Id)), c => c.IsPreferred);
        }

        // new ones at once for an item without any: one of them is it, and nobody fails
        var other = await app.ItemAsync(admin, "Kabel");
        var suppliers = conditions.Select(c => c.SupplierId).ToList();
        await Task.WhenAll(suppliers.Select(s => Task.Run(() => app.ConditionsAsync(admin, c => c.SaveAsync(new SupplierConditionInput { SupplierId = s, ItemId = other.Id, Price = 5m }))))).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal((6, 1), ((await app.ConditionsAsync(admin, c => c.SourcesAsync(other.Id))).Count, (await app.ConditionsAsync(admin, c => c.SourcesAsync(other.Id))).Count(c => c.IsPreferred)));

        // the database allows no second one either, whoever writes it
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => app.DbAsync(company.Id, async db =>
        {
            var plain = await db.SupplierCondition.FirstAsync(c => c.ItemId == item.Id && !c.IsPreferred);
            plain.IsPreferred = true;
            return await db.SaveChangesAsync();
        }));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(refused.GetBaseException()).SqlState);
    }

    [DatabaseFact]
    public async Task Prices_need_their_own_right()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        var condition = await app.ConditionAsync(admin, supplier, item, 47.11m);
        var reader = TestActors.Person(company.Id, PurchasingModule.Read, "items.read", "contacts.read");
        Assert.Equal("forbidden", await DeliveryKit.CodeAsync(() => app.ConditionsAsync(reader, c => c.SaveAsync(new SupplierConditionInput { Id = condition.Id, Price = 1m }))));
        using (var client = app.ClientAs(reader))
        {
            // reading shows them, changing them needs the right: pages and API
            Assert.Contains("47,11", await client.TextAsync("/purchasing/Conditions"), StringComparison.Ordinal);
            Assert.DoesNotContain("/purchasing/Conditions/Edit", await client.TextAsync("/purchasing/Conditions"), StringComparison.Ordinal);
            Assert.Equal(47.11m, (await client.GetJsonAsync<PageResult<SupplierConditionDto>>(Api + "conditions")).Items.Single().Price);
            using var page = await client.GetAsync(new Uri("/purchasing/Conditions/Edit?id=" + condition.Id, UriKind.Relative));
            using var post = await client.PostJsonAsync(Api + "conditions", new SupplierConditionInput { SupplierId = supplier.Id, ItemId = item.Id, Price = 1m });
            Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (page.StatusCode, post.StatusCode));
        }

        var stranger = TestActors.Person(company.Id, "items.read", "contacts.read");
        using (var client = app.ClientAs(stranger))
        {
            using var page = await client.GetAsync(new Uri("/purchasing/Item?id=" + item.Id, UriKind.Relative));
            using var api = await client.GetAsync(new Uri(Api + "conditions", UriKind.Relative));
            Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (page.StatusCode, api.StatusCode));
        }

        var buyer = TestActors.Person(company.Id, PurchasingModule.Read, PurchasingModule.Conditions, "items.read", "contacts.read");
        using (var client = app.ClientAs(buyer))
        {
            var id = condition.Id.ToString("D");
            using var saved = await client.PostFormAsync("/purchasing/Conditions/Edit?id=" + id, new Dictionary<string, string>
            {
                ["Id"] = id, ["Revision"] = condition.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture), ["Price"] = "48,50", ["Currency"] = "EUR", ["MinQuantity"] = "2", ["LeadTimeDays"] = "3",
            });
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.Equal((48.5m, 2m, 3), await PriceAsync());
            Assert.Contains("48,50", await client.TextAsync("/purchasing/Item?id=" + item.Id), StringComparison.Ordinal);
            Assert.Contains("48,50", await client.TextAsync("/purchasing/Supplier?id=" + supplier.Id), StringComparison.Ordinal);
            using var stale = await client.PutAsync(new Uri(Api + "conditions/" + id, UriKind.Relative), System.Net.Http.Json.JsonContent.Create(new SupplierConditionInput { Price = 1m, Revision = condition.Revision }));
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }

        async Task<(decimal, decimal, int)> PriceAsync() => await app.ConditionsAsync(admin, async c => (await c.GetAsync(condition.Id))! is var now ? (now.Price, now.MinQuantity, now.LeadTimeDays) : default);
    }

    [DatabaseFact]
    public async Task The_order_goes_to_the_supplier_by_mail_and_its_paper_has_the_suppliers_numbers()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 31.5m, sku: "HVS-2250");
        await app.ConditionsAsync(admin, c => c.SaveProfileAsync(supplier.Id, new SupplierProfileInput { CustomerAccount = "KW-20457" }));
        await app.SetAsync(company.Id, ModuleIds.Purchasing, PurchasingModule.DeliveryAddressKey, "Tor 3, Speicherstr. 12, Hamburg");
        var order = await app.PlacedAsync(admin, supplier, (item, 4m));
        var mail = await app.AsAsync(admin, sp => sp.GetRequiredService<DocumentDispatchService>().ProposeAsync(order.Id));
        Assert.Equal("orders@supplier.example", mail.To);
        Assert.Contains("B-2026-0001", mail.Subject, StringComparison.Ordinal);
        Assert.NotEmpty(mail.Attachments);
        var paper = (await app.PdfTextAsync(admin, order.Id)).Replace("\u00a0", " ", StringComparison.Ordinal);
        Assert.All(["Bestellung", "HVS-2250", "KW-20457", "Tor 3", "31,50"], text => Assert.Contains(text, paper, StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task Every_page_is_drawn_and_the_forms_order_and_receive()
    {
        var (_, admin) = await app.CompanyAsync();
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        using var client = app.ClientAs(admin);
        foreach (var path in new[] { "/purchasing", "/purchasing/Receive", "/purchasing/Receipts", "/purchasing/Conditions", "/purchasing/Conditions/Edit", "/purchasing/Reorder", "/purchasing/SupplierEdit?id=" + supplier.Id })
        {
            await client.AssertPageAsync(path);
        }

        await app.ConditionAsync(admin, supplier, item, 20m);
        var order = await app.DraftAsync(admin, supplier, (item, 6m));
        await client.AssertPageAsync("/purchasing/Edit?id=" + order.Id);
        await client.AssertPageAsync($"/purchasing/Line?id={order.Id}&line={order.Lines[0].Id}");
        order = await app.ActAsync(admin, order, PurchaseOrderActions.Place);
        await client.AssertPageAsync("/purchasing/Details?id=" + order.Id);

        // "Mengen anpassen" makes a draft of everything, its lines are changed on their page; then "Alles angekommen" takes the rest
        var receive = "/purchasing/Receive?id=" + order.Id;
        await client.AssertPageAsync(receive);
        using (var part = await client.PostFormAsync(receive, new Dictionary<string, string> { ["Id"] = order.Id.ToString("D"), ["DeliveryNote"] = "LS-7", ["ReceiptDate"] = "2026-06-15" }, receive + "&handler=Part"))
        {
            Assert.StartsWith("/purchasing/Receipts/Edit?id=", part.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        var draft = Assert.Single(await app.ReceiptsAsync(admin, r => r.ListAsync(order.Id)));
        Assert.Equal((ReceiptStates.Draft, 6m, "LS-7"), (draft.State, draft.Lines.Single().Quantity, draft.DeliveryNote));
        await client.AssertPageAsync($"/purchasing/Receipts/Line?id={draft.Id}&line={draft.Lines[0].Id}");
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(draft.Id, null);
            return true;
        });
        using (var all = await client.PostFormAsync(receive, new Dictionary<string, string> { ["Id"] = order.Id.ToString("D"), ["ReceiptDate"] = "2026-06-15" }))
        {
            Assert.StartsWith("/purchasing/Receipts/Details?id=", all.Headers.Location?.ToString(), StringComparison.Ordinal);
            await client.AssertPageAsync(all.Headers.Location!.ToString());
        }

        Assert.Equal(PurchaseOrderStates.Received, await app.StateAsync(admin, order.Id));
        Assert.Contains("WE-2026-0001", await client.TextAsync("/purchasing/OrderReceipts?id=" + order.Id), StringComparison.Ordinal);
        foreach (var path in new[] { "/purchasing", "/purchasing/Receipts", "/purchasing/Conditions" })
        {
            await client.AssertPageAsync(path);
        }
    }

    private const string PriceModeNet = "Net";

    private static decimal Rounding(decimal value) => Domain.Rounding.Commercial(value, 2);
}
