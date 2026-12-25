using MatBiz.Contracts;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Tracking;
using MatBiz.Tracking.Data;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tracking.Business;

/// <summary>A number that cannot be, and why.</summary>
/// <param name="Code">The fixed code.</param>
/// <param name="Key">The key of the text.</param>
/// <param name="Number">The number.</param>
/// <param name="Args">The values of the text.</param>
internal sealed record Refusal(string Code, string Key, string Number, params string[] Args)
{
    public BizException Error(string? field) => TrackingError.Of(Code, Key, field, [.. Args]);
}

/// <summary>What the numbers of a movement did: the entries that name them, and what could not be.</summary>
internal sealed class Moved
{
    /// <summary>The new entries.</summary>
    public List<TrackingEntry> Entries { get; } = [];

    public List<Refusal> Refusals { get; } = [];

    /// <summary>What the entries give together, with their sign.</summary>
    public decimal Quantity => Entries.Sum(e => e.Quantity);
}

/// <summary>
/// Moves serial numbers and batches: the only place that changes where they are. A serial number comes in once and leaves once, a batch never goes below zero; what does
/// not fit is refused, never bent. Whoever calls it holds the item (<see cref="TrackingDbContext.HoldItemAsync"/>) and saves.
/// </summary>
internal sealed class TrackingLedger(TrackingScope scope)
{
    private TrackingDbContext Db => scope.Db;

    /// <summary>A new entry with everything <paramref name="facts"/> says of the movement.</summary>
    public static TrackingEntry Like(TrackingEntry facts, decimal quantity, TrackingEntryState state) => new()
    {
        AppId = Guid.CreateVersion7(),
        MovementAppId = facts.MovementAppId,
        Sequence = facts.Sequence,
        ItemAppId = facts.ItemAppId,
        LocationAppId = facts.LocationAppId,
        LocationName = facts.LocationName,
        Kind = facts.Kind,
        Quantity = quantity,
        State = state,
        DocumentType = facts.DocumentType,
        DocumentAppId = facts.DocumentAppId,
        DocumentNumber = facts.DocumentNumber,
        LineAppId = facts.LineAppId,
        ContactAppId = facts.ContactAppId,
        ContactName = facts.ContactName,
        Booking = facts.Booking,
        MovementDate = facts.MovementDate,
        BookedAt = facts.BookedAt,
        PairMovementAppId = facts.PairMovementAppId,
    };

    /// <summary>Moves serial numbers for <paramref name="quantity"/>, each one piece, at most as many as there are pieces.</summary>
    public async Task<Moved> SerialsAsync(TrackingEntry facts, decimal quantity, IEnumerable<string> numbers, CancellationToken ct)
    {
        var moved = new Moved();
        var left = Math.Abs(quantity);
        foreach (var number in numbers.Distinct(StringComparer.Ordinal))
        {
            if (left < 1m)
            {
                break;
            }

            if (await SerialAsync(facts, quantity > 0m, number, moved, ct) is { } serial)
            {
                Add(moved, facts, Math.Sign(quantity)).Serial = serial;
                left -= 1m;
            }
        }

        return moved;
    }

    /// <summary>Moves parts of batches for <paramref name="quantity"/>, together at most as much. A batch nobody knows comes to be when it comes in.</summary>
    /// <param name="setup">How the item is tracked: with it a new batch needs its date and a known one keeps it (somebody types it now); without it nothing is asked.</param>
    public async Task<Moved> BatchesAsync(TrackingEntry facts, decimal quantity, IEnumerable<BatchPart> parts, ItemTracking? setup, CancellationToken ct)
    {
        var moved = new Moved();
        var left = Math.Abs(quantity);
        foreach (var part in TrackingRules.Merge(parts))
        {
            var wanted = Math.Min(left, part.Quantity);
            if (wanted <= 0m)
            {
                continue;
            }

            var batch = await FindBatchAsync(facts.ItemAppId, part.Number, ct);
            if (quantity > 0m)
            {
                if (part.Number.Length is 0 or > TrackingRules.BatchLength)
                {
                    moved.Refusals.Add(TooLong(part.Number, TrackingMode.Batch));
                    continue;
                }

                if (setup is { BestBeforeRequired: true } && (batch?.BestBefore ?? part.BestBefore) is null)
                {
                    moved.Refusals.Add(new Refusal("tracking_best_before", "tracking.Error.BestBefore", part.Number, part.Number));
                    continue;
                }

                if (setup is not null && batch?.BestBefore is { } known && part.BestBefore is { } typed && known != typed)
                {
                    moved.Refusals.Add(new Refusal("tracking_best_before_other", "tracking.Error.BestBeforeOther", part.Number, part.Number, TrackingScope.Day(known, scope.Actor.Language)));
                    continue;
                }

                batch ??= await NewBatchAsync(new Batch { ItemAppId = facts.ItemAppId, Number = part.Number, BestBefore = part.BestBefore }, ct);
                batch.BestBefore ??= part.BestBefore;
            }

            if (batch is null)
            {
                moved.Refusals.Add(new Refusal("tracking_not_in_stock", "tracking.Error.BatchUnknown", part.Number, part.Number));
                continue;
            }

            left -= wanted;
            await BatchAsync(facts, Math.Sign(quantity) * wanted, batch, moved, ct);
        }

        return moved;
    }

