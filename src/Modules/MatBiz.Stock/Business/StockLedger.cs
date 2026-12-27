using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Stock;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Stock.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Stock.Business;

/// <summary>What a booking stands for in the journal.</summary>
internal sealed record LedgerSource(DateOnly Date, string? Type = null, Guid? Id = null, string? Label = null, Guid? Key = null)
{
    /// <summary>Whether a location may fall below zero: only what already happened (an event, another module), never a booking by hand.</summary>
    public bool AllowNegative { get; init; }

    /// <summary>The field of the input an error about the quantity belongs to; null for a booking without a form.</summary>
    public string? QuantityField { get; init; }

    /// <summary>Whether a person books it now and chose the day (S-03): a day in a closed month is refused then. Whatever happened elsewhere is booked today instead.</summary>
    public bool ByHand { get; init; }
}

/// <summary>A line of a booking, checked: the item is counted, the location is one of the company.</summary>
internal sealed record LedgerLine(ItemRef Item, Location Location, StockMovementKind Kind, decimal Quantity)
{
    /// <summary>The id the movement gets: extensions of the line know it before it is booked.</summary>
    public Guid Id { get; init; } = Guid.CreateVersion7();

    /// <summary>What a unit cost: of a receipt it goes into the average, of anything else it is only kept with the movement.</summary>
    public decimal? UnitCost { get; init; }

    /// <summary>What a unit cost of goods that are taken out because they never should have come in (W-03): that cost leaves the average with them.</summary>
    public decimal? CostBack { get; init; }

    public string? Note { get; init; }

    /// <summary>What this line comes from instead of the source: the other location of a transfer.</summary>
    public Location? Other { get; init; }

    public IReadOnlyDictionary<string, JsonElement>? Extensions { get; init; }
}

/// <summary>
/// The one place that changes the stock (W-01): journal, level, average cost and the watch over the reorder level, in the transaction of the
/// caller. Rows are always taken in the same order (<c>StockSql</c>), whatever the order of the lines: two bookings of the same items never wait
/// for each other in a circle.
/// </summary>
internal sealed class StockLedger(StockContext context)
{
    /// <summary>Books every line or, with an exception, none.</summary>
    /// <returns>The movements in the order of <paramref name="lines"/>.</returns>
    /// <exception cref="BizException"><c>unknown_location</c> (taken out of use at this moment), <c>below_zero</c>.</exception>
    public async Task<IReadOnlyList<StockMovement>> BookAsync(LedgerSource source, IReadOnlyList<LedgerLine> lines, CancellationToken ct)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        var db = context.Db;
        source = await OpenDayAsync(source, ct);
        var active = await context.Sql.ShareLocationsAsync(lines.Select(l => l.Location.Id), ct);
        if (lines.FirstOrDefault(l => !active.Contains(l.Location.Id)) is { } gone)
        {
            throw StockError.Of("location_inactive", "stock.Error.LocationInactive", nameof(BookingInput.LocationId), gone.Location.Name);
        }

        var movements = new StockMovement[lines.Count];
        var numbered = lines.Select((line, index) => (Line: line, Index: index)).ToList();
        foreach (var item in numbered.GroupBy(l => l.Line.Item.AppId).OrderBy(g => g.Key))
        {
            var row = await context.Sql.LockItemAsync(item.Key, ct);
            var before = await db.StockLevel.Where(l => l.ItemId == item.Key).SumAsync(l => l.Quantity, ct);
            var reserved = await db.StockReservation.Where(r => r.ItemId == item.Key).SumAsync(r => r.Quantity, ct);

            var average = row.AverageCost
                          ?? (item.Any(l => l.Line is { Kind: StockMovementKind.Receipt, UnitCost: not null }) ? await PurchasePriceAsync(item.Key, ct) : null);
            var total = before;
            foreach (var (line, _) in item)
            {
                average = line.CostBack is { } back
                    ? StockRules.AverageWithout(total, average, -line.Quantity, back)
                    : StockRules.Average(total, average, line.Kind == StockMovementKind.Receipt ? line.Quantity : 0m, line.UnitCost);
                total += line.Quantity;
            }

            foreach (var place in item.GroupBy(l => l.Line.Location.Id).OrderBy(g => g.Key))
            {
                var balance = 0m;
                foreach (var (line, index) in place)
                {
                    balance = await context.Sql.AddAsync(item.Key, place.Key, line.Quantity, ct);
                    movements[index] = Movement(source, line, index + 1, balance);
                }

                var change = place.Sum(l => l.Line.Quantity);
                if (!source.AllowNegative && change < 0m && balance < 0m)
                {
                    var first = place.First().Line;
                    throw StockError.Of("below_zero", "stock.Error.BelowZero", source.QuantityField, first.Item.Name, first.Location.Name, balance - change);
                }
            }

            var low = StockRules.IsBelowReorderLevel(total, row.ReorderLevel);
            if (average != row.AverageCost || low != row.IsLow)
            {
                await context.Sql.SetItemAsync(row with { AverageCost = average, IsLow = low }, ct);
            }

            var available = StockRules.Available(total, reserved);
            foreach (var (_, index) in item)
            {
                db.StockMovement.Add(movements[index]);
                db.Publish(StockEvents.MovementBooked, 1, Event(movements[index], lines[index], total, available));
            }

            if (low && !row.IsLow)
            {
                await PublishLowAsync(item.First().Line.Item, total, available, ct);
            }
        }

