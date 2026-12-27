using System.Globalization;
using System.Text.Json.Serialization;
using MatBiz.Domain.Payments;

namespace MatBiz.Domain.Datev;

/// <summary>Whether the company takes off the tax a supplier billed, on the day a record counts.</summary>
public enum DatevInputTax
{
    /// <summary>It does.</summary>
    Deducted,

    /// <summary>It does not (a small business): what suppliers bill is expense with the tax in it.</summary>
    None,

    /// <summary>It does not now, and nobody kept whether it did then: a tax that would be taken off is a gap.</summary>
    Unknown,
}

/// <summary>What an account of the assignment is for. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DatevPurpose>))]
public enum DatevPurpose
{
    /// <summary>Sales, per tax case and rate.</summary>
    Revenue,

    /// <summary>What suppliers bill, per cost category, tax case and rate.</summary>
    Expense,

    /// <summary>Bank, till and the like, per method of payment.</summary>
    Money,

    /// <summary>Cash discount customers take, per tax case and rate.</summary>
    DiscountGranted,

    /// <summary>Cash discount of suppliers, per tax case and rate.</summary>
    DiscountReceived,

    /// <summary>The one account of all customers.</summary>
    DebtorCollective,

    /// <summary>The one account of all suppliers.</summary>
    CreditorCollective,

    /// <summary>What an amount to pay was rounded by.</summary>
    Rounding,

    /// <summary>Written-off rests, per tax case and rate. Without an account they are not exported.</summary>
    WriteOff,

    /// <summary>Dunning fees and interest customers paid. Without an account they are not exported.</summary>
    Fee,
}

/// <summary>On which side a contact has its account. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DatevRole>))]
public enum DatevRole
{
    /// <summary>A customer.</summary>
    Debtor,

    /// <summary>A supplier.</summary>
    Creditor,
}

/// <summary>Whether contacts have accounts of their own. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DatevPartyMode>))]
public enum DatevPartyMode
{
    /// <summary>One account for all customers and one for all suppliers.</summary>
    Collective,

    /// <summary>An account per contact, given with its first export and never changed.</summary>
    Individual,
}

/// <summary>The chart of accounts of the tax adviser. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DatevChart>))]
public enum DatevChart
{
    /// <summary>One of its own: every account is entered by hand.</summary>
    None,

    /// <summary>SKR03.</summary>
    Skr03,

    /// <summary>SKR04.</summary>
    Skr04,
}

/// <summary>What an export takes. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DatevSource>))]
public enum DatevSource
{
    /// <summary>Issued invoices and credit notes.</summary>
    Invoices,

    /// <summary>Approved invoices and credit notes of suppliers.</summary>
    SupplierInvoices,

    /// <summary>What customers paid, with cash discount, write-offs and fees.</summary>
    Payments,

    /// <summary>What was paid to suppliers, with cash discount.</summary>
    SupplierPayments,
}

/// <summary>What was exported of a record. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DatevRecordKind>))]
public enum DatevRecordKind
{
    /// <summary>An invoice or credit note of the company.</summary>
    Invoice,

    /// <summary>An invoice or credit note of a supplier.</summary>
    SupplierInvoice,

    /// <summary>A booking at a customer without what it wrote off.</summary>
    Payment,

    /// <summary>What such a booking wrote off: exported as soon as there is an account for it, maybe later than the rest.</summary>
    WriteOff,

    /// <summary>A booking at a supplier.</summary>
    SupplierPayment,
}

/// <summary>
/// The place of an account in the assignment: its purpose and what it is for. Null means "every one"; an empty cost category or method means "without one".
/// </summary>
/// <param name="Purpose">What for.</param>
/// <param name="CaseKey">The tax case; null for every one.</param>
/// <param name="Percent">The rate; null for every one.</param>
/// <param name="CostCategory">The cost category (<c>purchasing.costCategory</c>); empty for lines without one, null for every one.</param>
/// <param name="PaymentMethod">The method of payment; empty for payments without one.</param>
public sealed record DatevSlot(DatevPurpose Purpose, string? CaseKey = null, decimal? Percent = null, string? CostCategory = null, string? PaymentMethod = null)
{
    private const char Between = '~';
    private const string Without = "-";

    /// <summary>The place as one word for an address or a client: <c>Expense~input~19~goods~</c>. <see cref="Parse"/> reads it.</summary>
    public string Key => string.Join(
        Between, Purpose.ToString(), CaseKey, Percent?.ToString("0.##", CultureInfo.InvariantCulture), CostCategory is "" ? Without : CostCategory, PaymentMethod is "" ? Without : PaymentMethod);

