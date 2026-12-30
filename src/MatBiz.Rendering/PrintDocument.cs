namespace MatBiz.Rendering;

/// <summary>A fact in the head of the paper, beside the address: a label and its value, both ready to print ("Rechnungsnummer", "RE-2026-0042").</summary>
/// <param name="Label">The label.</param>
/// <param name="Value">The value.</param>
public sealed record PrintFact(string Label, string Value);

/// <summary>A position of a document as it is printed. A line of text (<see cref="IsText"/>) has no number, no quantity and no amount.</summary>
public sealed record PrintLine
{
    /// <summary>The number of the position (1, 2 …); 0 for a line of text.</summary>
    public int Position { get; init; }

    /// <summary>A line of text between the positions: only <see cref="Name"/> and <see cref="Description"/> are printed.</summary>
    public bool IsText { get; init; }

    /// <summary>The number of the item; printed after the name when <see cref="PrintDocument.ShowItemNumbers"/> says so.</summary>
    public string? ItemNumber { get; init; }

    /// <summary>The text of the position.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>A longer description under the text.</summary>
    public string? Description { get; init; }

    /// <summary>Small lines under the text (a serial number, a batch: what extensions of lines print).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    /// <summary>The price of one unit, net or gross as <see cref="PrintDocument.PricesGross"/>.</summary>
    public decimal UnitPrice { get; init; }

    /// <summary>The discount of the position in percent; the column "Rabatt" appears only when a position has one.</summary>
    public decimal DiscountPercent { get; init; }

    /// <summary>The tax rate; the column appears only when the positions have more than one.</summary>
    public decimal TaxPercent { get; init; }

    /// <summary>
    /// What stands in place of the rate for a position on which no tax may be stated ("§ 25a", E-01): in the column of the rates, or as a small line under the
    /// text when every position has one. Null for a position with a rate.
    /// </summary>
    public string? TaxMark { get; init; }

    /// <summary>The amount of the position (after its discount), net or gross as the prices.</summary>
    public decimal Amount { get; init; }
}

/// <summary>A tax line of the totals: one per tax case and rate.</summary>
/// <param name="Label">The name of the tax case; null prints the word for VAT ("Umsatzsteuer").</param>
/// <param name="Percent">The rate.</param>
/// <param name="Net">The net amount it is on.</param>
/// <param name="Tax">The tax.</param>
public sealed record PrintTaxLine(string? Label, decimal Percent, decimal Net, decimal Tax);

/// <summary>The cash discount of a document ("Skonto"), computed.</summary>
/// <param name="Percent">The percent.</param>
/// <param name="Until">The last day it applies.</param>
/// <param name="Amount">What it takes off the total.</param>
/// <param name="Payable">What is to be paid with it.</param>
public sealed record PrintCashDiscount(decimal Percent, DateOnly Until, decimal Amount, decimal Payable);

/// <summary>The totals of a document, computed by whoever builds the print model (MatBiz: the document core).</summary>
public sealed record PrintTotals
{
    /// <summary>The sum of the positions, in the mode of the prices.</summary>
    public decimal LinesTotal { get; init; }

    /// <summary>What the discount of the document took off (positive); 0 without one.</summary>
    public decimal Discount { get; init; }

    /// <summary>The discount of the document in percent, when it was given so.</summary>
    public decimal? DiscountPercent { get; init; }

    /// <summary>A text of its own for the discount ("Treuerabatt").</summary>
    public string? DiscountLabel { get; init; }

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Gross { get; init; }

    /// <summary>One line per tax case and rate.</summary>
    public IReadOnlyList<PrintTaxLine> TaxLines { get; init; } = [];

    /// <summary>
    /// Whether the totals hold positions on which no tax may be stated (<see cref="PrintLine.TaxMark"/>): then no net amount is printed, for it would hold their
    /// price with the tax in it, and every tax line names what it is on.
    /// </summary>
    public bool HasUnstatedTax { get; init; }

