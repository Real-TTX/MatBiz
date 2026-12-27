using System.ComponentModel.DataAnnotations.Schema;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Payments.Business;

namespace MatBiz.Payments.Models;

/// <summary>
/// A booking (table <c>payments.Payment</c>): money that came in or was given back, an offset, a write-off. It is never changed and never deleted; a reversal is a
/// booking of its own with the other signs. Only <see cref="Unallocated"/>, what of a payment belongs to no invoice yet, goes down and up with later bookings.
/// </summary>
internal sealed class Payment : CompanyEntity
{
    /// <summary>The longest reference or reason.</summary>
    public const int TextLength = 300;

    /// <summary>The longest name of a source.</summary>
    public const int SourceLength = 40;

    /// <summary>The longest key of a source.</summary>
    public const int KeyLength = 100;

    public PaymentKind Kind { get; set; }

    /// <summary>The day it is booked.</summary>
    public DateOnly PaymentDate { get; set; }

    /// <summary>The day the bank has booked the money when its month was closed already (S-03); null when that is <see cref="PaymentDate"/>.</summary>
    public DateOnly? PaidOn { get; set; }

    /// <summary>The day the money came: what a cash discount and the day an invoice was paid go by.</summary>
    [NotMapped]
    public DateOnly MoneyDay => PaidOn ?? PaymentDate;

    /// <summary>The money: above zero in, below out, zero when none moved.</summary>
    public decimal Amount { get; set; }

    /// <summary>What of the rest of <see cref="Origin"/> is the fee or the interest of a dunning letter; below zero when that is taken back, zero for every other booking.</summary>
    public decimal Fee { get; set; }

    /// <summary>The letter that asked for the <see cref="Fee"/>, when one was named.</summary>
    [NoAudit]
    public long? DunningNoticeId { get; set; }

    public DunningNotice? DunningNotice { get; set; }

    public string Currency { get; set; } = string.Empty;

    /// <summary>The key of the method (value list <c>payments.method</c>).</summary>
    public string? Method { get; set; }

    public string? Reference { get; set; }

    /// <summary>Why it was taken back or written off.</summary>
    public string? Reason { get; set; }

    [NoAudit]
    public Guid? ContactAppId { get; set; }

    [AuditRight(PaymentScope.ReadContacts)]
    public string? ContactNumber { get; set; }

    [AuditRight(PaymentScope.ReadContacts)]
    public string? ContactName { get; set; }

    /// <summary>What of a payment belongs to no invoice.</summary>
    [NoAudit]
    public decimal Unallocated { get; set; }

    /// <summary>The booking this one takes back; one reversal each.</summary>
    public long? ReversesId { get; set; }

    public Payment? Reverses { get; set; }

    /// <summary>The payment whose rest this one used (an allocation, a refund of the rest, a fee).</summary>
    public long? OriginId { get; set; }

    public Payment? Origin { get; set; }

    /// <summary>Who booked it through <c>IPaymentBooking</c>; with <see cref="SourceKey"/> once per company.</summary>
    public string? Source { get; set; }

    public string? SourceKey { get; set; }

    public List<Allocation> Allocations { get; } = [];
}

/// <summary>What a booking did to an item (table <c>payments.Allocation</c>); its history is that of the booking.</summary>
internal sealed class Allocation : CompanyEntity, IAuditChild, INotInChangeLog
{
    public long PaymentId { get; set; }

    public Payment Payment { get; set; } = null!;

    public long OpenItemId { get; set; }

    public OpenItem OpenItem { get; set; } = null!;

    [AuditRight(PaymentScope.ReadInvoices)]
    public AllocationKind Kind { get; set; }

    /// <summary>How much of the item it settled; negative when it opened it again or used up a credit.</summary>
    [AuditRight(PaymentScope.ReadInvoices)]
    public decimal Amount { get; set; }

    /// <summary>Cash discount and write-offs per tax case and rate (<c>jsonb</c>, a list of <c>TaxPart</c>).</summary>
    [NoAudit]
    public string Taxes { get; set; } = "[]";

    /// <summary>The allocation this one takes back; one each.</summary>
    [NoAudit]
    public long? ReversesId { get; set; }

    public Allocation? Reverses { get; set; }

    public RecordRef AuditRoot => new(PaymentsNames.PaymentRecord, Payment.AppId);
}
