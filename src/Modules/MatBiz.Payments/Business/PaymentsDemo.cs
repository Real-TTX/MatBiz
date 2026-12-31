using System.Globalization;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Demo;

namespace MatBiz.Payments.Business;

/// <summary>
/// The payments of the demo „Klangwerk HiFi GmbH": the invoices the module invoicing made are paid as its list shows them, those of the months before
/// and three more in full and two in parts, ten days after their date. The rest stays open: one invoice has its second dunning letter, one its first,
/// one is due for a reminder. It writes only for the invoices made in the same run. The invoices learn of it as always, by the events the app
/// delivers: the demo data may be made beside a running app, and only one process may deliver them.
/// </summary>
internal sealed class PaymentsDemo(PaymentService payments, OpenItemService items, ItemLedger ledger, DunningService dunning) : IDemoData
{
    /// <summary>The invoice of the demo and what is paid of it; null for everything.</summary>
    private static readonly (string Invoice, decimal? Amount)[] Paid = [("shop", null), ("turntable", null), ("terrace", 400m), ("order", null), ("subwoofer", 200m)];

    /// <summary>
    /// The letters of the demo, the oldest first: the invoice and how many days ago. Three letters lead up to the second dunning letter, two to the first.
    /// </summary>
    private static readonly (string Invoice, int DaysAgo)[] Letters = [("dunned", 49), ("dunned", 35), ("reminded", 28), ("dunned", 21), ("reminded", 9)];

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
        var past = Enumerable.Range(1, 24).Select(i => (Invoice: "past." + i.ToString(CultureInfo.InvariantCulture), Amount: (decimal?)null));
        foreach (var (name, amount) in past.Concat(Paid))
        {
            if (context.FindAppId("invoicing.invoice." + name) is { } invoice && await items.ForDocumentAsync(invoice, ct) is { } item && item.Item.Paid == 0m)
            {
                // the last one is always of this year, so that the year has money that came in from its first day on
                var day = name == Paid[^1].Invoice ? context.AgoThisYear(2) : item.Item.DocumentDate.AddDays(10);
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

        foreach (var (name, daysAgo) in Letters)
        {
            if (context.FindAppId("invoicing.invoice." + name) is { } invoice && await items.ForDocumentAsync(invoice, ct) is { } item)
            {
                await dunning.RunAsync(new DunningSelection([item.Item.Id]), context.Today.AddDays(-daysAgo), ct);
            }
        }
    }
}
