using MatBiz.Domain.Payments;

namespace MatBiz.Contracts.Payments;

/// <summary>
/// An open item (V-10): what an issued invoice still asks for, or what a credit note still gives back. The amounts of an invoice are positive, those of a
/// credit note negative. <see cref="Open"/> = <see cref="Amount"/> − <see cref="Paid"/> − <see cref="Discount"/> − <see cref="WrittenOff"/> −
/// <see cref="Offset"/> − <see cref="Credited"/>.
/// </summary>
public sealed record OpenItemDto
{
    /// <summary>The item.</summary>
    public required Guid Id { get; init; }

    /// <summary>Rises with every change.</summary>
    public long Revision { get; init; }

    /// <summary>The invoice or the credit note.</summary>
    public required Guid DocumentAppId { get; init; }

    /// <summary><c>invoicing.invoice</c> or <c>invoicing.creditNote</c>.</summary>
    public required string DocumentType { get; init; }

    /// <summary>Its number.</summary>
    public string? DocumentNumber { get; init; }

    /// <summary>The invoice a credit note takes back; null for an invoice.</summary>
    public Guid? CounterOfAppId { get; init; }

    /// <summary>The contact; null for a document written without one.</summary>
    public Guid? ContactAppId { get; init; }

    /// <summary>The number of the contact; null without the right to read contacts.</summary>
    public string? ContactNumber { get; init; }

    /// <summary>The name of the contact as the document has it; null without the right to read contacts.</summary>
    public string? ContactName { get; init; }

    public DateOnly DocumentDate { get; init; }

    public DateOnly? DueDate { get; init; }

    public required string Currency { get; init; }

    /// <summary>What the document asks for: its payable amount, cash rounding included.</summary>
    public decimal Amount { get; init; }

    /// <summary>The money received for it less the money given back.</summary>
    public decimal Paid { get; init; }

    /// <summary>The cash discount taken.</summary>
    public decimal Discount { get; init; }

    /// <summary>What was written off.</summary>
    public decimal WrittenOff { get; init; }

    /// <summary>What was offset with other invoices.</summary>
    public decimal Offset { get; init; }

    /// <summary>What the invoice and its own credit notes settled of each other.</summary>
    public decimal Credited { get; init; }

    /// <summary>What is still open; negative when the company owes it.</summary>
    public decimal Open { get; init; }

    /// <summary>Where it stands.</summary>
    public SettlementState State { get; init; }

    /// <summary>The invoice was taken back completely.</summary>
    public bool Cancelled { get; init; }

    /// <summary>Something is open and the due day is over.</summary>
    public bool Overdue { get; init; }

    /// <summary>The cash discount in percent; zero for none.</summary>
    public decimal DiscountPercent { get; init; }

    /// <summary>The last day of the cash discount.</summary>
    public DateOnly? DiscountUntil { get; init; }

    /// <summary>The dunning level; zero for none.</summary>
    public int DunningLevel { get; init; }

    /// <summary>The name of the dunning level; null for none.</summary>
    public string? DunningName { get; init; }

    /// <summary>The day of the last letter.</summary>
    public DateOnly? LastDunningDate { get; init; }

    /// <summary>The dunning block of the item or of its contact; null when it is not blocked today.</summary>
    public DunningBlockDto? Block { get; init; }
}

/// <summary>An item with everything booked on it and the items of its credit notes (of a credit note: its invoice).</summary>
/// <param name="Item">The item.</param>
/// <param name="Family">The invoice and its credit notes, the item itself included, the invoice first.</param>
/// <param name="Open">What is open of all of them: what the invoice shows as open.</param>
/// <param name="Bookings">What was booked on them, the newest first.</param>
/// <param name="Notices">The dunning letters that name the item, the newest first.</param>
public sealed record OpenItemDetailDto(
    OpenItemDto Item,
    IReadOnlyList<OpenItemDto> Family,
    decimal Open,
    IReadOnlyList<ItemBookingDto> Bookings,
    IReadOnlyList<DunningNoticeRefDto> Notices);

