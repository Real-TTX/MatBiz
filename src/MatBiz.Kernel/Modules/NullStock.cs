using MatBiz.Contracts.Stock;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IStockReader"/> while the module <c>stock</c> is off in the company (or not installed): nothing is kept count of.</summary>
public sealed class NullStockReader : IStockReader
{
    public bool Available => false;

    public Task<StockLevelDto?> LevelAsync(Guid itemId, CancellationToken ct = default) => Task.FromResult<StockLevelDto?>(null);

    public Task<IReadOnlyList<StockLevelDto>> LevelsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<StockLevelDto>>([]);

    public Task<IReadOnlyList<StockLevelDto>> BelowReorderLevelAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<StockLevelDto>>([]);

    public Task<IReadOnlyList<LocationDto>> LocationsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<LocationDto>>([]);
}

/// <summary>The empty <see cref="IStockBooking"/> while the module <c>stock</c> is off in the company (or not installed): nothing is booked.</summary>
public sealed class NullStockBooking : IStockBooking
{
    public bool Available => false;

    public Task<StockBookingResult> BookAsync(StockSource source, string key, IReadOnlyList<StockBookingLine> lines, CancellationToken ct = default) =>
        Task.FromResult(new StockBookingResult(false, []));
}
