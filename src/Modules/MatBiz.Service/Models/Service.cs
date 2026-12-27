using MatBiz.Contracts.Records;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;

namespace MatBiz.Service.Models;

/// <summary>An installation at a customer (table <c>service.Asset</c>).</summary>
internal sealed class Asset : CompanyEntity, IHasCustomValues
{
    public const int NumberLength = 40;

    public const int NameLength = 200;

    public const int SerialLength = 100;

    public const int LocationLength = 200;

    public const int TextLength = 4000;

    public string Number { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? SerialNumber { get; set; }

    /// <summary>The customer (a contact of the module contacts, no foreign key).</summary>
    [NoAudit]
    public Guid? ContactId { get; set; }

    /// <summary>Its name when the installation was saved last.</summary>
    public string? ContactName { get; set; }

    public string? Location { get; set; }

    public DateOnly? InstalledOn { get; set; }

    /// <summary>The months between two maintenances; null for none.</summary>
    public int? IntervalMonths { get; set; }

    public DateOnly? LastMaintenance { get; set; }

    public DateOnly? NextMaintenance { get; set; }

    /// <summary>The <see cref="NextMaintenance"/> an order was planned for last: the job plans a day once, also when the order was given up or deleted.</summary>
    public DateOnly? PlannedFor { get; set; }

    public bool IsActive { get; set; } = true;

    public string? Notes { get; set; }

    public string? CustomValues { get; set; }
}

/// <summary>A service order (table <c>service.ServiceOrder</c>).</summary>
[RecordType(ServiceNames.OrderRecord)]
internal sealed class ServiceOrder : CompanyEntity, IHasCustomValues
{
    public const int NumberLength = 40;

    public const int TitleLength = 200;

    public const int TextLength = 4000;

    public string Number { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public ServiceOrderKind Kind { get; set; }

    public ServicePriority Priority { get; set; } = ServicePriority.Normal;

    public ServiceOrderStatus Status { get; set; } = ServiceOrderStatus.New;

    /// <summary>The customer (a contact of the module contacts, no foreign key).</summary>
    [NoAudit]
    public Guid? ContactId { get; set; }

    /// <summary>Its name when the order was saved last.</summary>
    public string? ContactName { get; set; }

    [NoAudit]
    public long? AssetId { get; set; }

    public Asset? Asset { get; set; }

    /// <summary>Who does it (the id of the account, no foreign key).</summary>
    [NoAudit]
    public long? TechnicianId { get; set; }

    public DateOnly? ScheduledDate { get; set; }

    /// <summary>The day the work was done: the day of supply of the invoice.</summary>
    public DateOnly? DoneDate { get; set; }

    /// <summary>The day it was done on before it was taken up again: suggested when it is done once more.</summary>
    [NoAudit]
    public DateOnly? DoneBefore { get; set; }

    public string? Description { get; set; }

    public string? Resolution { get; set; }

    /// <summary>The invoice, or its draft; null while the order is not billed.</summary>
    [NoAudit]
    public Guid? InvoiceId { get; set; }

    /// <summary>The number of the invoice once it is issued.</summary>
    [AuditRight(ServiceModule.ReadInvoices)]
    public string? InvoiceNumber { get; set; }

    /// <summary>The dates of the installation before this maintenance was done: taken up again, the order gives them back.</summary>
    [NoAudit]
    public DateOnly? AssetLastBefore { get; set; }

    [NoAudit]
    public DateOnly? AssetNextBefore { get; set; }

    /// <summary>The next maintenance this order set; the dates are given back only while the installation still has it.</summary>
    [NoAudit]
    public DateOnly? AssetNextSet { get; set; }

    public string? CustomValues { get; set; }
}

/// <summary>Hours or material of a service order (table <c>service.ServiceOrderItem</c>).</summary>
internal sealed class ServiceOrderItem : CompanyEntity, IAuditChild
{
    public const int DescriptionLength = 500;

    public const int NameLength = 200;

    public const int UnitLength = 40;

    public long OrderId { get; set; }

    public ServiceOrder? Order { get; set; }

    public ServiceItemKind Kind { get; set; }

    public DateOnly WorkDate { get; set; }

    public string? Description { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>The price of one without tax; null while nobody knows it, 0 for free of charge.</summary>
    public decimal? UnitPrice { get; set; }

    /// <summary>The unit of the article when it was booked; null for hours and for material without an article.</summary>
    public string? Unit { get; set; }

    /// <summary>The rate class of the article when it was booked: for when it is gone.</summary>
    [NoAudit]
    public string? RateClass { get; set; }

    /// <summary>The article (of the module items, no foreign key).</summary>
    [NoAudit]
    public Guid? ItemId { get; set; }

    /// <summary>Who worked (the id of the account, no foreign key); null for material.</summary>
    [NoAudit]
    public long? PersonId { get; set; }

    /// <summary>The name of who worked when it was booked: for when it is no member any more.</summary>
    public string? PersonName { get; set; }

    public RecordRef AuditRoot => new(ServiceNames.OrderRecord, Order?.AppId ?? Guid.Empty);
}

/// <summary>
/// One time a service order was done (table <c>service.OrderCompletion</c>): what the stock has to follow. An order that is taken up again and done once more has two. It
/// knows its order by <see cref="OrderAppId"/>, so it can be taken back also after the order is deleted.
/// </summary>
internal sealed class OrderCompletion : CompanyEntity, INotAudited, INotInChangeLog
{
    public Guid OrderAppId { get; set; }

    public string OrderNumber { get; set; } = string.Empty;

    /// <summary>The day somebody said that it is done: the stock books on that day, also when the work was done before.</summary>
    public DateOnly DoneDate { get; set; }

    /// <summary>
    /// Whether the stock follows it: it was on when the order was done, or goods of the order had left before and only wait to come back. What was used without the stock is never
    /// booked later.
    /// </summary>
    public bool BooksStock { get; set; }

    /// <summary>When the stock booked it (UTC); null while it has not.</summary>
    public DateTime? BookedDate { get; set; }

    /// <summary>The day the order was taken up again; null while it is done.</summary>
    public DateOnly? ReopenedDate { get; set; }

    /// <summary>When the stock took it back (UTC); null while it has not.</summary>
    public DateTime? ReversalBookedDate { get; set; }

    /// <summary>Whether the stock still has something to do.</summary>
    public bool IsWaiting => BooksStock && (ReopenedDate is null ? BookedDate is null : ReversalBookedDate is null);
}
