using System.Net;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Purchasing;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tests.Purchasing;

/// <summary>Supplier invoices from the order to the approval and back (W-04): the match, the checks, four eyes, refusal and cancellation.</summary>
[Collection(PurchasingCollection.Name)]
public sealed class SupplierInvoiceTests(PurchasingFactory app)
{
    private const string Api = PurchasingFactory.Api;

    private static BizActor Second(long company) => TestActors.Person(company, PurchasingRights.InvoicesRead, PurchasingRights.InvoicesWrite, PurchasingRights.InvoicesApprove, PurchasingRights.InvoicesPay);

    [DatabaseFact]
    public async Task Approving_fixes_the_invoice_and_gives_it_a_number()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, items, order, _) = await app.BoughtAsync(admin);
        var draft = await app.ImportAsync(admin, SupplierInvoiceKit.PaperOf(order));
        var approved = await app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id, revision: draft.Revision));
        Assert.Equal((PurchaseInvoiceStates.Approved, "ER-2026-0001", DocumentPhase.Issued), (approved.State, approved.Number, approved.Phase));

        // fixed: neither the document nor its match changes any more
        Assert.Equal("document_issued", await DeliveryKit.CodeAsync(() => app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(approved), approved.Revision))));
        Assert.Equal("document_issued", await DeliveryKit.CodeAsync(() => app.MatchesAsync(admin, m => m.SetAsync(draft.Id, new InvoiceMatchInput([new InvoiceLineMatchInput(draft.Lines[0].Id, null)])))));

        var told = Assert.Single(await app.EventsAsync<PurchaseInvoiceEvent>(company.Id, PurchasingEvents.InvoiceApproved));
        Assert.Equal(("ER-2026-0001", "RE-4711", (Guid?)supplier.Id, order.Number, 327.25m), (told.Number, told.ExternalNumber, told.SupplierId, told.OrderNumber, told.Payable));
        Assert.Equal([(items[0].Id, 2m, 200m, "goods"), (items[1].Id, 10m, 75m, "goods")], told.Lines.Select(l => (l.ItemId!.Value, l.Quantity, l.Net, l.CostCategory)));
        Assert.Equal([order.Lines[0].Id, order.Lines[1].Id], told.Lines.Select(l => l.OrderLineId!.Value));
        Assert.NotNull(told.OriginalFileId);

        // everything is billed: another invoice over the order finds nothing, a second one of the supplier over the same goods deviates
        Assert.Equal("nothing_to_bill", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.CreateFromOrderAsync(order.Id))));
        var second = await app.ImportAsync(admin, SupplierInvoiceKit.PaperOf(order, "RE-4712"));
        Assert.All((await app.MatchAsync(admin, second.Id)).Lines, l => Assert.Equal((InvoiceMatchResult.QuantityDeviation, true), (l.Result, l.IsDeviation)));

        // one that names the order and bills something else is as little what was ordered
        var other = await app.ImportAsync(admin, new SupplierPaper { Number = "RE-4713", Order = "Ihre Bestellung " + order.Number + " vom 15.06.", Lines = [new("Beratung", 1m, 80m)] });
        Assert.All((await app.MatchAsync(admin, other.Id)).Lines, l => Assert.Equal((InvoiceMatchResult.NoOrder, true), (l.Result, l.IsDeviation)));
        var rent = await app.ImportAsync(admin, new SupplierPaper { Number = "RE-4714", Lines = [new("Miete", 1m, 80m)] });
        Assert.False((await app.InvoicesAsync(admin, i => i.ChecksAsync(rent.Id)))!.NeedsReason);
    }

    [DatabaseFact]
    public async Task The_same_invoice_twice_is_a_duplicate()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var first = await app.ImportAsync(admin, new SupplierPaper());

        // the same number on two drafts is a note, whatever its spaces and capitals
        var second = await app.ImportAsync(admin, new SupplierPaper { Number = "re - 4711", Terms = "netto" });
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(InvoiceCheckSeverity.Warning, (await app.ChecksAsync(admin, first.Id))["duplicate"]);

        // once one is approved the other never is, not even with a reason
        await app.InvoicesAsync(admin, i => i.ApproveAsync(first.Id));
        var check = (await app.InvoicesAsync(admin, i => i.ChecksAsync(second.Id)))!.Checks.Single(c => c.Code == "duplicate");
        Assert.Equal((InvoiceCheckSeverity.Blocking, (Guid?)first.Id), (check.Severity, check.InvoiceId));
        Assert.Equal("document_problems", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(second.Id, "trotzdem"))));

        // another supplier has numbers of its own, and so have credit notes
        await app.VendorAsync(admin, "Zweiter GmbH", vatId: null, iban: null);
        await app.ApprovedAsync(admin, new SupplierPaper { Seller = "Zweiter GmbH", SellerVat = null, Iban = null });
        await app.ApprovedAsync(admin, new SupplierPaper { TypeCode = "381" });

        // cancelled, the number may come again
        await app.InvoicesAsync(admin, i => i.CancelAsync(first.Id, "falsch erfasst"));
        Assert.Equal(PurchaseInvoiceStates.Approved, (await app.InvoicesAsync(admin, i => i.ApproveAsync(second.Id))).State);
    }

    [DatabaseFact]
    public async Task Two_approvals_at_the_same_moment_book_once()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);

        // the same draft: one wins, the other hears that it is no draft any more
        var draft = await app.ImportAsync(admin, new SupplierPaper());
        var codes = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id, revision: draft.Revision)))));
        Assert.Single(codes, c => c is null);

        // two drafts of one invoice: the number of the supplier counts once, and no number of ours is lost
        var twins = new[] { await app.ImportAsync(admin, new SupplierPaper { Number = "T-1" }), await app.ImportAsync(admin, new SupplierPaper { Number = "T-1", Terms = "netto" }) };
        codes = await Task.WhenAll(twins.Select(t => DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(t.Id)))));
        Assert.Single(codes, c => c is null);
        Assert.Contains(codes, c => c is "duplicate" or "document_problems");
        Assert.Equal("ER-2026-0003", (await app.ApprovedAsync(admin, new SupplierPaper { Number = "T-2" })).Number);
        Assert.Equal(3, (await app.EventsAsync<PurchaseInvoiceEvent>(company.Id, PurchasingEvents.InvoiceApproved)).Count);
    }

    [DatabaseFact]
    public async Task Two_invoices_over_the_same_goods_at_the_same_moment_do_not_both_pass()
    {
        var (_, admin) = await app.CompanyAsync();
        var (_, _, order, _) = await app.BoughtAsync(admin);
        var drafts = new[] { await app.ImportAsync(admin, SupplierInvoiceKit.PaperOf(order, "A-1")), await app.ImportAsync(admin, SupplierInvoiceKit.PaperOf(order, "A-2")) };
        var codes = await Task.WhenAll(drafts.Select(d => DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(d.Id)))));
        Assert.Equal([null, "reason_required"], codes.Order());
    }

    [DatabaseFact]
    public async Task A_deviation_needs_a_reason()
    {
        var (company, admin) = await app.CompanyAsync();
        var (_, _, order, _) = await app.BoughtAsync(admin);
        var paper = SupplierInvoiceKit.PaperOf(order);

        // within the tolerance of 1 %: nothing; 5 % more, more pieces than came, and something nobody ordered: three deviations
        var fine = await app.ImportAsync(admin, paper with { Number = "ok", Lines = [paper.Lines[0] with { Price = 101m }] });
        Assert.False((await app.InvoicesAsync(admin, i => i.ChecksAsync(fine.Id)))!.NeedsReason);
        var draft = await app.ImportAsync(admin, paper with { Lines = [paper.Lines[0] with { Price = 105m }, paper.Lines[1] with { Quantity = 11m }, new PaperLine("Verpackung", 1m, 9.9m)] });
        var match = await app.MatchAsync(admin, draft.Id);
        Assert.Equal([InvoiceMatchResult.PriceDeviation, InvoiceMatchResult.QuantityDeviation, InvoiceMatchResult.NoOrder], match.Lines.Select(l => l.Result));
        Assert.True(match.HasDeviation);
        var checks = (await app.InvoicesAsync(admin, i => i.ChecksAsync(draft.Id)))!;
        Assert.True(checks.NeedsReason);
        Assert.Equal(["match_no_order", "match_price", "match_quantity"], checks.Checks.Where(c => c.Severity == InvoiceCheckSeverity.Deviation).Select(c => c.Code).Order());

        var client = app.ClientAs(admin);
        using var refused = await client.PostJsonAsync($"{Api}invoices/{draft.Id}/actions/approve", new { revision = draft.Revision });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
        Assert.Equal(("reason_required", "reason"), (problem.RootElement.GetProperty("code").GetString(), problem.RootElement.GetProperty("field").GetString()));
        Assert.Equal(PurchaseInvoiceStates.Draft, await app.StateAsync(admin, draft.Id));

        using var done = await client.PostJsonAsync($"{Api}invoices/{draft.Id}/actions/approve", new { revision = draft.Revision, reason = "Mit dem Lieferanten geklaert" });
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        checks = (await app.InvoicesAsync(admin, i => i.ChecksAsync(draft.Id)))!;
        Assert.Equal(("Mit dem Lieferanten geklaert", 3), (checks.Reason, checks.Checks.Count(c => c.Severity == InvoiceCheckSeverity.Deviation)));
        Assert.Equal([InvoiceMatchResult.PriceDeviation, InvoiceMatchResult.QuantityDeviation, InvoiceMatchResult.NoOrder], (await app.MatchAsync(admin, draft.Id)).Lines.Select(l => l.Result));
        Assert.Equal("Mit dem Lieferanten geklaert", (await app.EventsAsync<PurchaseInvoiceEvent>(company.Id, PurchasingEvents.InvoiceApproved)).Single().Reason);
        Assert.Equal(3, await app.DbAsync(company.Id, db => db.InvoiceLineMatch.CountAsync(m => m.InvoiceAppId == draft.Id && m.Approved && m.OverrideReason != null)));
    }

    [DatabaseFact]
    public async Task Goods_that_did_not_come_yet_deviate_until_they_do()
    {
        var (_, admin) = await app.CompanyAsync();
        var supplier = await app.VendorAsync(admin);
        var item = await app.ItemAsync(admin);
        await app.ConditionAsync(admin, supplier, item, 100m, sku: "LS-1");
        var order = await app.PlacedAsync(admin, supplier, (item, 5m));
        var draft = await app.ImportAsync(admin, new SupplierPaper { Order = order.Number, Lines = [new("Lautsprecher", 3m, 100m, "LS-1")] });
        Assert.Equal(InvoiceMatchResult.NotReceived, (await app.MatchAsync(admin, draft.Id)).Lines[0].Result);
        Assert.DoesNotContain("match_price", await app.ChecksAsync(admin, draft.Id));

        // the goods come after the invoice: it fits by itself, and its approval names the goods receipt
        var receipt = await app.ReceiveAsync(admin, order, 3m);
        Assert.Equal(InvoiceMatchResult.Ok, (await app.MatchAsync(admin, draft.Id)).Lines[0].Result);
        await app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id));
        Assert.Contains((await app.DocsAsync(admin, d => d.ChainAsync(draft.Id))).Predecessors, p => p.Id == receipt.Id);
    }

    [DatabaseFact]
    public async Task A_price_nobody_agreed_on_is_said_beside_goods_that_did_not_come()
    {
        var (_, admin) = await app.CompanyAsync();
        var supplier = await app.VendorAsync(admin);
        var item = await app.ItemAsync(admin);
        await app.ConditionAsync(admin, supplier, item, 100m, sku: "LS-1");
        var order = await app.PlacedAsync(admin, supplier, (item, 5m));
        var draft = await app.ImportAsync(admin, new SupplierPaper { Order = order.Number, Lines = [new("Lautsprecher", 1m, 120m, "LS-1")] });

        // the graver finding is the result of the line, whoever approves knows of both
        var line = (await app.MatchAsync(admin, draft.Id)).Lines[0];
        Assert.Equal(InvoiceMatchResult.NotReceived, line.Result);
        Assert.StartsWith("Noch nicht angekommen. Preis 120,00", line.Text, StringComparison.Ordinal);
        var said = await app.ChecksAsync(admin, draft.Id);
        Assert.Equal((InvoiceCheckSeverity.Deviation, InvoiceCheckSeverity.Deviation), (said["match_not_received"], said["match_price"]));
        await app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id, "Vorkasse"));
        Assert.Equal(line.Text, (await app.MatchAsync(admin, draft.Id)).Lines[0].Text);
    }

    [DatabaseFact]
    public async Task A_line_without_a_number_takes_the_item_that_was_ordered()
    {
        var (company, admin) = await app.CompanyAsync();
        var supplier = await app.VendorAsync(admin);
        ItemDto[] items = [await app.ItemAsync(admin, "Lautsprecher"), await app.ItemAsync(admin, "Kabel")];
        await app.ConditionAsync(admin, supplier, items[0], 100m);
        await app.ConditionAsync(admin, supplier, items[1], 7.5m);
        var order = await app.PlacedAsync(admin, supplier, (items[0], 2m), (items[1], 10m));
        await app.ReceiveAsync(admin, order);

        // the paper names no number of anybody: the first line is called as it was ordered, the second one is assigned by a person
        var draft = await app.ImportAsync(admin, new SupplierPaper { Order = order.Number, Lines = [new(order.Lines[0].Name, 2m, 100m), new("Meterware schwarz", 10m, 7.5m)] });
        Assert.Equal([items[0].Id, null], draft.Lines.Select(l => l.ItemId));
        await app.MatchesAsync(admin, m => m.SetAsync(draft.Id, new InvoiceMatchInput([new InvoiceLineMatchInput(draft.Lines[1].Id, order.Lines[1].Id)])));
        await app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id, "geprueft"));
        var approved = Assert.Single(await app.EventsAsync<PurchaseInvoiceEvent>(company.Id, PurchasingEvents.InvoiceApproved));
        Assert.Equal([(items[0].Id, items[0].Number), (items[1].Id, items[1].Number)], approved.Lines.Select(l => (l.ItemId!.Value, l.ItemNumber!)));
    }

    [DatabaseFact]
    public async Task Four_eyes_refuses_the_same_person()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        await app.SetAsync(company.Id, "purchasing", PurchasingModule.FourEyesKey, "true");
        var draft = await app.ImportAsync(admin, new SupplierPaper());
        Assert.False((await app.InvoicesAsync(admin, i => i.ChecksAsync(draft.Id)))!.CanApprove);
        Assert.Equal("four_eyes", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id, "ich darf das"))));

        // that somebody else changed the draft in between changes nothing about who captured it
        var second = Second(company.Id);
        var changed = await app.DocsAsync(second, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Subject = "geprueft" }, draft.Revision));
        Assert.Equal("four_eyes", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id))));
        Assert.Equal(PurchaseInvoiceStates.Approved, (await app.InvoicesAsync(second, i => i.ApproveAsync(draft.Id, revision: changed.Revision))).State);
    }

    [DatabaseFact]
    public async Task A_refused_invoice_keeps_its_data_and_its_file()
    {
        var (company, admin) = await app.CompanyAsync();
        var (_, _, order, _) = await app.BoughtAsync(admin);
        var paper = SupplierInvoiceKit.PaperOf(order);
        var draft = await app.ImportAsync(admin, paper);
        Assert.NotNull(await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.RejectAsync(draft.Id, " "))));
        var refused = await app.InvoicesAsync(admin, i => i.RejectAsync(draft.Id, "Nicht bestellt"));
        Assert.Equal((PurchaseInvoiceStates.Rejected, (string?)null, 327.25m), (refused.State, refused.Number, refused.Totals.Payable));
        await using (var file = (await app.InvoicesAsync(admin, i => i.OriginalAsync(draft.Id)))!.Content)
        {
            Assert.True(file.ReadByte() > 0);
        }

        var told = Assert.Single(await app.EventsAsync<PurchaseInvoiceEvent>(company.Id, PurchasingEvents.InvoiceRejected));
        Assert.Equal((draft.Id, "Nicht bestellt", PurchaseInvoiceStates.Rejected), (told.InvoiceId, told.Reason, told.State));

        // it bills nothing, and the same file may come in again
        Assert.False((await app.ImportAsync(admin, paper.Xml())).AlreadyThere);
        Assert.Equal("action_not_allowed", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id))));
    }

    [DatabaseFact]
    public async Task What_a_person_says_about_a_line_stays()
    {
        var (_, admin) = await app.CompanyAsync();
        var (supplier, _, order, _) = await app.BoughtAsync(admin);

        // a paper without any number of ours: names nobody knows
        var draft = await app.ImportAsync(admin, new SupplierPaper { Lines = [new("Boxen", 2m, 100m), new("Strippe", 10m, 7.5m)] });
        var match = await app.MatchAsync(admin, draft.Id);
        Assert.All(match.Lines, l => Assert.Null(l.OrderLineId));
        Assert.Equal([order.Lines[0].Id, order.Lines[1].Id], match.Candidates.Select(c => c.OrderLineId));

        var client = app.ClientAs(admin);
        using var answer = await client.PutAsync(new Uri($"{Api}invoices/{draft.Id}/match", UriKind.Relative), new StringContent(
            JsonSerializer.Serialize(new { revision = match.Revision, lines = new[] { new { lineId = draft.Lines[0].Id, orderLineId = order.Lines[0].Id } } }), System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var set = JsonSerializer.Deserialize<InvoiceMatchDto>(await answer.Content.ReadAsStringAsync(), PageKit.Json)!;
        Assert.Equal((order.Lines[0].Id, InvoiceMatchResult.Ok), (set.Lines[0].OrderLineId!.Value, set.Lines[0].Result));
        Assert.True(set.Revision > match.Revision);
        Assert.Equal("conflict", await DeliveryKit.CodeAsync(() => app.MatchesAsync(admin, m => m.SetAsync(draft.Id, new InvoiceMatchInput([], match.Revision)))));

        // a change of the draft proposes the rest anew and keeps what was said
        var now = (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!;
        var changed = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(now) with { Lines = [.. now.Lines.Select((l, i) => DocumentInputs.From(now).Lines![i] with { Name = i == 1 ? "Kabel" : l.Name })] }, now.Revision));
        match = await app.MatchAsync(admin, draft.Id);
        Assert.Equal([order.Lines[0].Id, order.Lines[1].Id], match.Lines.Select(l => l.OrderLineId!.Value));

        // "for none" stays too; a line of another supplier is refused
        await app.MatchesAsync(admin, m => m.SetAsync(draft.Id, new InvoiceMatchInput([new InvoiceLineMatchInput(draft.Lines[1].Id, null)])));
        await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(changed) with { Subject = "x" }, null));
        Assert.Null((await app.MatchAsync(admin, draft.Id)).Lines[1].OrderLineId);
        var other = await app.VendorAsync(admin, "Anderer GmbH", vatId: null, iban: null);
        var item = await app.ItemAsync(admin, "Fremdes");
        await app.ConditionAsync(admin, other, item, 1m);
        var foreign = await app.PlacedAsync(admin, other, (item, 1m));
        Assert.Equal("order_line_unknown", await DeliveryKit.CodeAsync(() => app.MatchesAsync(admin, m => m.SetAsync(draft.Id, new InvoiceMatchInput([new InvoiceLineMatchInput(draft.Lines[1].Id, foreign.Lines[0].Id)])))));
        Assert.Equal("line_unknown", await DeliveryKit.CodeAsync(() => app.MatchesAsync(admin, m => m.SetAsync(draft.Id, new InvoiceMatchInput([new InvoiceLineMatchInput(Guid.NewGuid(), null)])))));

        // another supplier has other orders: nothing of the first one is left
        await app.DocsAsync(admin, async d =>
        {
            var latest = (await d.GetAsync(draft.Id))!;
            return await d.UpdateAsync(draft.Id, DocumentInputs.From(latest) with { ContactId = other.Id }, latest.Revision);
        });
        Assert.All((await app.MatchAsync(admin, draft.Id)).Lines, l => Assert.Null(l.OrderLineId));
        Assert.DoesNotContain((await app.DocsAsync(admin, d => d.ChainAsync(draft.Id))).Predecessors, p => p.Id == order.Id);
        // to and fro between the two and proposed anew as often as somebody likes: "Kabel" finds its line again
        foreach (var contact in new[] { supplier.Id, other.Id, supplier.Id, supplier.Id })
        {
            await app.DocsAsync(admin, async d =>
            {
                var latest = (await d.GetAsync(draft.Id))!;
                return await d.UpdateAsync(draft.Id, DocumentInputs.From(latest) with { ContactId = contact }, latest.Revision);
            });
            var proposed = await app.MatchesAsync(admin, m => m.ProposeAsync(draft.Id));
            Assert.Equal([null, contact == supplier.Id ? order.Lines[1].Id : (Guid?)null], proposed.Lines.Select(l => l.OrderLineId));
        }
    }

    [DatabaseFact]
    public async Task An_invoice_from_an_order_has_what_came_and_is_not_billed()
    {
        var (_, admin) = await app.CompanyAsync();
        var supplier = await app.VendorAsync(admin);
        var (box, cable) = (await app.ItemAsync(admin, "Lautsprecher"), await app.ItemAsync(admin, "Kabel"));
        await app.ConditionAsync(admin, supplier, box, 100m);
        await app.ConditionAsync(admin, supplier, cable, 5m);
        var order = await app.PlacedAsync(admin, supplier, (box, 4m), (cable, 10m));
        Assert.Equal("nothing_to_bill", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.CreateFromOrderAsync(order.Id))));

        var first = await app.ReceiveAsync(admin, order, 1m, 10m);
        var second = await app.ReceiveAsync(admin, order, 3m, 0m);
        var draft = await app.InvoicesAsync(admin, i => i.CreateFromOrderAsync(order.Id, new OrderInvoiceInput { ExternalNumber = "R-1", InvoiceDate = new DateOnly(2026, 6, 1), Receipts = [first.Id] }));
        Assert.Equal(("R-1", new DateOnly(2026, 6, 1), order.Number, 150m), (draft.Field(PurchasingDocuments.ExternalNumber), draft.DocumentDate, draft.Field(PurchasingDocuments.OrderReference), draft.Totals.Net));
        Assert.False((await app.MatchAsync(admin, draft.Id)).HasDeviation);

        // the draft holds its goods: the next one has only the rest
        var rest = await app.InvoicesAsync(admin, i => i.CreateFromOrderAsync(order.Id));
        Assert.Equal([3m], rest.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.Quantity));
        Assert.Equal("nothing_to_bill", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.CreateFromOrderAsync(order.Id))));
        Assert.Equal("receipt_unknown", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.CreateFromOrderAsync(order.Id, new OrderInvoiceInput { Receipts = [Guid.NewGuid()] }))));

        // the chain has the order, both goods receipts and the invoices
        await app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id));
        await app.InvoicesAsync(admin, i => i.ApproveAsync(rest.Id));
        var chain = await app.DocsAsync(admin, d => d.ChainAsync(rest.Id));
        Assert.Contains(chain.Predecessors, p => p.Id == second.Id);
        Assert.Contains(chain.Predecessors, p => p.Id == order.Id);
    }

    [DatabaseFact]
    public async Task A_billed_goods_receipt_is_not_taken_back_before_its_invoice()
    {
        var (_, admin) = await app.CompanyAsync();
        var (_, _, order, receipt) = await app.BoughtAsync(admin);

        // once made from the goods receipt, once uploaded: both bill the goods
        var draft = await app.InvoicesAsync(admin, i => i.CreateFromOrderAsync(order.Id));
        var approved = await app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id));
        Assert.Equal("receipt_billed", await DeliveryKit.CodeAsync(() => app.ReceiptsAsync(admin, r => r.ReverseAsync(receipt.Id, "falsch"))));
        await app.InvoicesAsync(admin, i => i.CancelAsync(approved.Id, "falsch"));
        await app.ApprovedAsync(admin, SupplierInvoiceKit.PaperOf(order));
        Assert.Equal("receipt_billed", await DeliveryKit.CodeAsync(() => app.ReceiptsAsync(admin, r => r.ReverseAsync(receipt.Id, "falsch"))));

        // of goods nobody billed it goes, whatever is billed of others
        var (_, _, _, free) = await app.BoughtAsync(await OtherAsync());
        Assert.NotEqual(receipt.Id, free.Id);
        async Task<BizActor> OtherAsync() => (await app.CompanyAsync()).Admin;
    }

    [DatabaseFact]
    public async Task Cancelling_makes_a_credit_note_over_the_rest_and_frees_the_order()
    {
        var (company, admin) = await app.CompanyAsync();
        var (_, _, order, receipt) = await app.BoughtAsync(admin);
        var invoice = await app.ApprovedAsync(admin, SupplierInvoiceKit.PaperOf(order));

        // a part first: a draft that takes one of the two pieces back
        var part = await app.DocsAsync(admin, d => d.CreateCounterAsync(invoice.Id, new CounterInput([new CounterLineInput(invoice.Lines[0].Id, 1m)])));
        Assert.Equal((PurchasingDocuments.CreditNote, DocumentKind.Correction, -119m), (part.TypeId, part.Kind, part.Totals.Payable));
        Assert.Equal("counter_drafts", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.CancelAsync(invoice.Id, "falsch"))));
        part = await app.InvoicesAsync(admin, i => i.ApproveAsync(part.Id));
        Assert.Equal((PurchaseInvoiceStates.Paid, PurchaseInvoiceStates.Approved), (part.State, await app.StateAsync(admin, invoice.Id)));
        Assert.Equal((208.25m, 119m), await OpenAsync(company.Id, invoice.Id));

        // one piece is free again
        var again = await app.InvoicesAsync(admin, i => i.CreateFromOrderAsync(order.Id));
        Assert.Equal([1m], again.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.Quantity));
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(again.Id, again.Revision);
            return true;
        });

        // then all of it
        var cancelled = await app.InvoicesAsync(admin, i => i.CancelAsync(invoice.Id, "falscher Lieferant"));
        Assert.Equal(PurchaseInvoiceStates.Cancelled, cancelled.State);
        Assert.Equal((0m, 327.25m), await OpenAsync(company.Id, invoice.Id));
        var told = Assert.Single(await app.EventsAsync<PurchaseInvoiceEvent>(company.Id, PurchasingEvents.InvoiceCancelled));
        Assert.Equal((invoice.Id, "falscher Lieferant"), (told.InvoiceId, told.Reason));
        Assert.NotNull(told.CounterId);
        var approvals = await app.EventsAsync<PurchaseInvoiceEvent>(company.Id, PurchasingEvents.InvoiceApproved);
        Assert.Equal((3, 0m, 0m), (approvals.Count, approvals.Sum(e => e.Payable), approvals.SelectMany(e => e.Lines).Sum(l => l.Net)));
        Assert.All(approvals.Skip(1), e => Assert.Equal(invoice.Id, e.CounterOfId));

        // the goods are billed by nobody: the goods receipt may go
        await app.ReceiptsAsync(admin, r => r.ReverseAsync(receipt.Id, "zurueck"));
    }

    [DatabaseFact]
    public async Task A_supplier_credit_note_reduces_what_is_billed_and_may_be_larger_than_the_invoice()
    {
        var (company, admin) = await app.CompanyAsync();
        var (_, _, order, _) = await app.BoughtAsync(admin);
        var invoice = await app.ApprovedAsync(admin, SupplierInvoiceKit.PaperOf(order));

        // one speaker came back: matched to the line of the order the invoice billed
        var credit = await app.ApprovedAsync(admin, new SupplierPaper { Number = "GS-1", TypeCode = "381", Preceding = "RE-4711", Lines = [new("Lautsprecher Paar", 1m, 100m, "LS-1")] });
        var told = (await app.EventsAsync<PurchaseInvoiceEvent>(company.Id, PurchasingEvents.InvoiceApproved)).Last();
        Assert.Equal((credit.Id, (Guid?)invoice.Id, (Guid?)order.Lines[0].Id, -100m), (told.InvoiceId, told.CounterOfId, told.Lines[0].OrderLineId, told.Lines[0].Net));

        // more than was billed deviates; with a reason it is what the supplier wrote
        var more = await app.ImportAsync(admin, new SupplierPaper { Number = "GS-2", TypeCode = "381", Preceding = "RE-4711", Lines = [new("Lautsprecher Paar", 5m, 100m, "LS-1")] });
        Assert.Equal(InvoiceMatchResult.QuantityDeviation, (await app.MatchAsync(admin, more.Id)).Lines[0].Result);
        var approved = await app.InvoicesAsync(admin, i => i.ApproveAsync(more.Id, "Kulanz"));
        Assert.Equal((-595m, PurchaseInvoiceStates.Approved), (approved.Totals.Payable, approved.State));
        Assert.Equal((-595m, 0m), await OpenAsync(company.Id, more.Id));
    }

    [DatabaseFact]
    public async Task The_number_of_an_approved_invoice_leaves_no_gap_when_the_approval_fails()
    {
        var (_, admin) = await app.CompanyAsync();
        var (_, _, order, _) = await app.BoughtAsync(admin);
        var paper = SupplierInvoiceKit.PaperOf(order);
        var bad = await app.ImportAsync(admin, paper with { Lines = [paper.Lines[0] with { Price = 200m }] });
        Assert.Equal("reason_required", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(bad.Id))));
        Assert.Equal("ER-2026-0001", (await app.ApprovedAsync(admin, paper with { Number = "2" })).Number);
    }

    /// <summary>What is open of a document and what was taken back of it.</summary>
    private async Task<(decimal Open, decimal Credited)> OpenAsync(long company, Guid document)
    {
        var row = await app.DbAsync(company, db => db.SupplierInvoice.AsNoTracking().SingleAsync(i => i.DocumentAppId == document));
        return (row.Open, row.Credited);
    }
}
