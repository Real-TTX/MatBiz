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
/// The demo data of the module for „Klangwerk HiFi GmbH": twelve invoices in every state (paid, partially paid, overdue, open, cancelled, two drafts),
/// one of them over all of a completed order, one over half of a confirmed one, one with a credit note over a part; the last issued one is that of the
/// mockup (3.867,50 gross). It writes only into a company without invoices. The payments are those of the module payments (V-10); only while that is off the
/// balances are set here, so that the list looks the same.
/// </summary>
public sealed class InvoicingDemo(
    InvoiceService invoices, InvoicingDefaults defaults, IDocuments documents, IDocumentEditor editor, IItemReader items, NumberRangeService ranges, IBizHost host, IPaymentBooking payments)
    : IDemoData
{
    /// <summary>The number of the first invoice; the mockup's is the tenth (<c>RE-2026-0431</c>).</summary>
    public const long FirstInvoice = 422;

    /// <summary>The number of the first credit note.</summary>
    public const long FirstCreditNote = 17;

    private const string Record = "Plattenladen Ottensen";

    private const string Office = "Kanzlei Brandt & Partner";

    private const string Person = "Jonas Weber";

    private const string Cafe = "Caf\u00e9 Elbblick";

    /// <summary>Its twelve invoices: the context has each under <c>invoicing.invoice.&lt;name&gt;</c>. Other modules put invoices of their own beside them.</summary>
    public static IReadOnlyList<string> Invoices { get; } =
        ["shop", "turntable", "bar", "due", "terrace", "order", "breakfast", "subwoofer", "part", "mockup", "waiting", "repair"];

    public int Order => 220;

    public string Key => "invoicing";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if ((await documents.SummaryAsync(new DocumentQuery(InvoicingDocuments.Invoice), ct)).Count > 0)
        {
            return;
        }

        await ranges.SetNextAsync(InvoicingDocuments.Invoice, FirstInvoice, ct);
        await ranges.SetNextAsync(InvoicingDocuments.CreditNote, FirstCreditNote, ct);
        var hotel = DemoContext.Klangwerk.FirstCustomer;

        // numbers count per year: everything of the demo lies in the year of today, in the order of the dates
        DateOnly Ago(int days) => context.Today.AddDays(-days) is var day && day.Year == context.Today.Year ? day : new DateOnly(context.Today.Year, 1, 1);

        await PaidAsync(context, "shop", await IssueAsync(await WriteAsync(context, Record, "Shop", Ago(61), [("A-00214", 4m), ("A-00118", 1m)], ct), ct), ct: ct);
        await PaidAsync(context, "turntable", await IssueAsync(await WriteAsync(context, Person, "Turntable", Ago(52), [("A-00045", 1m)], ct), ct), ct: ct);
        var wrong = await IssueAsync(await WriteAsync(context, hotel, "Bar", Ago(45), [("A-00142", 6m)], ct), ct);
        context.Remember("invoicing.invoice.bar", wrong.Id);
        await documents.TransitionAsync(wrong.Id, InvoiceActions.Cancel, wrong.Revision, T("Bar.Reason"), ct);

        // nothing came in for this one: it is due for a reminder
        var due = await IssueAsync(await WriteAsync(context, Office, "Meeting", Ago(40), [("A-00063", 1m), ("L-00004", 4m)], ct), ct);
        context.Remember("invoicing.invoice.due", due.Id);
        await PaidAsync(context, "terrace", await IssueAsync(await WriteAsync(context, Cafe, "Terrace", Ago(33), [("A-00142", 4m), ("A-00214", 2m), ("L-00004", 5m)], ct), ct), 400m, ct);
        if (await FromOrderAsync(OrderStates.Completed, Ago(27), all: true, ct) is { } whole)
        {
            await PaidAsync(context, "order", await IssueAsync(whole, ct), ct: ct);
        }

        var breakfast = await IssueAsync(await WriteAsync(context, hotel, "Breakfast", Ago(21), [("A-00142", 10m), ("A-00063", 1m)], ct), ct);
        context.Remember("invoicing.invoice.breakfast", breakfast.Id);
        var back = await documents.CreateCounterAsync(breakfast.Id, new CounterInput([new CounterLineInput(breakfast.Lines[0].Id, 2m)]), ct);
        await documents.TransitionAsync(back.Id, InvoiceActions.Issue, back.Revision, ct: ct);
        await PaidAsync(context, "subwoofer", await IssueAsync(await WriteAsync(context, Person, "Subwoofer", Ago(12), [("A-00118", 1m)], ct), ct), 200m, ct);
        if (await FromOrderAsync(OrderStates.Confirmed, Ago(9), all: false, ct) is { } part)
        {
            context.Remember("invoicing.invoice.part", (await IssueAsync(part, ct)).Id);
        }

        // the invoice of the mockup (docs/rebuild/mockups/png/03-rechnungen.png)
        var mockup = await IssueAsync(await WriteAsync(context, hotel, "Lobby", Ago(2), [("A-00142", 12m), ("A-00063", 2m), ("A-00214", 3m), ("L-00004", 8m)], ct), ct);
        context.Remember("invoicing.invoice.mockup", mockup.Id);

        context.Remember("invoicing.invoice.waiting", (await WriteAsync(context, Office, "Waiting", Ago(1), [("A-00142", 2m), ("L-00004", 2m)], ct)).Id);
        context.Remember("invoicing.invoice.repair", (await WriteAsync(context, Record, "Repair", context.Today, [("L-00004", 3m)], ct)).Id);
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

    /// <summary>A draft over all, or half of each line, of the first order in <paramref name="state"/>; null when the module sales is off or has none.</summary>
    private async Task<DocumentDto?> FromOrderAsync(string state, DateOnly date, bool all, CancellationToken ct)
    {
        if ((await documents.TypesAsync(ct)).All(t => t.Id != SalesDocuments.Order)
            || (await documents.ListAsync(new DocumentQuery(SalesDocuments.Order, State: state, Page: new PageQuery(1, 1)), ct)).Items.FirstOrDefault() is not { } order)
        {
            return null;
        }

        var open = await documents.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice, ct);
        var lines = all ? null : open.Select(o => new SuccessorLineInput(o.LineId, Math.Ceiling(o.Open / 2m))).ToList();
        var draft = await documents.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [order.Id], lines), ct);
        return await documents.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { DocumentDate = date }, draft.Revision, ct);
    }

    private async Task<DocumentDto> IssueAsync(DocumentDto draft, CancellationToken ct) => await documents.TransitionAsync(draft.Id, InvoiceActions.Issue, draft.Revision, ct: ct);

    /// <summary>
    /// Marks <paramref name="amount"/> (null for everything) as paid ten days after the invoice. While the module payments is on its demo records the payment
    /// (the same amount) and finds the invoice under <c>invoicing.invoice.&lt;name&gt;</c>.
    /// </summary>
    private async Task PaidAsync(DemoContext context, string name, DocumentDto invoice, decimal? amount = null, CancellationToken ct = default)
    {
        context.Remember("invoicing.invoice." + name, invoice.Id);
        if (payments.Available)
        {
            return;
        }

        var day = invoice.DocumentDate.AddDays(10);
        await invoices.ApplyBalanceAsync(invoice.Id, new BalanceInput(amount ?? invoice.Totals.Payable, 1, day > context.Today ? context.Today : day), ct);
    }

    private string T(string key) => Text.In(host.Actor.Language, "invoicing.Demo." + key);
}
