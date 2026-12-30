using System.Text.Json.Serialization;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;

namespace MatBiz.Contracts.Invoicing;

/// <summary>Which day puts a document into a period.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InvoiceDateKind>))]
public enum InvoiceDateKind
{
    /// <summary>The date of the invoice.</summary>
    InvoiceDate,

    /// <summary>The last day of supply (the tax on agreed fees); the date of the invoice when there is none.</summary>
    SupplyDate,

    /// <summary>
    /// The day the tax counts (S-01, <see cref="IssuedInvoiceDto.TaxDay"/>): the last day of supply of an invoice (its date when there is none), the date of a credit note that takes back a part, and
    /// for a credit note that cancels an invoice the day of that invoice.
    /// </summary>
    TaxDay,
}

/// <summary>An issued invoice or credit note for another module.</summary>
/// <param name="Invoice">The document as its events say it, with its state now.</param>
/// <param name="Phase"><see cref="DocumentPhase.Issued"/>, or <see cref="DocumentPhase.Cancelled"/> for an invoice taken back completely since.</param>
/// <param name="Balance">What is open of an invoice; null for a credit note.</param>
public sealed record IssuedInvoiceDto(InvoiceEvent Invoice, DocumentPhase Phase, InvoiceBalanceDto? Balance)
{
    /// <summary>The day that puts it into a period of the VAT return (<see cref="InvoiceDateKind.TaxDay"/>).</summary>
    public DateOnly TaxDay { get; init; }

    /// <summary>The VAT ID of the customer as the document names it; null for none.</summary>
    public string? CustomerVatId { get; init; }

    /// <summary>The country of the customer as ISO code; null when the document names none.</summary>
    public string? CustomerCountry { get; init; }

    /// <summary>Whether the document names the customer as a business.</summary>
    public bool CustomerIsBusiness { get; init; }

    /// <summary>The format of the e-invoice it was issued as.</summary>
    public EInvoiceFormat EInvoiceFormat { get; init; }
}

/// <summary>What the invoices and credit notes of a period have of one tax case and rate.</summary>
/// <param name="Currency">The currency of the documents.</param>
/// <param name="TaxCase">The key of the tax case.</param>
/// <param name="Percent">The rate.</param>
/// <param name="Net">The sum of the net amounts.</param>
/// <param name="Tax">The sum of the tax.</param>
public sealed record InvoiceTaxSumDto(string Currency, string TaxCase, decimal Percent, decimal Net, decimal Tax);

/// <summary>
/// The read contract of the module <c>invoicing</c> (ARCHITECTURE 4.3) for payments, tax, exports and reports: what was issued, with the amounts as they
/// stand on paper. It works in the company of the actor and checks no right: the caller checks its own. While the module is off the kernel's empty
/// implementation answers: <see cref="Available"/> is false and nothing is found.
/// </summary>
public interface IInvoiceReader
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>An issued invoice or credit note, also a cancelled one; null for a draft and for one that does not exist.</summary>
    Task<IssuedInvoiceDto?> GetAsync(Guid appId, CancellationToken ct = default);

    /// <summary>The issued invoices and credit notes among <paramref name="appIds"/> in one go, in the order they were issued.</summary>
    Task<IReadOnlyList<IssuedInvoiceDto>> FindAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default);

    /// <summary>
    /// The invoices and credit notes of a period, both days included, in the order they were issued. An invoice cancelled since is there with its
    /// amounts, and so is the credit note that took it back with negative ones: adding everything up gives the turnover of the period.
    /// </summary>
    Task<IReadOnlyList<IssuedInvoiceDto>> IssuedAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.InvoiceDate, CancellationToken ct = default);

    /// <summary>
    /// What the invoices and credit notes of a period have of each tax case and rate, per currency: the same documents as <see cref="IssuedAsync"/> and the same sums, without reading the
    /// documents themselves.
    /// </summary>
    Task<IReadOnlyList<InvoiceTaxSumDto>> TaxesAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.InvoiceDate, CancellationToken ct = default);

    /// <summary>The issued credit notes of an invoice in the order they were issued, also the one that cancelled it; empty for none.</summary>
    Task<IReadOnlyList<IssuedInvoiceDto>> CreditNotesAsync(Guid invoiceId, CancellationToken ct = default);

    /// <summary>
    /// The invoices with an open amount now, overpaid ones too (negative), dated until <paramref name="asOf"/> (null for all), in the order they were
    /// issued. An invoice whose credit notes took back everything and of which nothing was paid is not among them.
    /// </summary>
    Task<IReadOnlyList<IssuedInvoiceDto>> OpenAsync(DateOnly? asOf = null, CancellationToken ct = default);

    /// <summary>What <see cref="OpenAsync"/> has of one contact (E-15), without reading the documents of the others.</summary>
    Task<IReadOnlyList<IssuedInvoiceDto>> OpenOfContactAsync(Guid contactId, CancellationToken ct = default);
}
