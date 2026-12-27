using MatBiz.Contracts.Records;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;

namespace MatBiz.Site.Models;

/// <summary>A construction site (table <c>site.BuildingSite</c>; its name is not <c>Site</c>, because that is the namespace).</summary>
[RecordType(SiteNames.SiteRecord)]
internal sealed class BuildingSite : CompanyEntity, IHasCustomValues
{
    public const int NumberLength = 40;

    public const int NameLength = 200;

    public const int StreetLength = 200;

    public const int PostalCodeLength = 20;

    public const int CityLength = 100;

    public const int TextLength = 4000;

    public string Number { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public SiteStatus Status { get; set; } = SiteStatus.Planned;

    /// <summary>The customer (a contact of the module contacts, no foreign key).</summary>
    [NoAudit]
    public Guid? ContactId { get; set; }

    /// <summary>Its name when the site was saved last.</summary>
    public string? ContactName { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    /// <summary>Who runs it (the id of the account, no foreign key).</summary>
    [NoAudit]
    public long? ManagerId { get; set; }

    public DateOnly? StartDate { get; set; }

    public DateOnly? AcceptanceDate { get; set; }

    public DateOnly? WarrantyUntil { get; set; }

    public decimal RetentionPercent { get; set; }

    public DateOnly? RetentionDueDate { get; set; }

    public bool ReverseCharge { get; set; }

    public bool PrivateCustomer { get; set; }

    public string? Notes { get; set; }

    public string? CustomValues { get; set; }
}

/// <summary>An order of a site (table <c>site.SiteOrder</c>). Everything about the order is read from the document.</summary>
internal sealed class SiteOrder : CompanyEntity, IAuditChild
{
    public long SiteId { get; set; }

    public BuildingSite? Site { get; set; }

    /// <summary>The order (a document of the kernel, no foreign key).</summary>
    [NoAudit]
    public Guid OrderId { get; set; }

    /// <summary>Whether it came after the first one.</summary>
    public bool IsChangeOrder { get; set; }

    public RecordRef AuditRoot => new(SiteNames.SiteRecord, Site?.AppId ?? Guid.Empty);
}

/// <summary>A sheet of measurements (table <c>site.Measurement</c>).</summary>
internal sealed class Measurement : CompanyEntity
{
    public const int TitleLength = 200;

    public const int PersonLength = 200;

    public const int TextLength = 4000;

    [NoAudit]
    public long SiteId { get; set; }

    public BuildingSite? Site { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateOnly MeasureDate { get; set; }

    /// <summary>Who measured (the id of the account, no foreign key).</summary>
    [NoAudit]
    public long? PersonId { get; set; }

    /// <summary>The name of who measured when the sheet was saved: for when it is no member any more.</summary>
    public string? PersonName { get; set; }

    public MeasurementStatus Status { get; set; } = MeasurementStatus.Draft;

    public string? Notes { get; set; }

    /// <summary>The invoice that covers its days; null while none does. How much is billed say the documents, never this.</summary>
    [NoAudit]
    public long? InvoiceId { get; set; }

    public SiteInvoice? Invoice { get; set; }
}

/// <summary>A line of a sheet (table <c>site.MeasurementLine</c>).</summary>
internal sealed class MeasurementLine : CompanyEntity, IAuditChild
{
    public const int DescriptionLength = 500;

    public const int LocationLength = 200;

    public const int UnitLength = 40;

    public long MeasurementId { get; set; }

    public Measurement? Measurement { get; set; }

    /// <summary>The line of an order (no foreign key); null for extra work.</summary>
    [NoAudit]
    public Guid? OrderLineId { get; set; }

    /// <summary>What was measured: for a line of an order its name when it was written.</summary>
    public string Description { get; set; } = string.Empty;

    public string? Location { get; set; }

    public string Formula { get; set; } = string.Empty;

    public decimal Quantity { get; set; }

    public string? Unit { get; set; }

    /// <summary>The price of extra work in the price mode of the orders; null while nobody knows it.</summary>
    [AuditRight(SiteModule.ReadOrders)]
    public decimal? UnitPrice { get; set; }

    public RecordRef AuditRoot => new(SiteNames.MeasurementRecord, Measurement?.AppId ?? Guid.Empty);
}

/// <summary>The state of a line of an order in percent (table <c>site.LineProgress</c>): for lines that are not measured.</summary>
internal sealed class LineProgress : CompanyEntity, IAuditChild
{
    public long SiteId { get; set; }

    public BuildingSite? Site { get; set; }

    [NoAudit]
    public Guid OrderLineId { get; set; }

    public decimal Percent { get; set; }

    /// <summary>The day the line was that far.</summary>
    public DateOnly Day { get; set; }

    /// <summary>The invoice that covers it; null while none does.</summary>
    [NoAudit]
    public long? InvoiceId { get; set; }

    public SiteInvoice? Invoice { get; set; }

    public RecordRef AuditRoot => new(SiteNames.SiteRecord, Site?.AppId ?? Guid.Empty);
}

/// <summary>
/// An invoice the module made for a site (table <c>site.SiteInvoice</c>). Number, dates and amounts stand on the document only; here is what the document does not know: what the invoice
/// is for the site and what the customer keeps back of it. It is not in the history, which also those read who may not see invoices.
/// </summary>
internal sealed class SiteInvoice : CompanyEntity, INotAudited, INotInChangeLog
{
    public long SiteId { get; set; }

    public BuildingSite? Site { get; set; }

    public SiteInvoiceKind Kind { get; set; }

    public int Sequence { get; set; }

    public BillingBasis Basis { get; set; }

    /// <summary>The invoice (a document of the kernel, no foreign key).</summary>
    public Guid DocumentId { get; set; }

    /// <summary>Where the document stood when it was looked at last; whoever decides looks again.</summary>
    public SiteInvoiceStatus Status { get; set; }

    public decimal RetentionPercent { get; set; }

    public DateOnly? RetentionDueDate { get; set; }
}

