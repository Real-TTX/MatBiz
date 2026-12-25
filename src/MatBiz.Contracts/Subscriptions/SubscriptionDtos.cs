using System.Text.Json.Serialization;
using MatBill.Domain.Billing;
using MatBiz.Contracts.Documents;
using MatBiz.Domain;
using MatBiz.Domain.Documents;

namespace MatBiz.Contracts.Subscriptions;

/// <summary>Where a subscription stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SubscriptionStatus>))]
public enum SubscriptionStatus
{
    /// <summary>It makes no invoices: not started yet (<see cref="SubscriptionDto.Started"/> is empty) or paused by a person.</summary>
    Paused = 1,

    /// <summary>It makes an invoice on each of its dates.</summary>
    Active,

    /// <summary>It is over, for good.</summary>
    Ended,
}

/// <summary>How a run went.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SubscriptionRunStatus>))]
public enum SubscriptionRunStatus
{
    /// <summary>The invoice was made.</summary>
    Created = 1,

    /// <summary>There is no invoice; <see cref="SubscriptionRunDto.Message"/> says why.</summary>
    Failed,
}

/// <summary>Where the mail of an invoice of a run stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SubscriptionMailState>))]
public enum SubscriptionMailState
{
    /// <summary>The subscription does not send by itself.</summary>
    None = 1,

    /// <summary>It has to be handed to the mail service, or that is tried again.</summary>
    Pending,

    /// <summary>The mail service has it; whether it arrived stands at the invoice.</summary>
    Handed,

    /// <summary>It could not be handed over; a person sends the invoice.</summary>
    Failed,
}

