using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Purchasing;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Purchasing;

/// <summary>The reorder proposal (W-03): what is missing becomes one draft for each supplier, and nothing is ordered twice.</summary>
[Collection(PurchasingCollection.Name)]
public sealed class ReorderTests(PurchasingFactory app)
{
    [DatabaseFact]
    public async Task The_proposal_becomes_one_draft_per_supplier()
    {
        var (_, admin) = await app.CompanyAsync("Vorschlag");
        var (south, north) = (await app.SupplierAsync(admin, "Sued"), await app.SupplierAsync(admin, "Nord"));
        var (amp, cable, belt) = (await app.ItemAsync(admin, "Verstaerker"), await app.ItemAsync(admin, "Kabel"), await app.ItemAsync(admin, "Riemen"));
        var (lost, enough) = (await app.ItemAsync(admin, "Ohne Lieferant"), await app.ItemAsync(admin, "Genug"));
        await app.ConditionAsync(admin, south, amp, 100m, days: 3);
        await app.ConditionAsync(admin, south, cable, 5m, least: 25m, days: 7);
        await app.ConditionAsync(admin, north, belt, 4.2m);
        await app.ConditionAsync(admin, south, belt, 3m);
        await app.ConditionAsync(admin, north, enough, 1m);
        await app.LevelsAsync(admin, amp, 1m, 3m, 5m);
        await app.LevelsAsync(admin, cable, 2m, 10m, 20m);
        await app.LevelsAsync(admin, belt, 0m, 20m);
        await app.LevelsAsync(admin, lost, 0m, 2m);
        await app.LevelsAsync(admin, enough, 30m, 2m);

        var proposal = await app.ReorderAsync(admin, r => r.ProposeAsync());
        Assert.Equal(
            [("Riemen", 20m, "Nord", 84m), ("Verstaerker", 4m, "Sued", 400m), ("Kabel", 25m, "Sued", 125m), ("Ohne Lieferant", 2m, null, null)],
            proposal.Lines.Select(l => (l.ItemName, l.Quantity, l.SupplierName, l.Amount)));
        Assert.Equal((609m, 2, 0), (proposal.Totals.Single().Net, proposal.Suppliers, proposal.Covered));

        var result = await app.ReorderAsync(admin, r => r.CreateOrdersAsync());
        Assert.Equal([("Nord", 1), ("Sued", 2)], result.Orders.Select(o => (o.SupplierName, o.Lines)));
        Assert.Equal([lost.Id], result.WithoutSupplier);
        var order = await app.NowAsync(admin, result.Orders[1].OrderId);
        Assert.Equal((PurchaseOrderStates.Draft, 525m, "2026-06-22"), (order.State, order.Totals.Net, order.Fields[PurchasingDocuments.ExpectedDate].GetString()));
        Assert.Equal([(amp.Id, 4m, 100m), (cable.Id, 25m, 5m)], order.Lines.Select(l => (l.ItemId!.Value, l.Quantity, l.UnitPrice)));

        // nothing is left of it, and the page says that orders and drafts count
        proposal = await app.ReorderAsync(admin, r => r.ProposeAsync());
        Assert.Equal((3, "Ohne Lieferant"), (proposal.Covered, Assert.Single(proposal.Lines).ItemName));
        using var client = app.ClientAs(admin);
        Assert.Contains("data-reorder-covered", await client.TextAsync("/purchasing/Reorder"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Taken_twice_or_by_two_at_once_nothing_is_ordered_twice()
    {
        var (_, admin) = await app.CompanyAsync("Doppelt");
        var supplier = await app.SupplierAsync(admin);
        var items = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            var item = await app.ItemAsync(admin, "Ware " + i);
            await app.ConditionAsync(admin, supplier, item, 10m);
            await app.LevelsAsync(admin, item, 1m, 5m, 10m);
            items.Add(item.Id);
        }

        // five people at once: one of them orders, the others are told that it is done
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => app.ReorderAsync(admin, r => r.CreateOrdersAsync(new ReorderOrdersInput(items))))))
            .WaitAsync(TimeSpan.FromSeconds(120));
        Assert.Single(results.SelectMany(r => r.Orders));
        Assert.Equal(4, results.Count(r => r.Covered.Count == 3));
        Assert.Equal([9m, 9m, 9m], await OrderedAsync());

