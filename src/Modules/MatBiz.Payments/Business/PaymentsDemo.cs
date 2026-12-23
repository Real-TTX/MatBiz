using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Events;

namespace MatBiz.Payments.Business;

/// <summary>
/// The payments of the demo „Klangwerk HiFi GmbH": the invoices the module invoicing made are paid as its list shows them, three in full and two in parts, ten
/// days after their date. The rest stays open; one of it is due for a reminder. It writes only for the invoices made in the same run.
/// </summary>
internal sealed class PaymentsDemo(PaymentService payments, OpenItemService items, ItemLedger ledger, EventDispatcher events) : IDemoData
{
    /// <summary>The invoice of the demo and what is paid of it; null for everything.</summary>
    private static readonly (string Invoice, decimal? Amount)[] Paid = [("shop", null), ("turntable", null), ("terrace", 400m), ("order", null), ("subwoofer", 200m)];

    public int Order => 230;

    public string Key => "payments";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.FindAppId("invoicing.invoice.shop") is null)
        {
            return;
        }

        await ledger.CatchUpAsync(ct);
        foreach (var (name, amount) in Paid)
        {
            if (context.FindAppId("invoicing.invoice." + name) is { } invoice && await items.ForDocumentAsync(invoice, ct) is { } item && item.Item.Paid == 0m)
            {
                var day = item.Item.DocumentDate.AddDays(10);
                await payments.RecordAsync(
                    new PaymentInput
                    {
                        Date = day > context.Today ? context.Today : day,
                        Amount = amount ?? item.Item.Open,
                        Method = "transfer",
                        Reference = item.Item.DocumentNumber,
                        Allocations = [new AllocationInput(item.Item.Id, amount ?? item.Item.Open)],
                    },
                    ct);
            }
        }

        // the invoices show their payments at once, not only when the app runs
        while (await events.DispatchOnceAsync(ct) > 0)
        {
        }
    }
}
