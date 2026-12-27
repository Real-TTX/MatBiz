using System.Text.Json.Serialization;
using MatBiz.Contracts.Invoicing;
using MatBiz.Domain.Documents;

namespace MatBiz.Contracts.Purchasing;

/// <summary>
/// The read contract of the approved invoices and credit notes of suppliers (W-04) for tax (S-01), DATEV (S-02), exports (S-03) and accounting. It works in the
/// company of the actor and checks no right: the caller checks its own. While the module is off the kernel's empty implementation answers:
/// <see cref="Available"/> is false and nothing is found.
/// </summary>
public interface IPurchaseInvoiceReader
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>
    /// What was approved with a date in the period, both days included, in the order it was approved: invoices, and credit notes with negative amounts. A
    /// cancelled invoice stays in the list, the credit note that took it back stands beside it with its own date. Amounts are in the currency of the document.
    /// </summary>
    /// <param name="from">The first day.</param>
    /// <param name="to">The last day.</param>
    /// <param name="by">The date that counts: of the invoice, of its arrival, of the supply or of the tax (S-01).</param>
    /// <param name="ct">The cancellation.</param>
    Task<IReadOnlyList<ApprovedPurchaseInvoiceDto>> ApprovedAsync(DateOnly from, DateOnly to, PurchaseInvoiceDate by = PurchaseInvoiceDate.Invoice, CancellationToken ct = default);
}

/// <summary>The date of a supplier invoice a period is about.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PurchaseInvoiceDate>))]
public enum PurchaseInvoiceDate
{
    /// <summary>The date on the invoice.</summary>
    Invoice,

    /// <summary>The day it came in; the date on it when none was noted.</summary>
    Received,

    /// <summary>The last day of supply; the date on the invoice when it names none.</summary>
    Supply,

    /// <summary>
    /// The day the tax counts (S-01, <see cref="ApprovedPurchaseInvoiceDto.TaxDay"/>): the day a paper of the supplier came in, or the one it was approved on when that month was closed by then
    /// (<see cref="ApprovedPurchaseInvoiceDto.BookedDate"/>), and for a document of ours that cancels one the day of that paper.
    /// </summary>
    TaxDay,
}

/// <summary>An approved invoice or credit note of a supplier.</summary>
public sealed record ApprovedPurchaseInvoiceDto
{
    /// <summary>The document.</summary>
    public required Guid Id { get; init; }

    /// <summary><see cref="PurchasingDocuments.Invoice"/> or <see cref="PurchasingDocuments.CreditNote"/>.</summary>
    public required string TypeId { get; init; }

    /// <summary><c>Regular</c> for a paper of the supplier, else the credit note that takes an invoice back.</summary>
    public DocumentKind Kind { get; init; }

    /// <summary>The state now (<see cref="PurchaseInvoiceStates"/>).</summary>
    public required string State { get; init; }

    /// <summary>Our number.</summary>
    public string? Number { get; init; }

    /// <summary>The number of the supplier; null for a credit note we made ourselves to take an invoice back.</summary>
    public string? ExternalNumber { get; init; }

    public Guid? SupplierId { get; init; }

    public string? SupplierNumber { get; init; }

    public string? SupplierName { get; init; }

    public string? SupplierVatId { get; init; }

    /// <summary>The country of the supplier as ISO code.</summary>
    public string? SupplierCountry { get; init; }

    public DateOnly InvoiceDate { get; init; }

    /// <summary>The day it came in.</summary>
    public DateOnly? ReceivedDate { get; init; }

    /// <summary>The day it was booked because the month it came in was closed by then (S-03); null for one that was booked on time.</summary>
    public DateOnly? BookedDate { get; init; }

    /// <summary>The day that puts it into a period of the VAT return (<see cref="PurchaseInvoiceDate.TaxDay"/>).</summary>
    public DateOnly TaxDay { get; init; }

    public DateOnly? SupplyDate { get; init; }

    public DateOnly? SupplyDateTo { get; init; }

    public DateOnly? DueDate { get; init; }

    /// <summary>When it was approved (UTC).</summary>
    public DateTime? ApprovedAt { get; init; }

    public required string Currency { get; init; }

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Gross { get; init; }

    /// <summary>What the supplier rounded the amount to pay by.</summary>
    public decimal Rounding { get; init; }

    /// <summary>What the invoice says was paid before.</summary>
    public decimal Prepaid { get; init; }

    /// <summary>What is to be paid.</summary>
    public decimal Payable { get; init; }

    /// <summary>The amounts per tax case and rate, with the tax the company owes itself (<see cref="TaxAmountDto.SelfAssessedTax"/>).</summary>
    public IReadOnlyList<TaxAmountDto> Taxes { get; init; } = [];

    /// <summary>The same amounts per cost category, tax case and rate; they add up to <see cref="Taxes"/> to the cent.</summary>
    public IReadOnlyList<PurchaseCostDto> Costs { get; init; } = [];

    /// <summary>The item lines with their net amounts, as <see cref="PurchaseInvoiceEvent.Lines"/> said them when it was approved.</summary>
    public IReadOnlyList<PurchaseInvoiceEventLine> Lines { get; init; } = [];

    /// <summary>The invoice a credit note takes back; null for an invoice and for a credit note that names none.</summary>
    public Guid? CounterOfId { get; init; }

    public string? CounterOfNumber { get; init; }

    /// <summary>The date of the invoice a credit note of ours takes back; null for every paper of the supplier.</summary>
    public DateOnly? CounterOfDate { get; init; }

    /// <summary>The file as it came in (K-15); null for one written by hand.</summary>
    public Guid? OriginalFileId { get; init; }
}

/// <summary>What an invoice has of one cost category at one tax case and rate.</summary>
/// <param name="CostCategory">The key of the value list <c>purchasing.costCategory</c>; null for lines without one.</param>
/// <param name="CostCategoryName">Its name; null for none.</param>
/// <param name="TaxCase">The key of the tax case.</param>
/// <param name="Percent">The rate.</param>
/// <param name="Net">The net amount.</param>
/// <param name="Tax">The tax on it.</param>
/// <param name="Gross">Both.</param>
/// <param name="SelfAssessedTax">The tax the company owes itself; zero else.</param>
public sealed record PurchaseCostDto(
    string? CostCategory,
    string? CostCategoryName,
    string TaxCase,
    decimal Percent,
    decimal Net,
    decimal Tax,
    decimal Gross,
    decimal SelfAssessedTax);
