using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Demo;
using MatBiz.Payments.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Payments;

/// <summary>The payments of the demo „Klangwerk".</summary>
public sealed class PaymentsDemoTests
{
    [DatabaseFact]
    public async Task The_demo_pays_its_invoices_with_real_payments_and_a_second_run_changes_nothing()
    {
        await using var app = new BizFactory();
        var seeder = app.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        await PaymentsFactory.DispatchAsync(app);
        var admin = TestActors.Admin(context.CompanyId);

        // every invoice of the list shows what the open items say
        var before = await StateAsync();
        // the invoices of the months before are paid; of the others five by the demo of the payments, one from the statement of the demo of the bank
        var past = Enumerable.Range(1, 24).Count(i => context.FindAppId("invoicing.invoice.past." + i) is not null);
        Assert.True(past >= 12, "past: " + past);
        Assert.Equal(past + 6, before.Payments.Count);
        Assert.All(before.Payments, p => Assert.Equal((PaymentKind.Receipt, 0m), (p.Kind, p.Unallocated)));
        Assert.Equal((past + 4, 2), (before.Invoices.Count(i => i.State == InvoiceStates.Paid), before.Invoices.Count(i => i.State == InvoiceStates.PartiallyPaid)));
        foreach (var invoice in before.Invoices.Where(i => i.State != InvoiceStates.Draft))
        {
            var item = (await app.AsAsync(admin, sp => sp.GetRequiredService<OpenItemService>().ForDocumentAsync(invoice.Id)))!;
            Assert.Equal((invoice.Number, invoice.Open), (item.Item.DocumentNumber, item.Open));
        }

        // one of them is due for a reminder today
        var due = context.FindAppId("invoicing.invoice.due");
        var proposal = await app.AsAsync(admin, sp => sp.GetRequiredService<DunningService>().ProposeAsync());
        Assert.Contains(proposal.Contacts, c => c.Level == 1 && c.Items.Any(i => i.DocumentAppId == due));

        Assert.True(before.Summary is { Overdue: > 0, Sums.Count: 1 }, before.Summary.ToString());
        await seeder.RunAsync();
        await PaymentsFactory.DispatchAsync(app);
        var after = await StateAsync();
        Assert.Equal(before.Payments.Select(p => p.Id), after.Payments.Select(p => p.Id));
        Assert.Equal(before.Summary.Sums, after.Summary.Sums);

        async Task<(List<InvoiceListItem> Invoices, IReadOnlyList<PaymentDto> Payments, OpenItemSummaryDto Summary)> StateAsync()
        {
            var invoices = await app.AsAsync(admin, async sp => await sp.GetRequiredService<InvoiceService>().AllAsync(
                new ListRequest { Filters = new Dictionary<string, string>(StringComparer.Ordinal) { ["kind"] = "invoice" } }, default).ToListAsync());
            var payments = await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().ListAsync(new ListRequest { PageSize = 100 }));
            return (invoices, payments.Items, await app.AsAsync(admin, sp => sp.GetRequiredService<OpenItemService>().SummaryAsync()));
        }
    }
}
