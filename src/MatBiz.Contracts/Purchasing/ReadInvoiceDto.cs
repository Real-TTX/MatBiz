using System.Text.Json.Serialization;

namespace MatBiz.Contracts.Purchasing;

/// <summary>What kind of paper a file is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReadInvoiceKind>))]
public enum ReadInvoiceKind
{
    /// <summary>An invoice.</summary>
    Invoice,

    /// <summary>A credit note: its amounts are negative here, whatever sign the file has.</summary>
    CreditNote,
}

/// <summary>
/// What was read of an invoice of a supplier (W-04): of its XML, of the text of a PDF, or by a recogniser (<c>IInvoiceRecognizer</c>). Everything may be
/// missing but the source; nothing is checked, nothing is worked out. The amounts are those of the file, those of a credit note negative.
/// </summary>
public sealed record ReadInvoiceDto
{
    /// <summary>How it was read (<see cref="InvoiceSources"/>).</summary>
    public required string Source { get; init; }

    /// <summary>Whether the values come from structured data of the supplier (XML); false for a guess a person has to look at.</summary>
    public bool Exact { get; init; }

    /// <summary>The syntax of the XML: <c>CII</c> or <c>UBL</c>; null without one.</summary>
    public string? Syntax { get; init; }

    /// <summary>The profile the XML names (BT-24, <c>urn:cen.eu:en16931:2017#compliant#…</c>).</summary>
    public string? Profile { get; init; }

    public ReadInvoiceKind Kind { get; init; }

    /// <summary>The supplier.</summary>
    public ReadPartyDto? Seller { get; init; }

    /// <summary>Whom the invoice is for.</summary>
    public ReadPartyDto? Buyer { get; init; }

    /// <summary>The number of the supplier (BT-1).</summary>
    public string? Number { get; init; }

    public DateOnly? InvoiceDate { get; init; }

    /// <summary>The day of supply, or the first one of a period.</summary>
    public DateOnly? SupplyDate { get; init; }

    public DateOnly? SupplyDateTo { get; init; }

    public DateOnly? DueDate { get; init; }

    /// <summary>The number of our order (BT-13).</summary>
    public string? OrderReference { get; init; }

    /// <summary>The number of the invoice a credit note corrects (BT-25).</summary>
    public string? PrecedingInvoice { get; init; }

    /// <summary>ISO 4217.</summary>
    public string? Currency { get; init; }

    /// <summary>The lines in their order; empty with <see cref="LinesOmitted"/>.</summary>
    public IReadOnlyList<ReadLineDto> Lines { get; init; } = [];

    /// <summary>The file has more lines than a document takes, or names none: only the amounts per tax are there.</summary>
    public bool LinesOmitted { get; init; }

    /// <summary>The discounts and extra costs of the whole document (BG-20, BG-21).</summary>
    public IReadOnlyList<ReadAllowanceDto> Allowances { get; init; } = [];

    /// <summary>The tax per category and rate (BG-23).</summary>
    public IReadOnlyList<ReadTaxDto> Taxes { get; init; } = [];

    /// <summary>The totals; null when the file has none.</summary>
    public ReadTotalsDto? Totals { get; init; }

    /// <summary>The terms of payment as the supplier wrote them.</summary>
    public string? PaymentTerms { get; init; }

    /// <summary>The cash discount in percent the terms name in a form a machine reads (<c>#SKONTO#…#</c>); zero for none.</summary>
    public decimal CashDiscountPercent { get; init; }

    /// <summary>The days of the cash discount from the date of the invoice.</summary>
    public int CashDiscountDays { get; init; }

    /// <summary>The amount the cash discount of the paper is for when that is only a part of the invoice; it is not taken over then, percent and days are 0.</summary>
    public decimal? CashDiscountBase { get; init; }

    /// <summary>The notes of the supplier.</summary>
    public string? Note { get; init; }

    /// <summary>Only the first pages of the file were looked at: lines and totals may be missing (C-06).</summary>
    public bool IsPartial { get; init; }

    /// <summary>A line or an amount at 0 % is one whose tax the reader does not know: the invoice names neither a tax nor a reason (C-06).</summary>
    public bool IsTaxOpen { get; init; }
}