        // once more, and after the draft became an order, and after a part came: still nothing
        Assert.Empty((await app.ReorderAsync(admin, r => r.CreateOrdersAsync())).Orders);
        var order = await app.ActAsync(admin, await app.NowAsync(admin, results.SelectMany(r => r.Orders).Single().OrderId), PurchaseOrderActions.Place);
        Assert.Empty((await app.ReorderAsync(admin, r => r.CreateOrdersAsync())).Orders);
        await app.ReceiveAsync(admin, order, 4m, 0m, 0m);
        await app.DispatchAsync();
        Assert.Empty((await app.ReorderAsync(admin, r => r.CreateOrdersAsync())).Orders);

        // the rest is cancelled: it is missing again, less what came
        await app.ActAsync(admin, await app.NowAsync(admin, order.Id), PurchaseOrderActions.Cancel, "Nicht lieferbar");
        var proposal = await app.ReorderAsync(admin, r => r.ProposeAsync());
        Assert.Equal([9m, 9m], proposal.Lines.Select(l => l.Quantity));

        async Task<decimal[]> OrderedAsync() =>
            [.. (await app.AsAsync(admin, sp => sp.GetRequiredService<IPurchaseReader>().OnOrderAsync(items))).OrderBy(o => o.ItemId).Select(o => o.Ordered + o.Drafted)];
    }

    [DatabaseFact]
    public async Task The_page_and_the_card_of_the_stock_order_what_is_checked()
    {
        var (company, admin) = await app.CompanyAsync("Seite");
        var supplier = await app.SupplierAsync(admin);
        var (one, two) = (await app.ItemAsync(admin, "Eins"), await app.ItemAsync(admin, "Zwei"));
        foreach (var item in new[] { one, two })
        {
            await app.ConditionAsync(admin, supplier, item, 47.11m);
            await app.LevelsAsync(admin, item, 0m, 5m);
        }

        using var client = app.ClientAs(admin);
        var stock = await client.TextAsync("/stock");
        Assert.Contains("id=\"stock-reorder-form\"", stock, StringComparison.Ordinal);
        Assert.Contains("action=\"/purchasing/Reorder\"", stock, StringComparison.Ordinal);

        // no quantity is typed in the list
        var page = await client.AssertPageAsync("/purchasing/Reorder");
        Assert.DoesNotContain("name=\"Quantity", page, StringComparison.Ordinal);
        using (var none = await client.PostFormAsync("/purchasing/Reorder", new Dictionary<string, string>()))
        {
            Assert.Equal(HttpStatusCode.OK, none.StatusCode);
        }

        // from the card: only what is checked, and the draft opens
        using (var made = await client.PostFormAsync("/stock", new Dictionary<string, string> { ["Items"] = two.Id.ToString("D") }, "/purchasing/Reorder"))
        {
            Assert.StartsWith("/purchasing/Edit?id=", made.Headers.Location?.ToString(), StringComparison.Ordinal);
        }

        var draft = Assert.Single((await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(PurchasingDocuments.Order)))).Items);
        Assert.Equal(two.Id, (await app.NowAsync(admin, draft.Id)).Lines.Single().ItemId);
        Assert.Equal("Eins", Assert.Single((await app.ReorderAsync(admin, r => r.ProposeAsync())).Lines).ItemName);

        // whoever only reads sees the proposal and makes nothing of it
        using var reader = app.ClientAs(TestActors.Person(company.Id, PurchasingModule.Read));
        Assert.DoesNotContain("data-reorder-do", await reader.TextAsync("/purchasing/Reorder"), StringComparison.Ordinal);
        using var refused = await reader.PostJsonAsync(PurchasingFactory.Api + "reorder-proposal/orders", new ReorderOrdersInput());
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Single((await client.PostJsonAsync<ReorderOrdersInput, ReorderResultDto>(PurchasingFactory.Api + "reorder-proposal/orders", new ReorderOrdersInput([one.Id, two.Id]))).Covered);
    }
}