    /// <summary>The place a <see cref="Key"/> names; null for anything else.</summary>
    public static DatevSlot? Parse(string? key)
    {
        var parts = key?.Split(Between) ?? [];
        if (parts.Length != 5 || !Enum.TryParse<DatevPurpose>(parts[0], out var purpose) || !Enum.IsDefined(purpose) || parts[0] != purpose.ToString())
        {
            return null;
        }

        decimal? percent = null;
        if (parts[2].Length > 0)
        {
            if (!decimal.TryParse(parts[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            {
                return null;
            }

            percent = number;
        }

        return new DatevSlot(purpose, Null(parts[1]), percent, Null(parts[3]) is Without ? string.Empty : Null(parts[3]), Null(parts[4]) is Without ? string.Empty : Null(parts[4]));

        static string? Null(string text) => text.Length == 0 ? null : text;
    }
}

/// <summary>An account of the assignment.</summary>
/// <param name="Slot">What it is for.</param>
/// <param name="Account">Its number: digits only.</param>
/// <param name="Automatic">DATEV works the tax out from the account itself, so no tax key is written.</param>
/// <param name="TaxKey">The tax key (BU-Schluessel) instead of the one of the tax case; null for that one.</param>
/// <param name="Confirmed">Whether a person saved it; false for one of a template nobody looked at.</param>
public sealed record DatevAccountRow(DatevSlot Slot, string Account, bool Automatic = false, string? TaxKey = null, bool Confirmed = false);

/// <summary>Where goods or services went, for the columns of the EU of a booking.</summary>
/// <param name="Country">The country as ISO code.</param>
/// <param name="VatId">The VAT ID of the customer; null for none.</param>
public sealed record DatevDestination(string? Country, string? VatId);

/// <summary>What a document has of one tax case and rate (and cost category): the amount a booking is made of.</summary>
/// <param name="TaxCase">The key of the tax case.</param>
/// <param name="Percent">The rate.</param>
/// <param name="Gross">Net and tax with their sign; without the tax the company owes itself.</param>
/// <param name="CostCategory">The cost category of a purchase; null for a sale.</param>
/// <param name="Tax">What of it the document states as tax; null when nobody says.</param>
/// <param name="Lines">How many lines of the document it is made of: each may have rounded its tax.</param>
public sealed record DatevAmount(string TaxCase, decimal Percent, decimal Gross, string? CostCategory = null, decimal? Tax = null, int Lines = 0);

/// <summary>What a document states as tax against what DATEV works out of its bookings, for one tax case and rate.</summary>
/// <param name="TaxCase">The key of the tax case.</param>
/// <param name="Percent">The rate.</param>
/// <param name="Difference">Stated less worked out.</param>
/// <param name="IsRounding">Whether rounding explains it: a cent per line, two at least.</param>
public sealed record DatevTaxDifference(string TaxCase, decimal Percent, decimal Difference, bool IsRounding);

/// <summary>An issued or approved document as the rules take it.</summary>
public sealed record DatevDocument
{
    public required Guid Id { get; init; }

    /// <summary><see cref="DatevRecordKind.Invoice"/> or <see cref="DatevRecordKind.SupplierInvoice"/>.</summary>
    public DatevRecordKind Kind { get; init; }

    /// <summary>Our number.</summary>
    public required string Number { get; init; }

    /// <summary>The number of the document it takes back; null for none.</summary>
    public string? CounterOf { get; init; }

    public DateOnly Date { get; init; }

    /// <summary>The day its tax counts.</summary>
    public DateOnly TaxDay { get; init; }

    /// <summary>The account of the customer or supplier; empty while it has none.</summary>
    public string Party { get; init; } = string.Empty;

    /// <summary>The day of the paper whose address of the customer or supplier it has: a document that takes one back has the address of that one.</summary>
    public DateOnly PartyDay { get; init; }

    /// <summary>Whether the tax on a purchase is taken off.</summary>
    public DatevInputTax InputTax { get; init; }

    /// <summary>The text of its bookings.</summary>
    public string? Text { get; init; }

    public required string Currency { get; init; }

    /// <summary>What the document adds up to: what its bookings have to give to the cent.</summary>
    public decimal Total { get; init; }

    /// <summary>What of it is the rounding of the amount to pay.</summary>
    public decimal Rounding { get; init; }

    public IReadOnlyList<DatevAmount> Amounts { get; init; } = [];

    /// <summary>Where it went; null for a purchase.</summary>
    public DatevDestination? Destination { get; init; }
}

/// <summary>What a line of a payment is.</summary>
public enum DatevPaymentPart
{
    /// <summary>Money for a document.</summary>
    Money,

    /// <summary>Cash discount.</summary>
    Discount,

    /// <summary>A rest written off.</summary>
    WriteOff,
}

/// <summary>What a payment did to one document.</summary>
/// <param name="Part">What.</param>
/// <param name="Number">Our number of the document.</param>
/// <param name="Amount">How much, with its sign.</param>
/// <param name="Taxes">Cash discount and write-offs per tax case and rate.</param>
/// <param name="Destination">Where the document went.</param>
/// <param name="Party">The account the document was exported on; null for the one of the payment.</param>
public sealed record DatevPaymentLine(DatevPaymentPart Part, string? Number, decimal Amount, IReadOnlyList<TaxPart> Taxes, DatevDestination? Destination = null, string? Party = null);

/// <summary>A payment as the rules take it: of a customer, or to a supplier.</summary>
public sealed record DatevPayment
{
    public required Guid Id { get; init; }

    /// <summary><see cref="DatevRecordKind.Payment"/> or <see cref="DatevRecordKind.SupplierPayment"/>.</summary>
    public DatevRecordKind Kind { get; init; }

    public DateOnly Date { get; init; }

    /// <summary>The money: above zero when a customer paid or a supplier was paid, below when it went back, zero when none moved.</summary>
    public decimal Amount { get; init; }

    /// <summary>What of the money that came in earlier is a dunning fee.</summary>
    public decimal Fee { get; init; }

    /// <summary>The method; empty for none.</summary>
    public string Method { get; init; } = string.Empty;

    /// <summary>The account of the customer or supplier for what belongs to no exported document; empty while it has none.</summary>
    public string Party { get; init; } = string.Empty;

    /// <summary>Whether the tax in a cash discount of a supplier was taken off.</summary>
    public DatevInputTax InputTax { get; init; }

    public string? Text { get; init; }

    /// <summary>The day the bank has booked the money when it is another one than <see cref="Date"/>: the posting text begins with it, for the line of the bank is found by it.</summary>
    public DateOnly? PaidOn { get; init; }

    public required string Currency { get; init; }

    public IReadOnlyList<DatevPaymentLine> Lines { get; init; } = [];
}

/// <summary>A line of the booking batch.</summary>
public sealed record DatevBooking
{
    /// <summary>The record it comes from.</summary>
    public Guid RecordId { get; init; }

    public DatevRecordKind Kind { get; init; }

    /// <summary>What the account beside the personal account is for.</summary>
    public DatevPurpose Purpose { get; init; }

    /// <summary>The amount, above zero.</summary>
    public required decimal Amount { get; init; }

    /// <summary>Whether <see cref="Account"/> is debited; else it is credited.</summary>
    public bool Debit { get; init; }

    public required string Currency { get; init; }

    /// <summary>The account ("Konto"): <see cref="Debit"/> is about this one.</summary>
    public required string Account { get; init; }

    /// <summary>The other account ("Gegenkonto"): the tax key belongs to it.</summary>
    public required string Contra { get; init; }

    /// <summary>The tax key with four digits; empty for none.</summary>
    public string TaxKey { get; init; } = string.Empty;

    public DateOnly Date { get; init; }

    /// <summary>The number of the document ("Belegfeld 1"): what clears an open item.</summary>
    public string Reference { get; init; } = string.Empty;

    /// <summary>The number of the document it takes back ("Belegfeld 2").</summary>
    public string CounterOf { get; init; } = string.Empty;

    public string Text { get; init; } = string.Empty;

    /// <summary>The VAT ID of the customer, or the country of a distance sale.</summary>
    public string Destination { get; init; } = string.Empty;

    /// <summary>The rate of the country of a distance sale; null for none.</summary>
    public decimal? DestinationPercent { get; init; }

    /// <summary>The day the tax counts; null when it is not written.</summary>
    public DateOnly? TaxDay { get; init; }

    /// <summary>The amount with a sign: above zero when <see cref="Account"/> is debited.</summary>
    public decimal Signed => Debit ? Amount : -Amount;
}

/// <summary>What keeps a record out of the file. While there is one, nothing is exported.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DatevGapCode>))]
public enum DatevGapCode
{
    /// <summary>The number of the tax adviser is missing.</summary>
    ConsultantMissing,

    /// <summary>The number of the client is missing.</summary>
    ClientMissing,

    /// <summary>There is no account for something.</summary>
    AccountMissing,

    /// <summary>There is an account, but no tax key says how it is taxed.</summary>
    KeyMissing,

    /// <summary>The bookings of a record do not add up to it.</summary>
    SumDiffers,

    /// <summary>Two documents would have the same number in the file.</summary>
    NumberTwice,

    /// <summary>The range of the personal accounts is used up.</summary>
    RangeFull,

    /// <summary>The company is a small business now, and nobody kept whether it took input tax off when the record counted.</summary>
    InputTaxUnclear,
}

/// <summary>Something that is missing for a record.</summary>
/// <param name="Code">What.</param>
/// <param name="Slot">The account that is missing; null for something else.</param>
/// <param name="RecordId">The record.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Number">Its number; null for a payment without a document.</param>
public sealed record DatevGap(DatevGapCode Code, DatevSlot? Slot, Guid RecordId, DatevRecordKind Kind, string? Number);

/// <summary>What the rules made of a record.</summary>
/// <param name="Bookings">Its bookings.</param>
/// <param name="Gaps">What is missing.</param>
/// <param name="LeftOut">
/// What is not booked and stops nothing: write-offs and fees without an account; a document or cash discount (<see cref="DatevPurpose.Revenue"/>, <see cref="DatevPurpose.Expense"/> and the discounts) whose
/// tax does not fit its rate, for DATEV would work out another one. With their sign.
/// </param>
public sealed record DatevOutcome(IReadOnlyList<DatevBooking> Bookings, IReadOnlyList<DatevGap> Gaps, IReadOnlyList<(DatevPurpose Purpose, decimal Amount)> LeftOut);