/// <summary>A booking as it stands at an item.</summary>
/// <param name="PaymentId">The booking (a payment, a refund, an offset …).</param>
/// <param name="ItemId">The item of the family it went to.</param>
/// <param name="Kind">What it is.</param>
/// <param name="AllocationKind">What it did to the item.</param>
/// <param name="Date">Its day.</param>
/// <param name="Amount">What it settled (negative when it opened the item again).</param>
/// <param name="Reference">Its reference, or the reason.</param>
/// <param name="Method">The key of the method; null for none.</param>
/// <param name="IsReversal">It takes back another booking.</param>
/// <param name="IsReversed">It was taken back.</param>
public sealed record ItemBookingDto(
    Guid PaymentId,
    Guid ItemId,
    PaymentKind Kind,
    AllocationKind AllocationKind,
    DateOnly Date,
    decimal Amount,
    string? Reference,
    string? Method,
    bool IsReversal,
    bool IsReversed)
{
    /// <summary>The day the bank has booked the money when it is another one than <see cref="Date"/>; null when both are the same.</summary>
    public DateOnly? PaidOn { get; init; }
}

/// <summary>What is open, per currency, and the counts of the fixed views.</summary>
/// <param name="Open">How many items are open (credits too).</param>
/// <param name="Overdue">How many of them are overdue.</param>
/// <param name="Credits">How many the company owes.</param>
/// <param name="Sums">The amounts per currency, the one with the most items first.</param>
public sealed record OpenItemSummaryDto(int Open, int Overdue, int Credits, IReadOnlyList<OpenItemSumDto> Sums);

/// <summary>What is open in one currency.</summary>
/// <param name="Currency">The currency.</param>
/// <param name="Receivable">What the contacts owe.</param>
/// <param name="Overdue">What of it is overdue.</param>
/// <param name="Credit">What the company owes the contacts (above zero).</param>
/// <param name="Unallocated">Money received that belongs to no invoice yet.</param>
/// <param name="OverdueCount">How many items are overdue.</param>
public sealed record OpenItemSumDto(string Currency, decimal Receivable, decimal Overdue, decimal Credit, decimal Unallocated, int OverdueCount);

/// <summary>A dunning block.</summary>
/// <param name="Until">The last day it holds; null until it is lifted.</param>
/// <param name="Reason">Why.</param>
/// <param name="OfContact">It is a block of the whole contact.</param>
public sealed record DunningBlockDto(DateOnly? Until, string Reason, bool OfContact);

/// <summary>Sets or lifts a dunning block.</summary>
/// <param name="Blocked">True sets it, false lifts it.</param>
/// <param name="Until">The last day it holds; null until it is lifted.</param>
/// <param name="Reason">Why (needed to set it).</param>
public sealed record DunningBlockInput(bool Blocked, DateOnly? Until = null, string? Reason = null);

/// <summary>Writes off what is left of an item.</summary>
/// <param name="Amount">How much; null for everything open. Above zero, also for a credit.</param>
/// <param name="Reason">Why.</param>
/// <param name="Date">The day; null for today.</param>
/// <param name="Id">The id a client chose, so that a call that comes twice books once (<c>id_taken</c>); null for a new one.</param>
public sealed record WriteOffInput(decimal? Amount, string? Reason, DateOnly? Date = null, Guid? Id = null);

/// <summary>Offsets a credit with an open invoice of the same contact.</summary>
/// <param name="CreditItemId">The item the company owes.</param>
/// <param name="ItemId">The open item.</param>
/// <param name="Amount">How much; null for as much as both allow.</param>
/// <param name="Date">The day; null for today.</param>
/// <param name="Id">The id a client chose, so that a call that comes twice books once (<c>id_taken</c>); null for a new one.</param>
public sealed record OffsetInput(Guid CreditItemId, Guid ItemId, decimal? Amount = null, DateOnly? Date = null, Guid? Id = null);
