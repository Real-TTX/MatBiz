using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Tracking;
using MatBiz.Tracking.Data;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tracking.Business;

/// <summary>How items are tracked: by serial number, by batch or not at all.</summary>
public sealed class TrackingSetupService
{
    /// <summary>The most days of warning.</summary>
    public const int MaxWarnDays = 3650;

    private readonly TrackingScope _scope;

    private readonly JournalFollower _follower;

    internal TrackingSetupService(TrackingScope scope, JournalFollower follower) => (_scope, _follower) = (scope, follower);

    private TrackingDbContext Db => _scope.Db;

    /// <summary>How the item is tracked; null when there is no such item in the company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<TrackingSetupDto?> GetAsync(Guid itemAppId, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return await _scope.Items.FindAsync(itemAppId, ct) is { } item ? await DtoAsync(item, ct) : null;
    }

    /// <summary>
    /// Sets how the item is tracked. The kind changes only while nothing of it is in stock and nothing waits for a number: from then on every movement counts.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>unknown_item</c>, <c>not_tracked</c> (nobody counts the item), <c>warn_days</c>, <c>tracking_mode_stock</c>, <c>tracking_open</c>.
    /// </exception>
    /// <exception cref="BizConflictException">Somebody changed it meanwhile.</exception>
    public async Task<TrackingSetupDto> SetAsync(Guid itemAppId, TrackingSetupInput input, long? revision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(TrackingRights.Write);
        if (!Enum.IsDefined(input.Mode))
        {
            throw TrackingError.Of("tracking_mode", "tracking.Error.Mode", nameof(input.Mode));
        }

        if (input.WarnDays is < 0 or > MaxWarnDays)
        {
            throw TrackingError.Of("warn_days", "tracking.Error.WarnDays", nameof(input.WarnDays), MaxWarnDays);
        }

        var item = await _scope.Items.FindAsync(itemAppId, ct) ?? throw TrackingError.Of("unknown_item", "tracking.Error.ItemUnknown");
        if (input.Mode != TrackingMode.None && !item.TracksStock)
        {
            throw TrackingError.Of("not_tracked", "tracking.Error.NotCounted", nameof(input.Mode), item.Name);
        }

        // what is booked already counts before anybody decides
        await _follower.CatchUpAsync(itemAppId, ct);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await Db.HoldItemAsync(itemAppId, ct);
            var setup = await Db.ItemTracking.FirstOrDefaultAsync(t => t.ItemAppId == itemAppId, ct);
            if (setup is null)
            {
                setup = new ItemTracking { ItemAppId = itemAppId };
                Db.ItemTracking.Add(setup);
            }

            Db.ExpectRevision(setup, revision ?? input.Revision);
            if (setup.Mode != input.Mode)
            {
                await StartAsync(itemAppId, item, setup.Mode, ct);
            }

            setup.Mode = input.Mode;
            setup.BestBeforeRequired = input is { Mode: TrackingMode.Batch, BestBeforeRequired: true };
            setup.WarnDays = input.Mode == TrackingMode.Batch ? input.WarnDays : null;
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        // a booking between the look at the stock and the commit found no tracked item: its movement is read now
        await _follower.CatchUpAsync(itemAppId, ct);
        Db.ChangeTracker.Clear();
        return await DtoAsync(item, ct);
    }

    /// <summary>The kind changes: the journal counts from where the stock is nothing.</summary>
    private async Task StartAsync(Guid itemAppId, ItemRef item, TrackingMode before, CancellationToken ct)
    {
        if (before != TrackingMode.None && await Waiting(itemAppId).AnyAsync(ct))
        {
            throw TrackingError.Of("tracking_open", "tracking.Error.Open", nameof(TrackingSetupInput.Mode));
        }

        var now = await _scope.Journal.PositionAsync(itemAppId, ct);
        if (now.Levels.Values.Any(l => l != 0m))
        {
            throw TrackingError.Of("tracking_mode_stock", "tracking.Error.ModeStock", nameof(TrackingSetupInput.Mode), TrackingScope.Number(now.Levels.Values.Sum(), _scope.Actor.Language), item.UnitLabel);
        }

        var position = await Db.TrackingPosition.FirstOrDefaultAsync(p => p.ItemAppId == itemAppId, ct);
        if (position is null)
        {
            position = new TrackingPosition { ItemAppId = itemAppId };
            Db.TrackingPosition.Add(position);
        }

        position.Sequence = now.Sequence;
    }

    private IQueryable<TrackingEntry> Waiting(Guid item) => Db.TrackingEntry.AsNoTracking()
        .Where(t => t.ItemAppId == item && t.ReplacedById == null && (t.State == TrackingEntryState.Open || t.State == TrackingEntryState.Conflict));

    private async Task<TrackingSetupDto> DtoAsync(ItemRef item, CancellationToken ct)
    {
        var setup = await _scope.SetupAsync(item.AppId, ct);
        var levels = (await _scope.Journal.PositionAsync(item.AppId, ct)).Levels.Values;
        var open = setup is null || setup.Mode == TrackingMode.None ? 0 : await Waiting(item.AppId).CountAsync(t => t.PairMovementAppId == null || t.Quantity < 0m, ct);
        return new TrackingSetupDto
        {
            ItemId = item.AppId,
            Revision = setup?.Revision,
            ItemNumber = item.Number,
            ItemName = item.Name,
            Unit = item.UnitLabel,
            Mode = setup?.Mode ?? TrackingMode.None,
            BestBeforeRequired = setup?.BestBeforeRequired ?? false,
            WarnDays = setup?.WarnDays,
            CanChangeMode = item.TracksStock && open == 0 && levels.All(l => l == 0m),
            OnHand = levels.Sum(),
            Open = open,
        };
    }
}

/// <summary><see cref="ITrackingReader"/> while the module is on.</summary>
internal sealed class TrackingReader(TrackingScope scope) : ITrackingReader
{
    public bool Available => true;

    public async Task<TrackingMode> ModeAsync(Guid itemId, CancellationToken ct = default) =>
        scope.Actor.CompanyId is null ? TrackingMode.None : (await scope.SetupAsync(itemId, ct))?.Mode ?? TrackingMode.None;

    public async Task<IReadOnlyList<TrackedNumberDto>> NumbersOfLineAsync(Guid documentId, Guid lineId, CancellationToken ct = default)
    {
        if (scope.Actor.CompanyId is null)
        {
            return [];
        }

        var entries = await scope.Db.TrackingEntry.AsNoTracking().Include(t => t.Batch).Include(t => t.Serial)
            .Where(t => t.DocumentAppId == documentId && t.LineAppId == lineId && t.State == TrackingEntryState.Assigned && t.ReplacedById == null).OrderBy(t => t.Id).ToListAsync(ct);
        return
        [
            .. entries.Where(t => t.Batch is not null || t.Serial is not null).GroupBy(t => t.Serial?.AppId ?? t.Batch!.AppId).Where(g => g.Sum(t => t.Quantity) != 0m).Select(g => g.First() is { Serial: { } serial }
                ? new TrackedNumberDto(TrackingMode.Serial, serial.AppId, serial.Number, Math.Abs(g.Sum(t => t.Quantity)), null)
                : new TrackedNumberDto(TrackingMode.Batch, g.Key, g.First().Batch!.Number, Math.Abs(g.Sum(t => t.Quantity)), g.First().Batch!.BestBefore)),
        ];
    }
}
