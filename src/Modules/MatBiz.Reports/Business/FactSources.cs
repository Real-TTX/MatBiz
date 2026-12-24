using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Reports;
using MatBiz.Contracts.Sales;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Home;
using MatBiz.Reports.Models;

namespace MatBiz.Reports.Business;

/// <summary>What one step of a document brings: its single values.</summary>
/// <param name="DocumentId">The document.</param>
/// <param name="Step"><see cref="Fact.Made"/> or <see cref="Fact.TakenBack"/>.</param>
/// <param name="Facts">The values; their sum is what the document says of itself.</param>
internal sealed record FactStep(Guid DocumentId, short Step, IReadOnlyList<Fact> Facts);

/// <summary>
/// Where single values come from: a kind of value of another module, by its events and once more by its read contract. Both ways give the same values for
/// the same document, so it does not matter which one comes first, or how often. A new kind is a class here, an entry in
/// <see cref="FactCollector"/>'s list, its events in the manifest and a line in <see cref="Measure.All"/>.
/// </summary>
internal abstract class FactSource
{
    /// <summary>The module the values come from.</summary>
    public abstract string ModuleId { get; }

    /// <summary>Whether the event <paramref name="type"/> tells of a document of this source.</summary>
    public abstract bool Hears(string type);

    /// <summary>What the document of <paramref name="envelope"/> brings; empty when it brings nothing.</summary>
    public abstract Task<IReadOnlyList<FactStep>> OfAsync(EventEnvelope envelope, CancellationToken ct);

    /// <summary>What every document dated in <paramref name="window"/> brings; empty while the module is off.</summary>
    public abstract Task<IReadOnlyList<FactStep>> ReadAsync(DateSpan window, CancellationToken ct);

    /// <summary>
    /// <paramref name="facts"/> and, when they do not add up to <paramref name="total"/>, a part of its own with the rest (<see cref="Fact.Part"/> 0): what a
    /// document says of itself counts, to the cent.
    /// </summary>
    protected static List<Fact> Whole(List<Fact> facts, decimal total, Func<Fact> make)
    {
        var rest = total - facts.Sum(f => f.Amount);
        if (rest != 0m || facts.Count == 0)
        {
            var fact = make();
            fact.Part = 0;
            fact.Amount = rest;
            facts.Insert(0, fact);
        }

        return facts;
    }

    /// <summary>The day from which a value of <paramref name="day"/> is compared that takes back a document of <paramref name="original"/>: the later one (<see cref="Fact.ComparedFrom"/>).</summary>
    protected static DateOnly ComparedFrom(DateOnly day, DateOnly? original) => original is { } later && later > day ? later : day;

    /// <summary>A text as the column holds it, never with half a character at its end (an emoji is two): the database would refuse it. Null for an empty one.</summary>
    protected static string? Cut(string? text, int length)
    {
        var trimmed = text?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null
            : trimmed.Length <= length ? trimmed
            : trimmed[..(char.IsHighSurrogate(trimmed[length - 1]) ? length - 1 : length)];
    }
}

/// <summary>
/// The revenue: every line of an issued invoice with its net amount after the discount of the document, and every line of a credit note with a minus. An
/// invoice that was cancelled keeps its values, its credit notes take them back on their own days; but it no longer stands (<see cref="Fact.Stands"/>). Whether it was
/// cancelled says the invoice, never the kind of a credit note: one over everything and the last of several over a part cancel it like the button does.
/// </summary>
internal sealed class RevenueSource(IInvoiceReader invoices) : FactSource
{
    public override string ModuleId => ModuleIds.Invoicing;

    public override bool Hears(string type) => type is InvoicingEvents.InvoiceIssued or InvoicingEvents.InvoiceCancelled or InvoicingEvents.CreditNoteIssued;

    public override Task<IReadOnlyList<FactStep>> OfAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return Task.FromResult<IReadOnlyList<FactStep>>([Of(envelope.DataAs<InvoiceEvent>(), envelope.Type == InvoicingEvents.InvoiceCancelled)]);
    }

    public override async Task<IReadOnlyList<FactStep>> ReadAsync(DateSpan window, CancellationToken ct) =>
        invoices.Available ? [.. (await invoices.IssuedAsync(window.From, window.To, ct: ct)).Select(i => Of(i.Invoice, i.Phase == DocumentPhase.Cancelled))] : [];

    /// <summary>The values of an invoice or a credit note; <paramref name="cancelled"/>: everything of the invoice was taken back since.</summary>
    internal static FactStep Of(InvoiceEvent invoice, bool cancelled)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var isInvoice = invoice.TypeId == InvoicingDocuments.Invoice;
        Fact Make() => new()
        {
            Kind = FactKind.Revenue,
            FactDate = invoice.InvoiceDate,
            ComparedFrom = ComparedFrom(invoice.InvoiceDate, invoice.CounterOfDate),
            DocumentType = invoice.TypeId,
            DocumentAppId = invoice.AppId,
            Step = Fact.Made,
            Reference = Cut(invoice.Number, Fact.NameLength),
            ContactAppId = invoice.ContactAppId,
            ContactName = Cut(invoice.ContactName, Fact.NameLength),
            Currency = invoice.Currency,
            Stands = isInvoice && !cancelled,
        };

        var facts = new List<Fact>(invoice.Lines.Count + 1);
        foreach (var line in invoice.Lines)
        {
            var fact = Make();
            fact.Part = facts.Count + 1;
            fact.ItemAppId = line.ItemAppId;
            fact.ItemNumber = Cut(line.ItemNumber, Fact.NumberLength);
            fact.ItemName = Cut(line.Name, Fact.NameLength);
            fact.Quantity = Rounding.Commercial(line.Quantity, 3);
            fact.Amount = Rounding.Commercial(line.Net, 2);
            fact.TaxCase = line.TaxCase;
            fact.TaxPercent = line.TaxPercent;
            facts.Add(fact);
        }

        Whole(facts, invoice.Net, Make);
        facts[0].Documents = isInvoice ? (short)1 : (short)0;
        return new FactStep(invoice.AppId, Fact.Made, facts);
    }
}

