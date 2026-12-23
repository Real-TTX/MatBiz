using System.Text.Json;

namespace MatBiz.Contracts.Stock;

/// <summary>The events of the module stock, all of version 1.</summary>
public static class StockEvents
{
    /// <summary>Goods came in, went out or moved: one event for each line of the journal (<see cref="StockMovementEvent"/>).</summary>
    public const string MovementBooked = "stock.movement.booked";

    /// <summary>An item fell below its reorder level: once, until it recovered (<see cref="StockLowEvent"/>).</summary>
    public const string LevelLow = "stock.level.low";
}

/// <summary>
/// The payload of <see cref="StockEvents.MovementBooked"/>. It says nothing about what the goods cost: an event leaves MatBiz through webhooks,
/// and purchase prices are for those who may see them.
/// </summary>
public sealed record StockMovementEvent
{
    /// <summary>The line of the journal.</summary>
    public required Guid MovementAppId { get; init; }

    public required Guid ItemAppId { get; init; }

    public string? ItemNumber { get; init; }

    public required Guid LocationAppId { get; init; }

    public string? LocationCode { get; init; }

    public StockMovementKind Kind { get; init; }

    /// <summary>What came in (positive) or went out (negative).</summary>
    public decimal Quantity { get; init; }

    /// <summary>What was at the location afterwards.</summary>
    public decimal Balance { get; init; }

    /// <summary>What was there over every location after the whole booking.</summary>
    public decimal OnHand { get; init; }

    /// <summary><see cref="OnHand"/> less what is reserved.</summary>
    public decimal Available { get; init; }

    public DateOnly MovementDate { get; init; }

    /// <summary>The kind of record the movement comes from; null for one booked by hand.</summary>
    public string? ReferenceType { get; init; }

    public Guid? ReferenceId { get; init; }

    public string? ReferenceLabel { get; init; }

    /// <summary>The data of the extensions of the line (K-13), by the id of the extension.</summary>
    public IReadOnlyDictionary<string, JsonElement> Extensions { get; init; } = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
}

/// <summary>The payload of <see cref="StockEvents.LevelLow"/>.</summary>
public sealed record StockLowEvent
{
    public required Guid ItemAppId { get; init; }

    public string? ItemNumber { get; init; }

    public string? ItemName { get; init; }

    /// <summary>What is there over every location.</summary>
    public decimal OnHand { get; init; }

    /// <summary><see cref="OnHand"/> less what is reserved.</summary>
    public decimal Available { get; init; }

    public decimal ReorderLevel { get; init; }

    /// <summary>The stock an order should fill up to; null for none.</summary>
    public decimal? TargetLevel { get; init; }
}
