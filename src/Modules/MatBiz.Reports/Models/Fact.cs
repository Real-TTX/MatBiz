using MatBiz.Contracts.Reports;
using MatBiz.Kernel.Data;

namespace MatBiz.Reports.Models;

/// <summary>
/// A single value (table <c>reports.Fact</c>): a line of an invoice, a credit note or an order, a payment. It is made from its document alone and never
/// changed; reading the document again replaces it only when something is different. An invoice that is cancelled later keeps its values, they only no longer <see cref="Stands"/>. Which one it
/// is follows from <see cref="Kind"/>, <see cref="DocumentAppId"/>, <see cref="Step"/> and <see cref="Part"/>, never from the event that told of it: read again it has no event.
/// Not audited and not in the change log: the documents say what happened.
/// </summary>
internal sealed class Fact : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public const int NameLength = 300;

    public const int NumberLength = 100;

    public const int TypeLength = 80;

    public const int TaxCaseLength = 60;

    /// <summary>The <see cref="Step"/> of what a document brought when it was made.</summary>
    public const short Made = 0;

    /// <summary>The <see cref="Step"/> of what was taken back in the document itself, on its own day (a cancelled order).</summary>
    public const short TakenBack = 1;

    public long CompanyId { get; set; }

    public FactKind Kind { get; set; }

    /// <summary>The day it counts on.</summary>
    public DateOnly FactDate { get; set; }

    /// <summary>
    /// The day from which it is compared with an earlier period: <see cref="FactDate"/>, but for what takes back a document with a later date the day of that document. Else the minus of
    /// the two would lower the change while the plus is still ahead.
    /// </summary>
    public DateOnly ComparedFrom { get; set; }

    /// <summary>The kind of record of the document (<c>invoicing.invoice</c>, <c>sales.order</c>, <c>payments.payment</c>).</summary>
    public string DocumentType { get; set; } = string.Empty;

    public Guid DocumentAppId { get; set; }

    public short Step { get; set; }

    /// <summary>The line of the document, from 1; 0 for what no line of it has, so the parts always add up to the document.</summary>
    public int Part { get; set; }

    /// <summary>The number of the document, or the reference of a payment.</summary>
    public string? Reference { get; set; }

    public Guid? ContactAppId { get; set; }

    /// <summary>The name the document had.</summary>
    public string? ContactName { get; set; }

    public Guid? ItemAppId { get; set; }

    public string? ItemNumber { get; set; }

    public string? ItemName { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>Net for documents, the money for a payment; below zero for what was taken back.</summary>
    public decimal Amount { get; set; }

    /// <summary>The currency of the document; only values in the currency of the company are added up.</summary>
    public string Currency { get; set; } = string.Empty;

    public string? TaxCase { get; set; }

    public decimal? TaxPercent { get; set; }

    /// <summary>
    /// How the value counts documents: 1 on the first line of an invoice, 0 everywhere else. So the number of invoices is a sum like every other figure.
    /// </summary>
    public short Documents { get; set; }

    /// <summary>
    /// True for every value of an invoice that was not cancelled since; false for one that was, on its own day too, and for whatever is no invoice. The average per invoice is made of
    /// the values that stand, and what of the <see cref="Documents"/> does not stand was cancelled.
    /// </summary>
    public bool Stands { get; set; }

    /// <summary>Whether <paramref name="other"/> says the same of the same part of the same document, whether it still <see cref="Stands"/> or not.</summary>
    public bool Says(Fact other) =>
        (Kind, FactDate, ComparedFrom, DocumentType, DocumentAppId, Step, Part) == (other.Kind, other.FactDate, other.ComparedFrom, other.DocumentType, other.DocumentAppId, other.Step, other.Part)
        && (Reference, ContactAppId, ContactName, ItemAppId, ItemNumber, ItemName) == (other.Reference, other.ContactAppId, other.ContactName, other.ItemAppId, other.ItemNumber, other.ItemName)
        && (Quantity, Amount, Currency, TaxCase, TaxPercent, Documents) == (other.Quantity, other.Amount, other.Currency, other.TaxCase, other.TaxPercent, other.Documents);
}
