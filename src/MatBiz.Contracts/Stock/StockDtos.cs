using System.Text.Json;

namespace MatBiz.Contracts.Stock;

/// <summary>What a movement of the stock is.</summary>
public enum StockMovementKind
{
    /// <summary>Goods came in.</summary>
    Receipt = 0,

    /// <summary>Goods went out.</summary>
    Issue = 1,

    /// <summary>A count found another quantity than the books.</summary>
    Adjustment = 2,

    /// <summary>One half of a transfer between two locations.</summary>
    Transfer = 3,
}

/// <summary>The state of a stocktake.</summary>
public enum StocktakeStatus
{
    /// <summary>Being counted.</summary>
    Open = 0,

    /// <summary>Its differences are booked; it never changes again.</summary>
    Posted = 1,
}

/// <summary>
/// The stock of an item over every location (W-01), as <c>IStockReader</c>, <c>GET stock/levels/{itemId}</c> and <c>GET changes</c> answer it.
/// <see cref="AverageCost"/> and <see cref="Value"/> only for whoever may see purchase prices (<c>items.purchase_prices</c>), else null.
/// </summary>
public sealed record StockLevelDto
{
    /// <summary>The item.</summary>
    public required Guid ItemId { get; init; }

    public string ItemNumber { get; init; } = string.Empty;

    public string ItemName { get; init; } = string.Empty;

    /// <summary>The label of the unit the item is counted in.</summary>
    public string Unit { get; init; } = string.Empty;

    /// <summary>Whether the stock still keeps count of the item.</summary>
    public bool TracksStock { get; init; } = true;

    /// <summary>What is there, over every location (three places; may be negative after an order was booked out).</summary>
    public decimal OnHand { get; init; }

    /// <summary>What confirmed orders hold.</summary>
    public decimal Reserved { get; init; }

    /// <summary><see cref="OnHand"/> less <see cref="Reserved"/>; negative when goods are missing.</summary>
    public decimal Available { get; init; }

    /// <summary>Below this stock the item has to be ordered again; null for none.</summary>
    public decimal? ReorderLevel { get; init; }

    /// <summary>The stock an order should fill up to; null for none.</summary>
    public decimal? TargetLevel { get; init; }

    /// <summary>Whether <see cref="OnHand"/> is below <see cref="ReorderLevel"/>.</summary>
    public bool IsLow { get; init; }

    /// <summary>The moving average of what a unit cost (net), or the purchase price of the item while there is no average; not rounded.</summary>
    public decimal? AverageCost { get; init; }

    /// <summary><see cref="OnHand"/> times <see cref="AverageCost"/>; not rounded.</summary>
    public decimal? Value { get; init; }

    /// <summary>The locations with stock or reservations, the default one first.</summary>
    public IReadOnlyList<StockAtLocationDto> Locations { get; init; } = [];

    /// <summary>The revision of <see cref="ReorderLevel"/> and <see cref="TargetLevel"/> (<see cref="ReorderInput.Revision"/>); a booking does not raise it.</summary>
    public long Revision { get; init; }
}

/// <summary>The stock of an item at one location.</summary>
public sealed record StockAtLocationDto
{
    public required Guid LocationId { get; init; }

    public string Code { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public decimal OnHand { get; init; }

    public decimal Reserved { get; init; }

    public decimal Available { get; init; }
}

/// <summary>A row of the list of stocks (<c>GET stock/levels</c>): an item at a location, with the figures of the item over every location beside it.</summary>
public sealed record StockRowDto
{
    public required Guid ItemId { get; init; }

    public string ItemNumber { get; init; } = string.Empty;

    public string ItemName { get; init; } = string.Empty;

    /// <summary>The name of the item's category.</summary>
    public string? Category { get; init; }

    public string Unit { get; init; } = string.Empty;

    /// <summary>The location; null for an item that never had any stock.</summary>
    public Guid? LocationId { get; init; }

    public string? LocationCode { get; init; }

    public string? LocationName { get; init; }

    /// <summary>What is at the location.</summary>
    public decimal OnHand { get; init; }

    /// <summary>What confirmed orders hold at the location.</summary>
    public decimal Reserved { get; init; }

    public decimal Available { get; init; }

    /// <summary>What is there over every location: what the reorder level is compared with.</summary>
    public decimal TotalOnHand { get; init; }

