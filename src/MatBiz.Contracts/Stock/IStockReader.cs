namespace MatBiz.Contracts.Stock;

/// <summary>The rights of the module <c>stock</c> other modules ask about.</summary>
public static class StockRights
{
    /// <summary>Seeing stocks, movements and reservations.</summary>
    public const string Read = "stock.read";
}

/// <summary>
/// The read contract of the module <c>stock</c> (ARCHITECTURE 4.3): what is there, what is reserved and what is still available of an item. While
/// the module is off (or not installed) the kernel's empty implementation answers: <see cref="Available"/> is false and nothing is found. Like
/// <c>IItemReader</c> it works in the company of the actor and asks for no right of the module, the caller checks its own; average cost and value are
/// there only for whoever may see purchase prices (<c>items.purchase_prices</c>), the system included.
/// </summary>
public interface IStockReader
{
    /// <summary>Whether the module is on in the company: without it, the caller hides what needs a stock.</summary>
    bool Available { get; }

    /// <summary>The stock of an item, with zeros for one that never had any; null for one the stock keeps no count of (a service, an unknown item).</summary>
    Task<StockLevelDto?> LevelAsync(Guid itemId, CancellationToken ct = default);

    /// <summary>The stocks of <paramref name="itemIds"/> by number of the item, without those the stock keeps no count of.</summary>
    Task<IReadOnlyList<StockLevelDto>> LevelsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct = default);

    /// <summary>Every item below its reorder level, by number.</summary>
    Task<IReadOnlyList<StockLevelDto>> BelowReorderLevelAsync(CancellationToken ct = default);

    /// <summary>The locations that can be booked at, the default one first.</summary>
    Task<IReadOnlyList<LocationDto>> LocationsAsync(CancellationToken ct = default);

    /// <summary>What a record holds now, by item (E-08): for itself that is available too.</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> HeldByAsync(Guid referenceId, CancellationToken ct = default);

    /// <summary>
    /// The records of the kind <paramref name="referenceType"/> that hold goods now (E-09). A module whose records could not let go while the stock was off looks here once
    /// it is on again.
    /// </summary>
    Task<IReadOnlyList<Guid>> HoldersAsync(string referenceType, CancellationToken ct = default);
}