/// <summary>A subscription: the template of a series of invoices, and the contract behind it when there is one.</summary>
public sealed record SubscriptionDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    /// <summary>What the company calls it.</summary>
    public required string Name { get; init; }

    /// <summary>The customer.</summary>
    public required Guid ContactId { get; init; }

    /// <summary>The name of the customer; null without the right to read contacts.</summary>
    public string? ContactName { get; init; }

    public RecurrenceInterval Interval { get; init; }

    /// <summary>The first date.</summary>
    public DateOnly StartDate { get; init; }

    /// <summary>The last day that has its invoice; null before the first one. After a change of the interval it goes on the day after.</summary>
    public DateOnly? InvoicedTo { get; init; }

    /// <summary>The last day; null for none.</summary>
    public DateOnly? EndDate { get; init; }

    /// <summary>The date of the next invoice; null while it is paused, over, or none is left before its end.</summary>
    public DateOnly? NextRunDate { get; init; }

    public SubscriptionStatus Status { get; init; }

    /// <summary>When it was started first; null for one that was never started.</summary>
    public DateTime? Started { get; init; }

    /// <summary>Whether its invoices are issued at once; else they stay drafts.</summary>
    public bool AutoIssue { get; init; }

    /// <summary>Whether its invoices are sent by mail at once.</summary>
    public bool AutoSend { get; init; }

    /// <summary>Whether the subject of an invoice names the period. The invoice itself always has it.</summary>
    public bool StatePeriod { get; init; }

    /// <summary>The days to pay; null for what is agreed with the customer.</summary>
    public int? PaymentTermDays { get; init; }

    /// <summary>The cash discount in percent; it counts only beside <see cref="PaymentTermDays"/>.</summary>
    public decimal CashDiscountPercent { get; init; }

    /// <summary>The days of the cash discount.</summary>
    public int CashDiscountDays { get; init; }

    /// <summary>The subject of the invoices.</summary>
    public string? Title { get; init; }

    public string? IntroText { get; init; }

    public string? ClosingText { get; init; }

    /// <summary>The invoice it was made from.</summary>
    public Guid? SourceDocumentId { get; init; }

    public string? ContractNumber { get; init; }

    /// <summary>The minimum term in months; 0 for none.</summary>
    public int MinimumTermMonths { get; init; }

    /// <summary>By how many months the contract renews; 0 when it goes on without a fixed term.</summary>
    public int RenewalMonths { get; init; }

    /// <summary>The days of notice.</summary>
    public int NoticeDays { get; init; }

    /// <summary>The day the notice was given; null for a contract nobody cancelled.</summary>
    public DateOnly? CancelledOn { get; init; }

    public string Currency { get; init; } = string.Empty;

    public PriceMode PriceMode { get; init; }

    /// <summary>The tax case of the invoices; null for the one of the customer.</summary>
    public string? TaxCase { get; init; }

    public string? ExemptionReason { get; init; }

    /// <summary>The discount on the whole invoice in percent.</summary>
    public decimal? DiscountPercent { get; init; }

    /// <summary>The discount on the whole invoice as an amount.</summary>
    public decimal? DiscountAmount { get; init; }

    public string? DiscountLabel { get; init; }

    /// <summary>What an invoice asks for without tax.</summary>
    public decimal NetAmount { get; init; }

    /// <summary>What an invoice asks for.</summary>
    public decimal GrossAmount { get; init; }

    /// <summary>What it brings in a month without tax; 0 unless it is active.</summary>
    public decimal MonthlyAmount { get; init; }

    /// <summary>How many invoices it made.</summary>
    public int CreatedCount { get; init; }

    public DateTime? LastRun { get; init; }

    /// <summary>Why the last run made no invoice; null when it did.</summary>
    public string? LastError { get; init; }

    /// <summary>How often the date failed that is due.</summary>
    public int FailedAttempts { get; init; }

    /// <summary>When it is tried again; null when it waits for a person, or nothing failed.</summary>
    public DateTime? RetryAfter { get; init; }

    /// <summary>The lines; empty in a list.</summary>
    public IReadOnlyList<SubscriptionLineDto> Lines { get; init; } = [];

    public DateTime Created { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>A line of the template, of the same shape as the line of a document.</summary>
public sealed record SubscriptionLineDto
{
    public required Guid Id { get; init; }

    public int Position { get; init; }

    public DocumentLineKind Kind { get; init; }

    public Guid? ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    public decimal UnitPrice { get; init; }

    public decimal DiscountPercent { get; init; }

    /// <summary>The tax case of its own; null for the one of the invoice.</summary>
    public string? TaxCase { get; init; }

    public string? RateClass { get; init; }

    /// <summary>Quantity times price less its discount.</summary>
    public decimal Amount { get; init; }
}

/// <summary>What a subscription is made or changed from: the whole template. What it says counts for the invoices that come, never for those that are there.</summary>
public sealed record SubscriptionInput
{
    /// <summary>The id of an existing one, or the one a client chose for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision that was read (<c>PUT</c>).</summary>
    public long? Revision { get; init; }

    /// <summary>What the company calls it; empty for a name from the customer and the first line.</summary>
    public string? Name { get; init; }

    public Guid? ContactId { get; init; }

    public RecurrenceInterval Interval { get; init; } = RecurrenceInterval.Monthly;

    /// <summary>The first date; null for today.</summary>
    public DateOnly? StartDate { get; init; }

    public DateOnly? EndDate { get; init; }

    /// <summary>Whether a new one starts at once; it needs a line then. One that exists is started with <c>resume</c>.</summary>
    public bool Start { get; init; }

    /// <summary>Whether its invoices are issued at once; null for the setting of the company (a new one) or what it was.</summary>
    public bool? AutoIssue { get; init; }

    /// <summary>Whether its invoices are sent at once; null for the setting of the company (a new one) or what it was.</summary>
    public bool? AutoSend { get; init; }

    public bool StatePeriod { get; init; } = true;

    /// <summary>The days to pay; null for what is agreed with the customer.</summary>
    public int? PaymentTermDays { get; init; }

    /// <summary>The cash discount in percent; it counts only beside <see cref="PaymentTermDays"/>.</summary>
    public decimal CashDiscountPercent { get; init; }

    /// <summary>The days of the cash discount.</summary>
    public int CashDiscountDays { get; init; }

    public string? Title { get; init; }

    public string? IntroText { get; init; }

    public string? ClosingText { get; init; }

    public string? ContractNumber { get; init; }

    public int MinimumTermMonths { get; init; }

    public int RenewalMonths { get; init; }

    public int NoticeDays { get; init; }

    /// <summary>The invoice a new one is made from.</summary>
    public Guid? SourceDocumentId { get; init; }

    /// <summary>The currency; null for the one of the company.</summary>
    public string? Currency { get; init; }

    /// <summary>Net or gross prices; net when it says nothing, as for a document.</summary>
    public PriceMode PriceMode { get; init; } = PriceMode.Net;

    /// <summary>The tax case of the invoices; null for the one of the customer.</summary>
    public string? TaxCase { get; init; }

    /// <summary>The reason of a tax exemption; it is on the invoice when its tax case, or the one of a line, needs it.</summary>
    public string? ExemptionReason { get; init; }

    public decimal? DiscountPercent { get; init; }

    public decimal? DiscountAmount { get; init; }

    public string? DiscountLabel { get; init; }

    /// <summary>The lines, in their order; a line without an id is new. What only a document has (fields, extensions, a source) is left out.</summary>
    public IReadOnlyList<DocumentLineInput> Lines { get; init; } = [];
}

/// <summary>How an invoice goes on as a subscription.</summary>
/// <param name="Interval">How often.</param>
/// <param name="StartDate">The first date; null for the next one after the date of the invoice.</param>
public sealed record FromInvoiceInput(RecurrenceInterval Interval = RecurrenceInterval.Monthly, DateOnly? StartDate = null);

/// <summary>A run: the invoice of a date, or why there is none.</summary>
public sealed record SubscriptionRunDto
{
    public required Guid Id { get; init; }

    /// <summary>The date of the series, also the date of the invoice.</summary>
    public DateOnly ScheduledDate { get; init; }

    public DateTime RunDate { get; init; }

    public SubscriptionRunStatus Status { get; init; }

    /// <summary>The invoice.</summary>
    public Guid? DocumentId { get; init; }

    /// <summary>Its number; null for a draft, and without the right to read invoices.</summary>
    public string? DocumentNumber { get; init; }

    /// <summary>Why there is no invoice, or what still has to be done with the draft.</summary>
    public string? Message { get; init; }

    /// <summary>Whether a person asked for it.</summary>
    public bool IsManual { get; init; }

    public SubscriptionMailState Mail { get; init; }

    /// <summary>Why the mail service did not take the mail.</summary>
    public string? MailError { get; init; }
}

/// <summary>Which date a person runs.</summary>
/// <param name="Date">The next date as the person saw it: an invoice that is there for it already is the answer, never a second one. Null for the next date there is.</param>
public sealed record RunInput(DateOnly? Date = null);

/// <summary>What a run did.</summary>
/// <param name="Date">The date of the series.</param>
/// <param name="DocumentId">The invoice; null when it failed.</param>
/// <param name="DocumentNumber">Its number; null for a draft.</param>
/// <param name="Error">Why there is no invoice.</param>
/// <param name="Existing">Whether the invoice of the date was there already.</param>
/// <param name="Note">What still has to be done with the draft: the last period of a contract that ends within it is never issued by itself.</param>
public sealed record RunResultDto(DateOnly Date, Guid? DocumentId, string? DocumentNumber, string? Error = null, bool Existing = false, string? Note = null);

/// <summary>The notice for a contract.</summary>
/// <param name="CancelledOn">The day it was given; null for today.</param>
public sealed record CancelContractInput(DateOnly? CancelledOn = null);

/// <summary>A change that was made against <paramref name="Revision"/>.</summary>
/// <param name="Revision">The revision that was read; null does not check.</param>
public sealed record SubscriptionRevisionInput(long? Revision = null);

/// <summary>How many subscriptions there are and what they bring.</summary>
/// <param name="Active">Those that make invoices.</param>
/// <param name="Paused">Those that wait for their start or are paused.</param>
/// <param name="Ended">Those that are over.</param>
/// <param name="Failed">Active ones whose last run made no invoice.</param>
/// <param name="Revenue">What the active ones bring in a month, per currency.</param>
public sealed record SubscriptionSummaryDto(int Active, int Paused, int Ended, int Failed, IReadOnlyList<SubscriptionRevenueDto> Revenue);

/// <summary>What the active subscriptions of a currency bring in a month.</summary>
/// <param name="Currency">The currency.</param>
/// <param name="PerMonth">The sum without tax.</param>
public sealed record SubscriptionRevenueDto(string Currency, decimal PerMonth);
