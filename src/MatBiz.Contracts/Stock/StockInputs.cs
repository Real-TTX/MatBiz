using System.Text.Json;

namespace MatBiz.Contracts.Stock;

/// <summary>A receipt or an issue booked by hand (<c>POST stock/bookings</c>). Nothing booked by hand takes a location below zero.</summary>
public sealed record BookingInput
{
    /// <summary>The item; it must be one the stock keeps count of.</summary>
    public Guid? ItemId { get; init; }

    /// <summary>The location; null for the default one.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>What comes in (positive) or goes out (negative), three places.</summary>
    public decimal? Quantity { get; init; }

    /// <summary>
    /// What a unit of a receipt cost (net); null keeps the moving average as it is. It counts only from someone who may see purchase prices
    /// (<c>items.purchase_prices</c>), from anyone else it is left out.
    /// </summary>
    public decimal? UnitCost { get; init; }

    /// <summary>The day of the movement; null for today.</summary>
    public DateOnly? MovementDate { get; init; }

    public string? Note { get; init; }

    /// <summary>The data of the extensions of the line (K-13), by the id of the extension.</summary>
    public IReadOnlyDictionary<string, JsonElement>? Extensions { get; init; }
}

/// <summary>What was counted of an item at a location (<c>POST stock/counts</c>): the difference to the books is booked as an adjustment.</summary>
public sealed record CountInput
{
    public Guid? ItemId { get; init; }

    /// <summary>The location; null for the default one.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>What is really there, 0 or more.</summary>
    public decimal? Counted { get; init; }

    public string? Note { get; init; }
}

/// <summary>Goods moved from one location to another (<c>POST stock/transfers</c>).</summary>
public sealed record TransferInput
{
    public Guid? ItemId { get; init; }

    public Guid? FromLocationId { get; init; }

    public Guid? ToLocationId { get; init; }

    /// <summary>How much, above 0 and at most what is there.</summary>
    public decimal? Quantity { get; init; }

    /// <summary>The day of the movement; null for today.</summary>
    public DateOnly? MovementDate { get; init; }

    public string? Note { get; init; }
}

/// <summary>When an item has to be ordered again (<c>PUT stock/levels/{itemId}/reorder</c>).</summary>
public sealed record ReorderInput
{
    /// <summary>The stock over every location below which the item is low; null for none.</summary>
    public decimal? ReorderLevel { get; init; }

    /// <summary>The stock an order fills up to, at least <see cref="ReorderLevel"/>; null for none.</summary>
    public decimal? TargetLevel { get; init; }

    /// <summary>The revision seen (<see cref="StockLevelDto.Revision"/>); null checks nothing.</summary>
    public long? Revision { get; init; }
}

/// <summary>A location to create or change.</summary>
public sealed record LocationInput
{
    /// <summary>The id: of the location to change, or chosen by the client for a new one.</summary>
    public Guid? Id { get; init; }

    /// <summary>1 to 20 letters, digits, <c>-</c> or <c>_</c>; kept in capitals.</summary>
    public string? Code { get; init; }

    public string? Name { get; init; }

    public string? Address { get; init; }

    /// <summary>Makes it the default one (the one before is it no more); null and false leave the default where it is.</summary>
    public bool? IsDefault { get; init; }

    /// <summary>Whether it can be booked at; null leaves it as it is.</summary>
    public bool? IsActive { get; init; }

    /// <summary>The revision seen; null checks nothing.</summary>
    public long? Revision { get; init; }
}

/// <summary>A stocktake to start.</summary>
public sealed record StocktakeStartInput
{
    /// <summary>The id chosen by the client; null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The location; null for the default one.</summary>
    public Guid? LocationId { get; init; }
}

/// <summary>What was counted for a stocktake (<c>PUT stock/stocktakes/{id}</c>); lines not named stay as they are.</summary>
public sealed record StocktakeCountsInput
{
    public IReadOnlyList<StocktakeCountInput> Counts { get; init; } = [];

    /// <summary>The revision seen; null checks nothing.</summary>
    public long? Revision { get; init; }
}

/// <summary>What was counted of one item; an item that is not on the stocktake yet is added.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="Counted">What is really there, 0 or more; null takes the count back.</param>
public sealed record StocktakeCountInput(Guid ItemId, decimal? Counted);

/// <summary>The revision seen of a record to delete or to post.</summary>
public sealed record StockRevisionInput(long? Revision = null);
