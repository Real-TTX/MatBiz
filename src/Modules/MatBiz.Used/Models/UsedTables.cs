using MatBiz.Contracts.Used;
using MatBiz.Kernel.Data;

namespace MatBiz.Used.Models;

/// <summary>
/// What is known of an item as used goods (table <c>used.UsedItem</c>). Its <c>AppId</c> is that of the item, so there is one row per item, and the change log and the
/// history name the item. Whether a piece can still be sold is no field: <see cref="PieceSale"/> tells it.
/// </summary>
[RecordType(UsedNames.ItemRecord)]
internal sealed class UsedItem : CompanyEntity
{
    public const int KeyLength = 100;

    public const int NoteLength = 4000;

    public const int SerialLength = 100;

    /// <summary>The key of the condition (<see cref="UsedNames.ConditionLookup"/>).</summary>
    public string? Condition { get; set; }

    public string? ConditionNote { get; set; }

    public string? SerialNumber { get; set; }

    /// <summary>There is only this one.</summary>
    public bool IsUnique { get; set; }

    /// <summary>Since when (UTC) it is a single piece: invoices from before sold something else.</summary>
    [NoAudit]
    public DateTime? UniqueSince { get; set; }

    /// <summary>Sold under the margin scheme.</summary>
    public bool MarginScheme { get; set; }

    /// <summary>What one piece cost; the basis of the margin.</summary>
    [AuditRight(UsedRights.Margin)]
    public decimal? PurchasePrice { get; set; }

    [AuditRight(UsedRights.Margin)]
    public DateOnly? PurchaseDate { get; set; }

    /// <summary>The voucher the price comes from; null for a price written by hand.</summary>
    [NoAudit]
    public Guid? VoucherAppId { get; set; }

    [AuditRight(UsedRights.Margin)]
    public string? VoucherNumber { get; set; }

    /// <summary>Whether it can still be sold; follows <see cref="PieceSale"/>.</summary>
    public UsedItemStatus Status { get; set; }

    /// <summary>The invoice that sold it.</summary>
    [NoAudit]
    public Guid? SoldDocumentAppId { get; set; }
}

/// <summary>
/// A sale of a single piece with an issued invoice (table <c>used.PieceSale</c>), one row per line. A piece is sold while one of its sales stands: neither taken back by a
/// credit note nor closed because the company bought the piece again.
/// </summary>
internal sealed class PieceSale : CompanyEntity, INotAudited, INotInChangeLog
{
    public Guid ItemAppId { get; set; }

    /// <summary>The invoice.</summary>
    public Guid DocumentAppId { get; set; }

    /// <summary>Its line.</summary>
    public Guid LineAppId { get; set; }

    /// <summary>A credit note or a cancellation took the line back.</summary>
    public bool TakenBack { get; set; }

    /// <summary>The voucher with which the company bought the piece back; null for none.</summary>
    public Guid? ClosedByVoucherAppId { get; set; }
}

/// <summary>
/// A piece on an issued voucher (table <c>used.VoucherLine</c>) with the purchase price it had before: a voucher that is cancelled gives it back.
/// </summary>
internal sealed class VoucherLine : CompanyEntity, INotAudited, INotInChangeLog
{
    public Guid VoucherAppId { get; set; }

    public Guid ItemAppId { get; set; }

    /// <summary>The voucher was cancelled.</summary>
    public bool Cancelled { get; set; }

    /// <summary>How many pieces it brought.</summary>
    public decimal Quantity { get; set; }

    /// <summary>What they cost together, after every discount.</summary>
    public decimal Amount { get; set; }

    public decimal? BeforePrice { get; set; }

    public DateOnly? BeforeDate { get; set; }

    public Guid? BeforeVoucherAppId { get; set; }

    public string? BeforeVoucherNumber { get; set; }
}

/// <summary>
/// An entry of the margins (table <c>used.MarginRecord</c>): what one document or booking (<see cref="SourceAppId"/>) changed at one line of an invoice. It is only ever
/// added; the context refuses to change or delete one. The entries of a line add up to what counts of it now.
/// </summary>
internal sealed class MarginRecord : CompanyEntity, INotAudited, INotInChangeLog
{
    public const int NumberLength = 100;

    public const int NameLength = 500;

    public MarginRecordKind Kind { get; set; }

    /// <summary>The invoice, the credit note or the booking of the cash discount; with the line only once.</summary>
    public Guid SourceAppId { get; set; }

    /// <summary>The invoice the line belongs to.</summary>
    public Guid InvoiceAppId { get; set; }

    /// <summary>The line of the invoice.</summary>
    public Guid LineAppId { get; set; }

    /// <summary>The document that shows it: the invoice or the credit note.</summary>
    public Guid DocumentAppId { get; set; }

    public string DocumentType { get; set; } = string.Empty;

    public string? DocumentNumber { get; set; }

    public DateOnly DocumentDate { get; set; }

    /// <summary>The last day of supply; the day of the payment for a cash discount.</summary>
    public DateOnly SupplyDate { get; set; }

    /// <summary>The day the tax counts (<see cref="Domain.Tax.Reporting.TaxDay"/>), the same as that of the document in the VAT return; the day of the payment for a cash discount.</summary>
    public DateOnly TaxDay { get; set; }

    public Guid? ItemAppId { get; set; }

    public string? ItemNumber { get; set; }

    public string? Name { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>The cash discount the entry is about, over the line; 0 for a document.</summary>
    public decimal Discount { get; set; }

    public decimal SalePrice { get; set; }

    public decimal PurchasePrice { get; set; }

    public decimal Margin { get; set; }

    public decimal MarginNet { get; set; }

    public decimal MarginVat { get; set; }

    public decimal RatePercent { get; set; }

    /// <summary>Of a sale: the voucher whose price it was booked with; null for a price written by hand.</summary>
    public Guid? VoucherAppId { get; set; }
}

/// <summary>What a credit note took back of a line without a margin, or a cash discount on its invoice, on the day its tax counts.</summary>
internal sealed record MarginGapStep(DateOnly Day, decimal Quantity, decimal Discount);

/// <summary>A line sold under the margin scheme whose margin cannot be worked out (table <c>used.MarginGap</c>); it goes when the entry is written.</summary>
internal sealed class MarginGap : CompanyEntity, INotAudited, INotInChangeLog
{
    public Guid DocumentAppId { get; set; }

    public string? DocumentNumber { get; set; }

    public DateOnly DocumentDate { get; set; }

    public DateOnly SupplyDate { get; set; }

    /// <summary>The day the tax of the sale counts (<see cref="MarginRecord.TaxDay"/>).</summary>
    public DateOnly TaxDay { get; set; }

    /// <summary>What happened to the line since, as JSON: the <see cref="MarginGapStep"/>s of its credit notes and cash discounts.</summary>
    public string? Steps { get; set; }

    public Guid LineAppId { get; set; }

    public Guid? ItemAppId { get; set; }

    public string? ItemNumber { get; set; }

    public string? Name { get; set; }

    public decimal Quantity { get; set; }

    public decimal SalePrice { get; set; }

    /// <summary>The rate of the tax in the margin; 0 when the company was a small business, null when nobody knows it.</summary>
    public decimal? RatePercent { get; set; }

    public MarginGapReason Reason { get; set; }

    /// <summary>What one piece cost, written at the gap itself: a piece the company bought again since has another price by now.</summary>
    public decimal? PurchasePrice { get; set; }
}
