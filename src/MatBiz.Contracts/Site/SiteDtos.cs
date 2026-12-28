using System.Text.Json;
using MatBiz.Domain;
using MatBiz.Domain.Site;

namespace MatBiz.Contracts.Site;

// The module "Aufmaß & Baustellen" (id site, E-07): construction sites with their orders, sheets of measurements, and the progress and final invoices made of them. The orders
// and invoices are documents; nothing of them is kept twice. An amount that is null is not known or not for the one who asks: it is never taken for 0.

/// <summary>A construction site.</summary>
public sealed record SiteDto
{
    /// <summary>The id of the site (its <c>AppId</c>).</summary>
    public required Guid Id { get; init; }

    /// <summary>The revision: give it back when changing or deleting.</summary>
    public long Revision { get; init; }

    /// <summary>The number (<c>BV-2026-001</c>), given by the server.</summary>
    public required string Number { get; init; }

    public required string Name { get; init; }

    public SiteStatus Status { get; init; }

    /// <summary>The states it can get now; the one that goes on comes first.</summary>
    public IReadOnlyList<SiteStatus> NextStatuses { get; init; } = [];

    /// <summary>What comes next.</summary>
    public SiteStep NextStep { get; init; }

    /// <summary>The customer (a contact); null for none.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The name of the customer when the site was saved last.</summary>
    public string? ContactName { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    /// <summary>Who runs it; null for nobody.</summary>
    public long? ManagerId { get; init; }

    /// <summary>The name of who runs it; null for somebody who is no member any more.</summary>
    public string? ManagerName { get; init; }

    public DateOnly? StartDate { get; init; }

    /// <summary>The day the customer accepted the work.</summary>
    public DateOnly? AcceptanceDate { get; init; }

    /// <summary>The last day of the warranty.</summary>
    public DateOnly? WarrantyUntil { get; init; }

    /// <summary>What the customer keeps back of every invoice, in percent of its gross amount; 0 for nothing.</summary>
    public decimal RetentionPercent { get; init; }

    /// <summary>The day what was kept back is due.</summary>
    public DateOnly? RetentionDueDate { get; init; }

    /// <summary>The customer is a builder itself: its invoices get the tax case "Steuerschuld des Empfängers" (§ 13b UStG) as a proposal.</summary>
    public bool ReverseCharge { get; init; }

    /// <summary>The customer is a private person: its invoices say how much of them is labour (§ 35a EStG).</summary>
    public bool PrivateCustomer { get; init; }

    public string? Notes { get; init; }

    /// <summary>The orders, the first one first; only when one site is read.</summary>
    public IReadOnlyList<SiteOrderDto> Orders { get; init; } = [];

    public int OrderCount { get; init; }

    /// <summary>What the orders come to without tax; null without the right to read orders.</summary>
    public decimal? OrderNet { get; init; }

    /// <summary>What was billed without tax, less credit notes; null without the right to read invoices.</summary>
    public decimal? BilledNet { get; init; }

    public required string Currency { get; init; }

    /// <summary>How much of the orders is done, by value, 0 to 100; null while there is nothing to go by.</summary>
    public decimal? ProgressPercent { get; init; }

    /// <summary>The draft of an invoice that waits; null for none, and without the right to read invoices.</summary>
    public Guid? DraftInvoiceId { get; init; }

    /// <summary>Whether it has its final invoice, also as a draft: nothing is measured, ordered or taken back then. Null without the right to read invoices.</summary>
    public bool? HasFinalInvoice { get; init; }

    /// <summary>
    /// Whether a progress invoice was cancelled behind the final one and its work is on no invoice now: the final invoice has to be cancelled and made again. Null without the right to read
    /// invoices.
    /// </summary>
    public bool? IsFinalInvoiceOutdated { get; init; }

    public JsonElement? CustomFields { get; init; }

    public DateTime Created { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>An order of a site.</summary>
public sealed record SiteOrderDto
{
    /// <summary>The order (a document).</summary>
    public required Guid OrderId { get; init; }

    public string? Number { get; init; }

    public string? Subject { get; init; }

    /// <summary>Whether it came after the first one (a Nachtrag).</summary>
    public bool IsChangeOrder { get; init; }

    /// <summary>Whether it was cancelled since: nothing of it is billed.</summary>
    public bool IsCancelled { get; init; }

    /// <summary>What it comes to without tax; null without the right to read orders.</summary>
    public decimal? Net { get; init; }
}

/// <summary>What makes or changes a construction site.</summary>
public sealed record SiteInput
{
    /// <summary>The id the client chose for a new site: sent twice, it makes one.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision that was read; null does not check.</summary>
    public long? Revision { get; init; }

    public string? Name { get; init; }

    /// <summary>The customer (a contact). A site with orders keeps the one of its orders.</summary>
    public Guid? ContactId { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    public long? ManagerId { get; init; }

    public DateOnly? StartDate { get; init; }

    public DateOnly? WarrantyUntil { get; init; }

    /// <summary>What the customer keeps back in percent, 0 to less than 100; left out, a new site takes the setting <c>site.retentionPercent</c>, an old one keeps its own.</summary>
    public decimal? RetentionPercent { get; init; }

    public DateOnly? RetentionDueDate { get; init; }

    public bool ReverseCharge { get; init; }

    public bool PrivateCustomer { get; init; }

    public string? Notes { get; init; }

    /// <summary>The order a new site is made for: it becomes its first one, and gives the customer. Ignored for a site that exists.</summary>
    public Guid? OrderId { get; init; }

    public JsonElement? CustomFields { get; init; }
}

/// <summary>Moves a site to another state.</summary>
/// <param name="Status">One of <see cref="SiteDto.NextStatuses"/>.</param>
/// <param name="Date">The day of acceptance; needed for <see cref="SiteStatus.Accepted"/>, not after today.</param>
/// <param name="Revision">The revision that was read; null does not check.</param>
public sealed record SiteStatusInput(SiteStatus Status, DateOnly? Date = null, long? Revision = null);

/// <summary>A change that was made against <paramref name="Revision"/>.</summary>
/// <param name="Revision">The revision that was read; null does not check.</param>
public sealed record SiteRevisionInput(long? Revision = null);

/// <summary>How far a site is.</summary>
public sealed record SiteProgressDto
{
    public required Guid SiteId { get; init; }

    /// <summary>The orders with their lines.</summary>
    public IReadOnlyList<SiteProgressOrderDto> Orders { get; init; } = [];

    /// <summary>Extra work that was measured and is in no order: it goes on the final invoice.</summary>
    public IReadOnlyList<MeasurementLineDto> Extras { get; init; } = [];
}

/// <summary>An order in a <see cref="SiteProgressDto"/>.</summary>
/// <param name="OrderId">The order.</param>
/// <param name="Number">Its number.</param>
/// <param name="IsChangeOrder">Whether it came after the first one.</param>
/// <param name="Lines">Its item lines.</param>
public sealed record SiteProgressOrderDto(Guid OrderId, string? Number, bool IsChangeOrder, IReadOnlyList<SiteProgressLineDto> Lines);

/// <summary>How far a line of an order is.</summary>
public sealed record SiteProgressLineDto
{
    public required Guid OrderLineId { get; init; }

    /// <summary>Which line of the order it is, from 1.</summary>
    public int Position { get; init; }

    public required string Name { get; init; }

    public string? Unit { get; init; }

    public decimal Ordered { get; init; }

    /// <summary>The state somebody set in percent; null when the line is measured.</summary>
    public decimal? Percent { get; init; }

    /// <summary>The day of that state; null when the line is measured, and when nobody said anything.</summary>
    public DateOnly? Day { get; init; }

    /// <summary>What is done: the sum of the sheets that count, or the state in percent; null when nobody said anything.</summary>
    public decimal? Done { get; init; }

    /// <summary>How much of <see cref="Ordered"/> that is in percent, more than 100 when more was done; null when nobody said anything.</summary>
    public decimal? DonePercent { get; init; }

    /// <summary>What is on invoices and drafts, with what was done beyond the order; null without the right to read invoices.</summary>
    public decimal? Billed { get; init; }
}

/// <summary>Sets the state of a line in percent.</summary>
/// <param name="Percent">0 to 100 with two places; null takes the state away.</param>
/// <param name="Day">The day the line was that far; null for today. It is the day of supply of an invoice.</param>
public sealed record LineProgressInput(decimal? Percent, DateOnly? Day = null);
