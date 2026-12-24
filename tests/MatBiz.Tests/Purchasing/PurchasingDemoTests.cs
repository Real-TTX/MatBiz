using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Purchasing.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Purchasing;

/// <summary>The demo data of purchasing for „Klangwerk" (W-03): suppliers with prices, an order in each state of the mockup and something to propose; a second run adds nothing.</summary>
public sealed class PurchasingDemoTests
{
    [DatabaseFact]
    public async Task The_demo_brings_orders_in_every_state_once()
    {
        await using var app = new BizFactory();
        var seeder = app.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);
        async Task<List<string>> OrdersAsync() =>
            [.. (await app.AsAsync(admin, sp => sp.GetRequiredService<IDocuments>().ListAsync(new DocumentQuery(PurchasingDocuments.Order)))).Items.Select(o => o.Number + " " + o.State).Order(StringComparer.Ordinal)];
        var before = await OrdersAsync();
        Assert.Equal(["B-2026-0071 received", "B-2026-0072 partiallyReceived", "B-2026-0073 ordered"], before);
        var proposal = await app.AsAsync(admin, sp => sp.GetRequiredService<ReorderService>().ProposeAsync());
        Assert.True(proposal.Lines.Count(l => l.SupplierId is not null) >= 2, $"{proposal.Covered} covered, {string.Join(", ", proposal.Lines.Select(l => $"{l.ItemNumber} {l.Available} {l.Ordered} {l.Quantity} {l.SupplierName}"))}");
        Assert.Equal((2, 1), (proposal.Suppliers, proposal.Covered));

        // the invoices of the suppliers (W-04): paid with cash discount, falling due, paid in part, and two in the inbox
        async Task<List<(string? Number, string State, string? Supplier, decimal Gross, decimal Open)>> InvoicesAsync() =>
        [
            .. (await app.AsAsync(admin, sp => sp.GetRequiredService<IncomingInvoiceService>().ListAsync(new ListRequest()))).Items
                .Select(i => (i.Number, i.State, i.ContactName, i.GrossTotal, i.Open)).OrderBy(i => i.Number ?? "z", StringComparer.Ordinal).ThenBy(i => i.GrossTotal),
        ];
        var bills = await InvoicesAsync();
        Assert.Equal(
        [
            ("ER-2026-0041", "paid", PurchasingDemo.Wholesaler, 600.95m, 0m),
            ("ER-2026-0042", "approved", PurchasingDemo.Dealer, 2046.80m, 2046.80m),
            ("ER-2026-0043", "partiallyPaid", PurchasingDemo.Neighbour, 295.12m, 145.12m),
            (null, "draft", SupplierInvoiceDemo.Unknown, 470.10m, 0m),
            (null, "draft", PurchasingDemo.Wholesaler, 1291.15m, 0m),
        ], bills);
        await seeder.RunAsync();
        Assert.Equal(before, await OrdersAsync());
        Assert.Equal(bills, await InvoicesAsync());
    }
}