/// <summary>
/// The order intake: every line of a confirmed order with its net amount after the discount of the document, and all of it with a minus on the day the order
/// was cancelled. The event only says which order to look at: the order itself knows its discount, whether it was ever confirmed and when it was cancelled.
/// </summary>
internal sealed class OrderSource(IDocuments documents, ReportScope scope) : FactSource
{
    public override string ModuleId => ModuleIds.Sales;

    public override bool Hears(string type) => type is SalesEvents.OrderConfirmed or SalesEvents.OrderCancelled;

    public override Task<IReadOnlyList<FactStep>> OfAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return QueryAsync(new IssuedDocumentQuery([SalesDocuments.Order], Ids: [envelope.DataAs<SalesDocumentEvent>().AppId]), ct);
    }

    public override Task<IReadOnlyList<FactStep>> ReadAsync(DateSpan window, CancellationToken ct) =>
        QueryAsync(new IssuedDocumentQuery([SalesDocuments.Order], window.From, window.To), ct);

    private async Task<IReadOnlyList<FactStep>> QueryAsync(IssuedDocumentQuery query, CancellationToken ct)
    {
        var orders = await documents.IssuedAsync(query, ct);
        if (orders.Count == 0)
        {
            return [];
        }

        var zone = (await scope.CompanyAsync(ct)).TimeZone;
        var steps = new List<FactStep>(orders.Count);
        foreach (var order in orders)
        {
            steps.Add(new FactStep(order.Id, Fact.Made, Of(order, order.DocumentDate, Fact.Made)));
            if (order.Phase == DocumentPhase.Cancelled && order.StateChangedAt is { } at)
            {
                var day = DateOnly.FromDateTime(HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)), zone));
                steps.Add(new FactStep(order.Id, Fact.TakenBack, Of(order, day, Fact.TakenBack)));
            }
        }

        return steps;
    }

    /// <summary>The values of <paramref name="order"/> on <paramref name="day"/>, with the other sign when it is taken back.</summary>
    internal static IReadOnlyList<Fact> Of(DocumentDto order, DateOnly day, short step)
    {
        ArgumentNullException.ThrowIfNull(order);
        var sign = step == Fact.TakenBack ? -1m : 1m;
        Fact Make() => new()
        {
            Kind = FactKind.OrderIntake,
            FactDate = day,
            ComparedFrom = ComparedFrom(day, order.DocumentDate),
            DocumentType = order.TypeId,
            DocumentAppId = order.Id,
            Step = step,
            Reference = Cut(order.Number, Fact.NameLength),
            ContactAppId = order.ContactId,
            ContactName = Cut(order.Contact?.Name, Fact.NameLength),
            Currency = order.Currency,
        };

        // the discount of the document goes to the lines by their amount, as an invoice says it (V-09)
        var items = order.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        var nets = new Dictionary<Guid, decimal>();
        foreach (var group in items.GroupBy(l => (l.TaxCase, l.TaxPercent)))
        {
            var lines = group.ToList();
            var net = order.Totals.TaxLines.Where(t => t.TaxCase == group.Key.TaxCase && t.Percent == group.Key.TaxPercent).Sum(t => t.Net);
            var parts = DocumentMath.SpreadNet(net, [.. lines.Select(l => l.Amount)], order.PriceMode, group.Key.TaxPercent);
            for (var i = 0; i < lines.Count; i++)
            {
                nets[lines[i].Id] = parts[i];
            }
        }

        var facts = new List<Fact>(items.Count + 1);
        foreach (var line in items)
        {
            var fact = Make();
            fact.Part = facts.Count + 1;
            fact.ItemAppId = line.ItemId;
            fact.ItemNumber = Cut(line.ItemNumber, Fact.NumberLength);
            fact.ItemName = Cut(line.Name, Fact.NameLength);
            fact.Quantity = sign * Rounding.Commercial(line.Quantity, 3);
            fact.Amount = sign * Rounding.Commercial(nets[line.Id], 2);
            fact.TaxCase = line.TaxCase;
            fact.TaxPercent = line.TaxPercent;
            facts.Add(fact);
        }

        return Whole(facts, sign * order.Totals.Net, Make);
    }
}

