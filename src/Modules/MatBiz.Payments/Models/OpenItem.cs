using MatBiz.Kernel.Data;

namespace MatBiz.Payments.Models;

/// <summary>
/// An open item (table <c>payments.OpenItem</c>): one per issued invoice (positive) and per credit note (negative), made from what the module invoicing
/// issued and never by hand. The amounts settled are the sums of its bookings (<see cref="Allocation"/>), so the audit log has those and not the item; nor is it in the
/// list of changes, for it is no kind of record of its own: the invoice changes with it. Whoever changes one holds the rows of the invoice and all its credit notes
/// (<c>ItemLedger.HoldAsync</c>).
/// </summary>
internal sealed class OpenItem : CompanyEntity, INotAudited, INotInChangeLog
{
    /// <summary>The longest number of a document.</summary>
    public const int NumberLength = 60;

    /// <summary>The longest name of a contact.</summary>
    public const int NameLength = 200;

    /// <summary>The invoice or the credit note; one item each.</summary>
    public Guid DocumentAppId { get; set; }

    /// <summary><c>invoicing.invoice</c> or <c>invoicing.creditNote</c>.</summary>
    public string DocumentType { get; set; } = string.Empty;

    public string? DocumentNumber { get; set; }

    /// <summary>The invoice a credit note takes back; null for an invoice.</summary>
    public Guid? CounterOfAppId { get; set; }

    public Guid? ContactAppId { get; set; }

    public string? ContactNumber { get; set; }

    public string? ContactName { get; set; }

    public DateOnly DocumentDate { get; set; }

    public DateOnly? DueDate { get; set; }

    public string Currency { get; set; } = string.Empty;

    /// <summary>The payable amount of the document.</summary>
    public decimal Amount { get; set; }

    /// <summary>
    /// What evens out the cash rounding when an invoice is cancelled: single credit notes rounded to 5 centimes need not add up to the invoice. Only at the
    /// credit note that took back the rest.
    /// </summary>
    public decimal Rounding { get; set; }

    /// <summary>The money received less the money given back.</summary>
    public decimal Paid { get; set; }

    public decimal Discount { get; set; }

    public decimal WrittenOff { get; set; }

    /// <summary>What moved to (positive) or from other invoices.</summary>
    public decimal Offset { get; set; }

    /// <summary>What the invoice and its own credit notes settled of each other; adds up to zero over them.</summary>
    public decimal Credited { get; set; }

    /// <summary>What is open (<see cref="Settle"/>); negative when the company owes it.</summary>
    public decimal Open { get; set; }

    /// <summary>The day of the last payment; money that was given back is none.</summary>
    public DateOnly? PaidDate { get; set; }

    /// <summary>The invoice was taken back completely.</summary>
    public bool Cancelled { get; set; }

    public decimal DiscountPercent { get; set; }

    public DateOnly? DiscountUntil { get; set; }

    /// <summary>The dunning level; zero for none.</summary>
    public int DunningLevel { get; set; }

    public DateOnly? LastDunningDate { get; set; }

    /// <summary>The day until which its last letter is to be paid, as that letter says it: no other one comes before it is over.</summary>
    public DateOnly? LastDunningPayUntil { get; set; }

    /// <summary>The amounts per tax case and rate (<c>jsonb</c>, a list of <c>TaxPart</c>).</summary>
    public string Taxes { get; set; } = "[]";

    /// <summary>Of an invoice: rises with every change of it or one of its credit notes; the invoice takes only a newer state.</summary>
    public long Sequence { get; set; }

    /// <summary>The invoice this item belongs to: its own, or the one it takes back.</summary>
    public Guid InvoiceAppId => CounterOfAppId ?? DocumentAppId;

    /// <summary>Works out <see cref="Open"/>.</summary>
    public void Settle() => Open = Amount + Rounding - Paid - Discount - WrittenOff - Offset - Credited;
}
