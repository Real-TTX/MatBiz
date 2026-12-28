using MatBiz.Domain;
using MatBiz.Domain.Site;

namespace MatBiz.Contracts.Site;

/// <summary>Asks for a progress or the final invoice of a site.</summary>
public sealed record SiteBillingInput
{
    public SiteInvoiceKind Kind { get; init; }

    /// <summary>What it goes by; null for what the last invoice of the site went by, and without one for the setting <c>site.defaultBasis</c>.</summary>
    public BillingBasis? Basis { get; init; }

    /// <summary>
    /// How far every line is, for a progress invoice by <see cref="BillingBasis.Percent"/>. The final invoice needs none: it bills what was measured of a line or its own state, and the
    /// whole line where nobody said anything (<see cref="SiteBillingPreviewDto.Assumed"/>).
    /// </summary>
    public decimal? Percent { get; init; }

    /// <summary>The day the site was that far, needed with <see cref="Percent"/>: the last day of supply. Otherwise it comes from the sheets, or from the acceptance.</summary>
    public DateOnly? Day { get; init; }

    /// <summary>
    /// Bills although an invoice (or draft) that is none of the site names it, a copy of one that was cancelled for instance. Without it that is refused: <c>invoice_exists</c>.
    /// </summary>
    public bool Again { get; init; }
}

/// <summary>Where a line of an invoice of a site comes from.</summary>
public enum SiteBillingSource
{
    /// <summary>A line of an order.</summary>
    Order,

    /// <summary>What was done beyond an order.</summary>
    Excess,

    /// <summary>Extra work.</summary>
    Extra,
}

/// <summary>What an invoice would have; nothing is stored.</summary>
public sealed record SiteBillingPreviewDto
{
    public required Guid SiteId { get; init; }

    public SiteInvoiceKind Kind { get; init; }

    public BillingBasis Basis { get; init; }

    /// <summary>The subject of the invoice.</summary>
    public required string Subject { get; init; }

    /// <summary>The first day of supply.</summary>
    public DateOnly From { get; init; }

    /// <summary>The last day of supply: the day whose rate counts.</summary>
    public DateOnly To { get; init; }

    public PriceMode PriceMode { get; init; }

    public IReadOnlyList<SiteBillingLineDto> Lines { get; init; } = [];

    /// <summary>The invoices before that count, in their order.</summary>
    public IReadOnlyList<SiteInvoiceDto> Earlier { get; init; } = [];

    /// <summary>The amounts of this invoice per rate.</summary>
    public IReadOnlyList<TaxShare> Taxes { get; init; } = [];

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Gross { get; init; }

    /// <summary>What the customer keeps back of it.</summary>
    public decimal Retention { get; init; }

    public DateOnly? RetentionDueDate { get; init; }

    /// <summary>What is to be paid now.</summary>
    public decimal Payable { get; init; }

    public required string Currency { get; init; }

    /// <summary>What the invoice says at its end.</summary>
    public required string Statement { get; init; }

    /// <summary>Lines nobody said anything about: nothing of them is billed.</summary>
    public IReadOnlyList<string> Unmeasured { get; init; } = [];

    /// <summary>Lines the final invoice by <see cref="BillingBasis.Percent"/> bills in full although nobody said that they are done.</summary>
    public IReadOnlyList<string> Assumed { get; init; } = [];

    /// <summary>Whether something waits for the final invoice: more than was ordered, or extra work.</summary>
    public bool WaitsForFinal { get; init; }
}

/// <summary>A line of a <see cref="SiteBillingPreviewDto"/>.</summary>
public sealed record SiteBillingLineDto(SiteBillingSource Source, string Name, decimal Quantity, string? Unit, decimal UnitPrice, decimal Amount);

/// <summary>An invoice of a site as it stands now.</summary>
public sealed record SiteInvoiceDto
{
    /// <summary>The invoice (a document).</summary>
    public required Guid DocumentId { get; init; }

    /// <summary>What it is; null for one that was made of an order of the site without the site.</summary>
    public SiteInvoiceKind? Kind { get; init; }

    /// <summary>Which one it is; null for one that was made without the site.</summary>
    public int? Sequence { get; init; }

    /// <summary>Its number; null for a draft.</summary>
    public string? Number { get; init; }

    public DateOnly Date { get; init; }

    public SiteInvoiceStatus Status { get; init; }

    /// <summary>Its net amount less credit notes; 0 for a cancelled one.</summary>
    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Gross { get; init; }

    /// <summary>What the customer keeps back of it.</summary>
    public decimal Retention { get; init; }

    /// <summary>The day that is due: the one of the site, which may be agreed after the invoice, else the one it was made with.</summary>
    public DateOnly? RetentionDueDate { get; init; }

    public required string Currency { get; init; }
}

/// <summary>The draft of an invoice of a site.</summary>
/// <param name="Invoice">The draft.</param>
/// <param name="Existing">Whether it was there already: its statement was brought up to date, its lines stay.</param>
public sealed record SiteBillingDto(SiteInvoiceDto Invoice, bool Existing);
