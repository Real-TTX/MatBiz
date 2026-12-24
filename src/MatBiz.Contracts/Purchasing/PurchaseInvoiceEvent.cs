using MatBiz.Contracts.Invoicing;
using MatBiz.Domain;
using MatBiz.Domain.Documents;

namespace MatBiz.Contracts.Purchasing;

/// <summary>
/// What every event of a supplier invoice says (W-04): the document after the change with its amounts per tax case and rate and per line. An invoice has
/// positive amounts, a credit note negative ones. The amounts are those the supplier wrote; <see cref="Net"/>, <see cref="Tax"/> and <see cref="Gross"/> are in
/// <see cref="Currency"/> (MatBiz invents no rate). A draft (<see cref="PurchasingEvents.InvoiceReceived"/>) may lack nearly everything.
/// </summary>
public sealed record PurchaseInvoiceEvent
{
    /// <summary>The document.</summary>
    public required Guid InvoiceId { get; init; }

    /// <summary><see cref="PurchasingDocuments.Invoice"/> or <see cref="PurchasingDocuments.CreditNote"/>.</summary>
    public required string TypeId { get; init; }

    /// <summary><c>Regular</c> for a paper of the supplier; the credit note that takes an invoice back is a <c>Cancellation</c> (all of it) or a <c>Correction</c>.</summary>
    public DocumentKind Kind { get; init; }

    /// <summary>Our number (<c>ER-2026-0031</c>); null before the approval.</summary>
    public string? Number { get; init; }

    /// <summary>The number the supplier gave it.</summary>
    public string? ExternalNumber { get; init; }

    /// <summary>The state after the change (<see cref="PurchaseInvoiceStates"/>).</summary>
    public required string State { get; init; }

    /// <summary>The supplier (its id in the module contacts); null while a draft has none.</summary>
    public Guid? SupplierId { get; init; }

    public string? SupplierNumber { get; init; }

    public string? SupplierName { get; init; }

    /// <summary>The date of the invoice.</summary>
    public DateOnly InvoiceDate { get; init; }

    /// <summary>The day it came in.</summary>
    public DateOnly? ReceivedDate { get; init; }

    /// <summary>The day of supply, or the first one of a period.</summary>
    public DateOnly? SupplyDate { get; init; }

    /// <summary>The last day of a period of supply; null for a single day.</summary>
    public DateOnly? SupplyDateTo { get; init; }

    /// <summary>The day it is to be paid until.</summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>The cash discount in percent; zero for none.</summary>
    public decimal CashDiscountPercent { get; init; }

    /// <summary>The last day for the cash discount; null for none.</summary>
    public DateOnly? CashDiscountUntil { get; init; }

    public required string Currency { get; init; }

    /// <summary>Whether the prices of the document are net or gross.</summary>
    public PriceMode PriceMode { get; init; }

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Gross { get; init; }

    /// <summary>What the supplier rounded the amount to pay by; zero for most.</summary>
    public decimal Rounding { get; init; }

    /// <summary>What the invoice says was paid before.</summary>
    public decimal Prepaid { get; init; }

    /// <summary>What is to be paid: gross and rounding less what was paid before.</summary>
    public decimal Payable { get; init; }

    /// <summary>The purchase order its lines were matched to, for several the first one; null for none.</summary>
    public Guid? OrderId { get; init; }

    public string? OrderNumber { get; init; }

    /// <summary>The invoice a credit note takes back or corrects; null for an invoice and for a credit note that names none.</summary>
    public Guid? CounterOfId { get; init; }

    public string? CounterOfNumber { get; init; }

    /// <summary>The date of the invoice a credit note of ours takes back; null for every paper of the supplier.</summary>
    public DateOnly? CounterOfDate { get; init; }

    /// <summary>With <see cref="PurchasingEvents.InvoiceCancelled"/> the credit note that took back the rest; else null.</summary>
    public Guid? CounterId { get; init; }

    public string? CounterNumber { get; init; }

    /// <summary>The reason of a refusal or a cancellation, or of an approval in spite of a deviation.</summary>
    public string? Reason { get; init; }

    /// <summary>The file as it came in; null for none.</summary>
    public Guid? OriginalFileId { get; init; }

    /// <summary>The amounts per tax case and rate; they add up to <see cref="Net"/>, <see cref="Tax"/> and <see cref="Gross"/>.</summary>
    public IReadOnlyList<TaxAmountDto> Taxes { get; init; } = [];

    /// <summary>
    /// The item lines in their order; their net amounts add up to <see cref="Net"/>. When the total of the supplier is more than a rounding away from its own
    /// lines, the difference is a last line without an item, a quantity and a name (<see cref="PurchaseInvoiceEventLine.IsDifference"/>).
    /// </summary>
    public IReadOnlyList<PurchaseInvoiceEventLine> Lines { get; init; } = [];
}

/// <summary>An item line in a <see cref="PurchaseInvoiceEvent"/>.</summary>
public sealed record PurchaseInvoiceEventLine
{
    /// <summary>The line; an empty id for the difference.</summary>
    public required Guid LineId { get; init; }

    /// <summary>Its place on the document, from 1 (lines of text count too); 0 for the difference.</summary>
    public int Position { get; init; }

    /// <summary>The line of the purchase order it was matched to; null for none.</summary>
    public Guid? OrderLineId { get; init; }

    /// <summary>The item of the line, else that of the line of the order it is for; null for a line without one (rent, freight).</summary>
    public Guid? ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string? Name { get; init; }

    /// <summary>The quantity; negative on a credit note.</summary>
    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    /// <summary>The key of the tax case (<c>input</c>, <c>input-reverse-charge</c> …).</summary>
    public string? TaxCase { get; init; }

    public decimal TaxPercent { get; init; }

    /// <summary>
    /// The net amount of the line after every discount: its share of the net of its tax group, to the cent; negative on a credit note. This is the expense.
    /// </summary>
    public decimal Net { get; init; }

    /// <summary>What the money was spent on, a key of the value list <c>purchasing.costCategory</c>; null for none.</summary>
    public string? CostCategory { get; init; }

    /// <summary>The name of <see cref="CostCategory"/> in the language of the company; null for none.</summary>
    public string? CostCategoryName { get; init; }

    /// <summary>What the lines of the supplier do not explain of its total: no line of the document.</summary>
    public bool IsDifference { get; init; }
}