    /// <summary>The cash discount; null without one.</summary>
    public PrintCashDiscount? CashDiscount { get; init; }

    /// <summary>What rounding the amount to pay adds to <see cref="Gross"/> (CHF to 0.05, X-04); 0 prints no line.</summary>
    public decimal Rounding { get; init; }
}

/// <summary>
/// A document as it is printed: only values, every one ready (texts in the language of the document, sums computed). <see cref="DocumentPdf"/>
/// draws it with a <see cref="PrintStationery"/>; the same model gives the PDF and the page images.
/// </summary>
public sealed record PrintDocument
{
    /// <summary>The title on the paper ("Rechnung").</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>The number, for the metadata of the PDF; the paper shows it as a fact.</summary>
    public string? Number { get; init; }

    /// <summary>The culture of the document (<c>de-DE</c>, <c>en-GB</c>; <c>de</c> and <c>en</c> are taken too): fixed words, numbers and dates.</summary>
    public string Language { get; init; } = "de-DE";

    /// <summary>ISO 4217.</summary>
    public string Currency { get; init; } = "EUR";

    /// <summary>The facts beside the address (number, date, customer number …).</summary>
    public IReadOnlyList<PrintFact> Facts { get; init; } = [];

    /// <summary>The lines of the address in the window.</summary>
    public IReadOnlyList<string> RecipientLines { get; init; } = [];

    /// <summary>A line in bold over the introduction (the subject).</summary>
    public string? Subject { get; init; }

    /// <summary>The text before the positions.</summary>
    public string? IntroText { get; init; }

    /// <summary>The positions and lines of text, in their order.</summary>
    public IReadOnlyList<PrintLine> Lines { get; init; } = [];

    /// <summary>The heading over the texts of the positions ("Artikel"); null takes "Leistung".</summary>
    public string? LinesTitle { get; init; }

    /// <summary>Whether the numbers of the items are printed (a delivery note).</summary>
    public bool ShowItemNumbers { get; init; }

    /// <summary>Whether the prices are gross (the headings say so, the tax is shown as included).</summary>
    public bool PricesGross { get; init; }

    public PrintTotals Totals { get; init; } = new();

    /// <summary>The notes the tax cases require; each is printed once.</summary>
    public IReadOnlyList<string> TaxNotes { get; init; } = [];

    /// <summary>The terms (payment terms of an invoice, conditions of a quote), in the box under the totals.</summary>
    public string? Terms { get; init; }

    /// <summary>The heading of the box of the terms; null takes "Zahlungsbedingungen".</summary>
    public string? TermsTitle { get; init; }

    /// <summary>The text after everything else.</summary>
    public string? ClosingText { get; init; }

    /// <summary>A line over the fields to sign ("Ware erhalten").</summary>
    public string? SignatureTitle { get; init; }

    /// <summary>Fields to sign under the closing text ("Datum", "Unterschrift"), each a line with its label under it.</summary>
    public IReadOnlyList<string> SignatureFields { get; init; } = [];

    /// <summary>The word across the page behind the content ("ENTWURF"); null for none.</summary>
    public string? Stamp { get; init; }

    /// <summary>Whether prices and totals are printed (a delivery note shows none).</summary>
    public bool ShowPrices { get; init; } = true;

    /// <summary>The word for the tax of the country ("MWST", X-04): the column of the rates and the tax lines say it; null keeps the words of the paper ("USt.", "Umsatzsteuer").</summary>
    public string? TaxName { get; init; }

    /// <summary>The word for the VAT number in the country of the company ("UID-Nr."); null keeps the word of the paper.</summary>
    public string? VatIdName { get; init; }

    /// <summary>The Swiss payment part with the receipt (X-04), printed on a page of its own at the end; null for none.</summary>
    public PrintSwissQrBill? SwissQrBill { get; init; }

    /// <summary>What makes it a receipt of a till, on a roll 80 mm wide (E-10); null for a letter.</summary>
    public PrintReceipt? Receipt { get; init; }
}
