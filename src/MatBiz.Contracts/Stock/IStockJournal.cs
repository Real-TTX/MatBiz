using System.Text.Json;

namespace MatBiz.Contracts.Stock;

/// <summary>
/// The journal of the module <c>stock</c> for a module that follows it item by item (serial numbers and batches, E-02): every movement in the order it was
/// booked, each once. An event only says that there is something new; whoever keeps the place it read to misses nothing and reads nothing twice, whatever
/// comes late, twice or not at all because the module was off. Like <see cref="IStockReader"/> it asks for no right; while the stock is off
/// <see cref="Available"/> is false and nothing is found.
/// </summary>
public interface IStockJournal
{
    /// <summary>Whether the module is on in the company.</summary>
    bool Available { get; }

    /// <summary>
    /// Whether goods of an order stay until the order is completed, whatever its delivery notes say (the settings <c>stock.bookSales</c> and <c>stock.issueOn</c> as they
    /// are now). Off, a delivery note books its goods itself, or orders book nothing at all.
    /// </summary>
    bool LeavesWithOrder { get; }

    /// <summary>What is there of an item at each location and the last movement that made it so, seen at one moment.</summary>
    Task<StockPosition> PositionAsync(Guid itemId, CancellationToken ct = default);

    /// <summary>
    /// The movements of an item after <paramref name="sequence"/> (0 for all), oldest first, at most <paramref name="max"/>. Bookings of one item wait for each
    /// other, so no movement with a smaller sequence appears later.
    /// </summary>
    Task<IReadOnlyList<StockJournalEntry>> AfterAsync(Guid itemId, long sequence, int max, CancellationToken ct = default);
}

/// <summary>What is there of an item (<see cref="IStockJournal.PositionAsync"/>).</summary>
/// <param name="Sequence">The last movement; 0 for none.</param>
/// <param name="Levels">What is at each location; those with nothing may be missing.</param>
public sealed record StockPosition(long Sequence, IReadOnlyDictionary<Guid, decimal> Levels);

/// <summary>A line of the journal as a module that follows it reads it.</summary>
public sealed record StockJournalEntry
{
    /// <summary>Its place in the journal of its item: it only rises. It never leaves the server.</summary>
    public required long Sequence { get; init; }

    public required Guid MovementId { get; init; }

    public required Guid ItemId { get; init; }

    public required Guid LocationId { get; init; }

    public StockMovementKind Kind { get; init; }

    /// <summary>What came in (positive) or went out (negative).</summary>
    public decimal Quantity { get; init; }

    public DateOnly MovementDate { get; init; }

    /// <summary>The kind of record it comes from, as the journal shows it; null for one booked by hand.</summary>
    public string? ReferenceType { get; init; }

    public Guid? ReferenceId { get; init; }

    public string? ReferenceLabel { get; init; }

    /// <summary>
    /// The document whose goods moved: the goods receipt where the journal names its order, else the document of the reference; null when it is none.
    /// </summary>
    public string? DocumentType { get; init; }

    public Guid? DocumentId { get; init; }

    /// <summary>What was booked together: the same for every movement of a booking, another one for what takes it back; null for one booked by hand.</summary>
    public Guid? Booking { get; init; }

    /// <summary>The booking this one takes back (E-08); null when it takes none back, or the journal cannot say which.</summary>
    public Guid? Reverses { get; init; }

    public string? Note { get; init; }

    /// <summary>The data of the extensions of the line (K-13), by the id of the extension.</summary>
    public IReadOnlyDictionary<string, JsonElement> Extensions { get; init; } = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
}
