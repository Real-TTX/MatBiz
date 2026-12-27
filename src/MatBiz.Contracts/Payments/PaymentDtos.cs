using System.Text.Json.Serialization;
using MatBiz.Domain.Payments;

namespace MatBiz.Contracts.Payments;

/// <summary>What a booking of the module <c>payments</c> is. None is ever changed or deleted: a reversal takes it back with the other sign.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PaymentKind>))]
public enum PaymentKind
{
    /// <summary>Money came in.</summary>
    Receipt,

    /// <summary>Money was given back: for a credit note, or what was left of a payment.</summary>
    Refund,

    /// <summary>What was left of a payment went to an invoice later.</summary>
    Allocation,

    /// <summary>A credit was offset with an invoice of the contact.</summary>
    Offset,

    /// <summary>A rest was written off.</summary>
    WriteOff,

    /// <summary>The invoice was cancelled: cash discount and write-offs on it hold no longer.</summary>
    Cancellation,

    /// <summary>What the invoice had as paid when the module was switched on: no money moved, no export counts it.</summary>
    Opening,

    /// <summary>A part of what was left of a payment is the fee or the interest of a dunning letter: no sale, no tax, and it settles no invoice.</summary>
    Fee,
}

/// <summary>What a booking did to an item.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AllocationKind>))]
public enum AllocationKind
{
    /// <summary>Money.</summary>
    Payment,

    /// <summary>Cash discount.</summary>
    CashDiscount,

    /// <summary>Moved to or from another item.</summary>
    Offset,

    /// <summary>Written off.</summary>
    WriteOff,
}

/// <summary>What of a payment goes to one item.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Amount">The money: above zero, at most what is open.</param>
/// <param name="Discount">The cash discount that settles the rest of it: only within its period and only when nothing stays open.</param>
public sealed record AllocationInput(Guid ItemId, decimal Amount, decimal Discount = 0m);

/// <summary>A payment a customer made.</summary>
public sealed record PaymentInput
{
    /// <summary>The id a client chose, so that a call that comes twice books once (<c>id_taken</c>); null for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The day the money came in; not after today.</summary>
    public DateOnly Date { get; init; }

    /// <summary>
    /// The day the bank has booked the money when its month is closed and the payment is booked on a later <see cref="Date"/>: cash discount goes by it. Only a module that has the movement of the bank
    /// (<see cref="IPaymentBooking"/>) names it; null when both are the same.
    /// </summary>
    public DateOnly? PaidOn { get; init; }

    /// <summary>How much: above zero, two places.</summary>
    public decimal Amount { get; init; }

    /// <summary>The key of the method (value list <c>payments.method</c>); null for none.</summary>
    public string? Method { get; init; }

    /// <summary>The reference (at most 300 characters).</summary>
    public string? Reference { get; init; }

    /// <summary>The contact; needed when something of the payment goes to no invoice.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The currency; null for that of the items, else of the company.</summary>
    public string? Currency { get; init; }

    /// <summary>What goes to which item; the rest stays at the payment and can go to an invoice later.</summary>
    public IReadOnlyList<AllocationInput> Allocations { get; init; } = [];
}

/// <summary>Money given back: for an item the company owes, or what is left of a payment. Exactly one of the two.</summary>
public sealed record RefundInput
{
    /// <summary>The id a client chose, so that a call that comes twice books once (<c>id_taken</c>); null for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The item (a credit note, an invoice paid too much).</summary>
    public Guid? ItemId { get; init; }

    /// <summary>The payment whose rest is given back.</summary>
    public Guid? PaymentId { get; init; }

    /// <summary>How much; null for everything.</summary>
    public decimal? Amount { get; init; }

    /// <summary>The day; null for today.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>The key of the method.</summary>
    public string? Method { get; init; }

    /// <summary>The reference.</summary>
    public string? Reference { get; init; }
}

/// <summary>What was left of a payment goes to items.</summary>
/// <param name="Allocations">What goes where.</param>
/// <param name="Date">The day it is booked; null for today. Whether cash discount holds depends on the day of the payment.</param>
/// <param name="Id">The id a client chose, so that a call that comes twice books once (<c>id_taken</c>); null for a new one.</param>
public sealed record AllocateInput(IReadOnlyList<AllocationInput> Allocations, DateOnly? Date = null, Guid? Id = null);

/// <summary>What was left of a payment is the fee or the interest of a dunning letter.</summary>
/// <param name="Amount">How much; null for everything that is left.</param>
/// <param name="NoticeId">The letter that asked for it, when it is known.</param>
/// <param name="Date">The day it is booked; null for today.</param>
/// <param name="Id">The id a client chose, so that a call that comes twice books once (<c>id_taken</c>); null for a new one.</param>
public sealed record FeeInput(decimal? Amount = null, Guid? NoticeId = null, DateOnly? Date = null, Guid? Id = null);

/// <summary>What of the rest of a payment could be the fee and the interest of a dunning letter: a proposal, nothing is booked.</summary>
/// <param name="Amount">The amount: the whole rest.</param>
/// <param name="NoticeId">The letter that asked for exactly that.</param>
/// <param name="NoticeNumber">Its number.</param>
public sealed record FeeProposalDto(decimal Amount, Guid NoticeId, string NoticeNumber);

