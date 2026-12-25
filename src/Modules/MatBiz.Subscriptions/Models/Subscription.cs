using MatBill.Domain.Billing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Subscriptions.Models;

/// <summary>A template that makes an invoice on each of its dates, with its contract (table <c>subscriptions.Subscription</c>).</summary>
internal sealed class Subscription : CompanyEntity
{
    public const int NameLength = 120;

    public const int TitleLength = 200;

    public const int TextLength = 4000;

    public const int ContractNumberLength = 60;

    public const int MessageLength = 1000;

    public string Name { get; set; } = string.Empty;

    /// <summary>The customer (a contact of the module contacts); its name and address are taken when an invoice is made.</summary>
    [NoAudit]
    public Guid ContactAppId { get; set; }

    public RecurrenceInterval Interval { get; set; }

    /// <summary>The first date; the terms of the contract count from it.</summary>
    public DateOnly StartDate { get; set; }

    /// <summary>
    /// The day the dates are counted from: the first date, the date of the invoice it goes on from (31 January keeps the end of the month), or the date a new interval
    /// began with.
    /// </summary>
    [NoAudit]
    public DateOnly AnchorDate { get; set; }

    /// <summary>The day of the month the series comes on: a series of the 31st keeps it, also while its dates are counted from 28 February or come every week.</summary>
    [NoAudit]
    public int AnchorDay { get; set; }

    /// <summary>The last day that has its invoice; null before the first one. No date lies on or before it.</summary>
    [NoAudit]
    public DateOnly? InvoicedTo { get; set; }

    public DateOnly? EndDate { get; set; }

    /// <summary>The date of the next invoice; null while it is paused, over, or has none left.</summary>
    [NoAudit]
    public DateOnly? NextRunDate { get; set; }

    public SubscriptionStatus Status { get; set; } = SubscriptionStatus.Paused;

    /// <summary>When it was started first (UTC).</summary>
    [NoAudit]
    public DateTime? StartedDate { get; set; }

    public bool AutoIssue { get; set; }

    public bool AutoSend { get; set; }

    public bool StatePeriod { get; set; }

    /// <summary>The days to pay; null for what is agreed with the customer (the discount below counts only beside it).</summary>
    public int? PaymentTermDays { get; set; }

    public decimal CashDiscountPercent { get; set; }

    public int CashDiscountDays { get; set; }

    public string? Title { get; set; }

    public string? IntroText { get; set; }

    public string? ClosingText { get; set; }

    [NoAudit]
    public Guid? SourceDocumentAppId { get; set; }

    /// <summary>The date of the invoice it goes on from.</summary>
    [NoAudit]
    public DateOnly? SourceDate { get; set; }

    public string? ContractNumber { get; set; }

    public int MinimumTermMonths { get; set; }

    public int RenewalMonths { get; set; }

    public int NoticeDays { get; set; }

    public DateOnly? CancelledOn { get; set; }

    public string Currency { get; set; } = string.Empty;

    public PriceMode PriceMode { get; set; }

    /// <summary>The tax case of the invoices; null for the one of the customer.</summary>
    public string? TaxCase { get; set; }

    /// <summary>The reason of a tax exemption, whoever needs it: the invoice, the customer's own case or a single line.</summary>
    public string? ExemptionReason { get; set; }

    public decimal? DiscountPercent { get; set; }

    public decimal? DiscountAmount { get; set; }

    public string? DiscountLabel { get; set; }

    /// <summary>What an invoice asks for without tax, as worked out at the last save or run.</summary>
    [NoAudit]
    public decimal NetAmount { get; set; }

    /// <summary>What an invoice asks for, as worked out at the last save or run.</summary>
    [NoAudit]
    public decimal GrossAmount { get; set; }

    [NoAudit]
    public int CreatedCount { get; set; }

    [NoAudit]
    public DateTime? LastRunDate { get; set; }

    [NoAudit]
    public string? LastError { get; set; }

    /// <summary>How often the date that is due failed by itself.</summary>
    [NoAudit]
    public int FailedAttempts { get; set; }

    /// <summary>When it is tried again (UTC); null when it waits for a person.</summary>
    [NoAudit]
    public DateTime? RetryAfterDate { get; set; }

    /// <summary>The date people were told of.</summary>
    [NoAudit]
    public DateOnly? UpcomingToldFor { get; set; }

    /// <summary>The end people were told of.</summary>
    [NoAudit]
    public DateOnly? ExpiringToldFor { get; set; }

    public List<SubscriptionLine> Lines { get; } = [];
}

/// <summary>A line of the template (table <c>subscriptions.SubscriptionLine</c>), of the same shape as the line of a document.</summary>
internal sealed class SubscriptionLine : CompanyEntity, IAuditChild
{
    public const int NameLength = 1000;

    public const int NumberLength = 60;

    public const int UnitLength = 40;

    public const int KeyLength = 60;

    public long SubscriptionId { get; set; }

    public Subscription? Subscription { get; set; }

    public int Position { get; set; }

    public DocumentLineKind Kind { get; set; }

    [NoAudit]
    public Guid? ItemAppId { get; set; }

    public string? ItemNumber { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public decimal Quantity { get; set; }

    public string? Unit { get; set; }

    public decimal UnitPrice { get; set; }

    public decimal DiscountPercent { get; set; }

    public string? TaxCase { get; set; }

    public string? RateClass { get; set; }

    public RecordRef AuditRoot => new(SubscriptionsNames.SubscriptionRecord, Subscription?.AppId ?? Guid.Empty);
}

/// <summary>
/// A run (table <c>subscriptions.SubscriptionRun</c>): the invoice of a date, or why there is none. One invoice per subscription and date, whatever runs at once:
/// the database holds it (a unique index over the created ones).
/// </summary>
internal sealed class SubscriptionRun : CompanyEntity, IAuditChild, INotInChangeLog
{
    public const int NumberLength = 100;

    public long SubscriptionId { get; set; }

    public Subscription? Subscription { get; set; }

    public DateOnly ScheduledDate { get; set; }

    /// <summary>When it ran (UTC).</summary>
    public DateTime RunDate { get; set; }

    public SubscriptionRunStatus Status { get; set; }

    [NoAudit]
    public Guid? DocumentAppId { get; set; }

    /// <summary>Its number when it was issued with the run.</summary>
    public string? DocumentNumber { get; set; }

    /// <summary>Why there is no invoice, or what a person still has to do with the draft.</summary>
    public string? Message { get; set; }

    public bool IsManual { get; set; }

    /// <summary>The mail of the invoice: written with it, handed to the mail service after it, so a crash in between loses none.</summary>
    [NoAudit]
    public SubscriptionMailState MailState { get; set; } = SubscriptionMailState.None;

    [NoAudit]
    public int MailAttempts { get; set; }

    /// <summary>When handing it over is tried again (UTC).</summary>
    [NoAudit]
    public DateTime? MailAfterDate { get; set; }

    [NoAudit]
    public string? MailError { get; set; }

    public RecordRef AuditRoot => new(SubscriptionsNames.SubscriptionRecord, Subscription?.AppId ?? Guid.Empty);
}
