using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Kernel.Audit;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Pricelists.Business;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Pricelists.PricelistKit;

namespace MatBiz.Tests.Pricelists;

/// <summary>The credit limit of a customer and what stands against it (E-15).</summary>
[Collection(PaymentsCollection.Name)]
public sealed class CreditTests(PaymentsFactory app)
{
    private static readonly string[] Seller = ["contacts.read", "items.read", "sales.quotes.read", "sales.quotes.write", "sales.orders.read", "sales.orders.write", "sales.orders.issue"];

    [DatabaseFact]
    public async Task An_order_over_the_limit_is_a_hint_or_a_block()
    {
        var admin = await app.WholesaleAsync();
        var seller = TestActors.Person(admin.CompanyId!.Value, Seller);
        var contact = await app.CustomerAsync(admin);
        await app.LimitAsync(admin, contact, 1190m);

        // exactly the limit is within it; the draft says it before anybody confirms
        Assert.Empty(CreditProblemsOf(await app.OrderDraftAsync(seller, contact, 1000m)));
        var draft = await app.OrderDraftAsync(seller, contact, 1000.01m);
        Assert.Equal([(CreditProblems.LimitExceeded, false)], CreditProblemsOf(draft));

        // the seller may not see credits: no amounts; the administrator reads both
        var text = Assert.Single(draft.Problems, p => p.Code == CreditProblems.LimitExceeded).Text;
        Assert.DoesNotContain("1.190", text, StringComparison.Ordinal);
        Assert.Contains("1.190,00 EUR", Assert.Single((await app.GetAsync(admin, draft.Id)).Problems, p => p.Code == CreditProblems.LimitExceeded).Text, StringComparison.Ordinal);

        // a hint: the seller confirms, and it is noted at the order
        var confirmed = await app.ActAsync(seller, draft, OrderActions.Confirm);
        Assert.Equal(OrderStates.Confirmed, confirmed.State);
        Assert.Contains("creditException", await TrailAsync(admin, confirmed.Id), StringComparison.Ordinal);
        Assert.Equal([(confirmed.Id, false)], await ExceededAsync(admin));

        // a block: the seller is stopped, whoever may override confirms, and the history says who
        await app.LimitModeAsync(admin, CreditLimitModes.Block);
        var second = await app.OrderDraftAsync(seller, contact, 1m);
        Assert.Equal([(CreditProblems.LimitExceeded, true)], CreditProblemsOf(second));
        Assert.Equal([CreditProblems.LimitExceeded], await StoppedAsync(() => app.ActAsync(seller, second, OrderActions.Confirm)));
        Assert.Equal(OrderStates.Open, (await app.GetAsync(admin, second.Id)).State);
        var chief = TestActors.Person(admin.CompanyId!.Value, [.. Seller, PricelistRights.OverrideLimit]);
        Assert.Equal([(CreditProblems.LimitExceeded, false)], CreditProblemsOf(await app.GetAsync(chief, second.Id)));
        await app.ActAsync(chief, second, OrderActions.Confirm);
        Assert.Equal([(confirmed.Id, false), (second.Id, true)], await ExceededAsync(admin));
        Assert.Contains("creditException", await TrailAsync(admin, second.Id), StringComparison.Ordinal);

        // not checked: nothing is said
        await app.LimitModeAsync(admin, CreditLimitModes.Off);
        Assert.Empty(CreditProblemsOf(await app.OrderDraftAsync(seller, contact, 5000m)));
        Assert.Equal(2, (await ExceededAsync(admin)).Count);
    }