    /// <summary>The reorder level of the item over every location.</summary>
    public decimal? ReorderLevel { get; init; }

    /// <summary>Whether <see cref="TotalOnHand"/> is below <see cref="ReorderLevel"/>.</summary>
    public bool IsLow { get; init; }

    /// <summary>As <see cref="StockLevelDto.AverageCost"/>, only with the right to see purchase prices.</summary>
    public decimal? AverageCost { get; init; }

    /// <summary><see cref="OnHand"/> times <see cref="AverageCost"/>, only with the right to see purchase prices.</summary>
    public decimal? Value { get; init; }

    /// <summary>When the stock changed last (UTC): a movement or a reservation.</summary>
    public DateTime? Moved { get; init; }

    /// <summary>
    /// What placed orders still bring of the item (W-03), on its first row only: nobody knows yet where the goods will lie. Null without the module purchasing.
    /// </summary>
    public decimal? Ordered { get; init; }

    /// <summary>The number of the order that brings it first; null for none and for whoever may not read orders.</summary>
    public string? OrderNumber { get; init; }

    /// <summary>The order of <see cref="OrderNumber"/>.</summary>
    public Guid? OrderId { get; init; }
}

/// <summary>The figures of the stock of a company (<c>GET stock/summary</c>). Every value only with the right to see purchase prices, else null.</summary>
public sealed record StockSummaryDto
{
    /// <summary>The currency of the values.</summary>
    public string Currency { get; init; } = string.Empty;

    /// <summary>What the stock is worth at the moving average; null without the right.</summary>
    public decimal? Value { get; init; }

    /// <summary>The locations with what their stock is worth and how many items lie there.</summary>
    public IReadOnlyList<StockLocationSummaryDto> Locations { get; init; } = [];

    /// <summary>The items the stock keeps count of.</summary>
    public int TrackedItems { get; init; }

    /// <summary>Those of them with something on hand.</summary>
    public int ItemsOnHand { get; init; }

    /// <summary>Those below their reorder level.</summary>
    public int BelowReorderLevel { get; init; }

    /// <summary>The items of <see cref="BelowReorderLevel"/> that are ordered already (W-03); null without the module purchasing.</summary>
    public int? BelowAndOrdered { get; init; }

    /// <summary>Those with less on hand than is reserved, or less than nothing.</summary>
    public int Shortages { get; init; }

    /// <summary>The lines of confirmed orders that hold goods.</summary>
    public int ReservedLines { get; init; }

    /// <summary>The orders they belong to.</summary>
    public int ReservedOrders { get; init; }

    /// <summary>What the reserved goods cost at the moving average; null without the right.</summary>
    public decimal? ReservedValue { get; init; }
}

/// <summary>A location in <see cref="StockSummaryDto"/>.</summary>
public sealed record StockLocationSummaryDto
{
    public required Guid LocationId { get; init; }

    public string Code { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    /// <summary>The items with something on hand there.</summary>
    public int Items { get; init; }

    /// <summary>What they are worth; null without the right to see purchase prices.</summary>
    public decimal? Value { get; init; }
}

/// <summary>A line of the journal of the stock: never changed, never deleted.</summary>
public sealed record MovementDto
{
    public required Guid Id { get; init; }

    public required Guid ItemId { get; init; }

    public string ItemNumber { get; init; } = string.Empty;

    public string ItemName { get; init; } = string.Empty;

    public string Unit { get; init; } = string.Empty;

    public required Guid LocationId { get; init; }

    public string LocationCode { get; init; } = string.Empty;

    public string LocationName { get; init; } = string.Empty;

    public StockMovementKind Kind { get; init; }

    /// <summary>What came in (positive) or went out (negative).</summary>
    public decimal Quantity { get; init; }

    /// <summary>What was at the location afterwards.</summary>
    public decimal Balance { get; init; }

    /// <summary>What a unit cost, for a receipt that said so; only with the right to see purchase prices.</summary>
    public decimal? UnitCost { get; init; }

    /// <summary>The day of the movement.</summary>
    public DateOnly MovementDate { get; init; }

    /// <summary>When it was booked (UTC).</summary>
    public DateTime Booked { get; init; }

    /// <summary>
    /// The kind of record it comes from (<c>sales.order</c>, <c>stock.stocktake</c>); null for one booked by hand, and, as the id and the label, for a
    /// document the person may not read.
    /// </summary>
    public string? ReferenceType { get; init; }

