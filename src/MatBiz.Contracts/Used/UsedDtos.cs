using System.Text.Json.Serialization;
using MatBiz.Contracts.Invoicing;

namespace MatBiz.Contracts.Used;

/// <summary>Whether a single piece can still be sold. Goods that are no single piece are always <see cref="Available"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<UsedItemStatus>))]
public enum UsedItemStatus
{
    /// <summary>It is there.</summary>
    Available,

    /// <summary>An issued invoice sold it.</summary>
    Sold,
}

/// <summary>What wrote an entry of the margins.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MarginRecordKind>))]
public enum MarginRecordKind
{
    /// <summary>An invoice.</summary>
    Sale,

    /// <summary>A credit note, or the cancellation of an invoice: it takes the entry of the invoice back, in part or completely.</summary>
    CreditNote,

    /// <summary>A cash discount that was booked with a payment, or taken back: it changes the sales price.</summary>
    CashDiscount,
}

/// <summary>Why a line sold under the margin scheme has no margin yet.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MarginGapReason>))]
public enum MarginGapReason
{
    /// <summary>The purchase price is not known.</summary>
    PurchasePrice,

    /// <summary>The line names no item.</summary>
    Item,

    /// <summary>The invoice is in another currency than the company.</summary>
    Currency,

    /// <summary>The rate class of the line has no rate on the day of supply.</summary>
    Rate,
}

/// <summary>What is known of an item as used goods. An item nobody described has revision 0 and empty values.</summary>
public sealed record UsedItemDto
{
    /// <summary>The item.</summary>
    public required Guid Id { get; init; }

    /// <summary>The revision to send back with a change; 0 while nothing is known of it.</summary>
    public long Revision { get; init; }

    public string? ItemNumber { get; init; }

    public string? ItemName { get; init; }

    /// <summary>The key of the condition (<see cref="UsedNames.ConditionLookup"/>).</summary>
    public string? Condition { get; init; }

    public string? ConditionName { get; init; }

    /// <summary>What a customer should know of the condition (at most 4000 characters).</summary>
    public string? ConditionNote { get; init; }

    public string? SerialNumber { get; init; }

    /// <summary>Whether there is only this one: it is sold once and with quantity 1.</summary>
    public bool IsUnique { get; init; }

    /// <summary>Whether it is sold under the margin scheme (§ 25a UStG): the sales price is the final price.</summary>
    public bool MarginScheme { get; init; }

    public UsedItemStatus Status { get; init; }

    /// <summary>The invoice that sold it; null without the right to read invoices.</summary>
    public Guid? SoldDocumentId { get; init; }

    /// <summary>Whether the one who asks sees what follows; without <see cref="UsedRights.Margin"/> it is empty although it may be known.</summary>
    public bool SeesPurchase { get; init; }

    /// <summary>What one piece cost, everything included.</summary>
    public decimal? PurchasePrice { get; init; }

    public DateOnly? PurchaseDate { get; init; }

    /// <summary>The voucher the purchase price comes from.</summary>
    public Guid? VoucherId { get; init; }

    public string? VoucherNumber { get; init; }

    /// <summary>Why the purchase price cannot be changed: <c>voucher</c> or <c>sold</c>; null when it can.</summary>
    public string? PurchaseLocked { get; init; }

    /// <summary>The purchase price of the item (module items) while none is known here: a proposal, never the basis of a margin.</summary>
    public decimal? ProposedPurchasePrice { get; init; }
}

/// <summary>What a person says of an item as used goods. It replaces everything that was known.</summary>
public sealed record UsedItemInput
{
    /// <summary>The revision that was read; null checks nothing.</summary>
    public long? Revision { get; init; }

    public string? Condition { get; init; }

    public string? ConditionNote { get; init; }

    public string? SerialNumber { get; init; }

    public bool IsUnique { get; init; }

    public bool MarginScheme { get; init; }

    /// <summary>What one piece cost. Left out, the known one stays; <c>null</c> takes it away. Without <see cref="UsedRights.Margin"/> it is left out.</summary>
    public decimal? PurchasePrice
    {
        get;
        init => (field, SaysPurchasePrice) = (value, true);
    }

