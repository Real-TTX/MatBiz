using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Purchasing;

namespace MatBiz.Contracts.Purchasing;

/// <summary>How much a check of a supplier invoice weighs.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InvoiceCheckSeverity>))]
public enum InvoiceCheckSeverity
{
    /// <summary>Good to know.</summary>
    Info,

    /// <summary>To be looked at; the invoice may be approved all the same.</summary>
    Warning,

    /// <summary>To be approved only with a reason.</summary>
    Deviation,

    /// <summary>It cannot be approved like this.</summary>
    Blocking,
}

/// <summary>What was found when a supplier invoice was checked.</summary>
/// <param name="Code">What it is, fixed and English (<c>duplicate</c>, <c>supplier_number_missing</c>, <c>sum_differs</c> …).</param>
/// <param name="Severity">How much it weighs.</param>
/// <param name="Text">The same as a sentence in the language of the one who asks.</param>
/// <param name="LineId">The line it is about; null for the whole document.</param>
/// <param name="InvoiceId">Another document it names (the duplicate); null for none.</param>
public sealed record InvoiceCheckDto(string Code, InvoiceCheckSeverity Severity, string Text, Guid? LineId = null, Guid? InvoiceId = null);

/// <summary>The checks of a supplier invoice (<c>GET invoices/{id}/checks</c>): of a draft as it is now, of an approved one as they were at the approval.</summary>
public sealed record InvoiceChecksDto
{
    public required Guid InvoiceId { get; init; }

    /// <summary>What was found, the gravest first.</summary>
    public IReadOnlyList<InvoiceCheckDto> Checks { get; init; } = [];

    /// <summary>Whether approving needs a reason.</summary>
    public bool NeedsReason { get; init; }

    /// <summary>Whether the one who asks may approve it now.</summary>
    public bool CanApprove { get; init; }

    /// <summary>The reason it was approved with.</summary>
    public string? Reason { get; init; }

    /// <summary>The report of a connected recogniser as a file of the draft; null for none.</summary>
    public Guid? ReportFileId { get; init; }
}

/// <summary>The lines of a supplier invoice and what of the purchase orders they are for (<c>GET invoices/{id}/match</c>).</summary>
public sealed record InvoiceMatchDto
{
    public required Guid InvoiceId { get; init; }

    /// <summary>The revision of the document, for <c>PUT</c>.</summary>
    public long Revision { get; init; }

    /// <summary>The item lines in their order.</summary>
    public IReadOnlyList<InvoiceLineMatchDto> Lines { get; init; } = [];

    /// <summary>The lines of the supplier's orders a line can be matched to: those with something to bill, and those matched already.</summary>
    public IReadOnlyList<MatchCandidateDto> Candidates { get; init; } = [];

    /// <summary>Whether a line deviates from its order.</summary>
    public bool HasDeviation { get; init; }

    /// <summary>Whether the one who asks may change it now.</summary>
    public bool CanChange { get; init; }
}

/// <summary>An item line of a supplier invoice with the line of the order it is for.</summary>
public sealed record InvoiceLineMatchDto
{
    /// <summary>The line of the invoice.</summary>
    public required Guid LineId { get; init; }

    public int Position { get; init; }

    public string? ItemNumber { get; init; }

    public string? Name { get; init; }

    /// <summary>The quantity on the invoice.</summary>
    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    /// <summary>The net price of a unit on the invoice, after every discount.</summary>
    public decimal UnitPrice { get; init; }

    /// <summary>The line of the order; null for none.</summary>
    public Guid? OrderLineId { get; init; }

    public Guid? OrderId { get; init; }

    public string? OrderNumber { get; init; }

    /// <summary>What was ordered.</summary>
    public decimal Ordered { get; init; }

    /// <summary>What came.</summary>
    public decimal Received { get; init; }

    /// <summary>What other approved invoices billed, less their credit notes.</summary>
    public decimal BilledBefore { get; init; }

    /// <summary>The net price of a unit on the order, after every discount; null for an order in another currency.</summary>
    public decimal? OrderPrice { get; init; }

    /// <summary>What the comparison says.</summary>
    public InvoiceMatchResult Result { get; init; }

    /// <summary>The same as a sentence in the language of the one who asks.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Whether a reason is needed because of it.</summary>
    public bool IsDeviation { get; init; }
}

/// <summary>A line of an order a line of an invoice can be matched to.</summary>
/// <param name="OrderLineId">The line of the order.</param>
/// <param name="OrderId">The order.</param>
/// <param name="OrderNumber">Its number.</param>
/// <param name="Position">The place of the line.</param>
/// <param name="ItemId">The item.</param>
/// <param name="ItemNumber">Its number.</param>
/// <param name="Name">The text of the line.</param>
/// <param name="Unit">The unit.</param>
/// <param name="Ordered">What was ordered.</param>
/// <param name="Received">What came.</param>
/// <param name="Billed">What approved invoices billed.</param>
public sealed record MatchCandidateDto(
    Guid OrderLineId,
    Guid OrderId,
    string? OrderNumber,
    int Position,
    Guid? ItemId,
    string? ItemNumber,
    string Name,
    string? Unit,
    decimal Ordered,
    decimal Received,
    decimal Billed);