/// <summary>The supplier or the buyer in a <see cref="ReadInvoiceDto"/>.</summary>
public sealed record ReadPartyDto
{
    public string? Name { get; init; }

    public string? Street { get; init; }

    public string? Street2 { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    /// <summary>The country as ISO code.</summary>
    public string? Country { get; init; }

    public string? VatId { get; init; }

    public string? TaxNumber { get; init; }

    public string? Email { get; init; }

    public string? Iban { get; init; }

    public string? Bic { get; init; }
}

/// <summary>A line in a <see cref="ReadInvoiceDto"/>.</summary>
public sealed record ReadLineDto
{
    /// <summary>The number the supplier has for the item (BT-155).</summary>
    public string? SellerSku { get; init; }

    /// <summary>Our number for the item, when the supplier names it (BT-156).</summary>
    public string? BuyerSku { get; init; }

    /// <summary>The barcode (GTIN, BT-157).</summary>
    public string? Barcode { get; init; }

    public string? Name { get; init; }

    public string? Description { get; init; }

    public decimal Quantity { get; init; }

    /// <summary>The unit as we write it (<c>Stk</c>), or the code of the file when MatBiz has no word for it.</summary>
    public string? Unit { get; init; }

    /// <summary>The net price of <see cref="PriceQuantity"/> units (BT-146).</summary>
    public decimal UnitPrice { get; init; }

    /// <summary>The quantity the price is for (BT-149); 1 for most.</summary>
    public decimal PriceQuantity { get; init; } = 1m;

    /// <summary>What the discounts (below zero) and extra costs (above zero) of the line add to quantity times price.</summary>
    public decimal Adjustment { get; init; }

    /// <summary>The net amount of the line after its discounts and extra costs (BT-131).</summary>
    public decimal Net { get; init; }

    /// <summary>The category of the tax (<c>S</c>, <c>AE</c>, <c>K</c> …, UNTDID 5305).</summary>
    public string? TaxCategory { get; init; }

    public decimal TaxPercent { get; init; }

    /// <summary>The number of our order at this line, when the file names one per line.</summary>
    public string? OrderReference { get; init; }
}

/// <summary>A discount or an extra cost of a whole document in a <see cref="ReadInvoiceDto"/>.</summary>
/// <param name="IsCharge">An extra cost (freight); else a discount.</param>
/// <param name="Amount">The net amount: above zero on an invoice, below it on a credit note; a discount takes it off, an extra cost adds it.</param>
/// <param name="Reason">What it is.</param>
/// <param name="TaxCategory">The category of its tax.</param>
/// <param name="TaxPercent">Its rate.</param>
public sealed record ReadAllowanceDto(bool IsCharge, decimal Amount, string? Reason, string? TaxCategory, decimal TaxPercent);

/// <summary>The tax of one category and rate in a <see cref="ReadInvoiceDto"/>.</summary>
/// <param name="Category">The category (UNTDID 5305).</param>
/// <param name="Percent">The rate.</param>
/// <param name="Net">The net amount.</param>
/// <param name="Tax">The tax.</param>
/// <param name="ExemptionReason">Why there is none.</param>
public sealed record ReadTaxDto(string Category, decimal Percent, decimal Net, decimal Tax, string? ExemptionReason = null);

/// <summary>The totals in a <see cref="ReadInvoiceDto"/>.</summary>
/// <param name="Lines">The sum of the lines (BT-106).</param>
/// <param name="Net">The net total (BT-109).</param>
/// <param name="Tax">The tax (BT-110).</param>
/// <param name="Gross">The gross total (BT-112).</param>
/// <param name="Prepaid">What was paid before (BT-113).</param>
/// <param name="Rounding">What the amount to pay was rounded by (BT-114).</param>
/// <param name="Payable">The amount to pay (BT-115).</param>
public sealed record ReadTotalsDto(decimal? Lines, decimal? Net, decimal? Tax, decimal? Gross, decimal Prepaid = 0m, decimal Rounding = 0m, decimal? Payable = null);
