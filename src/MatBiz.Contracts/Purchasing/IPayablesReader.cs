using System.Text.Json.Serialization;
using MatBiz.Contracts.Payments;
using MatBiz.Domain.Payments;

namespace MatBiz.Contracts.Purchasing;

/// <summary>
/// The read contract of what the company owes its suppliers and what it paid (W-04), for tax (S-01), DATEV (S-02), exports (S-03), bank (E-06) and
/// accounting. It works in the company of the actor and checks no right: the caller checks its own. While the module is off the kernel's empty implementation
/// answers: <see cref="Available"/> is false and nothing is found.
/// </summary>
public interface IPayablesReader
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>
    /// The bookings of a period, both days included, in the order they were made, reversals with the other signs. Cash discount lowers the input tax in the
    /// period of the payment: <see cref="SupplierPaymentDto.DiscountTaxes"/> has it per tax case and rate.
    /// </summary>
    Task<IReadOnlyList<SupplierPaymentDto>> PaymentsAsync(DateOnly from, DateOnly to, CancellationToken ct = default);

    /// <summary>
    /// What is open now of the documents dated until <paramref name="asOf"/> (null for all), credits with a negative amount, the oldest due first. It is the
    /// state of now, not that of the day.
    /// </summary>
    Task<IReadOnlyList<PayableDto>> OpenAsync(DateOnly? asOf = null, CancellationToken ct = default);
}

/// <summary>
/// The write contract for modules that see money go out (bank E-06). The rules and rights are those of a payment a person books: the one who acts needs
/// <see cref="PurchasingRights.InvoicesPay"/>. While the module is off the kernel's empty implementation refuses every call with <c>module_off</c>.
/// </summary>
public interface IPayablesBooking
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>
    /// Books a payment to a supplier once: a second call with the same <see cref="SupplierPaymentInput.Id"/> books nothing and answers with the first payment, also
    /// when both come at the same moment.
    /// </summary>
    /// <param name="source">Who books it (<c>bank</c>): at most 40 characters.</param>
    /// <param name="invoiceId">The invoice, or the credit note a supplier paid back.</param>
    /// <param name="input">The payment, with an id of the caller.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">as for a payment a person books (<c>exceeds_open</c>, <c>period_locked</c>, <c>forbidden</c> …).</exception>
    Task<SupplierPaymentDto> PayAsync(string source, Guid invoiceId, SupplierPaymentInput input, CancellationToken ct = default);

    /// <summary>Takes a payment back; one taken back already is answered as it is.</summary>
    /// <returns>The reversal.</returns>
    Task<SupplierPaymentDto> ReverseAsync(Guid paymentId, string reason, CancellationToken ct = default);
}

/// <summary>What a booking at a supplier invoice is. None is ever changed or deleted: a reversal takes it back with the other sign.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SupplierPaymentKind>))]
public enum SupplierPaymentKind
{
    /// <summary>Money went to the supplier.</summary>
    Payment,

    /// <summary>Money came back from the supplier: for a credit note, or for what was paid of an invoice that was cancelled.</summary>
    Refund,

    /// <summary>A credit note was offset with an invoice of the same supplier: no money moved.</summary>
    Offset,

    /// <summary>The invoice was taken back: the cash discount on it holds no longer.</summary>
    Cancellation,
}

/// <summary>A payment to a supplier (<c>POST invoices/{id}/payments</c>). At a document the supplier owes, the money comes back.</summary>
public sealed record SupplierPaymentInput
{
    /// <summary>The id a client chose, so that a call that comes twice books once; null for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The day the money went; not after today, null for today.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>
    /// The day the bank has booked the money when its month is closed and the payment is booked on a later <see cref="Date"/>: cash discount goes by it. Only a module that has the movement of the bank
    /// (<see cref="IPayablesBooking"/>) names it; null when both are the same.
    /// </summary>
    public DateOnly? PaidOn { get; init; }

    /// <summary>How much: above zero, two places, at most what is open.</summary>
    public decimal Amount { get; init; }

    /// <summary>The cash discount that settles the rest: only within its period and only when nothing stays open.</summary>
    public decimal CashDiscount { get; init; }

    /// <summary>The key of the method (value list <c>purchasing.paymentMethod</c>); null for none.</summary>
    public string? Method { get; init; }

    /// <summary>The reference (at most 300 characters).</summary>
    public string? Reference { get; init; }
}

/// <summary>
/// A credit of a supplier goes against one of its invoices. What comes back of an invoice paid with cash discount is worth less by it
/// (<see cref="PayableDto.CashDiscount"/> of the credit): an amount of all but that settles the credit.
/// </summary>
/// <param name="InvoiceId">The invoice.</param>
/// <param name="Amount">How much; null for as much as both allow, less the cash discount.</param>
/// <param name="Date">The day; null for today.</param>
/// <param name="Id">The id a client chose, so that a call that comes twice books once; null for a new one.</param>
public sealed record SupplierOffsetInput(Guid InvoiceId, decimal? Amount = null, DateOnly? Date = null, Guid? Id = null);

/// <summary>A booking at an invoice or a credit note of a supplier.</summary>
public sealed record SupplierPaymentDto
{
    public required Guid Id { get; init; }

