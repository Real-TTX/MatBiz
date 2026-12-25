using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Stock;
using MatBiz.Domain.Tracking;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking.Data;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tracking.Business;

/// <summary>Which numbers a movement moved: what to take, what still waits, and naming it afterwards.</summary>
public sealed class AssignmentService
{
    /// <summary>The waiting movements of a page.</summary>
    public const int PageSize = 25;

    private readonly TrackingScope _scope;

    private readonly JournalFollower _follower;

    private readonly TrackingLedger _ledger;

    internal AssignmentService(TrackingScope scope, JournalFollower follower) => (_scope, _follower, _ledger) = (scope, follower, new TrackingLedger(scope));

    private TrackingDbContext Db => _scope.Db;

    /// <summary>
    /// What to take for a quantity, at a location or over all: the batch that expires first (setting), never one that is blocked or empty, one whose date is over only
    /// when the setting lets it go. Serial numbers: the longest in stock first.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public Task<AssignmentSuggestionDto> SuggestAsync(Guid itemAppId, Guid? locationAppId, decimal quantity, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return ProposeAsync(itemAppId, locationAppId, quantity, ct);
    }

    /// <summary>The proposal for the line of a document: whoever writes the document chooses its numbers, with or without the right to look at the module.</summary>
    internal async Task<AssignmentSuggestionDto> ProposeAsync(Guid itemAppId, Guid? locationAppId, decimal quantity, CancellationToken ct)
    {
        var mode = (await _scope.SetupAsync(itemAppId, ct))?.Mode ?? TrackingMode.None;
        var wanted = StockRules.Round(Math.Abs(quantity));
        var suggestion = new AssignmentSuggestionDto { ItemId = itemAppId, Mode = mode, Quantity = wanted, Missing = mode == TrackingMode.None ? 0m : wanted };
        switch (mode)
        {
            case TrackingMode.Serial:
                var pieces = (int)Math.Min(decimal.Truncate(wanted), TrackingRules.MaxSerials);
                var numbers = await Db.Serial.AsNoTracking()
                    .Where(s => s.ItemAppId == itemAppId && s.Status == SerialStatus.InStock && (locationAppId == null || s.LocationAppId == locationAppId))
                    .OrderBy(s => s.Id).Select(s => s.Number).Take(pieces).ToListAsync(ct);
                return suggestion with { Serials = numbers, Missing = wanted - numbers.Count };
            case TrackingMode.Batch:
                var stock = await StockAsync(itemAppId, locationAppId, ct);
                var taken = TrackingRules.Suggest(stock, wanted, await _scope.TodayAsync(ct), !_scope.BlockExpired, _scope.SuggestEarliest);
                return suggestion with { Batches = [.. taken.Parts.Select(p => new AssignmentPart(p.Number, p.Quantity, p.BestBefore))], Missing = taken.Missing };
            default:
                return suggestion;
        }
    }

    /// <summary>The batches of an item with what is there, the oldest first.</summary>
    internal async Task<IReadOnlyList<BatchStock>> StockAsync(Guid item, Guid? location, CancellationToken ct)
    {
        var levels = await Db.BatchLevel.AsNoTracking().Where(l => l.Batch.ItemAppId == item && l.Quantity > 0m && (location == null || l.LocationAppId == location))
            .GroupBy(l => new { l.BatchId, l.Batch.Number, l.Batch.BestBefore, l.Batch.IsBlocked })
            .Select(g => new { g.Key.BatchId, g.Key.Number, g.Key.BestBefore, g.Key.IsBlocked, Quantity = g.Sum(l => l.Quantity) }).ToListAsync(ct);
        return [.. levels.OrderBy(l => l.BatchId).Select(l => new BatchStock(l.Number, l.Quantity, l.BestBefore, l.IsBlocked))];
    }

    /// <summary>The movements that wait for numbers, the oldest first. A transfer stands there once.</summary>
    /// <param name="itemAppId">Only those of an item.</param>
    /// <param name="page">The page, from 1.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<OpenAssignmentDto>> OpenAsync(Guid? itemAppId = null, int page = 1, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        var all = Waiting().Where(t => t.PairMovementAppId == null || t.Quantity < 0m);
        var total = await all.CountAsync(ct);
        var asked = itemAppId is null ? all : all.Where(t => t.ItemAppId == itemAppId);
        var matching = itemAppId is null ? total : await asked.CountAsync(ct);
        var at = Math.Clamp(page, 1, Math.Max(1, (matching + PageSize - 1) / PageSize));
        var entries = await asked.OrderBy(t => t.MovementDate).ThenBy(t => t.Sequence).ThenBy(t => t.Id).Skip((at - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        return new PageResult<OpenAssignmentDto>(await DtosAsync(entries, ct), total, matching, at, PageSize);
    }

    /// <summary>What waits of a movement (either half of a transfer); null when nothing does.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<OpenAssignmentDto?> FindOpenAsync(Guid movementAppId, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return await EntryAsync(movementAppId, ct) is { } entry ? (await DtosAsync([entry], ct))[0] : null;
    }

    /// <summary>
    /// Names the numbers of a movement that waits; fewer than its quantity are fine, the rest waits on. A batch that is blocked or over may be named: it moved already.
    /// Either all of <paramref name="input"/> is taken or nothing.
    /// </summary>
    /// <returns>What still waits of the movement; null when nothing does.</returns>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>not_open</c>, <c>tracking_empty</c>, <c>tracking_too_many</c>, <c>tracking_duplicate</c>, <c>tracking_quantity</c>,
    /// <c>tracking_number</c>, <c>tracking_not_in_stock</c>, <c>tracking_already_in_stock</c>, <c>tracking_best_before</c>, <c>tracking_best_before_other</c>.
    /// </exception>
    public async Task<OpenAssignmentDto?> AssignAsync(Guid movementAppId, AssignmentInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(TrackingRights.Write);
        if (await Db.TrackingEntry.AsNoTracking().Where(t => t.MovementAppId == movementAppId).Select(t => (Guid?)t.ItemAppId).FirstOrDefaultAsync(ct) is not { } item)
        {
            throw TrackingError.NotFound();
        }

        // the journal first: a goods receipt from a moment ago may have brought what is named here
        await _follower.CatchUpAsync(item, ct);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await Db.HoldItemAsync(item, ct);
            var setup = await _scope.SetupAsync(item, ct);
            if (setup is null || await EntryAsync(movementAppId, ct, track: true) is not { } waiting)
            {
                throw TrackingError.Of("not_open", "tracking.Error.NotOpen");
            }

            var moved = await MoveAsync(waiting, input, setup, ct);
            await SettleAsync(waiting, moved.Entries, ct);
            if (waiting.PairMovementAppId is { } other)
            {
                var arrives = await Waiting(track: true).FirstAsync(t => t.MovementAppId == other, ct);
                await SettleAsync(arrives, await _follower.ArriveAsync(moved, arrives, ct), ct);
            }

            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        Db.ChangeTracker.Clear();
        return await FindOpenAsync(movementAppId, ct);
    }

    private async Task<Moved> MoveAsync(TrackingEntry waiting, AssignmentInput input, ItemTracking setup, CancellationToken ct)
    {
        Moved moved;
        decimal named;
        if (setup.Mode == TrackingMode.Serial)
        {
            var numbers = (input.Serials ?? []).Select(TrackingRules.Clean).OfType<string>().ToList();
            named = numbers.Count;
            Check(TrackingRules.CheckSerials(waiting.Quantity, numbers), nameof(input.Serials), named);
            moved = await _ledger.SerialsAsync(waiting, waiting.Quantity, numbers, ct);
        }
        else
        {
            var parts = (input.Batches ?? []).Select(b => new BatchPart(TrackingRules.Clean(b.Number) ?? string.Empty, StockRules.Round(b.Quantity), b.BestBefore)).ToList();
            named = parts.Sum(p => p.Quantity);
            Check(TrackingRules.CheckBatches(waiting.Quantity, parts), nameof(input.Batches), named);
            moved = await _ledger.BatchesAsync(waiting, waiting.Quantity, parts, setup, ct);
        }

        if (moved.Refusals.Count > 0)
        {
            throw moved.Refusals[0].Error(setup.Mode == TrackingMode.Serial ? nameof(input.Serials) : nameof(input.Batches));
        }

        return moved;

        static void Check(IReadOnlyList<TrackingProblem> problems, string field, decimal named)
        {
            if (named <= 0m && problems.All(p => p.Kind is TrackingProblemKind.Missing))
            {
                throw TrackingError.Of("tracking_empty", "tracking.Error.Empty", field);
            }

            if (problems.FirstOrDefault(p => p.Kind != TrackingProblemKind.Missing) is { } problem)
            {
                throw ProblemOf(problem, field);
            }
        }
    }

    private static BizException ProblemOf(TrackingProblem problem, string field) => problem.Kind switch
    {
        TrackingProblemKind.Twice => TrackingError.Of("tracking_duplicate", "tracking.Error.Twice", field, problem.Number ?? string.Empty),
        TrackingProblemKind.NotWhole => TrackingError.Of("tracking_quantity", "tracking.Error.NotWhole", field),
        TrackingProblemKind.NoQuantity => TrackingError.Of("tracking_quantity", "tracking.Error.NoQuantity", field, problem.Number ?? string.Empty),
        TrackingProblemKind.NoNumber => TrackingError.Of("tracking_number", "tracking.Error.NumberMissing", field),
        _ => TrackingError.Of("tracking_too_many", "tracking.Error.TooMany", field),
    };

    /// <summary>The entries with the numbers stand for the one that waited; what nobody named yet waits on. It makes room first: a movement has one entry that waits.</summary>
    private async Task SettleAsync(TrackingEntry waiting, IReadOnlyList<TrackingEntry> named, CancellationToken ct)
    {
        waiting.ReplacedById = named[0].AppId;
        await Db.SaveChangesAsync(ct);
        if (waiting.Quantity - named.Sum(n => n.Quantity) is var rest and not 0m)
        {
            Db.TrackingEntry.Add(TrackingLedger.Like(waiting, rest, TrackingEntryState.Open));
            await Db.SaveChangesAsync(ct);
        }
    }

    private IQueryable<TrackingEntry> Waiting(bool track = false)
    {
        var all = track ? Db.TrackingEntry.AsTracking() : Db.TrackingEntry.AsNoTracking();
        return all.Where(t => t.ReplacedById == null && (t.State == TrackingEntryState.Open || t.State == TrackingEntryState.Conflict));
    }

    /// <summary>What waits of a movement; of a transfer the half that takes out.</summary>
    private Task<TrackingEntry?> EntryAsync(Guid movement, CancellationToken ct, bool track = false) =>
        Waiting(track).Where(t => (t.MovementAppId == movement && (t.PairMovementAppId == null || t.Quantity < 0m)) || (t.PairMovementAppId == movement && t.Quantity < 0m)).FirstOrDefaultAsync(ct);

    private async Task<IReadOnlyList<OpenAssignmentDto>> DtosAsync(IReadOnlyList<TrackingEntry> entries, CancellationToken ct)
    {
        var items = await _scope.ItemsAsync(entries.Select(e => e.ItemAppId), ct);
        var used = entries.Select(e => e.ItemAppId).Distinct().ToList();
        var setups = await Db.ItemTracking.AsNoTracking().Where(t => used.Contains(t.ItemAppId)).ToDictionaryAsync(t => t.ItemAppId, ct);
        var pairs = entries.Select(e => e.PairMovementAppId).OfType<Guid>().ToList();
        var targets = pairs.Count == 0 ? [] : await Db.TrackingEntry.AsNoTracking().Where(t => pairs.Contains(t.MovementAppId) && t.ReplacedById == null)
            .GroupBy(t => t.MovementAppId).Select(g => new { g.Key, Name = g.Max(t => t.LocationName) }).ToDictionaryAsync(g => g.Key, g => g.Name, ct);
        return
        [
            .. entries.Select(e =>
            {
                var item = items.GetValueOrDefault(e.ItemAppId);
                var setup = setups.GetValueOrDefault(e.ItemAppId);
                var sees = _scope.Sees(e.DocumentType);
                return new OpenAssignmentDto
                {
                    MovementId = e.MovementAppId,
                    ItemId = e.ItemAppId,
                    ItemNumber = item?.Number,
                    ItemName = item?.Name,
                    Unit = item?.UnitLabel,
                    Mode = setup?.Mode ?? TrackingMode.None,
                    BestBeforeRequired = setup?.BestBeforeRequired ?? false,
                    Kind = e.Kind,
                    Quantity = e.Quantity,
                    MovementDate = e.MovementDate,
                    LocationId = e.LocationAppId,
                    LocationName = e.LocationName,
                    TargetLocationName = e.PairMovementAppId is { } pair ? targets.GetValueOrDefault(pair) : null,
                    DocumentType = sees ? e.DocumentType : null,
                    DocumentId = sees ? e.DocumentAppId : null,
                    DocumentNumber = sees ? e.DocumentNumber : null,
                    ContactName = sees ? e.ContactName : null,
                    IsConflict = e.State == TrackingEntryState.Conflict,
                    Wanted = e.Wanted?.Split('\n') ?? [],
                    Reason = e.ReasonKey is { } key ? Text.In(_scope.Actor.Language, key, [.. (e.ReasonArgs ?? string.Empty).Split('\n').Cast<object>()]) : null,
                };
            }),
        ];
    }
}