    /// <summary>When it was bought; left out, the known day stays, <c>null</c> takes it away.</summary>
    public DateOnly? PurchaseDate
    {
        get;
        init => (field, SaysPurchaseDate) = (value, true);
    }

    /// <summary>Whether somebody gave <see cref="PurchasePrice"/>, be it <c>null</c>.</summary>
    [JsonIgnore]
    public bool SaysPurchasePrice { get; private init; }

    /// <summary>Whether somebody gave <see cref="PurchaseDate"/>, be it <c>null</c>.</summary>
    [JsonIgnore]
    public bool SaysPurchaseDate { get; private init; }
}

/// <summary>A piece as other modules see it: what may be told to a customer. What it cost is never in it.</summary>
/// <param name="ItemAppId">The item.</param>
/// <param name="Condition">The key of the condition.</param>
/// <param name="ConditionName">Its name in the company's value list.</param>
/// <param name="ConditionNote">What a customer should know of it.</param>
/// <param name="SerialNumber">The serial number.</param>
/// <param name="IsUnique">Whether there is only this one.</param>
/// <param name="MarginScheme">Whether it is sold under the margin scheme.</param>
/// <param name="Status">Whether it can still be sold.</param>
public sealed record UsedItemInfo(
    Guid ItemAppId,
    string? Condition,
    string? ConditionName,
    string? ConditionNote,
    string? SerialNumber,
    bool IsUnique,
    bool MarginScheme,
    UsedItemStatus Status);

/// <summary>Which entries of the margins.</summary>
/// <param name="From">The first day; null for the first of the current month.</param>
/// <param name="To">The last day; null for the end of the month of <paramref name="From"/>.</param>
/// <param name="By">Which day counts.</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="PageSize">How many on a page (1 to 200).</param>
public sealed record MarginQuery(DateOnly? From = null, DateOnly? To = null, InvoiceDateKind By = InvoiceDateKind.TaxDay, int Page = 1, int PageSize = 50);

/// <summary>
/// An entry of the margins, never changed and never deleted: what an invoice, a credit note or a cash discount did to the margin of one sold line. A credit note
/// has the opposite signs, so adding everything up gives what counts.
/// </summary>
public sealed record MarginRecordDto
{
    public required Guid Id { get; init; }

    public MarginRecordKind Kind { get; init; }

    /// <summary>The invoice or credit note; for a cash discount the invoice it was taken from.</summary>
    public required Guid DocumentId { get; init; }

    /// <summary><see cref="InvoicingDocuments.Invoice"/> or <see cref="InvoicingDocuments.CreditNote"/>.</summary>
    public required string DocumentType { get; init; }

    public string? DocumentNumber { get; init; }

    /// <summary>The date of the document; for a cash discount the day of the payment.</summary>
    public DateOnly DocumentDate { get; init; }

    /// <summary>The last day of supply (the date of the document when it has none); for a cash discount the day of the payment.</summary>
    public DateOnly SupplyDate { get; init; }

    /// <summary>
    /// The day the tax counts (<see cref="InvoiceDateKind.TaxDay"/>), as the VAT return has it: of an invoice the last day of supply, of a credit note its date, of one that cancels an invoice the
    /// day of that invoice, of a cash discount the day of the payment.
    /// </summary>
    public DateOnly TaxDay { get; init; }

    /// <summary>The booking of a cash discount; null for a document.</summary>
    public Guid? PaymentId { get; init; }

    public Guid? ItemAppId { get; init; }

    public string? ItemNumber { get; init; }

    public string? Name { get; init; }

    public decimal Quantity { get; init; }

    /// <summary>What the customer pays, less every discount.</summary>
    public decimal SalePrice { get; init; }

    public decimal PurchasePrice { get; init; }

    /// <summary>Sales price less purchase price, a loss counts as zero; the tax is in it.</summary>
    public decimal Margin { get; init; }

    public decimal MarginNet { get; init; }