    public SupplierPaymentKind Kind { get; init; }

    /// <summary>The invoice or the credit note.</summary>
    public required Guid InvoiceId { get; init; }

    /// <summary><see cref="PurchasingDocuments.Invoice"/> or <see cref="PurchasingDocuments.CreditNote"/>.</summary>
    public required string TypeId { get; init; }

    /// <summary>Our number of it.</summary>
    public string? InvoiceNumber { get; init; }

    /// <summary>The number of the supplier.</summary>
    public string? ExternalNumber { get; init; }

    public Guid? SupplierId { get; init; }

    public string? SupplierName { get; init; }

    public DateOnly Date { get; init; }

    /// <summary>The day the bank has booked the money when it is another one than <see cref="Date"/>; null when both are the same.</summary>
    public DateOnly? PaidOn { get; init; }

    /// <summary>The money: above zero when it went to the supplier, below when it came back, zero when none moved.</summary>
    public decimal Amount { get; init; }

    /// <summary>The cash discount that was taken; below zero when it is taken back.</summary>
    public decimal CashDiscount { get; init; }

    /// <summary>What was offset with another document: above zero at an invoice, below at a credit note.</summary>
    public decimal Offset { get; init; }

    public required string Currency { get; init; }

    /// <summary>The key of the method; null for none.</summary>
    public string? Method { get; init; }

    /// <summary>The name of the method.</summary>
    public string? MethodName { get; init; }

    public string? Reference { get; init; }

    /// <summary>Why it was taken back.</summary>
    public string? Reason { get; init; }

    /// <summary>The document it was offset with; null for none.</summary>
    public Guid? OffsetWithId { get; init; }

    /// <summary>The booking this one takes back; null when it is none.</summary>
    public Guid? ReversesId { get; init; }

    /// <summary>The booking that took this one back; null when it stands.</summary>
    public Guid? ReversedById { get; init; }

    /// <summary>Who booked it when it was no person at a page: <c>bank</c>; null for a page or the API.</summary>
    public string? Source { get; init; }

    /// <summary>
    /// <see cref="CashDiscount"/> per tax case and rate: net and tax fall with it (section 17 UStG). At a self-assessed case the tax part is zero and the net
    /// part lowers the base of the tax the company owes itself.
    /// </summary>
    public IReadOnlyList<TaxPart> DiscountTaxes { get; init; } = [];

    /// <summary>Whether the one who asks may take it back now.</summary>
    public bool CanReverse { get; init; }
}

/// <summary>What is open of an invoice of a supplier, or of a credit note (negative).</summary>
public sealed record PayableDto
{
    /// <summary>The document.</summary>
    public required Guid InvoiceId { get; init; }

    /// <summary><see cref="PurchasingDocuments.Invoice"/> or <see cref="PurchasingDocuments.CreditNote"/>.</summary>
    public required string TypeId { get; init; }

    /// <summary>Our number.</summary>
    public string? Number { get; init; }

    /// <summary>The number of the supplier: what belongs into the reference of the transfer.</summary>
    public string? ExternalNumber { get; init; }

    public Guid? SupplierId { get; init; }

    public string? SupplierName { get; init; }

    /// <summary>The account the invoice names; null for none.</summary>
    public string? Iban { get; init; }

    public DateOnly InvoiceDate { get; init; }

    public DateOnly? DueDate { get; init; }

    public required string Currency { get; init; }

    /// <summary>What the document asks for; negative for a credit note.</summary>
    public decimal Payable { get; init; }

    /// <summary>What credit notes took back of an invoice (zero or negative); at the credit note itself what went against its invoice (zero or positive).</summary>
    public decimal Credited { get; init; }

    /// <summary>The money that went to the supplier less what came back.</summary>
    public decimal Paid { get; init; }

    /// <summary>The cash discount taken.</summary>
    public decimal Discount { get; init; }

    /// <summary>What was offset with other documents of the supplier.</summary>
    public decimal Offset { get; init; }

    /// <summary>What is still open; negative when the supplier owes it.</summary>
    public decimal Open { get; init; }

    /// <summary>Where it stands.</summary>
    public SettlementState State { get; init; }

    /// <summary>The day of the last payment.</summary>
    public DateOnly? PaidDate { get; init; }

    /// <summary>Something is open and the due day is over.</summary>
    public bool Overdue { get; init; }

    /// <summary>The cash discount in percent; zero for none.</summary>
    public decimal CashDiscountPercent { get; init; }

    /// <summary>The last day of the cash discount.</summary>
    public DateOnly? CashDiscountUntil { get; init; }

    /// <summary>The cash discount that may be taken today, below zero at a credit: what comes back is less by it; zero for none.</summary>
    public decimal CashDiscount { get; init; }
}

/// <summary>What was paid of an invoice of a supplier (<c>GET invoices/{id}/payments</c>).</summary>
/// <param name="Balance">What is open.</param>
/// <param name="Payments">The bookings, the newest first.</param>
/// <param name="CanPay">Whether the one who asks may book a payment now.</param>
public sealed record SupplierPaymentsDto(PayableDto Balance, IReadOnlyList<SupplierPaymentDto> Payments, bool CanPay);
