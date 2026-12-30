using System.Net;
using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Todos;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Items.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Todos;
using MatBiz.Purchasing.Business;
using MatBiz.Stock.Business;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Purchasing;

/// <summary>What the review of purchasing found (W-03): each test was red before its repair.</summary>
[Collection(PurchasingCollection.Name)]
public sealed class PurchasingReviewTests(PurchasingFactory app)
{
    private const string Api = PurchasingFactory.Api;

    // ------------------------------------------------------------------------------------------------------------- goods receipts

    [DatabaseFact]
    public async Task Goods_of_a_self_assessed_order_cost_their_price_in_both_price_modes()
    {
        var (company, admin) = await app.CompanyAsync("Erwerb");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 100m);
        foreach (var taxCase in new[] { "input-intra-eu", "input-reverse-charge", "input" })
        {
            var draft = await app.DraftAsync(admin, supplier, (item, 10m));
            draft = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { PriceMode = PriceMode.Gross, TaxCase = taxCase }, draft.Revision));
            Assert.Equal((19m, 100m), (draft.Lines[0].TaxPercent, draft.Lines[0].UnitPrice));
            var order = await app.ActAsync(admin, draft, PurchaseOrderActions.Place);
            var receipt = await app.ReceiveAsync(admin, order);
            var received = (await app.EventsAsync<GoodsReceivedEvent>(company.Id, PurchasingEvents.GoodsReceived)).Single(e => e.ReceiptId == receipt.Id);

            // the net of the order is what the goods cost: nobody pays the supplier the tax of a self-assessed case
            Assert.Equal((taxCase, order.Totals.Net), (taxCase, Math.Round(received.Lines[0].UnitCost!.Value * 10m, 2)));
            Assert.Equal(taxCase == "input" ? 840.34m : 1000m, order.Totals.Net);
        }
    }

    [DatabaseFact]
    public async Task A_draft_of_a_goods_receipt_is_complete_from_its_first_save()
    {
        var (_, admin) = await app.CompanyAsync("Entwurf");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 10m);
        var north = await LocationAsync(admin);
        var order = await app.PlacedAsync(admin, supplier, (item, 4m));
        var input = new ReceiptInput { Id = Guid.NewGuid(), ReceiptDate = new DateOnly(2026, 6, 12), DeliveryNote = " LS-1 ", LocationId = north.Id };
        var draft = await app.ReceiptsAsync(admin, r => r.CreateDraftAsync(order.Id, input));

        // saved once: nobody ever meets it without date, delivery note and location
        Assert.Equal(1, draft.Revision);
        Assert.Equal((new DateOnly(2026, 6, 12), "LS-1", (Guid?)north.Id), (draft.ReceiptDate, draft.DeliveryNote, draft.LocationId));

        // the call that was cut off before the booking, sent again
        var booked = await app.ReceiptsAsync(admin, r => r.ReceiveAsync(order.Id, input));
        Assert.Equal((input.Id!.Value, ReceiptStates.Booked, "LS-1", "Lager Nord", (DateOnly?)new DateOnly(2026, 6, 12)), (booked.Id, booked.State, booked.DeliveryNote, booked.LocationName, booked.ReceiptDate));
    }

    [DatabaseFact]
    public async Task A_refused_goods_receipt_names_the_field_and_leaves_its_id_free()
    {
        var (_, admin) = await app.CompanyAsync("Abgelehnt");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 10m);
        var north = await LocationAsync(admin);
        await CloseAsync(admin, north);
        var order = await app.PlacedAsync(admin, supplier, (item, 4m));
        var id = Guid.NewGuid();
        using var client = app.ClientAs(admin);
        foreach (var (wrong, field) in new (ReceiptInput Input, string Field)[]
                 {
                     (new ReceiptInput { Id = id, ReceiptDate = new DateOnly(2026, 6, 16) }, "receiptDate"),
                     (new ReceiptInput { Id = id, LocationId = north.Id }, "locationId"),
                     (new ReceiptInput { Id = id, LocationId = Guid.NewGuid() }, "locationId"),
                     (new ReceiptInput { Id = id, DeliveryNote = new string('x', 301) }, "deliveryNote"),
                 })
        {
            using var refused = await client.PostJsonAsync($"{Api}orders/{order.Id}/receipts", wrong);
            var text = await refused.Content.ReadAsStringAsync();
            Assert.Equal((field, HttpStatusCode.UnprocessableEntity), (field, refused.StatusCode));
            Assert.Contains($"\"field\":\"{field}\"", text.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
        }

        Assert.Empty(await app.ReceiptsAsync(admin, r => r.ListAsync(order.Id)));
        using var made = await client.PostJsonAsync($"{Api}orders/{order.Id}/receipts", new ReceiptInput { Id = id, ReceiptDate = new DateOnly(2026, 6, 15) });
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        Assert.Equal(id, Assert.Single(await app.ReceiptsAsync(admin, r => r.ListAsync(order.Id))).Id);
    }

    [DatabaseFact]
    public async Task A_draft_for_a_location_out_of_use_can_take_the_only_one_left()
    {
        var (_, admin) = await app.CompanyAsync("Ein Ort");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 10m);
        var north = await LocationAsync(admin);
        var order = await app.PlacedAsync(admin, supplier, (item, 4m));
        var draft = await app.ReceiptsAsync(admin, r => r.CreateDraftAsync(order.Id, new ReceiptInput { LocationId = north.Id }));
        await CloseAsync(admin, north);
        var main = Assert.Single(await app.ReceiptsAsync(admin, r => r.LocationsAsync()));

        // the field is there with the one location that is left; chosen, the goods receipt can be booked
        var address = "/purchasing/Receipts/Edit?id=" + draft.Id;
        using var client = app.ClientAs(admin);
        var html = await client.GetStringAsync(new Uri(address, UriKind.Relative));
        Assert.Contains("data-value=\"" + main.Id.ToString("D") + "\"", html, StringComparison.Ordinal);
        var form = EditorForms.FormOf(html);
        form["Input.Fields[location]"] = main.Id.ToString("D");
        using (var saved = await client.PostFormAsync(address, form, "/purchasing/Receipts/Edit?handler=Save"))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var now = await app.NowAsync(admin, draft.Id);
        Assert.Empty(now.Problems);
        await app.ActAsync(admin, now, ReceiptActions.Book);
        Assert.Equal(main.Id, (await app.ReceiptsAsync(admin, r => r.GetAsync(draft.Id)))!.LocationId);
    }

    [DatabaseFact]
    public async Task Whoever_only_books_goods_in_has_the_expected_order_in_the_to_dos()
    {
        var (company, admin) = await app.CompanyAsync("Erwartet");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 1234.56m);
        var draft = await app.DraftAsync(admin, supplier, input => input with { Fields = With(input.Fields, PurchasingDocuments.ExpectedDate, "2026-06-15") }, (item, 8m));
        var order = await app.ActAsync(admin, draft, PurchaseOrderActions.Place);
        var refresher = app.Services.GetRequiredService<TodoRefresher>();
        await refresher.RefreshAsync(company.Id);
        var packer = TestActors.Person(company.Id, PurchasingRights.Receive);
        var point = Assert.Single(await TodosAsync(packer));
        Assert.Equal(("Wareneingang B-2026-0001 erwartet", "/purchasing/Receive?id=" + order.Id.ToString("D")), (point.Title, point.ActionHref));

        // no other right shows it, and it is gone once the goods are there
        Assert.Empty(await TodosAsync(TestActors.Person(company.Id, "stock.read")));
        await app.ReceiveAsync(admin, order);
        await refresher.RefreshAsync(company.Id);
        Assert.Empty(await TodosAsync(packer));

        async Task<IReadOnlyList<TodoDto>> TodosAsync(BizActor actor) => (await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items;
    }

    // ------------------------------------------------------------------------------------------------------------- the head of an order

    [DatabaseFact]
    public async Task Another_supplier_brings_its_own_numbers_or_none()
    {
        var (_, admin) = await app.CompanyAsync("Wechsel");
        var (first, second) = (await app.SupplierAsync(admin, "Eins"), await app.SupplierAsync(admin, "Zwei"));
        var items = new List<ItemDto>();
        foreach (var name in new[] { "Eigene Nummer", "Ohne Nummer", "Gleicher Preis", "Ohne Kondition", "Von Hand" })
        {
            items.Add(await app.ItemAsync(admin, name));
            await app.ConditionAsync(admin, first, items[^1], 10m, sku: "ALT-" + items.Count);
        }

        await app.ConditionAsync(admin, second, items[0], 9m, sku: "NEU-1");
        await app.ConditionAsync(admin, second, items[1], 8m);
        await app.ConditionAsync(admin, second, items[2], 10m, sku: "NEU-3");
        await app.ConditionAsync(admin, second, items[4], 6m, sku: "NEU-5");
        var draft = await app.DraftAsync(admin, first, [.. items.Select(i => (i, 1m))]);
        var typed = DocumentInputs.From(draft);
        draft = await app.DocsAsync(admin, d => d.UpdateAsync(
            draft.Id,
            typed with
            {
                Fields = With(typed.Fields, PurchasingDocuments.SupplierReference, "AB-99"),
                Lines =
                [
                    .. typed.Lines.Select((l, i) => i == 4 ? l with { UnitPrice = 7m } : l),
                    new DocumentLineInput { Kind = DocumentLineKind.Item, Name = "Fracht", Quantity = 1m, Unit = "St", UnitPrice = 5m, Fields = With(null, PurchasingDocuments.SupplierSku, "ALT-6") },
                ],
            },
            draft.Revision));
        Assert.Equal(["ALT-1", "ALT-2", "ALT-3", "ALT-4", "ALT-5", "ALT-6"], Numbers(draft.Lines));

        // a copy for the other supplier, then the draft itself
        var copy = await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentEditor>().PrepareAsync(PurchasingDocuments.Order, new PrepareInput(second.Id, null, draft.Id)));
        string[] theirs = ["NEU-1", "", "NEU-3", "", "NEU-5", ""];
        Assert.Equal(theirs, copy.Lines.Select(l => Number(l.Fields)));
        draft = await SupplierAsync(admin, draft, second);
        Assert.Equal(theirs, Numbers(draft.Lines));
        Assert.Equal([9m, 8m, 10m, 10m, 7m, 5m], draft.Lines.Select(l => l.UnitPrice));
        Assert.Equal(string.Empty, Number(draft.Fields, PurchasingDocuments.SupplierReference));

        // nothing of the supplier before goes to this one
        Assert.DoesNotContain("ALT-", await app.PdfTextAsync(admin, draft.Id), StringComparison.Ordinal);

        // a number typed later belongs to this supplier: it stays through everything but another supplier
        var input = DocumentInputs.From(draft);
        input = input with { Lines = [.. input.Lines.Select((l, i) => i == 1 ? l with { Fields = With(l.Fields, PurchasingDocuments.SupplierSku, "TYP-2") } : l)] };
        draft = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, input, draft.Revision));
        draft = await FollowAsync(admin, draft, i => Task.FromResult(i with { DocumentDate = i.DocumentDate!.Value.AddDays(-1) }));
        Assert.Equal("TYP-2", Numbers(draft.Lines)[1]);
    }

    [DatabaseFact]
    public async Task The_first_supplier_of_an_order_brings_prices_and_numbers()
    {
        var (_, admin) = await app.CompanyAsync("Zuerst");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 10m, sku: "NEU-1");
        var draft = await app.AsAsync(admin, async sp =>
        {
            var editor = sp.GetRequiredService<IDocumentEditor>();
            var input = await editor.NewAsync(PurchasingDocuments.Order);
            var line = await editor.ResolveLineAsync(PurchasingDocuments.Order, input, item.Id, 2m);
            return await sp.GetRequiredService<IDocuments>().CreateAsync(PurchasingDocuments.Order, input with { Lines = [line, line with { Fields = With(null, PurchasingDocuments.SupplierSku, "TYP-1") }] });
        });
        Assert.Equal([0m, 0m], draft.Lines.Select(l => l.UnitPrice));
        draft = await SupplierAsync(admin, draft, supplier);
        Assert.Equal([10m, 10m], draft.Lines.Select(l => l.UnitPrice));

        // what somebody typed before there was a supplier stays
        Assert.Equal(["NEU-1", "TYP-1"], Numbers(draft.Lines));
    }

    [DatabaseFact]
    public async Task An_order_takes_another_currency_and_its_prices_follow()
    {
        var (_, admin) = await app.CompanyAsync("Waehrung");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 50m, sku: "US-1", currency: "USD");
        var draft = await app.DraftAsync(admin, supplier, (item, 3m));

        // the line says why it has no price
        var problem = Assert.Single(draft.Problems, p => p.LineId == draft.Lines[0].Id);
        Assert.True(problem.Blocking);
        Assert.Contains("US-Dollar", problem.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("keine Kondition", problem.Text, StringComparison.Ordinal);

        // the head has the currencies by name; choosing one takes price and number of the condition
        var address = "/purchasing/Edit?id=" + draft.Id;
        using var client = app.ClientAs(admin);
        var html = await client.GetStringAsync(new Uri(address, UriKind.Relative));
        Assert.Contains("US-Dollar (USD)", WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        var form = EditorForms.FormOf(html);
        Assert.Equal("EUR", form["Input.Currency"]);
        form["Input.Currency"] = "USD";
        using (var saved = await client.PostFormAsync(address, form, "/purchasing/Edit?handler=Save"))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        draft = await app.NowAsync(admin, draft.Id);
        Assert.Equal(("USD", 50m, "US-1"), (draft.Currency, draft.Lines[0].UnitPrice, Numbers(draft.Lines)[0]));
        Assert.Empty(draft.Problems);

        // another supplier has it in euro: the page says so, and its price comes with its currency, whenever that is chosen
        var other = await app.SupplierAsync(admin, "Zwei");
        await app.ConditionAsync(admin, other, item, 47m, sku: "EU-1");
        draft = await SupplierAsync(admin, draft, other);
        Assert.Equal((50m, string.Empty), (draft.Lines[0].UnitPrice, Numbers(draft.Lines)[0]));
        problem = Assert.Single(draft.Problems, p => p.LineId == draft.Lines[0].Id);
        Assert.Equal((false, true), (problem.Blocking, problem.Text.Contains("Euro", StringComparison.Ordinal)));
        draft = await FollowAsync(admin, draft, i => Task.FromResult(i with { Currency = "EUR" }));
        Assert.Equal((47m, "EU-1"), (draft.Lines[0].UnitPrice, Numbers(draft.Lines)[0]));
        Assert.Empty(draft.Problems);
    }

    [DatabaseFact]
    public async Task A_sales_document_has_no_choice_of_the_currency()
    {
        var (_, admin) = await app.CompanyAsync("Verkauf");
        using var client = app.ClientAs(admin);
        var html = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/sales/Orders/Edit", UriKind.Relative)));
        Assert.Contains("<input type=\"hidden\" name=\"Input.Currency\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("US-Dollar (USD)", html, StringComparison.Ordinal);
        Assert.Contains("E-Mail f\u00fcr Rechnungen", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_copy_leaves_behind_what_belongs_to_the_one_document()
    {
        var (_, admin) = await app.CompanyAsync("Kopie");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 10m);
        await app.ConditionsAsync(admin, c => c.SaveProfileAsync(supplier.Id, new SupplierProfileInput { CustomerAccount = "KW-1" }));
        var draft = await app.DraftAsync(admin, supplier, input => input with
        {
            Fields = With(With(With(input.Fields, PurchasingDocuments.ExpectedDate, "2026-07-01"), PurchasingDocuments.SupplierReference, "AB-99"), PurchasingDocuments.DeliveryAddress, "Tor 3"),
        }, (item, 1m));
        using var client = app.ClientAs(admin);
        var copy = await client.PostJsonAsync<PrepareInput, DocumentInput>(Api + "orders/prepare", new PrepareInput(null, null, draft.Id));
        Assert.Equal([(PurchasingDocuments.CustomerAccount, "KW-1"), (PurchasingDocuments.DeliveryAddress, "Tor 3")], Fields(copy.Fields));

        // the day a customer was promised is no day of the next order
        var sale = await app.DocsAsync(admin, d => d.CreateAsync(SalesDocuments.Order, new DocumentInput { Fields = With(null, SalesDocuments.DeliveryDate, "2026-07-01") }));
        Assert.NotEmpty(sale.Fields);
        Assert.Empty(Fields((await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentEditor>().CopyAsync(sale.Id))).Fields));

        static (string, string)[] Fields(IReadOnlyDictionary<string, JsonElement>? fields) =>
            [.. (fields ?? new Dictionary<string, JsonElement>()).OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => (f.Key, f.Value.GetString()!))];
    }

    [DatabaseFact]
    public async Task The_mail_address_in_the_head_of_an_order_is_the_one_it_goes_to()
    {
        var (_, admin) = await app.CompanyAsync("Post");
        var item = await app.ItemAsync(admin);
        var supplier = await app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().CreateAsync(new ContactInput
        {
            Kind = ContactKind.Company, Name = "Analogteile", IsSupplier = true, Street = "Gerberweg 4", PostalCode = "70173", City = "Stuttgart", Country = "DE",
            Email = "orders@supplier.example", InvoiceEmail = "billing@supplier.example",
        }));
        await app.ConditionAsync(admin, supplier, item, 10m);

        // the field says what it is for and has the address of the supplier, not the one for our invoices
        using var client = app.ClientAs(admin);
        var address = "/purchasing/Edit?contact=" + supplier.Id;
        var html = await client.GetStringAsync(new Uri(address, UriKind.Relative));
        var text = WebUtility.HtmlDecode(html);
        Assert.Contains("E-Mail f\u00fcr Bestellungen", text, StringComparison.Ordinal);
        Assert.DoesNotContain("E-Mail f\u00fcr Rechnungen", text, StringComparison.Ordinal);
        var form = EditorForms.FormOf(html);
        Assert.Equal("orders@supplier.example", form["Input.Contact.Email"]);
        Assert.Contains("type=\"email\"", html, StringComparison.Ordinal);
        Assert.Equal("orders@supplier.example", await ToAsync(await app.PlacedAsync(admin, supplier, (item, 1m))));

        // another one typed there is where the order goes
        form["Input.Contact.Email"] = "weber@supplier.example";
        using var saved = await client.PostFormAsync(address, form, "/purchasing/Edit?handler=Save");
        var draft = await app.NowAsync(admin, EditorForms.IdOf(saved));
        var line = await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentEditor>().ResolveLineAsync(PurchasingDocuments.Order, DocumentInputs.From(draft), item.Id, 1m));
        draft = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Lines = [line] }, draft.Revision));
        Assert.Equal("weber@supplier.example", await ToAsync(await app.ActAsync(admin, draft, PurchaseOrderActions.Place)));

        async Task<string?> ToAsync(DocumentDto order) => (await app.AsAsync(admin, sp => sp.GetRequiredService<DocumentDispatchService>().ProposeAsync(order.Id))).To;
    }

    [DatabaseFact]
    public async Task The_buttons_for_a_new_order_read_like_those_of_the_other_lists()
    {
        var (_, admin) = await app.CompanyAsync("Knopf");
        var (supplier, item) = (await app.SupplierAsync(admin), await app.ItemAsync(admin));
        await app.ConditionAsync(admin, supplier, item, 10m);
        using var client = app.ClientAs(admin);
        var empty = await client.TextAsync("/purchasing");
        await app.DraftAsync(admin, supplier, (item, 1m));
        foreach (var (name, page) in new[] { ("empty", empty), ("list", await client.TextAsync("/purchasing")), ("supplier", await client.TextAsync("/purchasing/Supplier?id=" + supplier.Id)) })
        {
            Assert.False(page.Contains("Neu: Bestellung", StringComparison.Ordinal), name);
            Assert.True(page.Contains("<span>Bestellung anlegen</span>", StringComparison.Ordinal), name);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- the proposal

    [DatabaseFact]
    public async Task Nothing_is_proposed_from_a_supplier_that_is_offered_nowhere_any_more()
    {
        var (_, admin) = await app.CompanyAsync("Weg");
        var (first, second, third) = (await app.SupplierAsync(admin, "Eins"), await app.SupplierAsync(admin, "Zwei"), await app.SupplierAsync(admin, "Drei"));
        var (item, other) = (await app.ItemAsync(admin), await app.ItemAsync(admin, "Kabel"));
        await app.ConditionAsync(admin, first, item, 10m, preferred: true);
        await app.ConditionAsync(admin, second, item, 12m);
        await app.ConditionAsync(admin, third, item, 14m);
        await app.ConditionAsync(admin, first, other, 3m);
        await app.LevelsAsync(admin, item, 0m, 5m);
        await app.PlacedAsync(admin, first, (other, 1m));
        Assert.Equal("Eins", await ProposedAsync());

        // it has an order, so deleting it only locks it; the next one takes its place, until nobody is left
        await app.AsAsync(admin, async sp =>
        {
            await sp.GetRequiredService<ContactService>().DeleteAsync(first.Id, null);
            return true;
        });
        Assert.Equal("Zwei", await ProposedAsync());
        await ChangeAsync(second, c => c with { Status = ContactStatus.Inactive });
        Assert.Equal("Drei", await ProposedAsync());
        await ChangeAsync(third, c => c with { IsSupplier = false, IsCustomer = true });
        Assert.Null(await ProposedAsync());
        Assert.Equal([item.Id], (await app.ReorderAsync(admin, r => r.CreateOrdersAsync())).WithoutSupplier);

        async Task<string?> ProposedAsync() => Assert.Single((await app.ReorderAsync(admin, r => r.ProposeAsync())).Lines).SupplierName;

        Task ChangeAsync(ContactDto contact, Func<ContactInput, ContactInput> change) => app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().UpdateAsync(
            contact.Id,
            change(new ContactInput { Kind = ContactKind.Company, Name = contact.Name, IsSupplier = true, Street = "Landsberger Str. 101", PostalCode = "80339", City = "Muenchen", Country = "DE" }),
            contact.Revision));
    }

    [DatabaseFact]
    public async Task Only_active_items_are_proposed()
    {
        var (_, admin) = await app.CompanyAsync("Ausgelaufen");
        var supplier = await app.SupplierAsync(admin);
        foreach (var status in new[] { ItemStatus.Active, ItemStatus.Inactive, ItemStatus.Discontinued })
        {
            var item = await app.ItemAsync(admin, status.ToString());
            await app.ConditionAsync(admin, supplier, item, 10m);
            await app.LevelsAsync(admin, item, 1m, 5m);
            if (status != ItemStatus.Active)
            {
                await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().UpdateAsync(item.Id, new ItemInput { Name = item.Name, SalesPrice = 999m, TracksStock = true, Status = status }, null));
            }
        }

        var proposal = await app.ReorderAsync(admin, r => r.ProposeAsync());
        Assert.Equal(("Active", 0), (Assert.Single(proposal.Lines).ItemName, proposal.Covered));
        Assert.Equal(1, Assert.Single((await app.ReorderAsync(admin, r => r.CreateOrdersAsync())).Orders).Lines);
    }

    [DatabaseFact]
    public async Task Ticked_items_that_lost_their_supplier_are_said()
    {
        var (_, admin) = await app.CompanyAsync("Verloren");
        var supplier = await app.SupplierAsync(admin);
        var (kept, lost) = (await app.ItemAsync(admin, "Bleibt"), await app.ItemAsync(admin, "Verloren"));
        await app.ConditionAsync(admin, supplier, kept, 10m);
        var condition = await app.ConditionAsync(admin, supplier, lost, 10m);
        await app.LevelsAsync(admin, kept, 0m, 5m);
        await app.LevelsAsync(admin, lost, 0m, 5m);
        await app.ConditionsAsync(admin, async c =>
        {
            await c.DeleteAsync(condition.Id);
            return true;
        });

        // the draft of the one opens and says that the other is missing; alone, the proposal says it
        const string Said = "1 Artikel hat keinen Lieferanten und fehlt.";
        Assert.Contains(Said, await OrderedAsync(kept.Id, lost.Id), StringComparison.Ordinal);
        Assert.Contains(Said, await OrderedAsync(lost.Id), StringComparison.Ordinal);

        async Task<string> OrderedAsync(params Guid[] items)
        {
            // the page sends its ticks as fields of one name
            using var client = app.ClientAs(admin);
            var fields = items.Select((id, i) => ($"Items[{i}]", id.ToString("D"))).ToDictionary(f => f.Item1, f => f.Item2);
            using var made = await client.PostFormAsync("/purchasing/Reorder", fields);
            Assert.Equal(HttpStatusCode.Redirect, made.StatusCode);
            return await client.TextAsync(made.Headers.Location!.ToString());
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>A second location beside the default one.</summary>
    private Task<LocationDto> LocationAsync(BizActor actor) => app.AsAsync(actor, async sp =>
    {
        var locations = sp.GetRequiredService<LocationService>();
        if ((await locations.ListAsync()).Count == 0)
        {
            await locations.SaveAsync(new LocationInput { Code = "HAUPT", Name = "Hauptlager" });
        }

        return await locations.SaveAsync(new LocationInput { Code = "NORD", Name = "Lager Nord" });
    });

    private Task CloseAsync(BizActor actor, LocationDto location) =>
        app.AsAsync(actor, sp => sp.GetRequiredService<LocationService>().SaveAsync(new LocationInput { Id = location.Id, Code = location.Code, Name = location.Name, IsActive = false }));

    /// <summary>Another supplier in the head of a draft, as the editor takes it.</summary>
    private Task<DocumentDto> SupplierAsync(BizActor actor, DocumentDto draft, ContactDto supplier) =>
        FollowAsync(actor, draft, input => app.AsAsync(actor, sp => sp.GetRequiredService<IDocumentEditor>().ApplyContactAsync(PurchasingDocuments.Order, input, supplier.Id)));

    /// <summary>A change of the head whose prices follow, as the editor saves it.</summary>
    private async Task<DocumentDto> FollowAsync(BizActor actor, DocumentDto draft, Func<DocumentInput, Task<DocumentInput>> change)
    {
        var before = DocumentInputs.From(draft);
        var after = await change(before);
        var followed = await app.AsAsync(actor, sp => sp.GetRequiredService<IDocumentEditor>().FollowPricesAsync(PurchasingDocuments.Order, before, after));
        return await app.DocsAsync(actor, d => d.UpdateAsync(draft.Id, followed.Input, draft.Revision));
    }

    private static string[] Numbers(IEnumerable<DocumentLineDto> lines) => [.. lines.Select(l => Number(l.Fields))];

    private static string Number(IReadOnlyDictionary<string, JsonElement>? fields, string key = PurchasingDocuments.SupplierSku) =>
        fields is not null && fields.TryGetValue(key, out var value) ? value.GetString() ?? string.Empty : string.Empty;

    private static Dictionary<string, JsonElement> With(IReadOnlyDictionary<string, JsonElement>? fields, string key, string value) =>
        new(fields ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal) { [key] = JsonSerializer.SerializeToElement(value) };
}
