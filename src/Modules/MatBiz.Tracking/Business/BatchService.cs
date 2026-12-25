using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Tracking;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking.Data;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tracking.Business;

/// <summary>What of the batches needs a look.</summary>
/// <param name="Expired">Batches in stock whose best before date is over.</param>
/// <param name="Expiring">Batches in stock whose date comes within the days of warning.</param>
/// <param name="Blocked">Blocked batches, also those that are gone: as many as the list shows.</param>
/// <param name="Tracked">The items that are tracked by batch.</param>
public sealed record BatchSummary(int Expired, int Expiring, int Blocked, int Tracked);

/// <summary>Batches: their list, their data, blocking them and what expires soon. What is there of them changes only with the stock.</summary>
public sealed class BatchService
{
    /// <summary>The largest list of <see cref="ExpiringAsync"/>.</summary>
    public const int MaxExpiring = 500;

    private readonly TrackingScope _scope;

    private readonly TrackingLedger _ledger;

    internal BatchService(TrackingScope scope) => (_scope, _ledger) = (scope, new TrackingLedger(scope));

    private TrackingDbContext Db => _scope.Db;

    /// <summary>The list as it can be asked for, in the language of the reader.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(Guid? itemAppId = null, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return TrackingLists.WithItem(TrackingLists.Batches([], await _scope.TodayAsync(ct), 0).Describe(_scope.Actor.Language), itemAppId is { } id ? await _scope.Items.FindAsync(id, ct) : null, _scope.Actor.Language);
    }

    /// <summary>A page of the list.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<BatchDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(TrackingRights.Read);
        var named = await TrackingLists.ItemsOfAsync(_scope, request.Search, ct);
        var spec = TrackingLists.Batches(named, await _scope.TodayAsync(ct), _scope.WarnDays, request);
        var rows = await ListRunner.RunAsync(Rows(), request, spec, r => r, ct);
        return new PageResult<BatchDto>(await DtosAsync([.. rows.Items.Select(r => r.Batch)], ct), rows.Total, rows.Matching, rows.Page, rows.PageSize);
    }

    /// <summary>A batch; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<BatchDto?> GetAsync(Guid appId, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return await Db.Batch.AsNoTracking().FirstOrDefaultAsync(b => b.AppId == appId, ct) is { } batch ? (await DtosAsync([batch], ct))[0] : null;
    }

    /// <summary>A batch by its number; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<BatchDto?> FindAsync(Guid itemAppId, string number, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return TrackingRules.Clean(number) is { } clean && TrackingRules.IsReadable(clean) && await Db.Batch.AsNoTracking().FirstOrDefaultAsync(b => b.ItemAppId == itemAppId && b.Number == clean, ct) is { } batch ? (await DtosAsync([batch], ct))[0] : null;
    }

    /// <summary>The batches in stock that are over or come within <paramref name="days"/> days (null: the days of each item), the first to expire first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<BatchDto>> ExpiringAsync(int? days = null, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        var spec = TrackingLists.Expiring(Rows().Where(r => r.OnHand > 0m), await _scope.TodayAsync(ct), _scope.WarnDays, days);
        return await DtosAsync(await spec.OrderBy(r => r.Batch.BestBefore).ThenBy(r => r.Batch.Id).Select(r => r.Batch).Take(MaxExpiring).ToListAsync(ct), ct);
    }

    /// <summary>What needs a look.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<BatchSummary> SummaryAsync(CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        var today = await _scope.TodayAsync(ct);
        var there = Rows().Where(r => r.OnHand > 0m);
        var expired = await there.CountAsync(r => r.Batch.BestBefore < today, ct);
        return new BatchSummary(
            expired,
            await TrackingLists.Expiring(there, today, _scope.WarnDays, null).CountAsync(ct) - expired,
            await Db.Batch.AsNoTracking().CountAsync(b => b.IsBlocked, ct),
            await Db.ItemTracking.AsNoTracking().CountAsync(t => t.Mode == TrackingMode.Batch, ct));
    }

    /// <summary>What lies of an item at a location, the first to expire first: also what is blocked or over, for a movement that happened already.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<BatchStock>> AtAsync(Guid itemAppId, Guid locationAppId, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        var levels = await Db.BatchLevel.AsNoTracking().Where(l => l.Batch.ItemAppId == itemAppId && l.LocationAppId == locationAppId && l.Quantity > 0m)
            .Select(l => new { l.Batch.Number, l.Batch.BestBefore, l.Batch.IsBlocked, l.Quantity }).ToListAsync(ct);
        return [.. levels.OrderBy(l => l.BestBefore ?? DateOnly.MaxValue).ThenBy(l => l.Number, StringComparer.Ordinal).Select(l => new BatchStock(l.Number, l.Quantity, l.BestBefore, l.IsBlocked))];
    }

    /// <summary>The items that are tracked by batch, by their name.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<Contracts.Items.ItemRef>> ItemsAsync(CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        var tracked = await Db.ItemTracking.AsNoTracking().Where(t => t.Mode == TrackingMode.Batch).OrderByDescending(t => t.Id).Select(t => t.ItemAppId).Take(MaxExpiring).ToListAsync(ct);
        return [.. (await _scope.ItemsAsync(tracked, ct)).Values.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Makes a batch (it is empty until goods come in) or changes one.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>required</c>, <c>too_long</c>, <c>tracking_mode</c> (the item is not tracked by batch), <c>tracking_best_before</c>, <c>tracking_dates</c>,
    /// <c>tracking_batch_exists</c>, <c>duplicate_id</c>.
    /// </exception>
    /// <exception cref="BizConflictException">Somebody changed it meanwhile.</exception>
    public async Task<BatchDto> SaveAsync(BatchInput input, Guid? appId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(TrackingRights.Write);
        Db.ChangeTracker.Clear();
        var item = appId is { } id
            ? await Db.Batch.AsNoTracking().Where(b => b.AppId == id).Select(b => (Guid?)b.ItemAppId).FirstOrDefaultAsync(ct) ?? throw TrackingError.NotFound()
            : input.ItemId ?? throw TrackingError.Of("required", "tracking.Error.ItemRequired", nameof(input.ItemId));
        var number = TrackingRules.Clean(input.Number) ?? throw TrackingError.Of("required", "tracking.Error.NumberMissing", nameof(input.Number));
        if (!TrackingRules.IsReadable(number))
        {
            throw TrackingError.Of("tracking_number", "tracking.Error.Unreadable", nameof(input.Number));
        }

        if (number.Length > TrackingRules.BatchLength)
        {
            throw TrackingError.Of("too_long", "tracking.Error.TooLong", nameof(input.Number), TrackingRules.BatchLength);
        }

        if (input.ProducedOn is { } made && input.BestBefore is { } until && until < made)
        {
            throw TrackingError.Of("tracking_dates", "tracking.Error.Dates", nameof(input.BestBefore));
        }

        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await Db.HoldItemAsync(item, ct);
        var setup = await _scope.SetupAsync(item, ct);
        if (input.BestBefore is null && setup is { BestBeforeRequired: true })
        {
            throw TrackingError.Of("tracking_best_before", "tracking.Error.BestBefore", nameof(input.BestBefore), number);
        }

        Batch batch;
        if (appId is { } known)
        {
            batch = await Db.Batch.FirstAsync(b => b.AppId == known, ct);
            Db.ExpectRevision(batch, input.Revision);
        }
        else
        {
            if (setup is not { Mode: TrackingMode.Batch } || await _scope.Items.FindAsync(item, ct) is null)
            {
                throw TrackingError.Of("tracking_mode", "tracking.Error.NotByBatch", nameof(input.ItemId));
            }

            if (input.Id is { } own && await Db.Batch.AnyAsync(b => b.AppId == own, ct))
            {
                throw new BizException("duplicate_id", "tracking.Error.BatchExists", number);
            }

            batch = new Batch { AppId = input.Id ?? Guid.CreateVersion7(), ItemAppId = item };
        }

        if (await Db.Batch.AnyAsync(b => b.ItemAppId == item && b.Number == number && b.AppId != batch.AppId, ct))
        {
            throw TrackingError.Of("tracking_batch_exists", "tracking.Error.BatchExists", nameof(input.Number), number);
        }

        // a date that moved is told of anew
        if (batch.BestBefore != input.BestBefore)
        {
            batch.WarnedDate = null;
        }

        // what a delivery note claims is the batch, not its name
        if (appId is not null && batch.Number != number)
        {
            foreach (var claim in await Db.TrackingClaim.Where(c => c.ItemAppId == item && c.Number == batch.Number).ToListAsync(ct))
            {
                claim.Number = number;
            }
        }

        batch.Number = number;
        batch.BestBefore = input.BestBefore;
        batch.ProducedOn = input.ProducedOn;
        batch.SupplierBatch = TrackingError.Clean(input.SupplierBatch, Batch.SupplierBatchLength, nameof(input.SupplierBatch));
        batch.Note = TrackingError.Clean(input.Note, Batch.NoteLength, nameof(input.Note));
        if (appId is null)
        {
            await _ledger.NewBatchAsync(batch, ct);
        }

        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (await DtosAsync([batch], ct))[0];
    }

    /// <summary>Blocks a batch: nothing of it may leave with a document until it is released.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>required</c> (no reason), <c>too_long</c>.</exception>
    /// <exception cref="BizConflictException">Somebody changed it meanwhile.</exception>
    public async Task<BatchDto> BlockAsync(Guid appId, string? reason, long? revision = null, CancellationToken ct = default)
    {
        var why = TrackingError.Clean(reason, Batch.ReasonLength, nameof(BatchBlockInput.Reason));
        return await ChangeAsync(appId, revision, async batch =>
        {
            if (why is null)
            {
                throw TrackingError.Of("required", "tracking.Error.ReasonRequired", nameof(BatchBlockInput.Reason));
            }

            var told = batch.IsBlocked;
            (batch.IsBlocked, batch.BlockReason) = (true, why);
            if (!told)
            {
                Db.Publish(TrackingEvents.BatchBlocked, 1, await _ledger.EventAsync(batch.AppId, batch.Number, batch.ItemAppId, batch.BestBefore, why, ct));
            }
        }, ct);
    }

    /// <summary>Releases a blocked batch.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    /// <exception cref="BizConflictException">Somebody changed it meanwhile.</exception>
    public Task<BatchDto> UnblockAsync(Guid appId, long? revision = null, CancellationToken ct = default) => ChangeAsync(appId, revision, batch =>
    {
        (batch.IsBlocked, batch.BlockReason) = (false, null);
        return Task.CompletedTask;
    }, ct);

    private async Task<BatchDto> ChangeAsync(Guid appId, long? revision, Func<Batch, Task> change, CancellationToken ct)
    {
        _scope.Demand(TrackingRights.Block);
        Db.ChangeTracker.Clear();
        var item = await Db.Batch.AsNoTracking().Where(b => b.AppId == appId).Select(b => (Guid?)b.ItemAppId).FirstOrDefaultAsync(ct) ?? throw TrackingError.NotFound();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await Db.HoldItemAsync(item, ct);
        var batch = await Db.Batch.FirstAsync(b => b.AppId == appId, ct);
        Db.ExpectRevision(batch, revision);
        await change(batch);
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (await DtosAsync([batch], ct))[0];
    }

    /// <summary>Tells once for each batch in stock that its best before date comes within the days of warning, or is over. Returns how many were told.</summary>
    internal async Task<int> NotifyExpiringAsync(CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        var today = await _scope.TodayAsync(ct);
        var due = await TrackingLists.Expiring(Rows().Where(r => r.OnHand > 0m && (r.Batch.WarnedDate == null || r.Batch.WarnedDate != r.Batch.BestBefore)), today, _scope.WarnDays, null)
            .Select(r => new { r.Batch.AppId, r.Batch.ItemAppId }).ToListAsync(ct);
        var told = 0;
        foreach (var next in due)
        {
            Db.ChangeTracker.Clear();
            await using var transaction = await Db.Database.BeginTransactionAsync(ct);
            await Db.HoldItemAsync(next.ItemAppId, ct);

            // another worker may have told it meanwhile, or the goods are gone
            var held = await TrackingLists.Expiring(Rows().Where(r => r.Batch.AppId == next.AppId && r.OnHand > 0m), today, _scope.WarnDays, null).Select(r => r.Batch.Id).ToListAsync(ct);
            if (held is not [var id] || await Db.Batch.FirstAsync(b => b.Id == id, ct) is not { } batch || batch.WarnedDate == batch.BestBefore)
            {
                continue;
            }

            batch.WarnedDate = batch.BestBefore;
            Db.Publish(TrackingEvents.BatchExpiring, 1, await _ledger.EventAsync(batch.AppId, batch.Number, batch.ItemAppId, batch.BestBefore, null, ct));
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            told++;
        }

        return told;
    }

    /// <summary>The batches with what is there of them and the days of warning of their item.</summary>
    private IQueryable<BatchListRow> Rows() => Db.Batch.AsNoTracking().Select(b => new BatchListRow
    {
        Id = b.Id,
        Batch = b,
        OnHand = Db.BatchLevel.Where(l => l.BatchId == b.Id).Sum(l => l.Quantity),
        WarnDays = Db.ItemTracking.Where(t => t.ItemAppId == b.ItemAppId).Select(t => t.WarnDays).FirstOrDefault(),
    });

    private async Task<IReadOnlyList<BatchDto>> DtosAsync(IReadOnlyList<Batch> batches, CancellationToken ct)
    {
        if (batches.Count == 0)
        {
            return [];
        }

        var today = await _scope.TodayAsync(ct);
        var items = await _scope.ItemsAsync(batches.Select(b => b.ItemAppId), ct);
        var places = await _scope.PlacesAsync(ct);
        var ids = batches.Select(b => b.Id).ToList();
        var used = batches.Select(b => b.ItemAppId).Distinct().ToList();
        var levels = (await Db.BatchLevel.AsNoTracking().Where(l => ids.Contains(l.BatchId) && l.Quantity > 0m).OrderByDescending(l => l.Quantity).ToListAsync(ct)).ToLookup(l => l.BatchId);
        var warn = await Db.ItemTracking.AsNoTracking().Where(t => used.Contains(t.ItemAppId)).ToDictionaryAsync(t => t.ItemAppId, t => t.WarnDays, ct);
        return
        [
            .. batches.Select(b =>
            {
                var item = items.GetValueOrDefault(b.ItemAppId);
                var there = levels[b.Id].Select(l => new BatchLevelDto(l.LocationAppId, places.GetValueOrDefault(l.LocationAppId), l.Quantity)).ToList();
                return new BatchDto
                {
                    Id = b.AppId,
                    Revision = b.Revision,
                    ItemId = b.ItemAppId,
                    ItemNumber = item?.Number,
                    ItemName = item?.Name,
                    Unit = item?.UnitLabel,
                    Number = b.Number,
                    BestBefore = b.BestBefore,
                    ProducedOn = b.ProducedOn,
                    SupplierBatch = b.SupplierBatch,
                    Note = b.Note,
                    IsBlocked = b.IsBlocked,
                    BlockReason = b.BlockReason,
                    OnHand = there.Sum(l => l.Quantity),
                    Levels = there,
                    IsExpired = TrackingRules.IsExpired(b.BestBefore, today),
                    IsExpiring = TrackingRules.ExpiresWithin(b.BestBefore, today, warn.GetValueOrDefault(b.ItemAppId) ?? _scope.WarnDays),
                    DaysLeft = TrackingRules.DaysLeft(b.BestBefore, today),
                };
            }),
        ];
    }
}
