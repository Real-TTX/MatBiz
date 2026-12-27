using MatBiz.Domain.Site;

namespace MatBiz.Contracts.Site;

/// <summary>The events of the module site, all of version 1.</summary>
public static class SiteEvents
{
    /// <summary>A construction site was made (<see cref="SiteEvent"/>).</summary>
    public const string Created = "site.site.created";

    /// <summary>The customer accepted the work (<see cref="SiteEvent"/>, with <see cref="SiteEvent.AcceptanceDate"/>).</summary>
    public const string Accepted = "site.site.accepted";

    /// <summary>A sheet of measurements counts from now on (<see cref="MeasurementEvent"/>).</summary>
    public const string MeasurementFinalized = "site.measurement.finalized";

    /// <summary>The draft of an invoice of a site was made (<see cref="SiteInvoiceEvent"/>).</summary>
    public const string InvoiceDrafted = "site.invoice.drafted";
}

/// <summary>The names other modules and clients use.</summary>
public static class SiteNames
{
    /// <summary>The kind of record of a construction site.</summary>
    public const string SiteRecord = "site.site";

    /// <summary>The kind of record of a sheet of measurements.</summary>
    public const string MeasurementRecord = "site.measurement";

    /// <summary>The extension of the lines of an invoice with the share of labour (<see cref="LabourPercent"/>).</summary>
    public const string LabourExtension = "site.labour";

    /// <summary>The field of <see cref="LabourExtension"/>: how much of the amount is labour, machines and travel, 0 to 100.</summary>
    public const string LabourPercent = "percent";
}

/// <summary>A construction site as it is after what happened.</summary>
public sealed record SiteEvent
{
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    public required string Name { get; init; }

    public SiteStatus Status { get; init; }

    public Guid? ContactId { get; init; }

    public string? ContactName { get; init; }

    public DateOnly? AcceptanceDate { get; init; }
}

/// <summary>A sheet of measurements that counts. It says no price: who measures need not see any.</summary>
public sealed record MeasurementEvent
{
    public required Guid Id { get; init; }

    public required Guid SiteId { get; init; }

    public required string SiteNumber { get; init; }

    /// <summary>The title of the sheet, as a notification shows it.</summary>
    public required string Name { get; init; }

    public DateOnly MeasureDate { get; init; }

    public IReadOnlyList<MeasurementEventLine> Lines { get; init; } = [];
}

/// <summary>A line of a <see cref="MeasurementEvent"/>.</summary>
/// <param name="Id">The line.</param>
/// <param name="OrderLineId">The line of the order it measures; null for extra work.</param>
/// <param name="Description">What was measured.</param>
/// <param name="Quantity">How much.</param>
/// <param name="Unit">The unit.</param>
public sealed record MeasurementEventLine(Guid Id, Guid? OrderLineId, string Description, decimal Quantity, string? Unit);

/// <summary>The draft of an invoice of a site. Its amounts stand on the invoice only.</summary>
public sealed record SiteInvoiceEvent
{
    /// <summary>The site.</summary>
    public required Guid Id { get; init; }

    public required string Number { get; init; }

    public required string Name { get; init; }

    public SiteInvoiceKind Kind { get; init; }

    /// <summary>Which progress invoice it is; the final one goes on counting.</summary>
    public int Sequence { get; init; }

    /// <summary>The invoice.</summary>
    public required Guid DocumentId { get; init; }
}