    [DatabaseFact]
    public async Task A_blocked_customer_gets_no_order()
    {
        var admin = await app.WholesaleAsync();
        var seller = TestActors.Person(admin.CompanyId!.Value, Seller);
        var contact = await app.CustomerAsync(admin);
        Assert.Equal("required", await CodeAsync(() => app.CreditsAsync(admin, c => c.SaveAsync(contact, new CreditInput { IsBlocked = true }))));
        await app.LimitAsync(admin, contact, null, "Rechnung offen");
        var hint = await app.OrderDraftAsync(seller, contact, 1m);
        Assert.Equal([(CreditProblems.DeliveryBlocked, false)], CreditProblemsOf(hint));
        Assert.DoesNotContain("Rechnung offen", string.Join(' ', hint.Problems.Select(p => p.Text)), StringComparison.Ordinal);
        Assert.Contains("Rechnung offen", string.Join(' ', (await app.GetAsync(admin, hint.Id)).Problems.Select(p => p.Text)), StringComparison.Ordinal);
        await app.LimitModeAsync(admin, CreditLimitModes.Block);
        Assert.Equal([CreditProblems.DeliveryBlocked], await StoppedAsync(() => app.ActAsync(seller, hint, OrderActions.Confirm)));

        // the module off: the order goes; on again it is stopped again
        await app.WhileOffAsync(admin.CompanyId!.Value, ModuleIds.Pricelists, async () => Assert.Empty((await app.GetAsync(seller, hint.Id)).Problems));
        Assert.Equal([(CreditProblems.DeliveryBlocked, true)], CreditProblemsOf(await app.GetAsync(seller, hint.Id)));
        await app.LimitAsync(admin, contact, null);
        Assert.Equal(OrderStates.Confirmed, (await app.ActAsync(seller, hint, OrderActions.Confirm)).State);
    }

    [DatabaseFact]
    public async Task Exposure_is_open_items_plus_confirmed_orders()
    {
        var admin = await app.WholesaleAsync();
        var contact = await app.CustomerAsync(admin);
        await app.LimitAsync(admin, contact, 5000m);
        await app.OrderDraftAsync(admin, contact, 400m);
        await AssertAsync(0m, 0m);
        var order = await app.ConfirmedAsync(admin, contact, 1000m, 10m);
        await AssertAsync(0m, 1190m);

        // a draft of an invoice takes nothing off; issued, the part moves from the order to the open items, before and after the payments heard of it
        var draft = await app.PartAsync(admin, order, 4m);
        await AssertAsync(0m, 1190m);
        var invoice = await app.IssueAsync(admin, draft);
        await AssertAsync(476m, 714m);
        await app.DispatchAsync();
        await AssertAsync(476m, 714m);

        // paid in part, and the invoice cancelled: the order is open again
        await app.PayAsync(admin, invoice.Id, 100m);
        await app.DispatchAsync();
        await AssertAsync(376m, 714m);
        var other = await app.InvoiceForAsync(admin, contact, null, Line("Extra", 1m, 100m));
        await app.DispatchAsync();
        await AssertAsync(495m, 714m);
        await app.CancelAsync(admin, other.Id);
        await app.DispatchAsync();
        await AssertAsync(376m, 714m);

        // a cancelled order counts nothing
        var gone = await app.ConfirmedAsync(admin, contact, 100m);
        await AssertAsync(376m, 833m);
        await app.ActAsync(admin, await app.GetAsync(admin, gone.Id), OrderActions.Cancel, "Storno");
        await AssertAsync(376m, 714m);

        // without the payments the open items are unknown, and it says so
        await app.WhileOffAsync(admin.CompanyId!.Value, ModuleIds.Payments, async () =>
        {
            var credit = await app.CreditOfAsync(admin, contact);
            Assert.Equal((null, 714m, 714m, false), (credit.OpenItems, credit.OpenOrders, credit.Used, credit.IsComplete));
            var order = await app.OrderDraftAsync(admin, contact, 1m);
            Assert.Equal([(CreditProblems.Unknown, false)], CreditProblemsOf(order));
        });
        await AssertAsync(376m, 714m);

        async Task AssertAsync(decimal items, decimal orders)
        {
            var credit = await app.CreditOfAsync(admin, contact);
            Assert.Equal((items, orders, items + orders, 5000m - items - orders, true), (credit.OpenItems, credit.OpenOrders, credit.Used, credit.Free, credit.IsComplete));
        }
    }

