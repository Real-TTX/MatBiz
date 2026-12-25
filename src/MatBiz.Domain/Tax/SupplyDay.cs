namespace MatBiz.Domain.Tax;

/// <summary>
/// The day whose tax rate a document takes: the one place that says it. A supply over a period is done on its last day (section 13 (1) 1 a and section 27 (1) UStG), without a period
/// it is the day of supply, without one the date of the document. The core, the pages, the prices of items and the readers of the return ask here.
/// </summary>
public static class SupplyDay
{
    /// <summary>The day of supply that counts for the rate.</summary>
    /// <param name="date">The date of the document.</param>
    /// <param name="from">The day of supply or the first day of its period; null when the document names none.</param>
    /// <param name="to">The last day of the period; null for a single day.</param>
    public static DateOnly Of(DateOnly date, DateOnly? from, DateOnly? to) => to ?? from ?? date;
}
