namespace MatBiz.Rendering.EInvoicing;

/// <summary>Where the values of a <see cref="ReadInvoice"/> come from.</summary>
public enum ReadInvoiceOrigin
{
    /// <summary>An XML file (XRechnung).</summary>
    Xml,

    /// <summary>The XML inside a PDF (ZUGFeRD, Factur-X).</summary>
    PdfXml,

    /// <summary>The text of a PDF: a guess.</summary>
    PdfText,
}

/// <summary>
/// What <see cref="EInvoiceReader"/> found in a file (W-04), in plain values. Nothing is checked and nothing decided: what the file does not say is null.
/// The amounts and quantities of a credit note are negative, whatever sign the file gives them.
/// </summary>
public sealed record ReadInvoice
{
    public required ReadInvoiceOrigin Origin { get; init; }

    /// <summary>Whether the values are structured data; false for a guess.</summary>
    public bool IsExact => Origin != ReadInvoiceOrigin.PdfText;

    /// <summary><c>CII</c> or <c>UBL</c>; null for a guess.</summary>
    public string? Syntax { get; init; }

    /// <summary>The profile the file names (BT-24).</summary>
    public string? Profile { get; init; }

    public bool IsCreditNote { get; init; }

    public ReadInvoiceParty? Seller { get; init; }

    public ReadInvoiceParty? Buyer { get; init; }

    public string? Number { get; init; }

    public DateOnly? InvoiceDate { get; init; }

    public DateOnly? SupplyDate { get; init; }

    public DateOnly? SupplyDateTo { get; init; }

    public DateOnly? DueDate { get; init; }

    /// <summary>The number of the order (BT-13).</summary>
    public string? OrderReference { get; init; }

    /// <summary>The invoice a credit note or a correction is about (BT-25).</summary>
    public string? PrecedingInvoice { get; init; }

    public string? Currency { get; init; }

    public IReadOnlyList<ReadInvoiceLine> Lines { get; init; } = [];

    /// <summary>The file has more lines than <see cref="EInvoiceReadOptions.MaxLines"/>, or none although it has amounts: only those per tax are there.</summary>
    public bool LinesOmitted { get; init; }

    public IReadOnlyList<ReadInvoiceAllowance> Allowances { get; init; } = [];

    public IReadOnlyList<ReadInvoiceTax> Taxes { get; init; } = [];

    public ReadInvoiceTotals? Totals { get; init; }

    /// <summary>A guess that did not see the whole file: it has more pages than are looked at (C-06).</summary>
    public bool IsPartial { get; init; }

    /// <summary>The terms of payment in words, without the line a machine reads.</summary>
    public string? PaymentTerms { get; init; }

    public decimal CashDiscountPercent { get; init; }

    public int CashDiscountDays { get; init; }

    /// <summary>What the cash discount of the terms is for when that is not the whole amount due: percent and days are 0 then, for the document has one for all of it.</summary>
    public decimal? CashDiscountBase { get; init; }

    public string? Note { get; init; }
}

/// <summary>A party of a <see cref="ReadInvoice"/>.</summary>
public sealed record ReadInvoiceParty
{
    public string? Name { get; init; }

    public string? Street { get; init; }

    public string? Street2 { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    public string? Country { get; init; }

    public string? VatId { get; init; }

    public string? TaxNumber { get; init; }

    public string? Email { get; init; }

    public string? Iban { get; init; }

    public string? Bic { get; init; }
}

/// <summary>A line of a <see cref="ReadInvoice"/>.</summary>
public sealed record ReadInvoiceLine
{
    public string? SellerNumber { get; init; }

    public string? BuyerNumber { get; init; }

    public string? Barcode { get; init; }

    public string? Name { get; init; }

    public string? Description { get; init; }

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    /// <summary>The net price of <see cref="PriceQuantity"/> units.</summary>
    public decimal UnitPrice { get; init; }

    public decimal PriceQuantity { get; init; } = 1m;

    /// <summary>What the discounts (below zero) and extra costs (above zero) of the line add to quantity times price (BG-27, BG-28).</summary>
    public decimal Adjustment { get; init; }

    /// <summary>The net amount after discounts and extra costs of the line (BT-131).</summary>
    public decimal Net { get; init; }

    public string? TaxCategory { get; init; }

    public decimal TaxPercent { get; init; }

    public string? OrderReference { get; init; }
}

/// <summary>A discount or an extra cost of the whole document; <paramref name="Amount"/> has the sign of the document.</summary>
public sealed record ReadInvoiceAllowance(bool IsCharge, decimal Amount, string? Reason, string? TaxCategory, decimal TaxPercent);

/// <summary>The amounts of one tax category and rate.</summary>
public sealed record ReadInvoiceTax(string Category, decimal Percent, decimal Net, decimal Tax, string? ExemptionReason = null);

/// <summary>The totals of a <see cref="ReadInvoice"/>.</summary>
public sealed record ReadInvoiceTotals(decimal? Lines, decimal? Net, decimal? Tax, decimal? Gross, decimal Prepaid = 0m, decimal Rounding = 0m, decimal? Payable = null);

/// <summary>How much of a file of a stranger <see cref="EInvoiceReader"/> looks at. A file beyond a limit is one it cannot read.</summary>
public sealed record EInvoiceReadOptions
{
    /// <summary>The most bytes of a file.</summary>
    public int MaxBytes { get; init; } = 25 * 1024 * 1024;

    /// <summary>The deepest nesting of an XML; an invoice has about ten levels.</summary>
    public int MaxDepth { get; init; } = 64;

    /// <summary>The most elements of an XML, its attributes counted like them.</summary>
    public int MaxElements { get; init; } = 500_000;

    /// <summary>The most lines that are read one by one; an invoice with more has only its amounts per tax.</summary>
    public int MaxLines { get; init; } = 900;

    /// <summary>The most pages of a PDF; a longer one is no invoice.</summary>
    public int MaxPages { get; init; } = 500;

    /// <summary>The most files inside a PDF that are looked at.</summary>
    public int MaxAttachments { get; init; } = 20;

    /// <summary>The most bytes all compressed parts of a PDF may become: a small file can unpack to gigabytes.</summary>
    public long MaxUnpackedBytes { get; init; } = 128L * 1024 * 1024;

    /// <summary>VAT ids, accounts and names of the company the invoice came to: a guess never takes them for the supplier's.</summary>
    public IReadOnlyList<string> Own { get; init; } = [];
}
