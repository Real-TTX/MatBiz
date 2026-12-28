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

    private async Task<List<(Guid Order, bool Overridden)>> ExceededAsync(BizActor admin) => await app.AsAsync(admin, async sp =>
    {
        var payloads = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.SqlQueryRaw<string>(
                sp.GetRequiredService<Kernel.Data.KernelDbContext>().Database,
                "SELECT \"Payload\"::text AS \"Value\" FROM pricelists.\"OutboxMessage\" WHERE \"CompanyId\" = {0} AND \"Type\" = 'pricelists.credit.exceeded' ORDER BY \"Id\"", admin.CompanyId!));
        return payloads.Select(p => System.Text.Json.JsonSerializer.Deserialize<CreditExceededEvent>(p, PageKit.Json)!).Select(e => (e.OrderId, e.Overridden)).ToList();
    });
}
