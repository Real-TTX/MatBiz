namespace MatBiz.Contracts.Payments;

/// <summary>The events of the module payments, all of version 1.</summary>
public static class PaymentsEvents
{
    /// <summary>Something was booked (<see cref="ReceivedPaymentDto"/>): a payment, a refund, an offset, a write-off; <see cref="ReceivedPaymentDto.Kind"/> says what.</summary>
    public const string PaymentRecorded = "payments.payment.recorded";

    /// <summary>A booking was taken back: the reversal with the other signs (<see cref="ReceivedPaymentDto"/> with <see cref="ReceivedPaymentDto.ReversesId"/>).</summary>
    public const string PaymentReversed = "payments.payment.reversed";

    /// <summary>What is open of an invoice or its dunning level changed (<see cref="OpenItemEvent"/>).</summary>
    public const string ItemChanged = "payments.item.changed";

    /// <summary>A contact was dunned: the letter has its number and is final (<see cref="DunningEvent"/>).</summary>
    public const string DunningSent = "payments.dunningNotice.sent";
}

/// <summary>The names other modules and clients use.</summary>
public static class PaymentsNames
{
    /// <summary>The value list of the methods of payment.</summary>
    public const string MethodLookup = "payments.method";

    /// <summary>The kind of record of a booking.</summary>
    public const string PaymentRecord = "payments.payment";

    /// <summary>The kind of record of a dunning letter.</summary>
    public const string NoticeRecord = "payments.dunningNotice";
}

/// <summary>
/// The state of an invoice in the open items after a change, never the change: with its credit notes, so <see cref="Open"/> is what the invoice shows as
/// open. One event per change of the invoice or of one of its credit notes; <see cref="Sequence"/> rises with each, an older one is ignored.
/// </summary>
public sealed record OpenItemEvent
{
    /// <summary>The invoice.</summary>
    public required Guid DocumentAppId { get; init; }

    public string? DocumentNumber { get; init; }

    public Guid? ContactAppId { get; init; }

    public required string Currency { get; init; }

    /// <summary>What the invoice asks for.</summary>
    public decimal Amount { get; init; }

    /// <summary>What its credit notes take back: negative or zero. The module invoicing counts them itself.</summary>
    public decimal Credited { get; init; }

    /// <summary>The money received for it less the money given back, for its credit notes too.</summary>
    public decimal Paid { get; init; }

    /// <summary>What was settled without money: cash discount, write-offs, what moved to or from other invoices. Never its own credit notes.</summary>
    public decimal Settled { get; init; }

    /// <summary>What is open: negative when there is money to give back.</summary>
    public decimal Open { get; init; }

    /// <summary>The day of the last payment; null for none.</summary>
    public DateOnly? PaidDate { get; init; }

    /// <summary>The dunning level; zero for none.</summary>
    public int DunningLevel { get; init; }

    /// <summary>Rises with every change of the invoice.</summary>
    public long Sequence { get; init; }
}

/// <summary>
/// A booking for accounting, exports and reports, and what its event says. Everything is said with its sign: adding up the bookings of a period gives what
/// happened in it, reversals included. What belongs to no invoice changes by <see cref="Amount"/> less the allocations of kind <see cref="AllocationKind.Payment"/> less
/// <see cref="Fee"/>.
/// </summary>
public sealed record ReceivedPaymentDto
{
    /// <summary>The booking.</summary>
    public required Guid Id { get; init; }

    public PaymentKind Kind { get; init; }

    /// <summary>Its day.</summary>
    public DateOnly Date { get; init; }

    /// <summary>When it was written (UTC); null in the event of the booking itself, whose envelope says it.</summary>
    public DateTime? BookedAt { get; init; }

    /// <summary>The day the bank has booked the money when its month was closed and <see cref="Date"/> is a later one; null when both are the same.</summary>
    public DateOnly? PaidOn { get; init; }

    /// <summary>Why it was taken back or written off; null for none.</summary>
    public string? Reason { get; init; }

    /// <summary>The money: above zero when it came in, below when it was given back, zero when none moved.</summary>
    public decimal Amount { get; init; }

    /// <summary>
    /// Of a booking of the kind <see cref="PaymentKind.Fee"/>: what of the money of <see cref="OriginId"/> is dunning fee or interest, below zero when that is taken back.
    /// It is no sale and has no tax, and no allocation names it.
    /// </summary>
    public decimal Fee { get; init; }

    /// <summary>The dunning letter that asked for the <see cref="Fee"/>; null when none was named.</summary>
    public Guid? NoticeId { get; init; }

    public required string Currency { get; init; }

    /// <summary>The key of the method (value list <c>payments.method</c>); null for none.</summary>
    public string? Method { get; init; }

    public string? Reference { get; init; }

    public Guid? ContactAppId { get; init; }

    public string? ContactNumber { get; init; }

    public string? ContactName { get; init; }

    /// <summary>The booking this one takes back; null when it is none.</summary>
    public Guid? ReversesId { get; init; }

    /// <summary>The payment whose rest this one used; null for none.</summary>
    public Guid? OriginId { get; init; }

    /// <summary>What it did to which invoice or credit note, cash discount and write-offs per tax case and rate.</summary>
    public IReadOnlyList<AllocationDto> Allocations { get; init; } = [];
}

/// <summary>A dunning letter that has its number.</summary>
/// <param name="Id">The letter.</param>
/// <param name="Number">Its number.</param>
/// <param name="ContactAppId">The contact.</param>
/// <param name="Date">Its day.</param>
/// <param name="Level">Its level.</param>
/// <param name="LevelName">The name of the level.</param>
/// <param name="Currency">The currency.</param>
/// <param name="Open">What is asked for of the invoices.</param>
/// <param name="Fee">The fee.</param>
/// <param name="Interest">The interest.</param>
/// <param name="Total">Everything the letter asks for.</param>
/// <param name="PayUntil">The day until which it is to be paid.</param>
/// <param name="Invoices">The invoices it names.</param>
public sealed record DunningEvent(
    Guid Id,
    string Number,
    Guid? ContactAppId,
    DateOnly Date,
    int Level,
    string LevelName,
    string Currency,
    decimal Open,
    decimal Fee,
    decimal Interest,
    decimal Total,
    DateOnly PayUntil,
    IReadOnlyList<Guid> Invoices);
