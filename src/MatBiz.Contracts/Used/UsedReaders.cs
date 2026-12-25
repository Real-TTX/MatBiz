using MatBiz.Contracts.Invoicing;

namespace MatBiz.Contracts.Used;

/// <summary>
/// The read contract of the module <c>used</c> for channels, shops and labels: what may be told of a piece. It works in the company of the actor and checks no
/// right of the module: the caller checks its own. While the module is off the kernel's empty implementation answers: <see cref="Available"/> is false and
/// nothing is found.
/// </summary>
public interface IUsedItemReader
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>A piece; null for an item nobody described as used goods.</summary>
    Task<UsedItemInfo?> FindAsync(Guid itemAppId, CancellationToken ct = default);

    /// <summary>The pieces among <paramref name="itemAppIds"/>, in no particular order.</summary>
    Task<IReadOnlyList<UsedItemInfo>> FindManyAsync(IReadOnlyCollection<Guid> itemAppIds, CancellationToken ct = default);
}

/// <summary>
/// The margins under the margin scheme for the VAT return and the export to the accountant (S-01, S-02). It works in the company of the actor and checks no right:
/// the caller checks its own (who may see the VAT return needs no <see cref="UsedRights.Margin"/>), and shows no single purchase price to somebody without that
/// right. While the module is off <see cref="Available"/> is false and everything is empty: lines of the tax case <c>margin</c> then have no known margin.
/// </summary>
public interface IMarginReader
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>
    /// The sums per rate of a period, both days included. <paramref name="by"/> reads the days of the entries as <see cref="IInvoiceReader.IssuedAsync"/> reads
    /// those of the documents, so both put a document into the same period; the VAT return reads by <see cref="InvoiceDateKind.TaxDay"/>. A cash discount counts on the day of its payment.
    /// <see cref="MarginTotals.Missing"/> names the sold lines of the period without a margin: a return with one of them is not complete. Every entry is rounded for itself and the sums only
    /// add up, so they are the entries of <see cref="EntriesAsync"/> to the cent.
    /// </summary>
    Task<MarginTotals> TotalsAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.TaxDay, CancellationToken ct = default);

    /// <summary>The entries behind <see cref="TotalsAsync"/>, each with its document, in the order of their days.</summary>
    Task<IReadOnlyList<MarginRecordDto>> EntriesAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.TaxDay, CancellationToken ct = default);

    /// <summary>How much tax was in the margins of each of <paramref name="invoices"/> when it was issued: for one that was written off. An invoice without a line under the margin scheme is not among them.</summary>
    Task<IReadOnlyList<InvoiceMarginTax>> TaxesOfAsync(IReadOnlyCollection<Guid> invoices, CancellationToken ct = default);
}