    public Guid? ReferenceId { get; init; }

    /// <summary>What to show for the reference (<c>AU-2026-0113</c>).</summary>
    public string? ReferenceLabel { get; init; }

    public string? Note { get; init; }

    /// <summary>The data of the extensions of the line (K-13: serial numbers, batches), by the id of the extension.</summary>
    public IReadOnlyDictionary<string, JsonElement> Extensions { get; init; } = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
}

/// <summary>Goods a confirmed order holds. Which order is there only for whoever may read orders (<c>sales.orders.read</c>); else its fields are null.</summary>
public sealed record ReservationDto
{
    public required Guid Id { get; init; }

    /// <summary>What holds the goods (E-08): an order (<c>sales.order</c>), an order of the production (<c>production.order</c>); null for whoever may not read it.</summary>
    public string? ReferenceType { get; init; }

    /// <summary>The record of <see cref="ReferenceType"/>; null for whoever may not read it.</summary>
    public Guid? OrderId { get; init; }

    /// <summary>Null for whoever may not read orders.</summary>
    public string? OrderNumber { get; init; }

    /// <summary>The line of the order; null for whoever may not read orders.</summary>
    public Guid? OrderLineId { get; init; }

    public required Guid ItemId { get; init; }

    public string ItemNumber { get; init; } = string.Empty;

    public string ItemName { get; init; } = string.Empty;

    public string Unit { get; init; } = string.Empty;

    public required Guid LocationId { get; init; }

    public string LocationName { get; init; } = string.Empty;

    public decimal Quantity { get; init; }

    /// <summary>Since when (UTC).</summary>
    public DateTime Reserved { get; init; }
}

/// <summary>A place goods lie at: a warehouse, a workshop, a van.</summary>
public sealed record LocationDto
{
    public required Guid Id { get; init; }

    /// <summary>The short name (<c>HL</c>), unique in the company.</summary>
    public string Code { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string? Address { get; init; }

    /// <summary>The one goods go to and are reserved at when nobody names another.</summary>
    public bool IsDefault { get; init; }

    /// <summary>Whether it can still be booked at.</summary>
    public bool IsActive { get; init; }

    /// <summary>The items with stock there.</summary>
    public int Items { get; init; }

    /// <summary>Whether anything was ever booked there: such a location is only taken out of use, never deleted.</summary>
    public bool HasMovements { get; init; }

    public long Revision { get; init; }
}

/// <summary>A stocktake: the items of one location, what the books say and what was counted.</summary>
public sealed record StocktakeDto
{
    public required Guid Id { get; init; }

    public required Guid LocationId { get; init; }

    public string LocationName { get; init; } = string.Empty;

    /// <summary>The day it was started.</summary>
    public DateOnly CountDate { get; init; }

    public StocktakeStatus Status { get; init; }

    /// <summary>When it was booked (UTC); null while it is open.</summary>
    public DateTime? Posted { get; init; }

    /// <summary>How many items are on it.</summary>
    public int Lines { get; init; }

    /// <summary>How many of them are counted.</summary>
    public int Counted { get; init; }

    /// <summary>How many of the counted ones differ from the books.</summary>
    public int Differences { get; init; }

    /// <summary>The items in the order of their names; empty in a list of stocktakes.</summary>
    public IReadOnlyList<StocktakeLineDto> Items { get; init; } = [];

    public long Revision { get; init; }
}

/// <summary>An item on a stocktake.</summary>
public sealed record StocktakeLineDto
{
    public required Guid Id { get; init; }

    public required Guid ItemId { get; init; }

    public string ItemNumber { get; init; } = string.Empty;

    public string ItemName { get; init; } = string.Empty;

    public string Unit { get; init; } = string.Empty;

    /// <summary>What the books said: when the stocktake was started, and again when the item was counted.</summary>
    public decimal Expected { get; init; }

    /// <summary>What was counted; null for an item nobody counted (its stock stays as it is).</summary>
    public decimal? Counted { get; init; }

    /// <summary><see cref="Counted"/> less <see cref="Expected"/>; null while not counted.</summary>
    public decimal? Difference { get; init; }

    /// <summary>The movement that booked the difference; null while open and without a difference.</summary>
    public Guid? MovementId { get; init; }
}
