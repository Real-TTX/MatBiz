using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;

namespace MatBiz.Contracts.Invoicing;

/// <summary>The events of the module invoicing, all of version 1 with <see cref="InvoiceEvent"/>.</summary>
public static class InvoicingEvents
{
    /// <summary>An invoice was issued.</summary>
    public const string InvoiceIssued = "invoicing.invoice.issued";

    /// <summary>
    /// An invoice was taken back completely; it comes after the <see cref="CreditNoteIssued"/> of the credit note that took back the rest. The amounts
    /// are those of the invoice, <see cref="InvoiceEvent.CounterAppId"/> is that credit note.
    /// </summary>
    public const string InvoiceCancelled = "invoicing.invoice.cancelled";

    /// <summary>Nothing of an invoice is open any more: paid, or an invoice of nothing. Published each time it gets there, never twice in a row.</summary>
    public const string InvoicePaid = "invoicing.invoice.paid";

    /// <summary>A credit note was issued, for a part of an invoice or for all of it. Its amounts and quantities are negative.</summary>
    public const string CreditNoteIssued = "invoicing.creditNote.issued";
}

/// <summary>
/// What every event of the module says, and what <see cref="IInvoiceReader"/> answers: the document after the change with its amounts per tax case and
/// rate. A credit note has negative amounts. What only some people may see (purchase prices, margin) is left out: an event leaves MatBiz through webhooks.
/// </summary>
public sealed record InvoiceEvent
{
    /// <summary>The document.</summary>
    public required Guid AppId { get; init; }

    /// <summary><see cref="InvoicingDocuments.Invoice"/> or <see cref="InvoicingDocuments.CreditNote"/>.</summary>
    public required string TypeId { get; init; }

    /// <summary>An invoice is <c>Regular</c>; a credit note takes back all of it (<c>Cancellation</c>) or a part (<c>Correction</c>).</summary>
    public DocumentKind Kind { get; init; }

    /// <summary>Its number.</summary>
    public string? Number { get; init; }

    /// <summary>Its state after the change (<see cref="InvoiceStates"/>).</summary>
    public required string State { get; init; }

    /// <summary>The contact; null for a document written without one.</summary>
    public Guid? ContactAppId { get; init; }

    public string? ContactNumber { get; init; }

    public string? ContactName { get; init; }

    public DateOnly InvoiceDate { get; init; }

    /// <summary>The day of supply, or the first one of a period.</summary>
    public DateOnly? SupplyDate { get; init; }

    /// <summary>The last day of a period of supply; null for a single day.</summary>
    public DateOnly? SupplyDateTo { get; init; }

    /// <summary>The day it is due; null for a credit note.</summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>The cash discount in percent; zero for none.</summary>
    public decimal CashDiscountPercent { get; init; }

    /// <summary>The last day for the cash discount.</summary>
    public DateOnly? CashDiscountUntil { get; init; }

    /// <summary>The cash discount as an amount of <see cref="Payable"/>.</summary>
    public decimal CashDiscountAmount { get; init; }

    public required string Currency { get; init; }

    /// <summary>Whether the prices of the document are net or gross.</summary>
    public PriceMode PriceMode { get; init; }

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Gross { get; init; }

    /// <summary>What the cash rounding of the country adds (Switzerland, 0.05); zero elsewhere.</summary>
    public decimal Rounding { get; init; }

    /// <summary>What the customer pays: gross and rounding. Payments and open items are held against this amount.</summary>
    public decimal Payable { get; init; }

    /// <summary>The order the invoice was made from; null for none, for several the first one.</summary>
    public Guid? OrderAppId { get; init; }

    public string? OrderNumber { get; init; }

    /// <summary>The invoice a credit note takes back; null for an invoice.</summary>
    public Guid? CounterOfAppId { get; init; }

    public string? CounterOfNumber { get; init; }

    /// <summary>The date of the invoice a credit note takes back; it can be later than the one of the credit note. Null for an invoice.</summary>
    public DateOnly? CounterOfDate { get; init; }

    /// <summary>With <see cref="InvoicingEvents.InvoiceCancelled"/> the credit note that took back the rest; else null.</summary>
    public Guid? CounterAppId { get; init; }

    public string? CounterNumber { get; init; }

    /// <summary>The reason given with the cancellation.</summary>
    public string? Reason { get; init; }

    /// <summary>The amounts per tax case and rate; they add up to <see cref="Net"/>, <see cref="Tax"/> and <see cref="Gross"/>.</summary>
    public IReadOnlyList<TaxAmountDto> Taxes { get; init; } = [];

    /// <summary>The item lines in their order; their net amounts add up to <see cref="Net"/>.</summary>
    public IReadOnlyList<InvoiceEventLine> Lines { get; init; } = [];
}

/// <summary>The amounts of a document at one tax case and rate.</summary>
/// <param name="TaxCase">The key of the tax case (<c>TaxCases</c>).</param>
/// <param name="Percent">The rate.</param>
/// <param name="Category">The category of the e-invoice.</param>
/// <param name="Net">The net amount.</param>
/// <param name="Tax">The tax on it.</param>
/// <param name="Gross">Both.</param>
/// <param name="SelfAssessedTax">The tax the buyer owes instead (reverse charge); zero else.</param>
public sealed record TaxAmountDto(string TaxCase, decimal Percent, TaxCategory Category, decimal Net, decimal Tax, decimal Gross, decimal SelfAssessedTax);

/// <summary>An item line in an <see cref="InvoiceEvent"/>.</summary>
public sealed record InvoiceEventLine
{
    /// <summary>The line.</summary>
    public required Guid LineAppId { get; init; }

    /// <summary>The line it comes from: of the order, or of the invoice a credit note takes back.</summary>
    public Guid? SourceLineAppId { get; init; }

    /// <summary>Its place on the document, from 1 (lines of text count too).</summary>
    public int Position { get; init; }

    /// <summary>The item; null for a line written by hand.</summary>
    public Guid? ItemAppId { get; init; }

    public string? ItemNumber { get; init; }

    public string? Name { get; init; }

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    public string? TaxCase { get; init; }

    public decimal TaxPercent { get; init; }

    /// <summary>
    /// The net amount of the line after every discount, also the one on the whole document: its share of the net of its tax group, to the cent. The lines
    /// add up to the net of the document.
    /// </summary>
    public decimal Net { get; init; }
}