    public decimal MarginVat { get; init; }

    public decimal RatePercent { get; init; }
}

/// <summary>A line sold under the margin scheme whose margin cannot be worked out: the figures of its period are not complete without it.</summary>
/// <param name="Id">The missing entry: the purchase price can be added at it.</param>
/// <param name="DocumentId">The invoice.</param>
/// <param name="DocumentNumber">Its number.</param>
/// <param name="DocumentDate">Its date.</param>
/// <param name="SupplyDate">The last day of supply.</param>
/// <param name="ItemAppId">The item; null when the line names none.</param>
/// <param name="ItemNumber">Its number.</param>
/// <param name="Name">The text of the line.</param>
/// <param name="Quantity">The quantity.</param>
/// <param name="SalePrice">What the customer pays for it.</param>
/// <param name="Reason">What is missing.</param>
public sealed record MarginGapDto(
    Guid Id,
    Guid DocumentId,
    string? DocumentNumber,
    DateOnly DocumentDate,
    DateOnly SupplyDate,
    Guid? ItemAppId,
    string? ItemNumber,
    string? Name,
    decimal Quantity,
    decimal SalePrice,
    MarginGapReason Reason)
{
    /// <summary>The day its tax counts (<see cref="InvoiceDateKind.TaxDay"/>).</summary>
    public DateOnly TaxDay { get; init; }

    /// <summary>The rate of the tax in the margin: 0 when the company was a small business, so no tax is missing; null when nobody knows it.</summary>
    public decimal? RatePercent { get; init; }
}

/// <summary>What one piece of a missing entry cost.</summary>
/// <param name="PurchasePrice">The price of one piece, everything included.</param>
public sealed record MarginGapInput(decimal? PurchasePrice);

/// <summary>The sums of one rate.</summary>
/// <param name="RatePercent">The rate.</param>
/// <param name="SalePrice">What the customers pay.</param>
/// <param name="PurchasePrice">What the goods cost.</param>
/// <param name="Margin">The margins, the tax in them. It is not <paramref name="SalePrice"/> less <paramref name="PurchasePrice"/>: a loss counts as zero.</param>
/// <param name="MarginNet">The margins without the tax: the basis of the VAT return.</param>
/// <param name="MarginVat">The tax in the margins.</param>
public sealed record MarginRateTotal(decimal RatePercent, decimal SalePrice, decimal PurchasePrice, decimal Margin, decimal MarginNet, decimal MarginVat);

/// <summary>The margins of a period.</summary>
/// <param name="From">The first day.</param>
/// <param name="To">The last day.</param>
/// <param name="By">Which day put an entry into the period.</param>
/// <param name="Currency">The currency of the company; entries have no other.</param>
/// <param name="Rates">The sums per rate, the highest rate first; empty when there is no entry.</param>
/// <param name="Missing">
/// The sold lines without a margin; when there are any, the sums are not complete. By <see cref="InvoiceDateKind.TaxDay"/> these are the lines of which something counts in the period: also one sold
/// before it that a credit note or a cash discount of the period is about, and none that was taken back in the same period.
/// </param>
public sealed record MarginTotals(DateOnly From, DateOnly To, InvoiceDateKind By, string Currency, IReadOnlyList<MarginRateTotal> Rates, IReadOnlyList<MarginGapDto> Missing)
{
    /// <summary>The margins of every rate.</summary>
    public decimal Margin => Rates.Sum(r => r.Margin);

    /// <summary>The margins without the tax.</summary>
    public decimal MarginNet => Rates.Sum(r => r.MarginNet);

    /// <summary>The tax in the margins.</summary>
    public decimal MarginVat => Rates.Sum(r => r.MarginVat);
}

/// <summary>The tax in the margins of an invoice as it was issued, before any credit note or cash discount.</summary>
/// <param name="InvoiceId">The invoice.</param>
/// <param name="Tax">The tax; null while the margin of one of its lines is not known.</param>
public sealed record InvoiceMarginTax(Guid InvoiceId, decimal? Tax);