/// <summary>
/// The expense: every line of an approved supplier invoice with its net amount, a credit note with a minus on its own day. An invoice that is taken back keeps its values: the credit
/// note that does it is approved itself, so only approvals are heard and what the cancelled invoice says afterwards adds nothing.
/// </summary>
internal sealed class ExpenseSource(IPurchaseInvoiceReader invoices) : FactSource
{
    public override string ModuleId => ModuleIds.Purchasing;

    public override bool Hears(string type) => type is PurchasingEvents.InvoiceApproved;

    public override Task<IReadOnlyList<FactStep>> OfAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var said = envelope.DataAs<PurchaseInvoiceEvent>();
        return Task.FromResult<IReadOnlyList<FactStep>>(
            [Of(new Paper(said.InvoiceId, said.TypeId, said.InvoiceDate, said.CounterOfDate, said.Number, said.SupplierId, said.SupplierName, said.Currency, said.Net, said.Lines))]);
    }

    public override async Task<IReadOnlyList<FactStep>> ReadAsync(DateSpan window, CancellationToken ct) => !invoices.Available ? [] :
    [
        .. (await invoices.ApprovedAsync(window.From, window.To, ct: ct))
            .Select(i => Of(new Paper(i.Id, i.TypeId, i.InvoiceDate, i.CounterOfDate, i.Number, i.SupplierId, i.SupplierName, i.Currency, i.Net, i.Lines))),
    ];

    private static FactStep Of(Paper paper)
    {
        Fact Make() => new()
        {
            Kind = FactKind.Expense,
            FactDate = paper.Date,
            ComparedFrom = ComparedFrom(paper.Date, paper.CounterOfDate),
            DocumentType = paper.TypeId,
            DocumentAppId = paper.Id,
            Step = Fact.Made,
            Reference = Cut(paper.Number, Fact.NameLength),
            ContactAppId = paper.SupplierId,
            ContactName = Cut(paper.SupplierName, Fact.NameLength),
            Currency = paper.Currency,
        };

        var facts = new List<Fact>(paper.Lines.Count + 1);
        foreach (var line in paper.Lines)
        {
            var fact = Make();
            fact.Part = facts.Count + 1;
            fact.ItemAppId = line.ItemId;
            fact.ItemNumber = Cut(line.ItemNumber, Fact.NumberLength);
            fact.ItemName = Cut(line.Name, Fact.NameLength);
            fact.Quantity = Rounding.Commercial(line.Quantity, 3);
            fact.Amount = Rounding.Commercial(line.Net, 2);
            fact.TaxCase = line.TaxCase;
            fact.TaxPercent = line.TaxPercent;
            facts.Add(fact);
        }

        return new FactStep(paper.Id, Fact.Made, Whole(facts, paper.Net, Make));
    }

    /// <summary>What the event and the read contract both say of a document.</summary>
    private sealed record Paper(
        Guid Id, string TypeId, DateOnly Date, DateOnly? CounterOfDate, string? Number, Guid? SupplierId, string? SupplierName, string Currency, decimal Net,
        IReadOnlyList<PurchaseInvoiceEventLine> Lines);
}

/// <summary>
/// The payments: the money of every booking that moved some, on its day, reversals and refunds with a minus. What only moves between documents (an offset, a
/// write-off, a cash discount, an allocation later on) is no money and brings nothing.
/// </summary>
internal sealed class PaymentFacts(IReceivablesReader receivables) : FactSource
{
    public override string ModuleId => ModuleIds.Payments;

    public override bool Hears(string type) => type is PaymentsEvents.PaymentRecorded or PaymentsEvents.PaymentReversed;

    public override Task<IReadOnlyList<FactStep>> OfAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return Task.FromResult(Of([envelope.DataAs<ReceivedPaymentDto>()]));
    }

    public override async Task<IReadOnlyList<FactStep>> ReadAsync(DateSpan window, CancellationToken ct) =>
        receivables.Available ? Of(await receivables.PaymentsAsync(window.From, window.To, ct)) : [];

    private static IReadOnlyList<FactStep> Of(IEnumerable<ReceivedPaymentDto> payments) =>
    [
        .. payments.Where(p => p.Amount != 0m && p.Kind != PaymentKind.Opening).Select(p => new FactStep(p.Id, Fact.Made,
        [
            new Fact
            {
                Kind = FactKind.Payment,
                FactDate = p.Date,
                ComparedFrom = p.Date,
                DocumentType = PaymentsNames.PaymentRecord,
                DocumentAppId = p.Id,
                Step = Fact.Made,
                Part = 1,
                Reference = Cut(p.Reference, Fact.NameLength),
                ContactAppId = p.ContactAppId,
                ContactName = Cut(p.ContactName, Fact.NameLength),
                Amount = Rounding.Commercial(p.Amount, 2),
                Currency = p.Currency,
            },
        ])),
    ];
}