/// <summary>Takes a booking back.</summary>
/// <param name="Reason">Why.</param>
/// <param name="Date">The day; null for today.</param>
public sealed record ReverseInput(string? Reason, DateOnly? Date = null);

/// <summary>A booking.</summary>
public sealed record PaymentDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public PaymentKind Kind { get; init; }

    public DateOnly Date { get; init; }

    /// <summary>The day the bank has booked the money when it is another one than <see cref="Date"/>; null when both are the same.</summary>
    public DateOnly? PaidOn { get; init; }

    /// <summary>The money: above zero when it came in, below when it was given back, zero when none moved.</summary>
    public decimal Amount { get; init; }

    /// <summary>What of a payment was booked as dunning fee or interest (<see cref="PaymentKind.Fee"/>); below zero when that is taken back, zero for every other booking.</summary>
    public decimal Fee { get; init; }

    /// <summary>The dunning letter that asked for the <see cref="Fee"/>; null when none was named or without the right to read invoices.</summary>
    public Guid? NoticeId { get; init; }

    /// <summary>The number of that letter.</summary>
    public string? NoticeNumber { get; init; }

    public required string Currency { get; init; }

    /// <summary>The key of the method; null for none.</summary>
    public string? Method { get; init; }

    /// <summary>The name of the method.</summary>
    public string? MethodName { get; init; }

    /// <summary>The reference.</summary>
    public string? Reference { get; init; }

    /// <summary>The reason of a reversal or a write-off.</summary>
    public string? Reason { get; init; }

    public Guid? ContactAppId { get; init; }

    /// <summary>The name of the contact; null without the right to read contacts.</summary>
    public string? ContactName { get; init; }

    /// <summary>What of a payment belongs to no invoice yet.</summary>
    public decimal Unallocated { get; init; }

    /// <summary>The booking this one takes back; null when it is none.</summary>
    public Guid? ReversesId { get; init; }

    /// <summary>The booking that took this one back; null when it stands.</summary>
    public Guid? ReversedById { get; init; }

    /// <summary>The payment whose rest this one used (an allocation, a refund, a fee); null for none.</summary>
    public Guid? OriginId { get; init; }

    /// <summary>Who booked it when it was no person at a page: <c>bank</c>, <c>pos</c>; null for a page or the API.</summary>
    public string? Source { get; init; }

    /// <summary>Whether the one who asks may take it back now.</summary>
    public bool CanReverse { get; init; }

    /// <summary>What it did to which item.</summary>
    public IReadOnlyList<AllocationDto> Allocations { get; init; } = [];
}

/// <summary>What a booking did to one item.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="DocumentAppId">Its document.</param>
/// <param name="DocumentType">The type of the document.</param>
/// <param name="DocumentNumber">Its number.</param>
/// <param name="Kind">What was booked.</param>
/// <param name="Amount">How much of the item it settled; negative when it opened it again or used up a credit.</param>
/// <param name="Taxes">For cash discount and write-offs: the parts per tax case and rate, adding up to <paramref name="Amount"/>; else empty.</param>
public sealed record AllocationDto(
    Guid ItemId,
    Guid DocumentAppId,
    string DocumentType,
    string? DocumentNumber,
    AllocationKind Kind,
    decimal Amount,
    IReadOnlyList<TaxPart> Taxes);

/// <summary>What a payment could settle: a proposal, nothing is booked.</summary>
/// <param name="ContactId">The contact.</param>
/// <param name="Currency">The currency.</param>
/// <param name="Date">The day of the payment.</param>
/// <param name="Amount">The amount.</param>
/// <param name="Items">The open items of the contact, the oldest due first, with what of the amount would go to each.</param>
/// <param name="Rest">What would belong to no invoice.</param>
public sealed record PaymentProposalDto(Guid? ContactId, string Currency, DateOnly Date, decimal Amount, IReadOnlyList<ProposedAllocationDto> Items, decimal Rest)
{
    /// <summary>The proposal as the allocations of a <see cref="PaymentInput"/>.</summary>
    public IReadOnlyList<AllocationInput> ToAllocations() => [.. Items.Where(i => i.Amount > 0m || i.Discount > 0m).Select(i => new AllocationInput(i.Item.Id, i.Amount, i.Discount))];
}

/// <summary>An item of a proposal.</summary>
/// <param name="Item">The item.</param>
/// <param name="Amount">What of the money would go to it.</param>
/// <param name="Discount">The cash discount that would settle the rest.</param>
/// <param name="DiscountAllowed">The most cash discount it allows on that day.</param>
public sealed record ProposedAllocationDto(OpenItemDto Item, decimal Amount, decimal Discount, decimal DiscountAllowed);

/// <summary>What a proposal is for: a contact, or chosen items.</summary>
/// <param name="ContactId">The contact; null when items are named.</param>
/// <param name="Amount">The amount; null for everything the items ask for, less the cash discount they allow.</param>
/// <param name="Date">The day of the payment; null for today.</param>
/// <param name="Items">The items the money is for; null for every open one of the contact.</param>
/// <param name="Currency">The currency of the money; null for that of the items, and without one for that of the company.</param>
public sealed record PaymentProposalQuery(Guid? ContactId, decimal? Amount = null, DateOnly? Date = null, IReadOnlyList<Guid>? Items = null, string? Currency = null);
