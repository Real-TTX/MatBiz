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

    /// <summary>How often a change of the kind starts again because the item was booked in between.</summary>
    private const int Attempts = 5;

    private readonly JournalFollower _follower;

    private readonly LineClaims _claims;

    internal TrackingSetupService(TrackingScope scope, JournalFollower follower, LineClaims claims) => (_scope, _follower, _claims) = (scope, follower, claims);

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

        // what is booked already counts before anybody decides; what is booked between the two is read first
        for (var attempt = 1; !await TryAsync(itemAppId, item, input, revision ?? input.Revision, ct); attempt++)
        {
            if (attempt == Attempts)
            {
                throw TrackingError.Of("tracking_open", "tracking.Error.Open", nameof(input.Mode));
            }
        }

        // a booking between the look at the stock and the commit found no tracked item: its movement is read now
        await _follower.CatchUpAsync(itemAppId, ct);
        Db.ChangeTracker.Clear();
        return await DtoAsync(item, ct);
    }

    /// <returns>False when a movement nobody read yet stands in the way of the change.</returns>
    private async Task<bool> TryAsync(Guid itemAppId, ItemRef item, TrackingSetupInput input, long? revision, CancellationToken ct)
    {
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

            Db.ExpectRevision(setup, revision);
            if (setup.Mode != input.Mode && !await StartAsync(itemAppId, item, setup.Mode, ct))
            {
                return false;
            }

            setup.Mode = input.Mode;
            setup.BestBeforeRequired = input is { Mode: TrackingMode.Batch, BestBeforeRequired: true };
            setup.WarnDays = input.Mode == TrackingMode.Batch ? input.WarnDays : null;
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return true;
    }

    /// <summary>The kind changes: the journal counts from where the stock is nothing.</summary>
    /// <returns>False when a movement of the old kind was not read yet: its number would stay where it is for ever.</returns>
    private async Task<bool> StartAsync(Guid itemAppId, ItemRef item, TrackingMode before, CancellationToken ct)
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
        else if (before != TrackingMode.None && position.Sequence < now.Sequence)
        {
            return false;
        }

        position.Sequence = now.Sequence;
        await _claims.DropAsync(itemAppId, ct);
        return true;
    }

    private IQueryable<TrackingEntry> Waiting(Guid item) => Db.TrackingEntry.AsNoTracking()
        .Where(t => t.ItemAppId == item && t.ReplacedById == null && (t.State == TrackingEntryState.Open || t.State == TrackingEntryState.Conflict));

    /// <summary>The settings of the ids for whoever reads the changes; one whose item is gone is missing.</summary>
    internal async Task<IReadOnlyDictionary<Guid, TrackingSetupDto>> ManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var rows = await Db.ItemTracking.AsNoTracking().Where(t => ids.Contains(t.AppId)).Select(t => new { t.AppId, t.ItemAppId }).ToListAsync(ct);
        var items = await _scope.ItemsAsync(rows.Select(r => r.ItemAppId), ct);
        var found = new Dictionary<Guid, TrackingSetupDto>();
        foreach (var row in rows.Where(r => items.ContainsKey(r.ItemAppId)))
        {
            found[row.AppId] = await DtoAsync(items[row.ItemAppId], ct);
        }

        return found;
    }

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
            CanChangeMode = (item.TracksStock || setup is { Mode: not TrackingMode.None }) && open == 0 && levels.All(l => l == 0m),
            OnHand = levels.Sum(),
            Open = open,
        };
    }
}

/// <summary>How items are tracked for <c>GET changes</c> (K-16): the answer of <c>GET tracking/items/{itemId}</c>, and only for whoever may read it.</summary>
internal sealed class SetupChangeRecords(TrackingSetupService setups) : Kernel.Client.IChangeRecords
{
    public string RecordType => TrackingModule.SetupType;

    public string? ReadPermission => TrackingRights.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        (await setups.ManyAsync(ids, ct)).ToDictionary(s => s.Key, s => (object)s.Value);
}

/// <summary><see cref="ITrackingReader"/> while the module is on.</summary>
internal sealed class TrackingReader(TrackingScope scope) : ITrackingReader
{
    public bool Available => true;

    public async Task<TrackingMode> ModeAsync(Guid itemId, CancellationToken ct = default) =>
        scope.Actor.CompanyId is null ? TrackingMode.None : (await scope.TrackedAsync(itemId, ct))?.Mode ?? TrackingMode.None;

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
