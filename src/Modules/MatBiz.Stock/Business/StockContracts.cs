using System.Security.Cryptography;
using System.Text;
using MatBiz.Contracts;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Stock;
using MatBiz.Stock.Models;

namespace MatBiz.Stock.Business;

/// <summary>
/// <see cref="IStockReader"/> while the module is on (the kernel resolves it per call, <c>Provides</c> in the manifest). It asks for no right of the
/// module; what goods cost only for whoever may see purchase prices.
/// </summary>
internal sealed class StockReader(StockContext context) : IStockReader
{
    private readonly StockLevels _levels = new(context);

    public bool Available => true;

    public async Task<StockLevelDto?> LevelAsync(Guid itemId, CancellationToken ct = default) => (await LevelsAsync([itemId], ct)).FirstOrDefault();

    public async Task<IReadOnlyList<StockLevelDto>> LevelsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        return context.Actor.CompanyId is null ? [] : await _levels.DtosAsync(await _levels.ForAsync(itemIds, ct), ct);
    }

    public async Task<IReadOnlyList<StockLevelDto>> BelowReorderLevelAsync(CancellationToken ct = default) =>
        context.Actor.CompanyId is null ? [] : await _levels.DtosAsync((await _levels.AllAsync(null, ct)).Where(i => i.IsLow), ct);

    public async Task<IReadOnlyList<LocationDto>> LocationsAsync(CancellationToken ct = default) =>
        context.Actor.CompanyId is null ? [] : await new LocationService(context).ReadAsync(null, all: false, ct);
}

/// <summary>
/// <see cref="IStockBooking"/> while the module is on: a thin layer over the same ledger every booking goes through. Source and key become the id of
/// the booking, which is claimed first (<c>StockSql.ClaimAsync</c>), so the same one never happens twice.
/// </summary>
internal sealed class StockBookingService(StockContext context) : IStockBooking
{
    private const int KeyLength = 100;

    private readonly StockLedger _ledger = new(context);

    public bool Available => true;

    public async Task<StockBookingResult> BookAsync(StockSource source, string key, IReadOnlyList<StockBookingLine> lines, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.ReferenceType);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(key.Length, KeyLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(source.ReferenceType.Length, StockMovement.ReferenceTypeLength);
        _ = context.Company;
        var items = (await context.Items.FindManyAsync([.. lines.Select(l => l.ItemId).Distinct()], ct)).ToDictionary(i => i.AppId);
        foreach (var line in lines)
        {
            if (!items.ContainsKey(line.ItemId))
            {
                throw StockError.Of("unknown_item", "stock.Error.ItemUnknown", nameof(StockBookingLine.ItemId));
            }

            if (!StockRules.IsBookable(line.Quantity))
            {
                throw StockError.Of("quantity", "stock.Error.Quantity", nameof(StockBookingLine.Quantity), StockRules.MaxQuantity);
            }

            if (line.UnitCost < 0m)
            {
                throw StockError.Of("cost", "stock.Error.Cost", nameof(StockBookingLine.UnitCost));
            }
        }

        var db = context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var id = KeyOf(source, key);
        if (!await context.Sql.ClaimAsync(id, ct))
        {
            return new StockBookingResult(false, []);
        }

        var booked = new List<LedgerLine>();
        foreach (var line in lines.Where(l => items[l.ItemId].TracksStock))
        {
            var location = await context.LocationAsync(line.LocationId ?? source.LocationId, nameof(StockSource.LocationId), ct);
            booked.Add(new LedgerLine(items[line.ItemId], location, line.Quantity > 0m ? StockMovementKind.Receipt : StockMovementKind.Issue, StockRules.Round(line.Quantity))
            {
                UnitCost = line.UnitCost,
                Extensions = line.Extensions,
                Note = StockError.Clean(line.Note),
            });
        }

        var movements = await _ledger.BookAsync(
            new LedgerSource(source.Date ?? await context.TodayAsync(ct), source.ReferenceType, source.ReferenceId, StockError.Clean(source.ReferenceLabel), id)
            {
                AllowNegative = source.AllowNegative,
                QuantityField = nameof(StockBookingLine.Quantity),
            },
            booked,
            ct);
        await tx.CommitAsync(ct);
        return new StockBookingResult(true, [.. movements.Select(m => m.AppId)]);
    }

    /// <summary>The id of a booking: always the same for the same source and key, in every process.</summary>
    internal static Guid KeyOf(StockSource source, string key) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{source.ReferenceType}\n{source.ReferenceId:N}\n{key}")).AsSpan(0, 16));
}