    [DatabaseFact]
    public async Task What_was_delivered_counts_once_until_it_is_billed()
    {
        var admin = await app.WholesaleAsync();
        var contact = await app.CustomerAsync(admin);
        var order = await app.ConfirmedAsync(admin, contact, 1000m, 10m);
        var item = order.Lines.Single(l => l.Kind == DocumentLineKind.Item).Id;
        var note = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(SalesDocuments.Delivery, [order.Id], [new SuccessorLineInput(item, 6m)])));
        note = await app.ActAsync(admin, note, DeliveryActions.Issue);
        Assert.Equal(1190m, (await app.CreditOfAsync(admin, contact)).Used);

        // billed from the delivery note: the order has four left
        var invoice = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [note.Id])));
        await app.IssueAsync(admin, invoice);
        await app.DispatchAsync();
        Assert.Equal((714m, 476m), await app.CreditOfAsync(admin, contact) is var state ? (state.OpenItems, state.OpenOrders) : default);

        // closed after four of ten were delivered: only those four are owed
        var second = await app.CustomerAsync(admin);
        var closed = await app.ConfirmedAsync(admin, second, 1000m, 10m);
        var part = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(
            new SuccessorInput(SalesDocuments.Delivery, [closed.Id], [new SuccessorLineInput(closed.Lines.Single(l => l.Kind == DocumentLineKind.Item).Id, 4m)])));
        await app.ActAsync(admin, part, DeliveryActions.Issue);
        await app.ActAsync(admin, await app.GetAsync(admin, closed.Id), OrderActions.Complete);
        Assert.Equal(476m, (await app.CreditOfAsync(admin, second)).OpenOrders);
    }

    /// <summary>
    /// What stands against the credit after every step of an order over ten pieces of 119.00 each. The two amounts of a step are added up by hand: what the invoices have open,
    /// and what of the order no invoice has. <c>note</c> issues a delivery note, <c>bill</c> an invoice from the order, <c>billnote</c> one from the last delivery note
    /// (<c>first</c> from the first), <c>draft</c> leaves it a draft and <c>issue</c> issues that, <c>credit</c> takes pieces of the last invoice back, <c>void</c> cancels it.
    /// </summary>
    [DatabaseFact]
    public async Task Whatever_happens_to_an_order_each_piece_counts_once()
    {
        string[] orders =
        [
            // billed from the order although a delivery note has the pieces
            "note 4 = 0 1190; bill 4 = 476 714; complete = 476 0; pay 476 = 0 0",

            // a draft takes nothing off, neither before nor after the order is completed
            "note 10 = 0 1190; draft 10 = 0 1190; complete = 0 1190; issue = 1190 0; pay 1190 = 0 0",

            // what a credit note takes back is settled and does not come back as an order
            "note 10 = 0 1190; billnote 10 = 1190 0; credit 2 = 952 0; complete = 952 0; pay 952 = 0 0",
            "bill 4 = 476 714; pay 100 = 376 714; credit 1 = 257 714; complete = 257 0",

            // billed anew after the credit note: only the new invoice counts
            "bill 10 = 1190 0; credit 2 = 952 0; bill 2 = 1190 0",

            // in parts from both sides
            "note 6 = 0 1190; billnote 2 = 238 952; bill 3 = 595 595; note 4 = 595 595; complete = 595 595; billnote 4 = 1071 119",

            // a delivery note that is billed whole still counts as delivered beside one that is not
            "note 4 = 0 1190; note 3 = 0 1190; first 4 = 476 714; complete = 476 357; billnote 1 = 595 238; void = 476 357",

            // a cancelled invoice gives its pieces back, a cancelled order has none
            "bill 4 = 476 714; void = 0 1190; cancel = 0 0",
            "note 10 = 0 1190; billnote 10 = 1190 0; complete = 1190 0; void = 0 1190",

            // a cancelled delivery note was never delivered
            "note 5 = 0 1190; note 2 = 0 1190; unnote = 0 1190; complete = 0 595",

            // more delivered than ordered: billed is at most the order, so the two pieces above it are never owed
            "note 12 = 0 1190; bill 10 = 1190 0; complete = 1190 0; pay 1190 = 0 0",
            "note 12 = 0 1190; bill 4 = 476 714; complete = 476 714",
            "note 7 = 0 1190; note 5 = 0 1190; complete = 0 1190",
        ];
        var admin = await app.WholesaleAsync();
        await app.AllowOverAsync(admin.CompanyId!.Value);
        var (expected, wrong) = (new Dictionary<Guid, (decimal, decimal)>(), new List<string>());
        foreach (var steps in orders)
        {
            var contact = await app.CustomerAsync(admin);
            await app.LimitAsync(admin, contact, 5000m);
            var order = (await app.ConfirmedAsync(admin, contact, 1000m, 10m)).Id;
            var (notes, bill, draft) = (new List<Guid>(), Guid.Empty, Guid.Empty);
            foreach (var step in steps.Split(';', StringSplitOptions.TrimEntries))
            {
                var words = step.Split(' ');
                var number = words[1] == "=" ? 0m : Number(words[1]);
                switch (words[0])
                {
                    case "note": notes.Add((await IssuedAsync(SalesDocuments.Delivery, order, number, DeliveryActions.Issue)).Id); break;
                    case "unnote": await app.ActAsync(admin, await app.GetAsync(admin, notes[^1]), DeliveryActions.Cancel, "Falsch"); break;
                    case "bill": bill = (await IssuedAsync(InvoicingDocuments.Invoice, order, number, InvoiceActions.Issue)).Id; break;
                    case "billnote": bill = (await IssuedAsync(InvoicingDocuments.Invoice, notes[^1], number, InvoiceActions.Issue)).Id; break;
                    case "first": bill = (await IssuedAsync(InvoicingDocuments.Invoice, notes[0], number, InvoiceActions.Issue)).Id; break;
                    case "draft": draft = (await TakenAsync(InvoicingDocuments.Invoice, order, number)).Id; break;
                    case "issue": await app.IssueAsync(admin, await app.GetAsync(admin, bill = draft)); break;
                    case "credit": await app.IssueAsync(admin, await app.CreditAsync(admin, await app.GetAsync(admin, bill), number)); break;
                    case "void": await app.CancelAsync(admin, bill); break;
                    case "pay": await app.PayAsync(admin, bill, number); break;
                    case "complete": await app.ActAsync(admin, await app.GetAsync(admin, order), OrderActions.Complete); break;
                    case "cancel": await app.ActAsync(admin, await app.GetAsync(admin, order), OrderActions.Cancel, "Storno"); break;
                    default: Assert.Fail(words[0]); break;
                }

                // before the payments heard of it and after; what an invoice lost they only know then, so for a moment it counts too much
                expected[contact] = (Number(words[^2]), Number(words[^1]));
                for (var heard = 0; heard < 2; heard++)
                {
                    if ((heard == 1 || words[0] is not ("credit" or "void")) && await OpenAsync(contact) is var open && open != expected[contact])
                    {
                        wrong.Add($"{steps} / {step}: {open}");
                    }

                    await app.DispatchAsync();
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));

        // the list reads all customers at once and says the same of each
        var list = (await app.CreditsAsync(admin, c => c.ListAsync(new ListRequest { PageSize = 100 }))).Items;
        Assert.Equal(expected.OrderBy(e => e.Key).Select(e => (e.Key, e.Value)), list.OrderBy(c => c.ContactId).Select(c => (c.ContactId, (c.OpenItems!.Value, c.OpenOrders!.Value))));

        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        async Task<(decimal, decimal)> OpenAsync(Guid contact) => await app.CreditOfAsync(admin, contact) is var credit ? (credit.OpenItems!.Value, credit.OpenOrders!.Value) : default;

        async Task<DocumentDto> TakenAsync(string type, Guid from, decimal quantity)
        {
            var line = (await app.GetAsync(admin, from)).Lines.Single(l => l.Kind == DocumentLineKind.Item).Id;
            return await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(type, [from], [new SuccessorLineInput(line, quantity)])));
        }

        async Task<DocumentDto> IssuedAsync(string type, Guid from, decimal quantity, string action) => await app.ActAsync(admin, await TakenAsync(type, from, quantity), action);
    }

    [DatabaseFact]
    public async Task A_blocked_customer_gets_no_goods_for_an_order_confirmed_before()
    {
        var admin = await app.WholesaleAsync();
        string[] rights = [.. Seller, "sales.deliveries.read", "sales.deliveries.write", "sales.deliveries.issue"];
        var (keeper, chief) = (TestActors.Person(admin.CompanyId!.Value, rights), TestActors.Person(admin.CompanyId!.Value, [.. rights, PricelistRights.OverrideLimit]));
        var contact = await app.CustomerAsync(admin);
        var order = await app.ConfirmedAsync(admin, contact, 1000m, 10m);

        // far over the limit, but the limit was asked when the order was confirmed: a delivery note says nothing of it
        await app.LimitAsync(admin, contact, 1m);
        await app.LimitModeAsync(admin, CreditLimitModes.Block);
        Assert.Empty(CreditProblemsOf(await IssueAsync(keeper, await NoteAsync(1m))));
        Assert.Empty(await ExceededAsync(admin));

        // blocked since: refused, also a note that was a draft before, and without the reason for whoever may not see credits
        var waiting = await NoteAsync(1m);
        await app.LimitAsync(admin, contact, null, "Insolvenz");
        var note = await app.GetAsync(keeper, waiting.Id);
        Assert.Equal([(CreditProblems.DeliveryBlocked, true)], CreditProblemsOf(note));
        Assert.DoesNotContain("Insolvenz", string.Join(' ', note.Problems.Select(p => p.Text)), StringComparison.Ordinal);
        Assert.Equal([CreditProblems.DeliveryBlocked], await StoppedAsync(() => IssueAsync(keeper, note)));
        Assert.Equal(DeliveryStates.Draft, (await app.GetAsync(admin, note.Id)).State);

        // whoever may override it delivers, and the history of the note says who
        Assert.Equal([(CreditProblems.DeliveryBlocked, false)], CreditProblemsOf(await app.GetAsync(chief, note.Id)));
        await IssueAsync(chief, note);
        Assert.Contains("creditException", await TrailAsync(admin, note.Id), StringComparison.Ordinal);
        Assert.Equal([(order.Id, true)], await ExceededAsync(admin));

        // what MatBiz issues by itself is not stopped but noted
        await IssueAsync(TestActors.System(admin.CompanyId), await NoteAsync(1m));
        Assert.Equal([(order.Id, true), (order.Id, true)], await ExceededAsync(admin));

        // only a hint: everybody delivers, and it is noted for each delivery note
        await app.LimitModeAsync(admin, CreditLimitModes.Warn);
        var hint = await NoteAsync(2m);
        Assert.Equal([(CreditProblems.DeliveryBlocked, false)], CreditProblemsOf(await app.GetAsync(keeper, hint.Id)));
        hint = await IssueAsync(keeper, hint);
        Assert.Equal([(order.Id, true), (order.Id, true), (order.Id, false)], await ExceededAsync(admin));
        var last = (await EventsAsync(admin))[^1];
        Assert.Equal((order.Number, hint.Id, hint.Number, (decimal?)null, true), (last.OrderNumber, last.DeliveryId, last.DeliveryNumber, last.Used, last.IsBlocked));

        async Task<DocumentDto> NoteAsync(decimal quantity) => await app.DocsAsync(admin, d => d.CreateSuccessorAsync(
            new SuccessorInput(SalesDocuments.Delivery, [order.Id], [new SuccessorLineInput(order.Lines.Single(l => l.Kind == DocumentLineKind.Item).Id, quantity)])));

        Task<DocumentDto> IssueAsync(BizActor actor, DocumentDto delivery) => app.ActAsync(actor, delivery, DeliveryActions.Issue);
    }

    [DatabaseFact]
    public async Task A_check_reads_the_open_items_of_its_customer_only()
    {
        var admin = await app.WholesaleAsync();
        var (contact, other) = (await app.CustomerAsync(admin), await app.CustomerAsync(admin));
        var (known, foreign) = (await app.InvoiceForAsync(admin, contact, null, Line("A", 1m, 100m)), await app.InvoiceForAsync(admin, other, null, Line("B", 1m, 100m)));
        await app.DispatchAsync();

        // one the payments have not heard of yet, of each
        var fresh = await app.InvoiceForAsync(admin, contact, null, Line("C", 1m, 200m));
        await app.InvoiceForAsync(admin, other, null, Line("D", 1m, 200m));
        await app.AsAsync(admin, async sp =>
        {
            Assert.Equal([known.Id], (await sp.GetRequiredService<Contracts.Payments.IReceivablesReader>().OpenOfContactAsync(contact)).Select(i => i.DocumentAppId));
            Assert.Equal([known.Id, fresh.Id], (await sp.GetRequiredService<IInvoiceReader>().OpenOfContactAsync(contact)).Select(i => i.Invoice.AppId));
            Assert.Contains(foreign.Id, (await sp.GetRequiredService<IInvoiceReader>().OpenAsync()).Select(i => i.Invoice.AppId));
            Assert.Equal(4, (await sp.GetRequiredService<IInvoiceReader>().OpenAsync()).Count);

            // the exposure of one customer never asks for those of all
            var exposure = new CreditExposure(new PricelistsScope(new OnlyOneContact(sp)));
            Assert.Equal(357m, (await exposure.ReadAsync(contact, null, CancellationToken.None))[contact].OpenItems);
            await Assert.ThrowsAsync<InvalidOperationException>(() => exposure.ReadAsync(null, null, CancellationToken.None));
        });
    }

    [DatabaseFact]
    public async Task Other_currencies_are_said_and_never_added()
    {
        var admin = await app.WholesaleAsync();
        var seller = TestActors.Person(admin.CompanyId!.Value, Seller);
        var contact = await app.CustomerAsync(admin);
        await app.LimitAsync(admin, contact, 1000m);
        await app.LimitModeAsync(admin, CreditLimitModes.Block);
        var dollars = await app.OrderDraftAsync(seller, contact, 100m, change: d => d with { Currency = "USD" });
        Assert.Equal([(CreditProblems.Unknown, true)], CreditProblemsOf(dollars));
        Assert.Equal([CreditProblems.Unknown], await StoppedAsync(() => app.ActAsync(seller, dollars, OrderActions.Confirm)));
        await app.ActAsync(admin, dollars, OrderActions.Confirm);
        var credit = await app.CreditOfAsync(admin, contact);
        Assert.Equal((0m, false), (credit.Used, credit.IsComplete));
        Assert.Equal(("USD", 119m), Assert.Single(credit.OtherCurrencies) is var other ? (other.Currency, other.OpenOrders) : default);

        // within the limit, but not everything is known: a hint, no stop
        var euros = await app.OrderDraftAsync(seller, contact, 100m);
        Assert.Equal([(CreditProblems.Unknown, false)], CreditProblemsOf(euros));
        Assert.Equal(OrderStates.Confirmed, (await app.ActAsync(seller, euros, OrderActions.Confirm)).State);
    }

    [DatabaseFact]
    public async Task Two_orders_confirmed_at_the_same_moment_do_not_both_pass()
    {
        var admin = await app.WholesaleAsync();
        var seller = TestActors.Person(admin.CompanyId!.Value, Seller);
        var contact = await app.CustomerAsync(admin);
        await app.LimitAsync(admin, contact, 1200m);
        await app.LimitModeAsync(admin, CreditLimitModes.Block);
        var orders = new List<DocumentDto>();
        for (var i = 0; i < 4; i++)
        {
            orders.Add(await app.OrderDraftAsync(seller, contact, 1000m));
        }

        Assert.All(orders, o => Assert.Empty(CreditProblemsOf(o)));
        var results = await Task.WhenAll(orders.Select(o => StoppedAsync(() => app.ActAsync(seller, o, OrderActions.Confirm))));
        Assert.Equal((1, 3), (results.Count(r => r.Length == 0), results.Count(r => r is [CreditProblems.LimitExceeded])));
        Assert.Equal(1190m, (await app.CreditOfAsync(admin, contact)).OpenOrders);
    }

    [DatabaseFact]
    public async Task The_limit_of_the_settings_is_for_everybody_without_one()
    {
        var admin = await app.WholesaleAsync();
        await app.SettingsAsync(admin, ModuleIds.Pricelists, ("pricelists.defaultCreditLimit", "500"));
        var (plain, free, own) = (await app.CustomerAsync(admin), await app.CustomerAsync(admin), await app.CustomerAsync(admin));
        await app.CreditsAsync(admin, c => c.SaveAsync(free, new CreditInput { IsUnlimited = true }));
        await app.LimitAsync(admin, own, 0m);
        foreach (var (contact, over) in new[] { (plain, true), (free, false), (own, true) })
        {
            await app.ConfirmedAsync(admin, contact, 500m);
            Assert.Equal(over, (await app.CreditOfAsync(admin, contact)).IsOver);
        }

        // everybody with something open stands in the list, and the tile counts those over
        var list = (await app.CreditsAsync(admin, c => c.ListAsync(new ListRequest()))).Items;
        Assert.Equal(3, list.Count);
        Assert.Equal(2, await app.CreditsAsync(admin, c => c.OverCountAsync()));
        Assert.Equal(2, (await app.CreditsAsync(admin, c => c.ListAsync(new ListRequest { Filters = new Dictionary<string, string> { [CreditList.ShowFilter] = CreditList.Over } }))).Matching);
        Assert.Equal("invalid_limit", await CodeAsync(() => app.LimitAsync(admin, own, -1m)));
        Assert.Equal("invalid_limit", await CodeAsync(() => app.CreditsAsync(admin, c => c.SaveAsync(own, new CreditInput { IsUnlimited = true, CreditLimit = 1m }))));
        Assert.Equal("not_found", await CodeAsync(() => app.LimitAsync(admin, Guid.NewGuid(), 1m)));
    }

    [DatabaseFact]
    public async Task What_matbiz_confirms_by_itself_is_not_stopped_but_noted()
    {
        var admin = await app.WholesaleAsync();
        var contact = await app.CustomerAsync(admin);
        await app.LimitAsync(admin, contact, 1m);
        await app.LimitModeAsync(admin, CreditLimitModes.Block);
        var draft = await app.OrderDraftAsync(admin, contact, 100m);
        await app.ActAsync(TestActors.System(admin.CompanyId), draft, OrderActions.Confirm);
        Assert.Equal([(draft.Id, true)], await ExceededAsync(admin));
    }

    [DatabaseFact]
    public async Task Two_tabs_do_not_overwrite_a_limit()
    {
        var admin = await app.WholesaleAsync();
        var contact = await app.CustomerAsync(admin);
        var first = await app.LimitAsync(admin, contact, 100m, revision: 0);
        await Assert.ThrowsAsync<BizConflictException>(() => app.LimitAsync(admin, contact, 200m, revision: 0));
        await app.LimitAsync(admin, contact, 200m, revision: first.Revision);
        Assert.Equal(200m, (await app.CreditOfAsync(admin, contact)).Limit);
        await Assert.ThrowsAsync<BizConflictException>(() => app.LimitAsync(admin, contact, 300m, revision: first.Revision));
    }

    private async Task<string> TrailAsync(BizActor admin, Guid order) => System.Text.Json.JsonSerializer.Serialize(
        await app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(DocumentRecord.Type, order))), PageKit.Json);

    private async Task<List<(Guid Order, bool Overridden)>> ExceededAsync(BizActor admin) => [.. (await EventsAsync(admin)).Select(e => (e.OrderId, e.Overridden))];

    private async Task<List<CreditExceededEvent>> EventsAsync(BizActor admin) => await app.AsAsync(admin, async sp =>
    {
        var payloads = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.SqlQueryRaw<string>(
                sp.GetRequiredService<Kernel.Data.KernelDbContext>().Database,
                "SELECT \"Payload\"::text AS \"Value\" FROM pricelists.\"OutboxMessage\" WHERE \"CompanyId\" = {0} AND \"Type\" = 'pricelists.credit.exceeded' ORDER BY \"Id\"", admin.CompanyId!));
        return payloads.Select(p => System.Text.Json.JsonSerializer.Deserialize<CreditExceededEvent>(p, PageKit.Json)!).ToList();
    });

    /// <summary>The services of a request in which reading the open items of all customers fails.</summary>
    private sealed class OnlyOneContact(IServiceProvider services) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(Contracts.Payments.IReceivablesReader) ? new Receivables(services.GetRequiredService<Contracts.Payments.IReceivablesReader>()) : services.GetService(serviceType);

        private sealed class Receivables(Contracts.Payments.IReceivablesReader inner) : Contracts.Payments.IReceivablesReader
        {
            public bool Available => inner.Available;

            public Task<IReadOnlyList<Contracts.Payments.ReceivedPaymentDto>> PaymentsAsync(DateOnly from, DateOnly to, CancellationToken ct = default) => inner.PaymentsAsync(from, to, ct);

            public Task<IReadOnlyList<Contracts.Payments.ReceivedPaymentDto>> PaymentsOfAsync(IReadOnlyCollection<Guid> documents, CancellationToken ct = default) => inner.PaymentsOfAsync(documents, ct);

            public Task<IReadOnlyList<Contracts.Payments.OpenItemDto>> OpenAsync(DateOnly? asOf = null, CancellationToken ct = default) => throw new InvalidOperationException("everybody");

            public Task<IReadOnlyList<Contracts.Payments.OpenItemDto>> OpenOfContactAsync(Guid contactId, CancellationToken ct = default) => inner.OpenOfContactAsync(contactId, ct);

            public Task<IReadOnlyDictionary<int, string>> DunningNamesAsync(CancellationToken ct = default) => inner.DunningNamesAsync(ct);
        }
    }
}
