namespace MatBiz.Rendering.EInvoicing;

/// <summary>What an e-invoice is written as: ZUGFeRD in the profile EN 16931 (CII, inside a PDF/A-3) or XRechnung (CII, plain XML).</summary>
public enum EInvoiceProfile
{
    /// <summary>ZUGFeRD / Factur-X, profile EN 16931 (formerly "Comfort"): the XML goes into the PDF as <c>factur-x.xml</c>.</summary>
    ZugferdEn16931,

    /// <summary>XRechnung (German CIUS of EN 16931) in the syntax CII: the XML is the invoice, a PDF is only a copy to read.</summary>
    XRechnung,
}

/// <summary>The kind of an e-invoice: its type code (UNTDID 1001).</summary>
public enum EInvoiceKind
{
    /// <summary>A commercial invoice (380).</summary>
    Invoice,

    /// <summary>A credit note (381); its amounts are positive.</summary>
    CreditNote,

    /// <summary>A corrected invoice (384), e.g. a cancellation, with negative quantities; it names the invoice it corrects.</summary>
    Correction,
}

/// <summary>The VAT category of EN 16931 (UNCL 5305), as the tax case of the document gives it.</summary>
public enum EInvoiceCategory
{
    /// <summary>Standard rate.</summary>
    S,

    /// <summary>Zero rated.</summary>
    Z,

    /// <summary>Exempt from tax.</summary>
    E,

    /// <summary>Reverse charge: the buyer owes the tax.</summary>
    AE,

    /// <summary>Intra-community supply.</summary>
    K,

    /// <summary>Export outside the EU.</summary>
    G,

    /// <summary>Outside the scope of VAT.</summary>
    O,
}

/// <summary>
/// An e-invoice as plain values (V-08): everything comes computed, the writer computes nothing and decides no tax. Amounts are net, also for a
/// document entered with gross prices (the one who builds it turns them into net amounts whose sums agree with the document).
/// </summary>
public sealed record EInvoiceData
{
    /// <summary>The number of the invoice (BT-1).</summary>
    public required string Number { get; init; }

    /// <summary>Invoice, credit note or correction (BT-3).</summary>
    public EInvoiceKind Kind { get; init; } = EInvoiceKind.Invoice;

    /// <summary>The date of the invoice (BT-2).</summary>
    public required DateOnly IssueDate { get; init; }

    /// <summary>The date of supply (BT-72); null when a period is given or nothing is known.</summary>
    public DateOnly? SupplyDate { get; init; }

    /// <summary>The first day of the period of supply (BT-73).</summary>
    public DateOnly? PeriodStart { get; init; }

    /// <summary>The last day of the period of supply (BT-74).</summary>
    public DateOnly? PeriodEnd { get; init; }

    /// <summary>The due date (BT-9).</summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>The currency (ISO 4217, BT-5).</summary>
    public string Currency { get; init; } = "EUR";

    /// <summary>The language of the texts the writer adds itself (the reason of a discount, the payment means): <c>de</c> or <c>en</c>.</summary>
    public string Language { get; init; } = "de";

    /// <summary>The buyer reference (BT-10), for public buyers the Leitweg-ID.</summary>
    public string? BuyerReference { get; init; }

    /// <summary>The buyer's order reference (BT-13).</summary>
    public string? OrderReference { get; init; }

    /// <summary>The seller's order reference (BT-14), the number of the order confirmation.</summary>
    public string? SalesOrderReference { get; init; }

    /// <summary>The number of the invoice a correction or credit note refers to (BT-25).</summary>
    public string? CorrectedInvoiceNumber { get; init; }

    /// <summary>The date of that invoice (BT-26).</summary>
    public DateOnly? CorrectedInvoiceDate { get; init; }

    /// <summary>The notes on the invoice (BT-22) in their order: what the paper says besides the positions (subject, introduction, lines of text, closing text).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>The seller (BG-4).</summary>
    public required EInvoiceParty Seller { get; init; }

    /// <summary>The buyer (BG-7).</summary>
    public required EInvoiceParty Buyer { get; init; }

