using MatBiz.Contracts.Items;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Stock.Models;

/// <summary>A place goods lie at (table <c>stock.Location</c>): exactly one per company is the default one.</summary>
[RecordType("stock.location")]
internal sealed class Location : CompanyEntity
{
    public const int CodeLength = 20;

    public const int NameLength = 100;

    public const int AddressLength = 500;

    /// <summary>In capitals, unique in the company among the locations that are not deleted.</summary>
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Address { get; set; }

    public bool IsDefault { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// The stock of an item at a location (table <c>stock.StockLevel</c>): one row for each pair, written only by <c>StockLedger</c> with an atomic
/// statement. Not audited: the journal says what happened. Its revision rises with every booking and every reservation, so clients see both.
/// </summary>
[RecordType("stock.level")]
internal sealed class StockLevel : CompanyEntity, INotAudited
{
    /// <summary>The item (its <c>AppId</c> in the module items).</summary>
    public Guid ItemId { get; set; }

    public long LocationId { get; set; }

    public Location? Location { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary>
/// What the stock knows of an item over every location (table <c>stock.StockSetting</c>): when to order it again, what it cost, whether it is
/// low. One row for each item that was ever booked, on an order or given a level; its row is the lock every change of the item's stock takes first.
/// </summary>
[RecordType("stock.setting")]
internal sealed class StockSetting : CompanyEntity, IAuditChild
{
    public Guid ItemId { get; set; }

    [AuditRight(StockModule.Read)]
    public decimal? ReorderLevel { get; set; }

    [AuditRight(StockModule.Read)]
    public decimal? TargetLevel { get; set; }

    /// <summary>The moving average (net, six places); null while no receipt said what it cost.</summary>
    [AuditRight(ItemRights.PurchasePrices)]
    public decimal? AverageCost { get; set; }

    [NoAudit]
    public bool IsLow { get; set; }

    /// <summary>
    /// Whether an order holds nothing of the item because it was not counted when the order was last looked at: once the item is counted, the
    /// reservations are made anew (<c>OrderStock.FollowAsync</c>).
    /// </summary>
    [NoAudit]
    public bool LeftOut { get; set; }

    /// <summary>How often the levels were changed by hand: what a client names as the revision it saw, untouched by bookings.</summary>
    [NoAudit]
    public long ReorderRevision { get; set; }

    /// <summary>A changed level stands in the history of the item.</summary>
    public RecordRef AuditRoot => new(StockModule.ItemType, ItemId);
}

/// <summary>
/// A line of the journal (table <c>stock.StockMovement</c>): added, never changed, never deleted (<c>StockDbContext</c> refuses both). It keeps
/// number and name of the item as they were.
/// </summary>
[RecordType("stock.movement")]
internal sealed class StockMovement : BizEntity, ICompanyOwned, INotAudited
{
    public const int ItemNumberLength = 60;

    public const int ItemNameLength = 300;

    public const int ReferenceTypeLength = 100;

    public const int ReferenceLabelLength = 200;

    public const int NoteLength = 500;

    public long CompanyId { get; set; }

    public Guid ItemId { get; set; }

    public string ItemNumber { get; set; } = string.Empty;

    public string ItemName { get; set; } = string.Empty;

    public long LocationId { get; set; }

    public Location? Location { get; set; }

    public StockMovementKind Kind { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>What was at the location afterwards.</summary>
    public decimal Balance { get; set; }

    public decimal? UnitCost { get; set; }

    public DateOnly MovementDate { get; set; }

    public string? ReferenceType { get; set; }

    public Guid? ReferenceId { get; set; }

    public string? ReferenceLabel { get; set; }

    public string? Note { get; set; }

    /// <summary>The event, or the source and key of a booking of another module (<see cref="StockBooking.Key"/>); null for one booked by hand.</summary>
    public Guid? EventId { get; set; }

    /// <summary>Its place in its booking, from 1: the same item may come twice (two serial numbers).</summary>
    public int LineNo { get; set; }

    /// <summary>The data of the extensions of the line (<c>jsonb</c>, K-13), by the id of the extension.</summary>
    public string Extensions { get; set; } = "{}";

    protected override long? ChangeLogCompanyId => CompanyId;
}

/// <summary>
/// That a booking with a key was done (table <c>stock.StockBooking</c>): inserted first, before anything else of the booking, so of two workers
/// with the same event one waits for the other and then books nothing. Unique per company and key.
/// </summary>
internal sealed class StockBooking : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public long CompanyId { get; set; }

    public Guid Key { get; set; }

    /// <summary>The key of the booking this one takes back (E-08); null for any other.</summary>
    public Guid? ReversalOf { get; set; }
}

/// <summary>
/// Goods a confirmed order holds (table <c>stock.StockReservation</c>), one row for each of its lines with goods; since E-08 also what a record of another
/// module holds (<c>IStockBooking.ReserveAsync</c>). Derived from the order and rebuilt from it at any time, so it is neither audited nor in the change log (the
/// level it belongs to is).
/// </summary>
[RecordType("stock.reservation")]
internal sealed class StockReservation : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public long CompanyId { get; set; }

    /// <summary>What holds the goods: a confirmed order, or the kind of record of another module.</summary>
    public string ReferenceType { get; set; } = Contracts.Sales.SalesDocuments.Order;

    /// <summary>The order (its <c>AppId</c>).</summary>
    public Guid OrderId { get; set; }

    public string OrderNumber { get; set; } = string.Empty;

    /// <summary>The line of the order.</summary>
    public Guid OrderLineId { get; set; }

    public Guid ItemId { get; set; }

    public string ItemNumber { get; set; } = string.Empty;

    public string ItemName { get; set; } = string.Empty;

    public long LocationId { get; set; }

    public Location? Location { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary>A stocktake of one location (table <c>stock.Stocktake</c>): at most one is open there; a posted one never changes again.</summary>
[RecordType("stock.stocktake")]
internal sealed class Stocktake : CompanyEntity
{
    public long LocationId { get; set; }

    public Location? Location { get; set; }

    public DateOnly CountDate { get; set; }

    public StocktakeStatus Status { get; set; } = StocktakeStatus.Open;

    public DateTime? PostedDate { get; set; }

    /// <summary>How many of its lines are counted; it rises with them, so a stale count is noticed.</summary>
    [NoAudit]
    public int CountedLines { get; set; }

    public List<StocktakeLine> Lines { get; set; } = [];
}

/// <summary>An item on a stocktake (table <c>stock.StocktakeLine</c>).</summary>
[RecordType("stock.stocktakeLine")]
internal sealed class StocktakeLine : BizEntity, ICompanyOwned, INotAudited, INotInChangeLog
{
    public long CompanyId { get; set; }

    public long StocktakeId { get; set; }

    public Stocktake? Stocktake { get; set; }

    public Guid ItemId { get; set; }

    public string ItemNumber { get; set; } = string.Empty;

    public string ItemName { get; set; } = string.Empty;

    /// <summary>What the books said when the item was counted; before that, when the stocktake was started.</summary>
    public decimal Expected { get; set; }

    /// <summary>What was counted; null for an item nobody counted.</summary>
    public decimal? Counted { get; set; }

    /// <summary>The movement that booked the difference (its <c>AppId</c>).</summary>
    public Guid? MovementId { get; set; }
}
