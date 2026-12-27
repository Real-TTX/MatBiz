using System.Security.Cryptography;
using System.Text;
using MatBiz.Contracts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Stock;
using MatBiz.Stock.Models;
using Microsoft.EntityFrameworkCore;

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

    public async Task<IReadOnlyDictionary<Guid, decimal>> HeldByAsync(Guid referenceId, CancellationToken ct = default) =>
        context.Actor.CompanyId is null
            ? new Dictionary<Guid, decimal>()
            : await context.Db.StockReservation.AsNoTracking().Where(r => r.OrderId == referenceId)
                .GroupBy(r => r.ItemId).Select(g => new { g.Key, Sum = g.Sum(r => r.Quantity) }).ToDictionaryAsync(g => g.Key, g => g.Sum, ct);

    public async Task<IReadOnlyList<Guid>> HoldersAsync(string referenceType, CancellationToken ct = default) =>
        context.Actor.CompanyId is null ? [] : await context.Db.StockReservation.AsNoTracking().Where(r => r.ReferenceType == referenceType).Select(r => r.OrderId).Distinct().ToListAsync(ct);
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

        CheckHolds(source, source.Holds);
        var db = context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (source.Holds is not null)
        {
            await context.Sql.LockOrderAsync(source.ReferenceId, ct);
        }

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

        if (source.Holds is { } holds)
        {
            await HoldAsync(source, holds, booked, ct);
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

    public async Task<StockBookingResult> ReverseAsync(StockSource source, string key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.ReferenceType);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _ = context.Company;
        CheckHolds(source, source.Holds);
        var db = context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (source.Holds is not null)
        {
            await context.Sql.LockOrderAsync(source.ReferenceId, ct);
        }

        var (done, back) = (KeyOf(source, key), KeyOf(source, "reverse\n" + key));
        if (!await context.Sql.ClaimAsync(back, ct, reversalOf: done))
        {
            return new StockBookingResult(false, []);
        }

        if (await context.Sql.ClaimAsync(done, ct))
        {
            // it was never booked, and with its key taken never will be
            await tx.CommitAsync(ct);
            return new StockBookingResult(true, []);
        }

        var booked = await db.StockMovement.AsNoTracking().Where(m => m.EventId == done).OrderBy(m => m.LineNo)
            .Select(m => new { m.ItemId, m.LocationId, m.Quantity, m.UnitCost, m.Note }).ToListAsync(ct);
        IReadOnlyList<StockMovement> movements = [];
        if (booked.Count > 0)
        {
            await context.Sql.ShareItemsAsync(booked.Select(b => b.ItemId).Concat((source.Holds ?? []).Select(h => h.ItemId)), ct);
            var items = (await context.Items.FindManyAsync([.. booked.Select(b => b.ItemId).Distinct()], ct)).ToDictionary(i => i.AppId);
            var used = booked.Select(b => b.LocationId).Distinct().ToList();
            var sites = await db.Location.AsNoTracking().Where(l => used.Contains(l.Id) && l.IsActive).ToDictionaryAsync(l => l.Id, ct);
            var home = await context.DefaultLocationAsync(ct);
            List<LedgerLine> lines =
            [
                .. booked.Where(b => items.ContainsKey(b.ItemId)).Select(b => new LedgerLine(
                    items[b.ItemId], sites.GetValueOrDefault(b.LocationId) ?? home, b.Quantity > 0m ? StockMovementKind.Issue : StockMovementKind.Receipt, -b.Quantity)
                {
                    // each way at the cost it was booked with: what came in leaves the average, what left goes back into it
                    CostBack = b.Quantity > 0m ? b.UnitCost : null, UnitCost = b.Quantity < 0m ? b.UnitCost : null, Note = b.Note,
                }),
            ];
            if (source.Holds is { } holds)
            {
                await HoldAsync(source, holds, lines, ct);
            }

            movements = await _ledger.BookAsync(
                new LedgerSource(source.Date ?? await context.TodayAsync(ct), source.ReferenceType, source.ReferenceId, StockError.Clean(source.ReferenceLabel), back) { AllowNegative = true },
                lines,
                ct);
        }

        await tx.CommitAsync(ct);
        return new StockBookingResult(true, [.. movements.Select(m => m.AppId)]);
    }

    public async Task ReserveAsync(StockSource source, IReadOnlyList<StockHoldLine> lines, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.ReferenceType);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(source.ReferenceType.Length, StockMovement.ReferenceTypeLength);
        ArgumentNullException.ThrowIfNull(lines);
        _ = context.Company;
        CheckHolds(source, lines);
        var db = context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await context.Sql.LockOrderAsync(source.ReferenceId, ct);
        await HoldAsync(source, lines, [], ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Lets go of what the records of modules hold that are off: nobody can end what holds the goods any more. A module that is switched on again says anew what it
    /// holds; the orders of customers have a way of their own (<see cref="OrderStock"/>).
    /// </summary>
    internal async Task ReleaseAsync(CancellationToken ct)
    {
        var holding = await context.Db.StockReservation.AsNoTracking().Select(r => new { r.ReferenceType, r.OrderId }).Distinct().ToListAsync(ct);
        foreach (var record in holding)
        {
            var module = record.ReferenceType[..Math.Max(0, record.ReferenceType.IndexOf('.', StringComparison.Ordinal))];
            if (module != ModuleIds.Sales && context.Modules.Find(module) is not null && !context.Modules.IsOn(module, context.Company))
            {
                await ReserveAsync(new StockSource(record.ReferenceType, record.OrderId), [], ct);
            }
        }
    }

    private static void CheckHolds(StockSource source, IReadOnlyList<StockHoldLine>? lines)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(source.ReferenceType.Length, StockMovement.ReferenceTypeLength);
        if (lines is not null && lines.Any(l => l.Quantity is < 0m or > StockRules.MaxQuantity))
        {
            throw StockError.Of("quantity", "stock.Error.Quantity", nameof(StockHoldLine.Quantity), StockRules.MaxQuantity);
        }
    }

    /// <summary>
    /// Makes what the record holds exactly <paramref name="lines"/>, in the transaction of the caller that holds the record (<c>LockOrderAsync</c>), and takes the rows the
    /// booking of <paramref name="next"/> needs in the same go: locations first, then every item in the order of the ids.
    /// </summary>
    private async Task HoldAsync(StockSource source, IReadOnlyList<StockHoldLine> lines, IReadOnlyList<LedgerLine> next, CancellationToken ct)
    {
        var db = context.Db;
        await context.Sql.ShareItemsAsync(lines.Select(l => l.ItemId), ct);
        var held = await db.StockReservation.Where(r => r.OrderId == source.ReferenceId && r.ReferenceType == source.ReferenceType).ToListAsync(ct);
        var items = (await context.Items.FindManyAsync([.. lines.Select(l => l.ItemId).Distinct()], ct)).Where(i => i.TracksStock).ToDictionary(i => i.AppId);
        var wanted = new List<StockReservation>();
        foreach (var line in lines.Where(l => items.ContainsKey(l.ItemId) && StockRules.Round(l.Quantity) > 0m))
        {
            var item = items[line.ItemId];
            wanted.Add(new StockReservation
            {
                ReferenceType = source.ReferenceType,
                OrderId = source.ReferenceId,
                OrderNumber = StockError.Clean(source.ReferenceLabel) ?? string.Empty,
                OrderLineId = line.LineId,
                ItemId = item.AppId,
                ItemNumber = item.Number,
                ItemName = item.Name,
                LocationId = (await context.LocationAsync(source.LocationId, nameof(StockSource.LocationId), ct)).Id,
                Quantity = StockRules.Round(line.Quantity),
            });
        }

        var (gone, added) = Holds.Difference(held, wanted);
        if (gone.Count == 0 && added.Count == 0)
        {
            return;
        }

        await context.Sql.ShareLocationsAsync(gone.Concat(added).Select(r => r.LocationId).Concat(next.Select(l => l.Location.Id)), ct);
        foreach (var item in gone.Concat(added).Select(r => r.ItemId).Concat(next.Select(l => l.Item.AppId)).Distinct().Order())
        {
            await context.Sql.LockItemAsync(item, ct);
        }

        await Holds.WriteAsync(context, gone, added, ct);
    }

    /// <summary>The id of a booking: always the same for the same source and key, in every process.</summary>
    internal static Guid KeyOf(StockSource source, string key) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{source.ReferenceType}\n{source.ReferenceId:N}\n{key}")).AsSpan(0, 16));
}
