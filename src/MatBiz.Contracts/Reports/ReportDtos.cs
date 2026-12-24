using MatBiz.Domain.Reports;

namespace MatBiz.Contracts.Reports;

/// <summary>The period a report is asked for: the week, month, quarter or fiscal year that holds <see cref="Day"/>, or days of one's own.</summary>
public sealed record PeriodInput
{
    public PeriodKind Kind { get; init; } = PeriodKind.Month;

    /// <summary>A day of the period; null for today.</summary>
    public DateOnly? Day { get; init; }

    /// <summary>The first day of <see cref="PeriodKind.Custom"/>.</summary>
    public DateOnly? From { get; init; }

    /// <summary>The last day of <see cref="PeriodKind.Custom"/>.</summary>
    public DateOnly? To { get; init; }
}

/// <summary>A period as it was worked out.</summary>
/// <param name="Kind">Its kind.</param>
/// <param name="From">The first day.</param>
/// <param name="To">The last day.</param>
/// <param name="Name">Its name in the language of the person (<c>Dezember 2026</c>, <c>2. Quartal 2026/27</c>).</param>
/// <param name="Runs">It is not over yet: comparisons go up to the same day.</param>
public sealed record ReportPeriodDto(PeriodKind Kind, DateOnly From, DateOnly To, string Name, bool Runs);

/// <summary>
/// The figures of a period (<c>GET /api/apps/v1/reports/summary</c>), each with the period before and the same one a year earlier. All amounts are in
/// <see cref="Currency"/>; documents in another currency are never added up with them, <see cref="LeftOut"/> counts them.
/// </summary>
public sealed record SummaryDto
{
    public required ReportPeriodDto Period { get; init; }

    /// <summary>The days the figures are compared with as the period before: up to the same day while the period runs.</summary>
    public required DateOnly PreviousFrom { get; init; }

    public required DateOnly PreviousTo { get; init; }

    /// <summary>The days a year earlier, up to the same day while the period runs.</summary>
    public required DateOnly LastYearFrom { get; init; }

    public required DateOnly LastYearTo { get; init; }

    /// <summary>The currency of the company.</summary>
    public required string Currency { get; init; }

    /// <summary>The figures the person may see, in their order.</summary>
    public required IReadOnlyList<FigureDto> Figures { get; init; }

    /// <summary>Of the invoices issued in the period: how many were cancelled since, in whatever way and whenever.</summary>
    public int CancelledInvoices { get; init; }

    /// <summary>The documents of the period in another currency: they are in no sum.</summary>
    public int LeftOut { get; init; }

    /// <summary>Older documents are still being read (right after the module was switched on): the figures are not complete yet.</summary>
    public bool Reading { get; init; }
}

/// <summary>A figure of a period.</summary>
/// <param name="Measure">Its name (<see cref="ReportMeasures"/>).</param>
/// <param name="Title">What a person calls it.</param>
/// <param name="Value">The value of the whole period, with what is dated ahead of today; null when there is none (an average without an invoice).</param>
/// <param name="Previous">The value of the period before.</param>
/// <param name="LastYear">The value a year earlier.</param>
public sealed record FigureDto(string Measure, string Title, decimal? Value, decimal? Previous, decimal? LastYear)
{
    /// <summary>
    /// The change to the period before as a share (0.124 is 12.4 per cent); null without a basis above zero. While the period runs it is the change up to today: what is dated ahead,
    /// or takes back a document that is, is in <see cref="Value"/>, not in the change.
    /// </summary>
    public decimal? PreviousChange { get; init; }

    /// <summary>The change to a year earlier as a share, up to today like the other one; null without a basis above zero.</summary>
    public decimal? LastYearChange { get; init; }

    /// <summary>A number of documents, no amount.</summary>
    public bool IsCount { get; init; }
}

/// <summary>A figure over time (<c>GET /api/apps/v1/reports/series</c>) beside the same time a year earlier.</summary>
/// <param name="Measure">The figure.</param>
/// <param name="Title">What a person calls it.</param>
/// <param name="Grain">A point per day, week, month or quarter.</param>
/// <param name="Period">The period.</param>
/// <param name="Currency">The currency of the amounts.</param>
/// <param name="Name">The name of the values (<c>2026</c>).</param>
/// <param name="LastYearName">The name of the values a year earlier (<c>2025</c>).</param>
/// <param name="Points">The points, the first day first.</param>
public sealed record SeriesDto(
    string Measure, string Title, PeriodGrain Grain, ReportPeriodDto Period, string Currency, string Name, string LastYearName, IReadOnlyList<SeriesPointDto> Points);

/// <summary>A point of a <see cref="SeriesDto"/>.</summary>
/// <param name="From">Its first day.</param>
/// <param name="To">Its last day.</param>
/// <param name="Label">Its short name (<c>Dez</c>, <c>KW 52</c>).</param>
/// <param name="Value">The value; null while the point lies ahead and has none.</param>
/// <param name="LastYear">The whole value a year earlier, also of a point that still runs; null for a day that did not exist (29 February).</param>
/// <param name="Runs">The point is not over yet.</param>
public sealed record SeriesPointDto(DateOnly From, DateOnly To, string Label, decimal? Value, decimal? LastYear, bool Runs);

/// <summary>A customer or an item with its part of the revenue (<c>GET /api/apps/v1/reports/top/contacts</c>, <c>…/top/items</c>).</summary>
/// <param name="Id">The contact or the item.</param>
/// <param name="Name">The name the customer has now, or the item on its newest document.</param>
/// <param name="Number">The number of an item; null for a contact.</param>
/// <param name="Amount">The revenue of the period.</param>
/// <param name="Share">Its share of the whole revenue of the period; null when that is not above zero.</param>
/// <param name="Quantity">The quantity of an item; null for a contact.</param>
public sealed record RankingRowDto(Guid Id, string Name, string? Number, decimal Amount, decimal? Share, decimal? Quantity);

/// <summary>What a single value is about.</summary>
public enum FactKind
{
    /// <summary>A line of an invoice, or of a credit note with a minus.</summary>
    Revenue = 0,

    /// <summary>A line of a confirmed order; once more with a minus when it is cancelled.</summary>
    OrderIntake = 1,

    /// <summary>Money that came in, or went out with a minus.</summary>
    Payment = 2,

    /// <summary>A line of an approved supplier invoice (W-04).</summary>
    Expense = 3,
}

/// <summary>A single value (<c>GET /api/apps/v1/reports/facts</c>): every figure is a sum of these.</summary>
public sealed record FactDto
{
    public required FactKind Kind { get; init; }

    public DateOnly Date { get; init; }

    /// <summary>The kind of record of the document (<c>invoicing.invoice</c>).</summary>
    public required string DocumentType { get; init; }

    public Guid DocumentId { get; init; }

    /// <summary>The number of the document, or the reference of a payment.</summary>
    public string? Reference { get; init; }

    /// <summary>The customer; null when there is none, and for one who may not read contacts.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The name the document had; null when there is none, and for one who may not read contacts.</summary>
    public string? ContactName { get; init; }

    public Guid? ItemId { get; init; }

    public string? ItemNumber { get; init; }

    public string? ItemName { get; init; }

    public decimal Quantity { get; init; }

    public decimal Amount { get; init; }

    public required string Currency { get; init; }

    public string? TaxCase { get; init; }

    public decimal? TaxPercent { get; init; }
}

/// <summary>What reading everything anew did.</summary>
/// <param name="Documents">The documents that were read.</param>
/// <param name="Changed">Those whose values were missing or different; zero when everything was there already.</param>
public sealed record RebuildDto(int Documents, int Changed);