    /// <summary>Where the goods go (BG-13); null: not given (an intra-community supply then goes to the country of the buyer).</summary>
    public EInvoiceAddress? DeliverTo { get; init; }

    /// <summary>The positions (BG-25), lines of text left out.</summary>
    public IReadOnlyList<EInvoiceLine> Lines { get; init; } = [];

    /// <summary>The discounts of the whole document (BG-20), one per category and rate.</summary>
    public IReadOnlyList<EInvoiceAllowance> Allowances { get; init; } = [];

    /// <summary>The tax breakdown (BG-23), one per category and rate.</summary>
    public IReadOnlyList<EInvoiceTax> Taxes { get; init; } = [];

    /// <summary>The totals (BG-22).</summary>
    public required EInvoiceTotals Totals { get; init; }

    /// <summary>The terms of payment (BT-20) with the cash discount; null for none.</summary>
    public EInvoicePaymentTerms? PaymentTerms { get; init; }

    /// <summary>The accounts to pay to (BG-17), by credit transfer.</summary>
    public IReadOnlyList<EInvoiceBankAccount> BankAccounts { get; init; } = [];

    /// <summary>The reference the payment carries (BT-83): the QR or creditor reference of a Swiss payment part (X-04); null for none.</summary>
    public string? PaymentReference { get; init; }
}

/// <summary>An address of an e-invoice.</summary>
/// <param name="Street">Street and house number.</param>
/// <param name="Street2">A second line.</param>
/// <param name="PostalCode">The postal code.</param>
/// <param name="City">The city.</param>
/// <param name="Country">The country as ISO 3166 code (<c>DE</c>).</param>
/// <param name="Name">The name of the place (deliver to); null for the party's own address.</param>
public sealed record EInvoiceAddress(string? Street, string? Street2, string? PostalCode, string? City, string? Country, string? Name = null);

/// <summary>Seller or buyer of an e-invoice.</summary>
public sealed record EInvoiceParty
{
    /// <summary>The name (BT-27, BT-44), with its second line (the owner behind a trade name, the department of an authority).</summary>
    public required string Name { get; init; }

    /// <summary>The number the seller knows the buyer under (BT-46); for the seller unused.</summary>
    public string? Id { get; init; }

    /// <summary>The postal address (BG-5, BG-8).</summary>
    public required EInvoiceAddress Address { get; init; }

    /// <summary>The VAT identification number (BT-31, BT-48).</summary>
    public string? VatId { get; init; }

    /// <summary>The tax number (BT-32), for the seller.</summary>
    public string? TaxNumber { get; init; }

    /// <summary>The person to contact (BT-41, BT-56).</summary>
    public string? ContactName { get; init; }

    /// <summary>The phone of the contact (BT-42, BT-57).</summary>
    public string? Phone { get; init; }

    /// <summary>The e-mail of the contact (BT-43, BT-58).</summary>
    public string? Email { get; init; }

    /// <summary>The electronic address (BT-34, BT-49): an e-mail address, the scheme <c>EM</c>.</summary>
    public string? ElectronicAddress { get; init; }
}

/// <summary>A position of an e-invoice (BG-25).</summary>
public sealed record EInvoiceLine
{
    /// <summary>The id of the line (BT-126): its number on the paper (items counted, lines of text not).</summary>
    public required string Id { get; init; }

    /// <summary>The seller's item number (BT-155).</summary>
    public string? ItemNumber { get; init; }

    /// <summary>The name (BT-153).</summary>
    public required string Name { get; init; }

    /// <summary>The description (BT-154), with what extensions of lines print under the position (serial numbers).</summary>
    public string? Description { get; init; }

    /// <summary>The quantity (BT-129); negative in a cancellation.</summary>
    public decimal Quantity { get; init; }

    /// <summary>The unit as entered (<c>Stk</c>, <c>Std</c>, <c>HUR</c>); the writer makes the code of UN/ECE Recommendation 20 of it (<see cref="EInvoiceWriter.Unit"/>).</summary>
    public string? Unit { get; init; }

