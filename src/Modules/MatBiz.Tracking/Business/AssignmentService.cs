using System.Globalization;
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

    private readonly LineClaims _claims;

    internal AssignmentService(TrackingScope scope, JournalFollower follower, LineClaims claims) => (_scope, _follower, _claims, _ledger) = (scope, follower, claims, new TrackingLedger(scope));

    private TrackingDbContext Db => _scope.Db;

    /// <summary>
    /// What to take for a quantity, at a location or over all: the batch that expires first (setting), never one that is blocked or empty, one whose date is over only
    /// when the setting lets it go. Serial numbers: the longest in stock first. What an issued delivery note names is taken.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<AssignmentSuggestionDto> SuggestAsync(Guid itemAppId, Guid? locationAppId, decimal quantity, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return await ProposeAsync(itemAppId, locationAppId, quantity, await _claims.ForAsync(itemAppId, null, ct), ct);
    }

    /// <summary>What to take for a movement that waits: as <see cref="SuggestAsync"/> at its location, but what its own delivery note names is there for it.</summary>
    /// <param name="movement">The movement.</param>
    /// <param name="quantity">How much to propose; null for what waits.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<AssignmentSuggestionDto> SuggestForAsync(OpenAssignmentDto movement, decimal? quantity = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(movement);
        _scope.Demand(TrackingRights.Read);

        // the document may be hidden from whoever asks, its claims are not: the entry knows it. What left with an order is gone, never there for a movement
        var document = await Db.TrackingEntry.AsNoTracking().Where(t => t.MovementAppId == movement.MovementId).Select(t => t.DocumentAppId).FirstOrDefaultAsync(ct);
        var taken = document is null ? await _claims.ForBookingAsync(movement.ItemId, ct) : await _claims.ForAsync(movement.ItemId, document, ct) with { WithOrder = Taken.Nothing.WithOrder };
        return await ProposeAsync(movement.ItemId, movement.LocationId, quantity ?? movement.Quantity, taken, ct);
    }

    /// <summary>The proposal for the line of a document: whoever writes the document chooses its numbers, with or without the right to look at the module.</summary>
    internal async Task<AssignmentSuggestionDto> ProposeAsync(Guid itemAppId, Guid? locationAppId, decimal quantity, Taken taken, CancellationToken ct)
    {
        var mode = (await _scope.SetupAsync(itemAppId, ct))?.Mode ?? TrackingMode.None;
        var wanted = StockRules.Round(Math.Abs(quantity));
        var suggestion = new AssignmentSuggestionDto { ItemId = itemAppId, Mode = mode, Quantity = wanted, Missing = mode == TrackingMode.None ? 0m : wanted };
        switch (mode)
        {
            case TrackingMode.Serial:
                var pieces = (int)Math.Min(decimal.Truncate(wanted), TrackingRules.MaxSerials);
                var claimed = taken.Claims.Select(c => c.Number).ToList();
                var numbers = taken.WithOrder.Keys.Order(StringComparer.Ordinal).Take(pieces).ToList();
                numbers.AddRange(await Db.Serial.AsNoTracking()
                    .Where(s => s.ItemAppId == itemAppId && s.Status == SerialStatus.InStock && (locationAppId == null || s.LocationAppId == locationAppId) && !claimed.Contains(s.Number))
                    .OrderBy(s => s.Id).Select(s => s.Number).Take(pieces - numbers.Count).ToListAsync(ct));
                return suggestion with { Serials = numbers, Missing = wanted - numbers.Count };
            case TrackingMode.Batch:
                var stock = await StockAsync(itemAppId, locationAppId, taken, ct);
                var proposed = TrackingRules.Suggest(stock, wanted, await _scope.TodayAsync(ct), !_scope.BlockExpired, _scope.SuggestEarliest);
                return suggestion with { Batches = [.. proposed.Parts.Select(p => new AssignmentPart(p.Number, p.Quantity, p.BestBefore))], Missing = proposed.Missing };
            default:
                return suggestion;
        }
    }

    /// <summary>The batches of an item with what is free of them, the oldest first. A claim names no location: at one there is at most what is free over all.</summary>
    internal async Task<IReadOnlyList<BatchStock>> StockAsync(Guid item, Guid? location, Taken taken, CancellationToken ct)
    {
        var withOrder = taken.WithOrder.Keys.ToList();
        var batches = await Db.Batch.AsNoTracking().Where(b => b.ItemAppId == item && (withOrder.Contains(b.Number) || Db.BatchLevel.Any(l => l.BatchId == b.Id && l.Quantity > 0m)))
            .Select(b => new
            {
                b.Id, b.Number, b.BestBefore, b.IsBlocked,
                All = Db.BatchLevel.Where(l => l.BatchId == b.Id).Sum(l => l.Quantity),
                Here = Db.BatchLevel.Where(l => l.BatchId == b.Id && (location == null || l.LocationAppId == location)).Sum(l => l.Quantity),
            }).ToListAsync(ct);
        return
        [
            .. batches.OrderBy(b => b.Id)
                .Select(b => new BatchStock(b.Number, Math.Max(0m, Math.Min(b.Here, b.All - taken.Of(b.Number))) + taken.WithOrder.GetValueOrDefault(b.Number), b.BestBefore, b.IsBlocked))
                .Where(b => b.OnHand > 0m),
        ];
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
            await _claims.ReleaseAsync(item, moved.Entries, ct);
            if (waiting.PairMovementAppId is { } other)
            {
                var arrives = await Waiting(track: true).FirstAsync(t => t.MovementAppId == other, ct);
                await SettleAsync(arrives, await _follower.ArriveAsync(moved, arrives, ct), ct);
            }

            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        // it is saved: whoever may not read the module gets the rest all the same, not an error
        Db.ChangeTracker.Clear();
        return await EntryAsync(movementAppId, ct) is { } entry ? (await DtosAsync([entry], ct))[0] : null;
    }

    private async Task<Moved> MoveAsync(TrackingEntry waiting, AssignmentInput input, ItemTracking setup, CancellationToken ct)
    {
        Moved moved;
        decimal named;
        var bySerial = setup.Mode == TrackingMode.Serial;
        if (bySerial)
        {
            var numbers = (input.Serials ?? []).Select(TrackingRules.Clean).OfType<string>().ToList();
            named = numbers.Count;
            Check(TrackingRules.CheckSerials(waiting.Quantity, numbers));
            moved = await _ledger.SerialsAsync(waiting, waiting.Quantity, numbers, ct);
        }
        else
        {
            var parts = (input.Batches ?? []).Select(b => b is null ? new BatchPart(string.Empty, 0m) : new BatchPart(TrackingRules.Clean(b.Number) ?? string.Empty, b.Quantity, b.BestBefore)).ToList();
            if (parts.FindIndex(p => Math.Abs(p.Quantity) > StockRules.MaxQuantity) is var huge and >= 0)
            {
                throw ProblemOf(new TrackingProblem(TrackingProblemKind.TooMany), Field(huge, nameof(AssignmentPart.Quantity)));
            }

            parts = [.. parts.Select(p => p with { Quantity = StockRules.Round(p.Quantity) })];
            named = parts.Sum(p => p.Quantity);
            Check(TrackingRules.CheckBatches(waiting.Quantity, parts));
            var dates = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
            for (var row = 0; row < parts.Count; row++)
            {
                if (parts[row] is { BestBefore: { } day, Number: var number } && !dates.TryAdd(number, day) && dates[number] != day)
                {
                    throw TrackingError.Of(
                        "tracking_best_before_other", "tracking.Error.BestBeforeOther", Field(row, nameof(AssignmentPart.BestBefore)), number, TrackingScope.Day(dates[number], _scope.Actor.Language));
                }
            }

            moved = await _ledger.BatchesAsync(waiting, waiting.Quantity, parts, setup, ct);
        }

        if (moved.Refusals is [var refusal, ..])
        {
            var row = bySerial ? -1 : (input.Batches ?? []).ToList().FindIndex(b => TrackingRules.Clean(b?.Number) == refusal.Number);
            throw refusal.Error(row < 0 ? All() : Field(row, refusal.Code is "tracking_best_before" or "tracking_best_before_other" ? nameof(AssignmentPart.BestBefore) : nameof(AssignmentPart.Number)));
        }

        return moved;

        string All() => bySerial ? nameof(input.Serials) : nameof(input.Batches);

        string Field(int row, string part) => string.Create(CultureInfo.InvariantCulture, $"{nameof(input.Batches)}[{row}].{part}");

        void Check(IReadOnlyList<TrackingProblem> problems)
        {
            if (named <= 0m && problems.All(p => p.Kind is TrackingProblemKind.Missing))
            {
                throw TrackingError.Of("tracking_empty", "tracking.Error.Empty", All());
            }

            if (problems.FirstOrDefault(p => p.Kind != TrackingProblemKind.Missing) is { } problem)
            {
                throw ProblemOf(problem, bySerial || problem.Row is not { } row ? All() : Field(row, problem.Kind is TrackingProblemKind.NoQuantity ? nameof(AssignmentPart.Quantity) : nameof(AssignmentPart.Number)), setup.Mode);
            }
        }
    }

    private static BizException ProblemOf(TrackingProblem problem, string field, TrackingMode mode = TrackingMode.Batch) => problem.Kind switch
    {
        TrackingProblemKind.Twice => TrackingError.Of("tracking_duplicate", "tracking.Error.Twice", field, problem.Number ?? string.Empty),
        TrackingProblemKind.NotWhole => TrackingError.Of("tracking_quantity", "tracking.Error.NotWhole", field),
        TrackingProblemKind.NoQuantity => TrackingError.Of("tracking_quantity", "tracking.Error.NoQuantity", field, problem.Number ?? string.Empty),
        TrackingProblemKind.TooLong => TrackingError.Of("tracking_number", "tracking.Error.NumberLength", field, TrackingScope.LengthOf(mode)),
        TrackingProblemKind.NoNumber when mode == TrackingMode.Serial => TrackingError.Of("tracking_number", "tracking.Error.Unreadable", field),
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
