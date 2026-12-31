using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Texts;

namespace MatBiz.Invoicing.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": fourteen invoices in every state (paid, partially paid, overdue, two of them dunned, open, cancelled, two drafts),
/// one of them over all of a completed order, one over half of a confirmed one, one with a credit note over a part; the last issued one is that of the
/// mockup (3.867,50 gross). Before them a paid invoice in every month since the January of last year, one of them a supply to France and one under § 13b. They are
/// issued in the order of their dates, so numbers and dates agree. It writes only into a company without invoices. The payments are those of the module payments (V-10); only
/// while that is off the balances are set here, so that the list looks the same.
/// </summary>
public sealed class InvoicingDemo(
    InvoiceService invoices, InvoicingDefaults defaults, IDocuments documents, IDocumentEditor editor, IItemReader items, NumberRangeService ranges, IBizHost host, IPaymentBooking payments)
    : IDemoData
{
    /// <summary>The number of the mockup's invoice in the year of today (<c>RE-2026-0431</c>); the ones before it count up to it.</summary>
    public const long MockupInvoice = 431;

    /// <summary>The number of the first credit note.</summary>
    public const long FirstCreditNote = 17;

    private const string Record = "Plattenladen Ottensen";

    private const string Office = "Kanzlei Brandt & Partner";

    private const string Person = "Jonas Weber";

    private const string Cafe = "Caf\u00e9 Elbblick";

    private const string Private = "Thomas Brandt";

    private const string Practice = "Praxis Dr. Albers";

    private const string France = "Studio Lumi\u00e8re SARL";

    private const string Builder = "Hansebau Beispiel GmbH";

    /// <summary>What the months before sold, in turn; the lines are goods and work the demo has.</summary>
    private static readonly (string Customer, string Text, (string Number, decimal Quantity)[] Lines)[] Months =
    [
        (Cafe, "Terrace", [("A-00142", 6m), ("A-00063", 1m), ("L-00004", 6m)]),
        (Record, "Shop", [("A-00214", 5m), ("A-00118", 2m)]),
        (Practice, "Waiting", [("A-00142", 4m), ("L-00004", 3m)]),
        (Person, "Turntable", [("A-00045", 1m)]),
        (Office, "Meeting", [("A-00063", 2m), ("L-00004", 5m)]),
        (DemoContext.Klangwerk.FirstCustomer, "Breakfast", [("A-00142", 12m), ("A-00063", 1m), ("L-00004", 8m)]),
        (Private, "Subwoofer", [("A-00118", 1m), ("A-00214", 1m)]),
    ];

    /// <summary>Its fourteen invoices: the context has each under <c>invoicing.invoice.&lt;name&gt;</c>. The paid ones of the months before are
    /// <c>past.1</c>, <c>past.2</c> … in the order of their dates; other modules put invoices of their own beside them.</summary>
    public static IReadOnlyList<string> Invoices { get; } =
        ["dunned", "shop", "reminded", "turntable", "bar", "due", "terrace", "order", "breakfast", "subwoofer", "part", "mockup", "waiting", "repair"];

    public int Order => 220;

    public string Key => "invoicing";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if ((await documents.SummaryAsync(new DocumentQuery(InvoicingDocuments.Invoice), ct)).Count > 0)
        {
            return;
        }

        DateOnly Ago(int days) => context.Today.AddDays(-days);
        DateOnly Later(DateOnly a, DateOnly b) => a > b ? a : b;
        var hotel = DemoContext.Klangwerk.FirstCustomer;
        var completed = await OrderAsync(OrderStates.Completed, ct);
        var confirmed = await OrderAsync(OrderStates.Confirmed, ct);
        var past = Past(context.Today);
        List<Sale> sales =
        [
            .. past,
            new("dunned", Private, "Subwoofer", Ago(70), [("A-00118", 1m), ("A-00214", 2m)]),
            new("shop", Record, "Shop", Ago(61), [("A-00214", 4m), ("A-00118", 1m)], Paid: true),
            new("reminded", Practice, "Waiting", Ago(55), [("A-00142", 10m), ("L-00004", 4m)]),
            new("turntable", Person, "Turntable", Ago(52), [("A-00045", 1m)], Paid: true),
            new("bar", hotel, "Bar", Ago(45), [("A-00142", 6m)]),

            // nothing came in for this one: it is due for a reminder
            new("due", Office, "Meeting", Ago(40), [("A-00063", 1m), ("L-00004", 4m)]),
            new("terrace", Cafe, "Terrace", Ago(33), [("A-00142", 4m), ("A-00214", 2m), ("L-00004", 5m)], Paid: true, Amount: 400m),
        ];
        if (completed is not null)
        {
            sales.Add(new("order", string.Empty, string.Empty, Later(completed.DocumentDate, Ago(27)), [], Paid: true));
        }

        sales.Add(new("breakfast", hotel, "Breakfast", Ago(21), [("A-00142", 10m), ("A-00063", 1m)]));
        sales.Add(new("subwoofer", Person, "Subwoofer", Ago(12), [("A-00118", 1m)], Paid: true, Amount: 200m));
        if (confirmed is not null)
        {
            sales.Add(new("part", string.Empty, string.Empty, Later(confirmed.DocumentDate, Ago(9)), []));
        }

        // the invoice of the mockup (docs/rebuild/mockups/png/03-rechnungen.png), always in the year of today and the last of all
        var newYear = new DateOnly(context.Today.Year, 1, 1);
        sales.Add(new("mockup", hotel, "Lobby", Later(sales.Max(s => s.Date), Later(newYear, Ago(2))), [("A-00142", 12m), ("A-00063", 2m), ("A-00214", 3m), ("L-00004", 8m)]));

        // numbers count per year: those of last year start at 1, those of this one so that the mockup gets its number
        await ranges.SetNextAsync(InvoicingDocuments.Invoice, MockupInvoice + 1 - sales.Count(s => s.Date >= newYear), ct);
        await ranges.SetNextAsync(InvoicingDocuments.CreditNote, FirstCreditNote, ct);
        foreach (var sale in sales.OrderBy(s => s.Date))
        {
            var draft = sale.Name switch
            {
                "order" => await FromOrderAsync(completed!, sale.Date, all: true, ct),
                "part" => await FromOrderAsync(confirmed!, sale.Date, all: false, ct),
                _ => await WriteAsync(context, sale.Customer, sale.Text, sale.Date, sale.Lines, ct),
            };
            var invoice = await documents.TransitionAsync(draft.Id, InvoiceActions.Issue, draft.Revision, ct: ct);
            context.Remember("invoicing.invoice." + sale.Name, invoice.Id);
            if (sale.Paid)
            {
                await PaidAsync(context, invoice, sale.Amount, ct);
            }

            if (sale.Name == "bar")
            {
                await documents.TransitionAsync(invoice.Id, InvoiceActions.Cancel, invoice.Revision, T("Bar.Reason"), ct);
            }
            else if (sale.Name == "breakfast")
            {
                var back = await documents.CreateCounterAsync(invoice.Id, new CounterInput([new CounterLineInput(invoice.Lines[0].Id, 2m)]), ct);
                await documents.TransitionAsync(back.Id, InvoiceActions.Issue, back.Revision, ct: ct);
            }
        }

        context.Remember("invoicing.invoice.waiting", (await WriteAsync(context, Office, "Waiting", Ago(1), [("A-00142", 2m), ("L-00004", 2m)], ct)).Id);
        context.Remember("invoicing.invoice.repair", (await WriteAsync(context, Record, "Repair", context.Today, [("L-00004", 3m)], ct)).Id);
    }

    /// <summary>A sale in every month from the January of last year on, until the invoices of the last ten weeks take over.</summary>
    private static List<Sale> Past(DateOnly today)
    {
        var days = new List<DateOnly>();
        for (var day = new DateOnly(today.Year - 1, 1, 12); day <= today.AddDays(-75); day = day.AddMonths(1))
        {
            days.Add(day);
        }

        // two of them owe no German tax: goods to France, and work for a builder who owes the tax itself (§ 13b)
        return [.. days.Select((day, i) =>
        {
            var (customer, text, lines) = (days.Count - i) switch
            {
                4 => (France, "Turntable", [("A-00045", 2m), ("A-00214", 2m)]),
                5 => (Builder, "Lobby", [("L-00004", 16m)]),
                _ => Months[i % Months.Length],
            };
            return new Sale("past." + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), customer, text, day, lines, Paid: true);
        })];
    }

    private async Task<DocumentDto> WriteAsync(DemoContext context, string customer, string text, DateOnly date, (string Number, decimal Quantity)[] lines, CancellationToken ct)
    {
        const string type = InvoicingDocuments.Invoice;
        var contact = context.FindAppId("contacts." + customer) ?? throw new InvalidOperationException($"The demo knows no contact '{customer}'.");
        var input = await editor.NewAsync(type, defaults.Invoice, ct) with { DocumentDate = date, Subject = T(text) };
        input = await editor.ApplyContactAsync(type, input, contact, ct: ct);
        var written = new List<DocumentLineInput>();
        foreach (var (number, quantity) in lines)
        {
            // an item the demo did not make is left out
            if ((await items.SearchAsync(number, 5, ct: ct)).FirstOrDefault(i => i.Number == number) is { } item)
            {
                written.Add(await editor.ResolveLineAsync(type, input, item.AppId, quantity, ct: ct));
            }
        }

        return await documents.CreateAsync(type, input with { Lines = written }, ct);
    }

    /// <summary>The first order in <paramref name="state"/>; null when the module sales is off or has none.</summary>
    private async Task<DocumentDto?> OrderAsync(string state, CancellationToken ct) =>
        (await documents.TypesAsync(ct)).Any(t => t.Id == SalesDocuments.Order)
        && (await documents.ListAsync(new DocumentQuery(SalesDocuments.Order, State: state, Page: new PageQuery(1, 1)), ct)).Items.FirstOrDefault() is { } order
            ? await documents.GetAsync(order.Id, ct)
            : null;

    /// <summary>A draft over all, or half of each line, of <paramref name="order"/>.</summary>
    private async Task<DocumentDto> FromOrderAsync(DocumentDto order, DateOnly date, bool all, CancellationToken ct)
    {
        var open = await documents.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice, ct);
        var lines = all ? null : open.Select(o => new SuccessorLineInput(o.LineId, Math.Ceiling(o.Open / 2m))).ToList();
        var draft = await documents.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [order.Id], lines), ct);
        return await documents.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { DocumentDate = date }, draft.Revision, ct);
    }

    /// <summary>
    /// Marks <paramref name="amount"/> (null for everything) as paid ten days after the invoice. While the module payments is on its demo records the payment
    /// (the same amount) and finds the invoice under <c>invoicing.invoice.&lt;name&gt;</c>.
    /// </summary>
    private async Task PaidAsync(DemoContext context, DocumentDto invoice, decimal? amount, CancellationToken ct)
    {
        if (payments.Available)
        {
            return;
        }

        var day = invoice.DocumentDate.AddDays(10);
        await invoices.ApplyBalanceAsync(invoice.Id, new BalanceInput(amount ?? invoice.Totals.Payable, 1, day > context.Today ? context.Today : day), ct);
    }

    private string T(string key) => Text.In(host.Actor.Language, "invoicing.Demo." + key);

    /// <summary>An issued invoice of the demo; <paramref name="Amount"/> is what of it is paid, null for everything.</summary>
    private sealed record Sale(string Name, string Customer, string Text, DateOnly Date, (string Number, decimal Quantity)[] Lines, bool Paid = false, decimal? Amount = null);
}
