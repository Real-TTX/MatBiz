using MatBiz.Contracts.Items;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Production.Models;

/// <summary>What an article is made of (table <c>production.Bom</c>): one bill for each article of a company.</summary>
internal sealed class Bom : CompanyEntity
{
    public const int NotesLength = 2000;

    /// <summary>The article (of the module items).</summary>
    [NoAudit]
    public Guid ItemId { get; set; }

    public string? Notes { get; set; }

    public List<BomLine> Lines { get; } = [];
}

/// <summary>A component of a bill (table <c>production.BomLine</c>).</summary>
internal sealed class BomLine : CompanyEntity, IAuditChild, INotInChangeLog
{
    public long BomId { get; set; }

    public Bom? Bom { get; set; }

    [NoAudit]
    public Guid ComponentId { get; set; }

    /// <summary>How much one piece of the article needs.</summary>
    public decimal Quantity { get; set; }

    public RecordRef AuditRoot => new(ProductionNames.BomRecord, Bom?.AppId ?? Guid.Empty);
}

/// <summary>An order to make an article (table <c>production.ProductionOrder</c>); its texts are those of the day it was made.</summary>
[RecordType(ProductionNames.OrderRecord)]
internal sealed class ProductionOrder : CompanyEntity
{
    public const int NumberLength = 100;

    public const int ItemNumberLength = 60;

    public const int ItemNameLength = 1000;

    public const int UnitLength = 40;

    public const int NotesLength = 2000;

    public const int ReasonLength = 500;

    public string Number { get; set; } = string.Empty;

    [NoAudit]
    public Guid ItemId { get; set; }

    public string ItemNumber { get; set; } = string.Empty;

    public string ItemName { get; set; } = string.Empty;

    public string Unit { get; set; } = string.Empty;

    public decimal Quantity { get; set; }

    /// <summary>What was made: the sum of the outputs that stand.</summary>
    public decimal CompletedQuantity { get; set; }

    public ProductionStatus Status { get; set; }

    public DateOnly? PlannedStart { get; set; }

    public DateOnly? DueDate { get; set; }

    public DateOnly? CompletedDate { get; set; }

    public string? Notes { get; set; }

    public string? CancelReason { get; set; }

    public List<OrderComponent> Components { get; } = [];

    public List<ProductionOutput> Outputs { get; } = [];

    /// <summary>Whether it can still be worked on.</summary>
    public bool IsOpen => Status is ProductionStatus.Planned or ProductionStatus.Started;
}

/// <summary>A component of an order (table <c>production.OrderComponent</c>), taken from the bill when the order was made.</summary>
internal sealed class OrderComponent : CompanyEntity, IAuditChild, INotInChangeLog
{
    public long OrderId { get; set; }

    public ProductionOrder? Order { get; set; }

    /// <summary>Its place, as in the bill.</summary>
    [NoAudit]
    public int Position { get; set; }

    [NoAudit]
    public Guid ComponentId { get; set; }

    public string ComponentNumber { get; set; } = string.Empty;

    public string ComponentName { get; set; } = string.Empty;

    public string Unit { get; set; } = string.Empty;

    /// <summary>What the bill said for one piece.</summary>
    public decimal PerUnit { get; set; }

    /// <summary>What the order needs by the bill.</summary>
    public decimal Quantity { get; set; }

    /// <summary>What it really takes, over the whole order.</summary>
    public decimal ActualQuantity { get; set; }

    public RecordRef AuditRoot => new(ProductionNames.OrderRecord, Order?.AppId ?? Guid.Empty);
}

/// <summary>
/// Pieces of an order reported as done (table <c>production.ProductionOutput</c>): what is booked, once, as it stands here. It is never deleted; taken back it stays with
/// its reason.
/// </summary>
internal sealed class ProductionOutput : CompanyEntity, IAuditChild, INotInChangeLog
{
    public long OrderId { get; set; }

    public ProductionOrder? Order { get; set; }

    public decimal Quantity { get; set; }

    public DateOnly OutputDate { get; set; }

    public bool IsFinal { get; set; }

    /// <summary>Whether the stock books it, as the setting said then.</summary>
    [NoAudit]
    public bool BooksStock { get; set; }

    /// <summary>What a piece cost; it is worked out right before the first try to book it and stays.</summary>
    [AuditRight(ItemRights.PurchasePrices)]
    public decimal? UnitCost { get; set; }

    /// <summary>When the stock had it (UTC).</summary>
    [NoAudit]
    public DateTime? BookedDate { get; set; }

    public DateOnly? ReversedDate { get; set; }

    public string? ReverseReason { get; set; }

    /// <summary>When the stock had taken it back (UTC).</summary>
    [NoAudit]
    public DateTime? ReversalBookedDate { get; set; }

    /// <summary>The numbers of what was made (<c>jsonb</c>, K-13), by the id of the extension.</summary>
    [NoAudit]
    public string Extensions { get; set; } = "{}";

    public List<OutputComponent> Consumed { get; } = [];

    /// <summary>Whether the stock still has to do something for it.</summary>
    public bool IsWaiting => BooksStock && (ReversedDate is null ? BookedDate is null : ReversalBookedDate is null);

    public RecordRef AuditRoot => new(ProductionNames.OrderRecord, Order?.AppId ?? Guid.Empty);
}

/// <summary>What an output took of a component (table <c>production.OutputComponent</c>); it never changes.</summary>
internal sealed class OutputComponent : CompanyEntity, INotAudited, INotInChangeLog
{
    public long OutputId { get; set; }

    public ProductionOutput? Output { get; set; }

    public long OrderComponentId { get; set; }

    public OrderComponent? OrderComponent { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>The numbers that were taken (<c>jsonb</c>, K-13), by the id of the extension.</summary>
    public string Extensions { get; set; } = "{}";
}
