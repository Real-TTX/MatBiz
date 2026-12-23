namespace MatBiz.Contracts.Purchasing;

/// <summary>The events of the module purchasing, all of version 1. Those that name a price are only for whoever has <see cref="PurchasingRights.Read"/>.</summary>
public static class PurchasingEvents
{
    /// <summary>An order was placed with a supplier (<see cref="PurchaseOrderEvent"/>).</summary>
    public const string OrderPlaced = "purchasing.order.placed";

    /// <summary>An order, or what was still expected of it, was cancelled (<see cref="PurchaseOrderEvent"/>).</summary>
    public const string OrderCancelled = "purchasing.order.cancelled";

    /// <summary>Goods of an order came (<see cref="GoodsReceivedEvent"/>).</summary>
    public const string GoodsReceived = "purchasing.goods.received";

    /// <summary>A goods receipt was taken back (<see cref="GoodsReversedEvent"/>).</summary>
    public const string GoodsReversed = "purchasing.goods.reversed";

    /// <summary>What an item costs at a supplier changed (<see cref="ConditionChangedEvent"/>).</summary>
    public const string ConditionChanged = "purchasing.condition.changed";
}

/// <summary>What <see cref="PurchasingEvents.OrderPlaced"/> and <see cref="PurchasingEvents.OrderCancelled"/> say: the order as it stands.</summary>
public sealed record PurchaseOrderEvent
{
    public required Guid OrderId { get; init; }

    public string? Number { get; init; }

    /// <summary>The state before a cancellation or after placing (<see cref="PurchaseOrderStates"/>).</summary>
    public required string State { get; init; }

    public Guid? SupplierId { get; init; }

    public string? SupplierNumber { get; init; }

    public string? SupplierName { get; init; }

    public DateOnly OrderDate { get; init; }

    /// <summary>The day the goods are expected; null for none.</summary>
    public DateOnly? ExpectedDate { get; init; }

    public string Currency { get; init; } = string.Empty;

    public decimal Net { get; init; }

    public decimal Tax { get; init; }

    public decimal Gross { get; init; }

    /// <summary>Why it was cancelled.</summary>
    public string? Reason { get; init; }

    /// <summary>The item lines in their order.</summary>
    public IReadOnlyList<PurchaseOrderEventLine> Lines { get; init; } = [];
}

/// <summary>An item line of an order in an event.</summary>
public sealed record PurchaseOrderEventLine
{
    public required Guid OrderLineId { get; init; }

    public Guid? ItemId { get; init; }

    public string? ItemNumber { get; init; }

    /// <summary>The number the supplier has for the item.</summary>
    public string? SupplierSku { get; init; }

    public string Name { get; init; } = string.Empty;

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    public decimal UnitPrice { get; init; }

    public decimal DiscountPercent { get; init; }

    /// <summary>The amount of the line in the price mode of the order.</summary>
    public decimal Amount { get; init; }
}

/// <summary>What <see cref="PurchasingEvents.GoodsReceived"/> says: a goods receipt as it was booked. The stock books it in.</summary>
public sealed record GoodsReceivedEvent
{
    /// <summary>The goods receipt.</summary>
    public required Guid ReceiptId { get; init; }

    /// <summary>Its number (<c>WE-2026-0031</c>).</summary>
    public string? ReceiptNumber { get; init; }

    public required Guid OrderId { get; init; }

    public string? OrderNumber { get; init; }

    public Guid? SupplierId { get; init; }

    public string? SupplierName { get; init; }

    /// <summary>The day the goods came.</summary>
    public DateOnly ReceiptDate { get; init; }

    /// <summary>The number on the supplier's delivery note.</summary>
    public string? DeliveryNote { get; init; }

    /// <summary>The location of the stock the goods go to; null for the default one.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The item lines in their order.</summary>
    public IReadOnlyList<GoodsEventLine> Lines { get; init; } = [];

    /// <summary>Whether everything of the order is here now.</summary>
    public bool Complete { get; init; }
}

/// <summary>What <see cref="PurchasingEvents.GoodsReversed"/> says: the goods receipt that was taken back, with the lines it had.</summary>
public sealed record GoodsReversedEvent
{
    /// <summary>The goods receipt.</summary>
    public required Guid ReceiptId { get; init; }

    public string? ReceiptNumber { get; init; }

    public required Guid OrderId { get; init; }

    public string? OrderNumber { get; init; }

    public Guid? SupplierId { get; init; }

    public string? SupplierName { get; init; }

    /// <summary>The day the goods had come.</summary>
    public DateOnly ReceiptDate { get; init; }

    public string? DeliveryNote { get; init; }

    public Guid? LocationId { get; init; }

    /// <summary>Why it was taken back.</summary>
    public string? Reason { get; init; }

    /// <summary>The item lines in their order, without costs: the stock takes out what it booked in.</summary>
    public IReadOnlyList<GoodsEventLine> Lines { get; init; } = [];
}

/// <summary>An item line of a goods receipt in an event.</summary>
public sealed record GoodsEventLine
{
    /// <summary>The line of the order it came for.</summary>
    public required Guid OrderLineId { get; init; }

    /// <summary>The item; null for a line without one.</summary>
    public Guid? ItemId { get; init; }

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    /// <summary>
    /// What a unit cost: net, after every discount of the order, in the currency of the company. Null for an order in another currency (MatBiz invents
    /// no rate) and in <see cref="GoodsReversedEvent"/>.
    /// </summary>
    public decimal? UnitCost { get; init; }
}

/// <summary>What <see cref="PurchasingEvents.ConditionChanged"/> says: the condition as it stands, or as it was when it was deleted.</summary>
public sealed record ConditionChangedEvent
{
    public required Guid ConditionId { get; init; }

    public required Guid SupplierId { get; init; }

    public required Guid ItemId { get; init; }

    public string? SupplierSku { get; init; }

    public decimal Price { get; init; }

    public string Currency { get; init; } = string.Empty;

    public decimal MinQuantity { get; init; }

    public int LeadTimeDays { get; init; }

    /// <summary>Whether the item is bought here when nobody says otherwise.</summary>
    public bool IsPreferred { get; init; }

    /// <summary>Whether it was deleted.</summary>
    public bool Deleted { get; init; }
}