/// <summary>Which lines of orders the lines of a draft are for (<c>PUT invoices/{id}/match</c>); a line that is not named keeps what it has.</summary>
/// <param name="Lines">The lines.</param>
/// <param name="Revision">The revision the client saw.</param>
public sealed record InvoiceMatchInput(IReadOnlyList<InvoiceLineMatchInput> Lines, long? Revision = null);

/// <summary>The line of the order one line of an invoice is for.</summary>
/// <param name="LineId">The line of the invoice.</param>
/// <param name="OrderLineId">The line of the order; null for none.</param>
public sealed record InvoiceLineMatchInput(Guid LineId, Guid? OrderLineId);

/// <summary>What became of an uploaded invoice (<c>POST invoices/import</c>).</summary>
/// <param name="Document">The draft (or the document that has the same file already).</param>
/// <param name="AlreadyThere">The same file came in before: nothing was made.</param>
/// <param name="Read">What was read of the file; null when nothing was.</param>
/// <param name="SupplierBy">How the supplier was found (<c>vatId</c>, <c>iban</c>, <c>name</c>); null when nobody was.</param>
public sealed record InvoiceImportDto(DocumentDto Document, bool AlreadyThere, ReadInvoiceDto? Read, string? SupplierBy);

/// <summary>What came of an order and is on no invoice yet.</summary>
/// <param name="OrderId">The order.</param>
/// <param name="Number">Its number.</param>
/// <param name="SupplierName">The supplier.</param>
/// <param name="Receipts">Its goods receipts with something to bill, the oldest first.</param>
public sealed record OrderToBillDto(Guid OrderId, string? Number, string? SupplierName, IReadOnlyList<ReceiptToBillDto> Receipts);

/// <summary>How much of a line of an order came and is billed by approved invoices, less what credit notes took back.</summary>
public sealed record OrderLineBilledDto(Guid OrderLineId, string? ItemNumber, string Name, string? Unit, decimal Ordered, decimal Received, decimal Billed);

/// <summary>A goods receipt with something no invoice has yet.</summary>
/// <param name="ReceiptId">The goods receipt.</param>
/// <param name="Number">Its number.</param>
/// <param name="Date">The day the goods came.</param>
/// <param name="DeliveryNote">The delivery note of the supplier; null for none.</param>
/// <param name="Lines">How many of its lines are to bill.</param>
public sealed record ReceiptToBillDto(Guid ReceiptId, string? Number, DateOnly Date, string? DeliveryNote, int Lines);

/// <summary>What of an order is billed (<c>POST orders/{id}/invoices</c>).</summary>
public sealed record OrderInvoiceInput
{
    /// <summary>The id a client chose for the draft; null for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The number the supplier gave the invoice.</summary>
    public string? ExternalNumber { get; init; }

    /// <summary>The date on the invoice; null for today.</summary>
    public DateOnly? InvoiceDate { get; init; }

    /// <summary>The goods receipts it is for; empty for everything that came and is not billed.</summary>
    public IReadOnlyList<Guid> Receipts { get; init; } = [];
}

/// <summary>An invoice or a credit note of a supplier in the list, with what is open of it.</summary>
public sealed record PurchaseInvoiceListItem : DocumentListItem
{
    /// <summary>For the JSON reader and an object initializer.</summary>
    [JsonConstructor]
    public PurchaseInvoiceListItem()
    {
    }

    /// <summary>The row of the core with what the module adds.</summary>
    [SetsRequiredMembers]
    public PurchaseInvoiceListItem(DocumentListItem item)
        : base(item)
    {
    }

    /// <summary>The number the supplier gave it.</summary>
    public string? ExternalNumber { get; init; }

    /// <summary>The day it came in; null for a draft.</summary>
    public DateOnly? ReceivedDate { get; init; }

    /// <summary>How it came in (<see cref="InvoiceSources"/>); null when it was written by hand.</summary>
    public string? Source { get; init; }

    /// <summary>What is open; negative when the supplier owes it, zero for a draft.</summary>
    public decimal Open { get; init; }

    /// <summary>Something is open and the due day is over.</summary>
    public bool Overdue { get; init; }
}

/// <summary>How many supplier invoices are where and what is open per currency: the counts of the views of the list, the tile and the badge of the menu.</summary>
/// <param name="Drafts">Those to be checked.</param>
/// <param name="Open">Approved with something open.</param>
/// <param name="Due">Of those the ones due within seven days, overdue ones included.</param>
/// <param name="Overdue">Of those the ones whose day is over.</param>
/// <param name="Sums">What is open per currency.</param>
public sealed record PurchaseInvoiceSummaryDto(int Drafts, int Open, int Due, int Overdue, IReadOnlyList<PayableSumDto> Sums);

/// <summary>What is open to suppliers in one currency.</summary>
/// <param name="Currency">The currency.</param>
/// <param name="Open">What is open, credits taken off.</param>
/// <param name="Due">What of it is due within seven days or overdue.</param>
/// <param name="Overdue">What of it is overdue.</param>
public sealed record PayableSumDto(string Currency, decimal Open, decimal Due, decimal Overdue);
