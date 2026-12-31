using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Invoicing;

/// <summary>The invoices of the demo „Klangwerk".</summary>
public sealed class InvoicingDemoTests
{
    [DatabaseFact]
    public async Task The_demo_has_fourteen_invoices_in_every_state_and_a_second_run_changes_nothing()
    {
        await using var app = new BizFactory();
        var seeder = app.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        await PaymentsFactory.DispatchAsync(app); // the payments are those of the module payments (V-10); the app tells the invoices
        var admin = TestActors.Admin(context.CompanyId);
        Task<T> DocsAsync<T>(Func<IDocuments, Task<T>> action) => app.AsAsync(admin, sp => action(sp.GetRequiredService<IDocuments>()));
        Task<InvoiceSummaryDto> SummaryAsync() => app.AsAsync(admin, sp => sp.GetRequiredService<InvoiceService>().SummaryAsync());

        // the mockup, sum by sum
        var mockup = (await DocsAsync(d => d.GetAsync(context.GetAppId("invoicing.invoice.mockup"))))!;
        Assert.Equal(("RE-2026-0431", DemoContext.Klangwerk.FirstCustomer, InvoiceStates.Issued), (mockup.Number, mockup.Contact?.Name, mockup.State));
        Assert.Equal((3250.00m, 617.50m, 3867.50m), (mockup.Totals.Net, mockup.Totals.Tax, mockup.Totals.Gross));

        // the invoices of this demo; another module may write some of its own (used goods, E-01)
        var before = await StatesAsync();
        var invoices = new List<string>();
        foreach (var name in InvoicingDemo.Invoices)
        {
            invoices.Add((await DocsAsync(d => d.GetAsync(context.GetAppId("invoicing.invoice." + name))))!.State);
        }

        Assert.Equal(14, invoices.Count);
        foreach (var state in new[] { InvoiceStates.Draft, InvoiceStates.Issued, InvoiceStates.PartiallyPaid, InvoiceStates.Paid, InvoiceStates.Cancelled })
        {
            Assert.Contains(state, invoices);
        }

        // three are paid from the demo of the payments, one by the statement of the demo of the bank
        Assert.Equal((2, 4), (invoices.Count(s => s == InvoiceStates.Draft), invoices.Count(s => s == InvoiceStates.Paid)));
        var notes = (await DocsAsync(d => d.ListAsync(new DocumentQuery(InvoicingDocuments.CreditNote)))).Items;
        Assert.Equal([DocumentKind.Cancellation, DocumentKind.Correction], notes.Select(n => n.Kind).Order());

        // one invoice over a part of an order: something of it is still open
        var orders = new List<DocumentDto>();
        foreach (var item in (await DocsAsync(d => d.ListAsync(new DocumentQuery("sales.order", Page: new PageQuery(1, 50))))).Items)
        {
            orders.Add((await DocsAsync(d => d.GetAsync(item.Id)))!);
        }

        var parts = 0;
        foreach (var order in orders)
        {
            var open = await DocsAsync(d => d.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice));
            parts += open.Any(o => o.Taken != 0m) && open.Any(o => o.Open != 0m) ? 1 : 0;
        }

        Assert.Equal(1, parts);
        var summary = await SummaryAsync();
        Assert.True(summary is { Open: > 0, Overdue: > 0 }, summary.ToString());

        await seeder.RunAsync();
        Assert.Equal(before, await StatesAsync());

        // nothing is stored about being overdue: a year later every open invoice is
        app.Clock.Advance(TimeSpan.FromDays(365));
        var later = await SummaryAsync();
        Assert.Equal((summary.Open, summary.Open), (later.Open, later.Overdue));

        async Task<List<string>> StatesAsync()
        {
            var all = new List<string>();
            foreach (var type in new[] { InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote })
            {
                all.AddRange((await DocsAsync(d => d.ListAsync(new DocumentQuery(type, Page: new PageQuery(1, 50))))).Items.Select(i => $"{i.TypeId} {i.Number} {i.State}"));
            }

            return [.. all.Order(StringComparer.Ordinal)];
        }
    }
}