        await db.SaveChangesAsync(ct);
        return movements;
    }

    /// <summary>
    /// The day the booking gets (S-03). Who books by hand into a closed month is told so; what happened elsewhere (a goods receipt whose event came late) is booked today: the goods are there, and an event
    /// that is refused for ever would leave them out of the stock.
    /// </summary>
    private async Task<LedgerSource> OpenDayAsync(LedgerSource source, CancellationToken ct)
    {
        if (await context.Periods.HoldAsync(context.Db, source.Date, ct))
        {
            return source;
        }

        if (source.ByHand)
        {
            throw StockError.Of(PeriodGuard.Locked, "stock.Error.PeriodLocked", nameof(BookingInput.MovementDate), source.Date.ToString("d", HomeClock.CultureOf(context.Actor.Language)));
        }

        // today is never closed: only a month that is over can be
        var today = await context.TodayAsync(ct);
        await context.Periods.HoldAsync(context.Db, today, ct);
        return source with { Date = today };
    }

    /// <summary>Tells the others once that an item fell below its level; saved with the next <c>SaveChanges</c>.</summary>
    public async Task PublishLowAsync(ItemRef item, decimal onHand, decimal available, CancellationToken ct)
    {
        var levels = await context.Db.StockSetting.AsNoTracking().Where(s => s.ItemId == item.AppId).Select(s => new { s.ReorderLevel, s.TargetLevel }).SingleAsync(ct);
        context.Db.Publish(StockEvents.LevelLow, 1, new StockLowEvent
        {
            ItemAppId = item.AppId,
            ItemNumber = item.Number,
            ItemName = item.Name,
            OnHand = onHand,
            Available = available,
            ReorderLevel = levels.ReorderLevel ?? 0m,
            TargetLevel = levels.TargetLevel,
        });
    }

    /// <summary>
    /// What the item costs in the module items: until a receipt says what it cost, the stock is worth that (<c>StockLevels</c>), so the first average
    /// starts from there. Read as the system of the company, whoever books; it only goes into the average, which nobody sees without the right.
    /// </summary>
    private async Task<decimal?> PurchasePriceAsync(Guid item, CancellationToken ct)
    {
        using (context.Host.RunAs(BizActor.System(context.Company)))
        {
            return (await context.Items.FindAsync(item, ct))?.PurchasePrice;
        }
    }

    private static StockMovement Movement(LedgerSource source, LedgerLine line, int number, decimal balance) => new()
    {
        AppId = line.Id,
        ItemId = line.Item.AppId,
        ItemNumber = Cut(line.Item.Number, StockMovement.ItemNumberLength),
        ItemName = Cut(line.Item.Name, StockMovement.ItemNameLength),
        LocationId = line.Location.Id,
        Kind = line.Kind,
        Quantity = line.Quantity,
        Balance = balance,
        UnitCost = line.UnitCost,
        MovementDate = source.Date,
        ReferenceType = line.Other is null ? source.Type : StockModule.LocationType,
        ReferenceId = line.Other?.AppId ?? source.Id,
        ReferenceLabel = (line.Other?.Name ?? source.Label) is { } label ? Cut(label, StockMovement.ReferenceLabelLength) : null,
        Note = line.Note is { } note ? Cut(note, StockMovement.NoteLength) : null,
        EventId = source.Key,
        LineNo = number,
        Extensions = line.Extensions is { Count: > 0 } data ? JsonSerializer.Serialize(data, BizJson.Options) : "{}",
    };

    private static StockMovementEvent Event(StockMovement movement, LedgerLine line, decimal onHand, decimal available) => new()
    {
        MovementAppId = movement.AppId,
        ItemAppId = movement.ItemId,
        ItemNumber = movement.ItemNumber,
        LocationAppId = line.Location.AppId,
        LocationCode = line.Location.Code,
        Kind = movement.Kind,
        Quantity = movement.Quantity,
        Balance = movement.Balance,
        OnHand = onHand,
        Available = available,
        MovementDate = movement.MovementDate,
        ReferenceType = movement.ReferenceType,
        ReferenceId = movement.ReferenceId,
        ReferenceLabel = movement.ReferenceLabel,
        Extensions = line.Extensions ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal),
    };

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}