    /// <summary>The net price of one unit before the discount of the position (BT-148/BT-146).</summary>
    public decimal NetUnitPrice { get; init; }

    /// <summary>The discount of the position in percent; 0 for none.</summary>
    public decimal DiscountPercent { get; init; }

    /// <summary>What the discount of the position takes off (BT-136); 0 for none.</summary>
    public decimal DiscountAmount { get; init; }

    /// <summary>The net amount of the line (BT-131), after its discount.</summary>
    public decimal Net { get; init; }

    /// <summary>The VAT category (BT-151).</summary>
    public EInvoiceCategory Category { get; init; }

    /// <summary>The VAT rate (BT-152); 0 for every category but <see cref="EInvoiceCategory.S"/>.</summary>
    public decimal Percent { get; init; }
}

/// <summary>A discount of the whole document for one category and rate (BG-20).</summary>
/// <param name="Category">The VAT category (BT-95).</param>
/// <param name="Percent">The VAT rate (BT-96).</param>
/// <param name="Amount">What it takes off (BT-92).</param>
/// <param name="BaseAmount">What it was worked out on (BT-93); null when it is an amount.</param>
/// <param name="DiscountPercent">The percent of the discount (BT-94); null when it is an amount.</param>
/// <param name="Reason">Its reason (BT-97); null: "Rabatt"/"Discount".</param>
public sealed record EInvoiceAllowance(EInvoiceCategory Category, decimal Percent, decimal Amount, decimal? BaseAmount = null, decimal? DiscountPercent = null, string? Reason = null);

/// <summary>A line of the tax breakdown (BG-23).</summary>
/// <param name="Category">The VAT category (BT-118).</param>
/// <param name="Percent">The rate (BT-119).</param>
/// <param name="Basis">The net amount taxed (BT-116).</param>
/// <param name="Tax">The tax (BT-117).</param>
/// <param name="ExemptionReason">Why there is no tax (BT-120): the mandatory note of the tax case; null for S and Z.</param>
/// <param name="ExemptionCode">The VATEX code (BT-121); null for none.</param>
public sealed record EInvoiceTax(EInvoiceCategory Category, decimal Percent, decimal Basis, decimal Tax, string? ExemptionReason = null, string? ExemptionCode = null);

/// <summary>The totals of an e-invoice (BG-22).</summary>
/// <param name="LineTotal">The sum of the net amounts of the lines (BT-106).</param>
/// <param name="AllowanceTotal">The sum of the discounts of the document (BT-107).</param>
/// <param name="TaxBasis">The total without tax (BT-109).</param>
/// <param name="TaxTotal">The tax (BT-110).</param>
/// <param name="GrandTotal">The total with tax (BT-112).</param>
/// <param name="DuePayable">What is to be paid (BT-115): <see cref="GrandTotal"/> plus <see cref="Rounding"/>.</param>
public sealed record EInvoiceTotals(decimal LineTotal, decimal AllowanceTotal, decimal TaxBasis, decimal TaxTotal, decimal GrandTotal, decimal DuePayable)
{
    /// <summary>The rounding of the amount to pay (BT-114; X-04: CHF to 0.05); 0 writes none.</summary>
    public decimal Rounding { get; init; }
}

/// <summary>The terms of payment.</summary>
/// <param name="Text">The terms as text (BT-20), e.g. "Zahlbar bis 31.01.2027"; the line of the cash discount is added by the writer.</param>
/// <param name="CashDiscountPercent">The cash discount in percent; 0 for none.</param>
/// <param name="CashDiscountDays">The days of the cash discount.</param>
public sealed record EInvoicePaymentTerms(string? Text, decimal CashDiscountPercent = 0m, int CashDiscountDays = 0);

/// <summary>An account to pay to (BG-17).</summary>
/// <param name="Iban">The IBAN (BT-84).</param>
/// <param name="Bic">The BIC (BT-86).</param>
/// <param name="BankName">The name of the bank.</param>
/// <param name="AccountHolder">The holder of the account (BT-85).</param>
public sealed record EInvoiceBankAccount(string Iban, string? Bic = null, string? BankName = null, string? AccountHolder = null);
