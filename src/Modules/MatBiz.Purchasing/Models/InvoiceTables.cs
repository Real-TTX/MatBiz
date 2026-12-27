using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Purchasing;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;

namespace MatBiz.Purchasing.Models;

/// <summary>
/// A file a supplier invoice came in with (table <c>purchasing.InvoiceImport</c>): which document it is of, its hash, and what was read of it. One file has one
/// living document; the file itself is in the file service and never changes.
/// </summary>
internal sealed class InvoiceImport : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int HashLength = 64;

    public const int NameLength = 260;

    public const int MessageLength = 100;

    /// <summary>The draft that was made of it.</summary>
    public Guid DocumentAppId { get; set; }

    /// <summary>The file as it came in (K-15).</summary>
    public Guid FileId { get; set; }

    /// <summary>Its SHA-256 as the sender's bytes have it, lower case.</summary>
    public string Hash { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    /// <summary>How it was read (<see cref="InvoiceSources"/>).</summary>
    public string Source { get; set; } = InvoiceSources.File;

    /// <summary>How the supplier was found (<c>vatId</c>, <c>iban</c>, <c>name</c>); null when nobody was.</summary>
    public string? SupplierBy { get; set; }

    /// <summary>The supplier that was proposed.</summary>
    public Guid? SupplierId { get; set; }

    /// <summary>The report of a connected recogniser (K-15); null for none.</summary>
    public Guid? ReportFileId { get; set; }

    /// <summary>A connected recogniser did not answer when the file came in.</summary>
    public bool RecognizerSilent { get; set; }

    /// <summary>The key of the sentence that says why and what to do (C-06); null for the usual one.</summary>
    public string? RecognizerMessage { get; set; }

    /// <summary>What was read (<c>jsonb</c>, a <see cref="ReadInvoiceDto"/>); null when nothing was.</summary>
    public string? Read { get; set; }

    /// <summary>Its document was refused, deleted or taken back: the same file may come in again.</summary>
    public bool Released { get; set; }

    /// <summary><see cref="Read"/> as an object; null when nothing was read (or a version nobody knows wrote it).</summary>
    public ReadInvoiceDto? ReadInvoice()
    {
        try
        {
            return Read is null ? null : JsonSerializer.Deserialize<ReadInvoiceDto>(Read, BizJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// An approved invoice or credit note of a supplier with what is open of it (table <c>purchasing.SupplierInvoice</c>): one row per document, written with its
/// approval. The document itself is in the core; the bookings are <see cref="InvoicePayment"/>. Whoever changes a row holds the document first.
/// </summary>
internal sealed class SupplierInvoice : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int NumberLength = 200;

    public const int NameLength = 200;

    public const int ReasonLength = 1000;

    /// <summary>The document; one row each.</summary>
    public Guid DocumentAppId { get; set; }

    /// <summary><see cref="PurchasingDocuments.Invoice"/> or <see cref="PurchasingDocuments.CreditNote"/>.</summary>
    public string TypeId { get; set; } = string.Empty;

    /// <summary>A paper of the supplier, or the document that takes one back.</summary>
    public DocumentKind Kind { get; set; }

    /// <summary>The document this one takes back.</summary>
    public Guid? CounterOfAppId { get; set; }

    public string? Number { get; set; }

    /// <summary>The number of the supplier as it is on the paper.</summary>
    public string? ExternalNumber { get; set; }

    /// <summary>The same without spaces and in capitals: once per supplier and type as long as the document stands.</summary>
    public string? NumberKey { get; set; }

    public Guid SupplierId { get; set; }

    public string? SupplierName { get; set; }

    public DateOnly InvoiceDate { get; set; }

    public DateOnly? ReceivedDate { get; set; }

    /// <summary>The day it was booked because the month it came in was closed by then (S-03); null for one booked on time.</summary>
    public DateOnly? BookedDate { get; set; }

    /// <summary>The last day of supply; the date of the document when it names none.</summary>
    public DateOnly SupplyDay { get; set; }

    public DateOnly? DueDate { get; set; }

    public string Currency { get; set; } = string.Empty;

    /// <summary>What the document asks for; negative for what the supplier owes.</summary>
    public decimal Payable { get; set; }

    /// <summary>What this document and those that take it back settled of each other; adds up to zero over them.</summary>
    public decimal Credited { get; set; }

    /// <summary>The money that went out less the money that came back.</summary>
    public decimal Paid { get; set; }

    public decimal Discount { get; set; }

    /// <summary>What was offset with other documents of the supplier.</summary>
    public decimal Offset { get; set; }

    /// <summary>What is open (<see cref="Settle"/>); negative when the supplier owes it.</summary>
    public decimal Open { get; set; }

    /// <summary>The day of the last payment.</summary>
    public DateOnly? PaidDate { get; set; }

    public decimal DiscountPercent { get; set; }

    public DateOnly? DiscountUntil { get; set; }

    /// <summary>
    /// The amounts per tax case and rate (<c>jsonb</c>, a list of <c>TaxPart</c>); of an invoice what the documents that take back left of it, so a cash
    /// discount lowers only what still stands.
    /// </summary>
    public string Taxes { get; set; } = "[]";

    /// <summary>What the documents that take this one back ask for together, with their sign: <see cref="Payable"/> with the other sign when nothing is left.</summary>
    public decimal TakenBack { get; set; }

    /// <summary>
    /// At a document that takes back a part of an invoice paid with cash discount: the discount that goes back with it, per tax case and rate and with its sign
    /// (<c>jsonb</c>, a list of <c>TaxPart</c>). The supplier pays back that much less.
    /// </summary>
    public string DiscountBack { get; set; } = "[]";

    /// <summary>The account it asks to pay to.</summary>
    public string? Iban { get; set; }

    /// <summary>Taken back completely: its number may come again.</summary>
    public bool Cancelled { get; set; }

    /// <summary>Why it was approved in spite of a deviation.</summary>
    public string? ApprovalReason { get; set; }

    /// <summary>Works out <see cref="Open"/>.</summary>
    public void Settle() => Open = Payable - Credited - Paid - Discount - Offset;

    /// <summary>What <paramref name="original"/> still owes goes against what is open of <paramref name="counter"/>, which takes it back: as much as both have.</summary>
    public static void SettleEachOther(SupplierInvoice original, SupplierInvoice counter)
    {
        original.Settle();
        counter.Settle();
        if (original.Open == 0m || Math.Sign(original.Open) != -Math.Sign(counter.Open))
        {
            return;
        }

        var settled = Math.Sign(original.Open) * Math.Min(Math.Abs(original.Open), Math.Abs(counter.Open));
        original.Credited += settled;
        counter.Credited -= settled;
        original.Settle();
        counter.Settle();
    }
}

/// <summary>
/// Which line of an order a line of a supplier invoice is for (table <c>purchasing.InvoiceLineMatch</c>). The rows of approved documents add up to what is
/// billed of a line of an order; a document that takes one back has rows with the other sign.
/// </summary>
internal sealed class InvoiceLineMatch : CompanyEntity, INotAudited, INotInChangeLog
{
    public Guid InvoiceAppId { get; set; }

    public Guid InvoiceLineId { get; set; }

    /// <summary>The order; null while a person said that the line is for none.</summary>
    public Guid? OrderId { get; set; }

    public Guid? OrderLineId { get; set; }

    /// <summary>A person said so (of a draft); a proposal is made anew with every change.</summary>
    public bool Chosen { get; set; }

    /// <summary>The quantity of the line at the approval, with its sign; zero for a draft.</summary>
    public decimal Quantity { get; set; }

    /// <summary>What the comparison said at the approval; null for a draft.</summary>
    public InvoiceMatchResult? Result { get; set; }

    /// <summary>Why it was approved in spite of it.</summary>
    public string? OverrideReason { get; set; }

    /// <summary>The document is approved: the quantity counts as billed.</summary>
    public bool Approved { get; set; }
}

/// <summary>What was found when a supplier invoice was approved (table <c>purchasing.InvoiceCheck</c>); a draft is checked anew each time it is looked at.</summary>
internal sealed class InvoiceCheck : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int CodeLength = 100;

    public const int DetailLength = 1000;

    public Guid InvoiceAppId { get; set; }

    /// <summary>Its place, the gravest first.</summary>
    public int Position { get; set; }

    public string Code { get; set; } = string.Empty;

    public InvoiceCheckSeverity Severity { get; set; }

    /// <summary>The sentence as the one who approved it read it.</summary>
    public string Detail { get; set; } = string.Empty;

    public Guid? LineId { get; set; }

    /// <summary>Another document it names.</summary>
    public Guid? OtherAppId { get; set; }
}

/// <summary>
/// A booking at an approved supplier invoice (table <c>purchasing.InvoicePayment</c>): money that went out or came back, an offset, the end of a cash discount.
/// It is never changed and never deleted; a reversal is a row of its own with the other signs.
/// </summary>
internal sealed class InvoicePayment : CompanyEntity, IAuditChild, INotInChangeLog
{
    public const int ReferenceLength = 300;

    public const int SourceLength = 40;

    [NoAudit]
    public long SupplierInvoiceId { get; set; }

    public SupplierInvoice SupplierInvoice { get; set; } = null!;

    [AuditRight(PurchasingRights.InvoicesRead)]
    public SupplierPaymentKind Kind { get; set; }

    /// <summary>The day it is booked.</summary>
    [AuditRight(PurchasingRights.InvoicesRead)]
    public DateOnly PaymentDate { get; set; }

    /// <summary>The day the bank has booked the money when its month was closed already (S-03); null when that is <see cref="PaymentDate"/>.</summary>
    [AuditRight(PurchasingRights.InvoicesRead)]
    public DateOnly? PaidOn { get; set; }

    /// <summary>The money: above zero when it went out, below when it came back, zero when none moved.</summary>
    [AuditRight(PurchasingRights.InvoicesRead)]
    public decimal Amount { get; set; }

    [AuditRight(PurchasingRights.InvoicesRead)]
    public decimal CashDiscount { get; set; }

    /// <summary>What was offset with the document of <see cref="OffsetWith"/>.</summary>
    [AuditRight(PurchasingRights.InvoicesRead)]
    public decimal Offset { get; set; }

    [AuditRight(PurchasingRights.InvoicesRead)]
    public string Currency { get; set; } = string.Empty;

    /// <summary>The key of the method (value list <c>purchasing.paymentMethod</c>).</summary>
    [AuditRight(PurchasingRights.InvoicesRead)]
    public string? Method { get; set; }

    [AuditRight(PurchasingRights.InvoicesRead)]
    public string? Reference { get; set; }

    /// <summary>Why it was taken back.</summary>
    [AuditRight(PurchasingRights.InvoicesRead)]
    public string? Reason { get; set; }

    /// <summary>The cash discount per tax case and rate (<c>jsonb</c>, a list of <c>TaxPart</c>).</summary>
    [NoAudit]
    public string DiscountTaxes { get; set; } = "[]";

    /// <summary>The other side of an offset: the same pair has the same key.</summary>
    [NoAudit]
    public Guid? PairKey { get; set; }

    /// <summary>The document it was offset with.</summary>
    [NoAudit]
    public Guid? OffsetWith { get; set; }

    /// <summary>The booking this one takes back; one reversal each.</summary>
    [NoAudit]
    public long? ReversesId { get; set; }

    public InvoicePayment? Reverses { get; set; }

    /// <summary>Who booked it when it was no person at a page.</summary>
    [AuditRight(PurchasingRights.InvoicesRead)]
    public string? Source { get; set; }

    public RecordRef AuditRoot => new(DocumentRecord.Type, SupplierInvoice.DocumentAppId);
}
