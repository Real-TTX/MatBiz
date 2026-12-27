using MatBiz.Domain.Documents;

namespace MatBiz.Domain.Tax.Reporting;

/// <summary>
/// The day that puts a document into a period of the VAT return and of everything beside it: the one place that decides. A credit note changes the tax in the period it is given in (section 17
/// UStG); a cancellation says that the invoice was wrong from the start, so it stays in the period of the invoice. The readers of the documents filter by the same rule in SQL; a test holds both
/// together.
/// </summary>
public static class TaxDay
{
    /// <summary>The day of an invoice, credit note or cancellation of the company.</summary>
    /// <param name="kind">What it is in its chain.</param>
    /// <param name="date">Its date.</param>
    /// <param name="supply">The first day of supply; null when it names none.</param>
    /// <param name="supplyTo">The last day of supply; null when it names none.</param>
    /// <param name="original">The same day of the document it takes back; null for none.</param>
    public static DateOnly OfSale(DocumentKind kind, DateOnly date, DateOnly? supply, DateOnly? supplyTo, DateOnly? original = null) => kind switch
    {
        DocumentKind.Correction => date,
        DocumentKind.Cancellation when original is { } day => day,
        _ => SupplyDay.Of(date, supply, supplyTo),
    };

    /// <summary>The day of a paper of a supplier, or of the one the company takes it back with.</summary>
    /// <param name="kind">What it is in its chain.</param>
    /// <param name="date">Its date.</param>
    /// <param name="received">The day it came in, or the one it was booked on when that month was closed by then (S-03); null when nobody noted it.</param>
    /// <param name="original">The same day of the paper it takes back; null for none.</param>
    public static DateOnly OfPurchase(DocumentKind kind, DateOnly date, DateOnly? received, DateOnly? original = null) =>
        kind == DocumentKind.Cancellation && original is { } day ? day : received ?? date;
}