    /// <summary>Moves a known batch; when less is there than goes out, what is there goes and the rest is refused.</summary>
    public async Task<decimal> BatchAsync(TrackingEntry facts, decimal quantity, Batch batch, Moved moved, CancellationToken ct)
    {
        var level = await LevelAsync(batch, facts.LocationAppId, ct);
        var there = level?.Quantity ?? 0m;
        var goes = quantity > 0m ? quantity : -Math.Min(there, -quantity);
        if (goes != quantity)
        {
            moved.Refusals.Add(new Refusal(
                "tracking_not_in_stock", "tracking.Error.BatchNotEnough", batch.Number, batch.Number, TrackingScope.Number(there, scope.Actor.Language), facts.LocationName ?? "\u2013"));
        }

        if (goes != 0m)
        {
            if (level is null)
            {
                level = new BatchLevel { Batch = batch, LocationAppId = facts.LocationAppId };
                Db.BatchLevel.Add(level);
            }

            level.Quantity += goes;
            Db.ShowAnew(batch);
            Add(moved, facts, goes).Batch = batch;
        }

        return goes;
    }

    /// <summary>Lets a serial number come in or go out; null (and a refusal) when it cannot.</summary>
    public async Task<Serial?> SerialAsync(TrackingEntry facts, bool comesIn, string number, Moved moved, CancellationToken ct)
    {
        if (number.Length is 0 or > TrackingRules.SerialLength)
        {
            moved.Refusals.Add(TooLong(number, TrackingMode.Serial));
            return null;
        }

        var serial = Db.Serial.Local.FirstOrDefault(s => s.ItemAppId == facts.ItemAppId && s.Number == number)
                     ?? await Db.Serial.FirstOrDefaultAsync(s => s.ItemAppId == facts.ItemAppId && s.Number == number, ct);
        if (comesIn)
        {
            if (serial is { Status: SerialStatus.InStock })
            {
                moved.Refusals.Add(new Refusal("tracking_already_in_stock", "tracking.Error.AlreadyInStock", number, number));
                return null;
            }

            if (serial is null)
            {
                serial = new Serial { AppId = Guid.CreateVersion7(), ItemAppId = facts.ItemAppId, Number = number };
                Db.Serial.Add(serial);
                Db.Publish(TrackingEvents.SerialRegistered, 1, await EventAsync(serial.AppId, number, facts.ItemAppId, null, null, ct));
            }

            (serial.Status, serial.LocationAppId) = (SerialStatus.InStock, facts.LocationAppId);
            return serial;
        }

        if (serial is not { Status: SerialStatus.InStock })
        {
            moved.Refusals.Add(new Refusal("tracking_not_in_stock", "tracking.Error.SerialNotInStock", number, number));
            return null;
        }

        if (serial.LocationAppId != facts.LocationAppId)
        {
            var places = await scope.PlacesAsync(ct);
            moved.Refusals.Add(new Refusal(
                "tracking_not_in_stock", "tracking.Error.SerialElsewhere", number, number, serial.LocationAppId is { } at && places.TryGetValue(at, out var name) ? name : "\u2013"));
            return null;
        }

        var withDocument = facts is { DocumentAppId: not null, Kind: StockMovementKind.Issue or StockMovementKind.Receipt };
        (serial.Status, serial.LocationAppId) = (withDocument ? SerialStatus.Out : SerialStatus.Scrapped, null);
        return serial;
    }

    /// <summary>A batch of an item by its number, written exactly so.</summary>
    public async Task<Batch?> FindBatchAsync(Guid item, string number, CancellationToken ct) =>
        Db.Batch.Local.FirstOrDefault(b => b.ItemAppId == item && b.Number == number) ?? await Db.Batch.FirstOrDefaultAsync(b => b.ItemAppId == item && b.Number == number, ct);

    /// <summary>Adds a batch and tells of it.</summary>
    public async Task<Batch> NewBatchAsync(Batch batch, CancellationToken ct)
    {
        if (batch.AppId == Guid.Empty)
        {
            batch.AppId = Guid.CreateVersion7();
        }

        Db.Batch.Add(batch);
        Db.Publish(TrackingEvents.BatchCreated, 1, await EventAsync(batch.AppId, batch.Number, batch.ItemAppId, batch.BestBefore, null, ct));
        return batch;
    }

    /// <summary>What an event says of a number: <c>Name</c> is what a notification shows, in the language of the company.</summary>
    public async Task<TrackingNumberEvent> EventAsync(Guid id, string number, Guid item, DateOnly? bestBefore, string? reason, CancellationToken ct)
    {
        var known = (await scope.ItemsAsync([item], ct)).GetValueOrDefault(item);
        return new TrackingNumberEvent
        {
            Id = id,
            Number = number,
            Name = string.Join(" \u00b7 ", new[] { number, known?.Name, bestBefore is { } day ? TrackingScope.Day(day, await scope.CompanyLanguageAsync(ct)) : null, reason }.OfType<string>()),
            ItemId = item,
            ItemNumber = known?.Number,
            ItemName = known?.Name,
            BestBefore = bestBefore,
            Reason = reason,
        };
    }

    private static Refusal TooLong(string number, TrackingMode mode) => new("tracking_number", "tracking.Error.NumberLength", number, TrackingScope.LengthOf(mode));

    private async Task<BatchLevel?> LevelAsync(Batch batch, Guid location, CancellationToken ct) =>
        Db.BatchLevel.Local.FirstOrDefault(l => l.LocationAppId == location && (l.Batch == batch || (batch.Id != 0 && l.BatchId == batch.Id)))
        ?? (batch.Id == 0 ? null : await Db.BatchLevel.FirstOrDefaultAsync(l => l.BatchId == batch.Id && l.LocationAppId == location, ct));

    private TrackingEntry Add(Moved moved, TrackingEntry facts, decimal quantity)
    {
        var entry = Like(facts, quantity, TrackingEntryState.Assigned);
        Db.TrackingEntry.Add(entry);
        moved.Entries.Add(entry);
        return entry;
    }
}
