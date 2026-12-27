using System.Runtime.CompilerServices;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Stock;
using MatBiz.Kernel.Lists;
using MatBiz.Stock.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Stock.Business;

/// <summary>One of the latest things that happened to the stock: a line of the journal, or goods an order holds since that day.</summary>
/// <param name="Day">The day, in the company.</param>
/// <param name="Movement">The line of the journal; null for a reservation.</param>
/// <param name="Reservation">What an order holds; null for a line of the journal.</param>
public sealed record StockNews(DateOnly Day, MovementDto? Movement, ReservationDto? Reservation);

/// <summary>
/// The stock of the actor's company for people (W-01, port of generation 2's <c>StockService</c>): what is there, what is reserved, the journal, and
/// everything booked by hand: receipts, issues, transfers, counts, reorder levels. Nothing booked by hand takes a location below zero. What goods
/// cost is answered, taken and exported only for whoever may see purchase prices.
/// </summary>
public sealed class StockService
{
    /// <summary>What an extension of lines (K-13) sees as the kind of document of a booking.</summary>
    public const string BookingScope = "stock.movement";

    /// <summary>The largest cost of a unit.</summary>
    private const decimal MaxCost = 1_000_000_000m;

    private readonly StockContext _context;
    private readonly StockLevels _levels;
    private readonly StockLedger _ledger;

    internal StockService(StockContext context)
    {
        _context = context;
        _levels = new StockLevels(context);
        _ledger = new StockLedger(context);
    }

    /// <summary>Whether the actor may book.</summary>
    public bool CanBook => _context.Actor.Has(StockModule.Book);

    /// <summary>Whether the actor may set reorder levels and change locations.</summary>
    public bool CanManage => _context.Actor.Has(StockModule.Manage);

    /// <summary>Whether the actor sees what goods cost.</summary>
    public bool SeesCosts => _context.SeesCosts;

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list of stocks offers the actor; the locations are those of the company.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) =>
        (await LevelSpecAsync(ct)).Describe(_context.Actor.Language);

    /// <summary>A page of the stocks, a row for each item at each location.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<StockRowDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _context.Demand(StockModule.Read);
        var (rows, total) = await RowsAsync(request, ct);
        return StockLists.Page(rows, request, await LevelSpecAsync(ct), total);
    }

    /// <summary>Every row of the stocks the request selects, for the export (K-21).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async IAsyncEnumerable<StockRowDto> ExportAsync(ListRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _context.Demand(StockModule.Export);
        var (rows, _) = await RowsAsync(request, ct);
        foreach (var row in StockLists.Rows(rows, request, await LevelSpecAsync(ct)))
        {
            yield return row;
        }
    }

    /// <summary>The stock of an item over every location; null for one the stock keeps no count of.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<StockLevelDto?> LevelAsync(Guid itemId, CancellationToken ct = default)
    {
        _context.Demand(StockModule.Read);
        return (await DtosAsync([itemId], ct)).FirstOrDefault();
    }

    /// <summary>
    /// The stocks a picker of items offers: those whose number, name or code matches <paramref name="search"/>, by number, a page at a time; and
    /// whether there are more.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<(IReadOnlyList<StockLevelDto> Items, bool More)> PickAsync(string? search, int page = 1, int size = 20, CancellationToken ct = default)
    {
        _context.Demand(StockModule.Read);
        var found = await _levels.AllAsync(StockError.Clean(search), ct);
        var skip = (Math.Max(1, page) - 1) * size;
        return (await _levels.DtosAsync(found.Skip(skip).Take(size), ct), found.Count > skip + size);
    }

    /// <summary>
    /// The fields other modules add to a booking by hand at <paramref name="locationId"/> (null: the default location; K-13: serial numbers, batches), each with the id
    /// of its extension; usually none.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<(string ExtensionId, LineFieldDto Field)>> FieldsAsync(
        Guid? itemId, decimal quantity, IReadOnlyDictionary<string, JsonElement>? data = null, Guid? locationId = null, CancellationToken ct = default)
    {
        _context.Demand(StockModule.Book);
        var fields = new List<(string, LineFieldDto)>();
        var extensions = itemId is null ? [] : _context.Extensions.For(new LineScope(BookingScope, MovesGoods: true));
        if (extensions.Count == 0)
        {
            return fields;
        }

        var location = locationId ?? await _context.Db.Location.AsNoTracking().Where(l => l.IsDefault).Select(l => (Guid?)l.AppId).FirstOrDefaultAsync(ct);
        foreach (var extension in extensions)
        {
            JsonElement? kept = data is not null && data.TryGetValue(extension.Id, out var value) ? value : null;
            fields.AddRange((await extension.FieldsAsync(new LineContext(BookingScope, Guid.Empty, Guid.Empty, itemId, quantity) { LocationId = location }, kept, ct)).Select(f => (extension.Id, f)));
        }

        return fields;
    }

    /// <summary>The figures of the stock.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<StockSummaryDto> SummaryAsync(CancellationToken ct = default)
    {
        _context.Demand(StockModule.Read);
        var items = await _levels.AllAsync(null, ct);
        var sites = await _levels.SitesAsync(ct);
        var counted = items.Select(i => i.Item.AppId).ToHashSet();
        var held = (await _context.Db.StockReservation.AsNoTracking().Select(r => new { r.ItemId, r.OrderId }).ToListAsync(ct)).Where(r => counted.Contains(r.ItemId)).ToList();
        var sees = _context.SeesCosts;
        var orders = await OnOrderAsync(ct);
        return new StockSummaryDto
        {
            Currency = await _context.CurrencyAsync(ct),
            Value = sees ? items.Sum(i => StockRules.Value(i.OnHand, i.Cost) ?? 0m) : null,
            Locations = [.. sites.Where(s => s.IsActive).Select(s =>
            {
                var there = items.SelectMany(i => i.Places.Where(p => p.LocationId == s.Id && p.OnHand != 0m).Select(p => (p.OnHand, i.Cost))).ToList();
                return new StockLocationSummaryDto
                {
                    LocationId = s.AppId,
                    Code = s.Code,
                    Name = s.Name,
                    Items = there.Count,
                    Value = sees ? there.Sum(p => StockRules.Value(p.OnHand, p.Cost) ?? 0m) : null,
                };
            })],
            TrackedItems = items.Count,
            ItemsOnHand = items.Count(i => i.OnHand > 0m),
            BelowReorderLevel = items.Count(i => i.IsLow),
            BelowAndOrdered = orders is null ? null : items.Count(i => i.IsLow && orders.ContainsKey(i.Item.AppId)),
            Shortages = items.Count(i => StockRules.Shortage(i.OnHand, i.Reserved) > 0m),
            ReservedLines = held.Count,
            ReservedOrders = held.Select(r => r.OrderId).Distinct().Count(),
            ReservedValue = sees ? items.Sum(i => StockRules.Value(i.Reserved, i.Cost) ?? 0m) : null,
        };
    }

    /// <summary>The currency costs and values are in: the company's.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public Task<string> CurrencyAsync(CancellationToken ct = default)
    {
        _context.Demand(StockModule.Read);
        return _context.CurrencyAsync(ct);
    }

    /// <summary>What the list of movements offers the actor.</summary>
    public async Task<ListDefinitionDto> MovementDefinitionAsync(CancellationToken ct = default) =>
        (await MovementSpecAsync(ct)).Describe(_context.Actor.Language);

    /// <summary>A page of the journal, the newest first; of one item with <paramref name="itemId"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<MovementDto>> MovementsAsync(ListRequest request, Guid? itemId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _context.Demand(StockModule.Read);
        var query = _context.Db.StockMovement.AsNoTracking();
        if (itemId is { } item)
        {
            query = query.Where(m => m.ItemId == item);
        }

        var page = await ListRunner.RunAsync(query, request, await MovementSpecAsync(ct), m => new MovementRow(m, m.Location!.AppId, m.Location.Code, m.Location.Name), ct);
        return new PageResult<MovementDto>(await MovementDtosAsync(page.Items, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>One line of the journal; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<MovementDto?> MovementAsync(Guid id, CancellationToken ct = default)
    {
        _context.Demand(StockModule.Read);
        return (await ManyMovementsAsync([id], ct)).FirstOrDefault();
    }

    /// <summary>What the list of reservations offers the actor.</summary>
    public async Task<ListDefinitionDto> ReservationDefinitionAsync(CancellationToken ct = default) =>
        (await ReservationSpecAsync(ct)).Describe(_context.Actor.Language);

    /// <summary>
    /// A page of what confirmed orders hold, and records of other modules (E-08); of one item with <paramref name="itemId"/>. Whoever may not read what holds
    /// them sees that goods are held, not for which order.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<ReservationDto>> ReservationsAsync(ListRequest request, Guid? itemId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _context.Demand(StockModule.Read);
        var query = _context.Db.StockReservation.AsNoTracking();
        if (itemId is { } item)
        {
            query = query.Where(r => r.ItemId == item);
        }

        var hidden = _context.HiddenDocuments();
        var page = await ListRunner.RunAsync(
            query,
            request,
            await ReservationSpecAsync(ct),
            r => new ReservationDto
            {
                Id = r.AppId,
                ReferenceType = hidden.Contains(r.ReferenceType) ? null : r.ReferenceType,
                OrderId = hidden.Contains(r.ReferenceType) ? null : r.OrderId,
                OrderNumber = hidden.Contains(r.ReferenceType) ? null : r.OrderNumber,
                OrderLineId = hidden.Contains(r.ReferenceType) ? null : r.OrderLineId,
                ItemId = r.ItemId,
                ItemNumber = r.ItemNumber,
                ItemName = r.ItemName,
                LocationId = r.Location!.AppId,
                LocationName = r.Location.Name,
                Quantity = r.Quantity,
                Reserved = r.CreateDate,
            },
            ct);
        var units = await UnitsAsync(page.Items.Select(r => r.ItemId), ct);
        return new PageResult<ReservationDto>([.. page.Items.Select(r => r with { Unit = units.GetValueOrDefault(r.ItemId, string.Empty) })], page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>
    /// The latest that happened, the newest first: lines of the journal and what orders hold since (a reservation never stands in the journal). One order can hold
    /// many items, so what is held takes at most half of the places as long as there are movements for the others.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<StockNews>> LatestAsync(int count, CancellationToken ct = default)
    {
        var movements = await MovementsAsync(ListRequest.Default with { PageSize = count }, null, ct);
        var reservations = await ReservationsAsync(ListRequest.Default with { PageSize = count, Sort = StockLists.ReservedSort, Descending = true }, null, ct);
        var day = await _context.DaysAsync(ct);
        var held = Math.Max(count / 2, count - movements.Items.Count);
        return
        [
            .. movements.Items.Select(m => (m.Booked, News: new StockNews(m.MovementDate, m, null)))
                .Concat(reservations.Items.Take(held).Select(r => (Booked: r.Reserved, News: new StockNews(day(r.Reserved), null, r))))
                .OrderByDescending(n => n.News.Day).ThenByDescending(n => n.Booked).Take(count).Select(n => n.News),
        ];
    }

    // ------------------------------------------------------------------------------------------------------------- booking by hand

    /// <summary>
    /// Checks and completes what the extensions of lines (K-13: serial numbers, batches) keep of a booking; without one, nothing.
    /// </summary>
    /// <exception cref="BizException"><c>extension</c>, at the field <c>ext.&lt;Id&gt;.&lt;Key&gt;</c>.</exception>
    private async Task<IReadOnlyDictionary<string, JsonElement>> ExtensionsAsync(LedgerLine line, IReadOnlyDictionary<string, JsonElement>? data, CancellationToken ct)
    {
        var scope = new LineScope(BookingScope, MovesGoods: true);
        var result = await _context.Extensions.ValidateAllAsync(
            scope, new LineContext(BookingScope, line.Id, line.Id, line.Item.AppId, line.Quantity) { LocationId = line.Location.AppId }, data, LineStage.Commit, ct);
        return result.Errors.Count == 0
            ? result.Data
            : throw StockError.Of("extension", result.Errors.First().Value.TextKey, result.Errors.First().Key, [.. result.Errors.First().Value.Args]);
    }

    /// <summary>
    /// Books a receipt (positive) or an issue (negative) by hand: the line of the journal and the stock in one transaction. A cost moves the
    /// average; it counts only from someone who may see purchase prices.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>unknown_item</c>, <c>not_tracked</c>,
    /// <c>unknown_location</c>, <c>location_inactive</c>, <c>quantity</c>, <c>cost</c>, <c>date</c>, <c>too_long</c>, <c>extension</c>, <c>below_zero</c>.</exception>
    public async Task<MovementDto> BookAsync(BookingInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(StockModule.Book);
        var item = await _context.ItemAsync(input.ItemId, nameof(BookingInput.ItemId), ct);
        var quantity = Quantity(input.Quantity, nameof(BookingInput.Quantity));
        var cost = _context.SeesCosts && quantity > 0m ? input.UnitCost : null;
        if (cost is < 0m or > MaxCost)
        {
            throw StockError.Of("cost", "stock.Error.Cost", nameof(BookingInput.UnitCost));
        }

        var note = StockError.Clean(input.Note, StockMovement.NoteLength, nameof(BookingInput.Note));
        var date = await DateAsync(input.MovementDate, nameof(BookingInput.MovementDate), ct);
        return await InTransactionAsync(async () =>
        {
            var location = await _context.LocationAsync(input.LocationId, nameof(BookingInput.LocationId), ct);
            var line = new LedgerLine(item, location, quantity > 0m ? StockMovementKind.Receipt : StockMovementKind.Issue, quantity) { UnitCost = cost, Note = note };
            line = line with { Extensions = await ExtensionsAsync(line, input.Extensions, ct) };
            return await _ledger.BookAsync(new LedgerSource(date) { QuantityField = nameof(BookingInput.Quantity), ByHand = true }, [line], ct);
        }, ct);
    }

    /// <summary>Moves goods from one location to another: two lines of the journal, both or none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>unknown_item</c>, <c>not_tracked</c>,
    /// <c>unknown_location</c>, <c>location_inactive</c>, <c>same_location</c>, <c>quantity</c>, <c>date</c>, <c>too_long</c>, <c>below_zero</c>.</exception>
    public async Task<MovementDto> TransferAsync(TransferInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(StockModule.Book);
        var item = await _context.ItemAsync(input.ItemId, nameof(TransferInput.ItemId), ct);
        var quantity = Quantity(input.Quantity, nameof(TransferInput.Quantity), positive: true);
        var note = StockError.Clean(input.Note, StockMovement.NoteLength, nameof(TransferInput.Note));
        var date = await DateAsync(input.MovementDate, nameof(TransferInput.MovementDate), ct);
        if (input.ToLocationId is null || input.ToLocationId == Guid.Empty)
        {
            throw StockError.Of("required", "stock.Error.ToRequired", nameof(TransferInput.ToLocationId));
        }

        return await InTransactionAsync(async () =>
        {
            var from = await _context.LocationAsync(input.FromLocationId, nameof(TransferInput.FromLocationId), ct);
            var to = await _context.LocationAsync(input.ToLocationId, nameof(TransferInput.ToLocationId), ct);
            if (from.Id == to.Id)
            {
                throw StockError.Of("same_location", "stock.Error.SameLocation", nameof(TransferInput.ToLocationId));
            }

            return await _ledger.BookAsync(
                new LedgerSource(date) { QuantityField = nameof(TransferInput.Quantity), ByHand = true },
                [
                    new LedgerLine(item, from, StockMovementKind.Transfer, -quantity) { Other = to, Note = note },
                    new LedgerLine(item, to, StockMovementKind.Transfer, quantity) { Other = from, Note = note },
                ],
                ct);
        }, ct);
    }

    /// <summary>
    /// Takes what was counted for the truth: the difference to the books becomes an adjustment. An open stocktake that counted the item there already
    /// hears of it, so it does not book the same difference once more.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>required</c>, <c>unknown_item</c>, <c>not_tracked</c>,
    /// <c>unknown_location</c>, <c>location_inactive</c>, <c>quantity</c>, <c>too_long</c>, <c>nothing_to_book</c>.</exception>
    public async Task<MovementDto> CountAsync(CountInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(StockModule.Book);
        var item = await _context.ItemAsync(input.ItemId, nameof(CountInput.ItemId), ct);
        var counted = Counted(input.Counted, nameof(CountInput.Counted)) ?? throw StockError.Of("required", "stock.Error.CountedRequired", nameof(CountInput.Counted));
        var note = StockError.Clean(input.Note, StockMovement.NoteLength, nameof(CountInput.Note));
        var date = await _context.TodayAsync(ct);
        return await InTransactionAsync(async () =>
        {
            // no stocktake starts meanwhile, and one that is open waits: what was counted there and what is counted here are one after the other
            await _context.Db.LockAllAsync<Stocktake>(ct);
            var location = await _context.LocationAsync(input.LocationId, nameof(CountInput.LocationId), ct);
            var taken = await CountedLineAsync(location.Id, item.AppId, ct);

            // the books as they are now, held until the difference is booked
            await _context.Sql.ShareLocationsAsync([location.Id], ct);
            await _context.Sql.LockItemAsync(item.AppId, ct);
            var there = await _context.Db.StockLevel.Where(l => l.ItemId == item.AppId && l.LocationId == location.Id).SumAsync(l => l.Quantity, ct);
            if (counted == there)
            {
                throw StockError.Of("nothing_to_book", "stock.Error.NothingToBook", nameof(CountInput.Counted), there);
            }

            if (taken?.Stocktake is { } stocktake)
            {
                // saved with the booking; whoever saw the stocktake before notices
                taken.Expected += counted - there;
                _context.Db.Entry(stocktake).Property(s => s.CountedLines).IsModified = true;
            }

            return await _ledger.BookAsync(new LedgerSource(date) { QuantityField = nameof(CountInput.Counted), ByHand = true }, [new LedgerLine(item, location, StockMovementKind.Adjustment, counted - there) { Note = note }], ct);
        }, ct);
    }

    /// <summary>
    /// Sets when an item has to be ordered again and up to what; null takes a level away. When the item is below the new level already,
    /// <see cref="StockEvents.LevelLow"/> says so at once.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>unknown_item</c>, <c>not_tracked</c>, <c>quantity</c>, <c>target_below</c>,
    /// <c>conflict</c>.</exception>
    public async Task<StockLevelDto> SetReorderLevelAsync(Guid itemId, ReorderInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(StockModule.Manage);
        var item = await _context.ItemAsync(itemId, nameof(StockLevelDto.ItemId), ct);
        var level = Counted(input.ReorderLevel, nameof(ReorderInput.ReorderLevel));
        var target = Counted(input.TargetLevel, nameof(ReorderInput.TargetLevel));
        if (target < level)
        {
            throw StockError.Of("target_below", "stock.Error.TargetBelow", nameof(ReorderInput.TargetLevel));
        }

        var db = _context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await _context.Sql.LockItemAsync(item.AppId, ct);
        var setting = await db.StockSetting.SingleAsync(s => s.ItemId == item.AppId, ct);
        if (input.Revision is { } seen && seen != setting.ReorderRevision)
        {
            throw new BizConflictException(setting.ReorderRevision);
        }

        var onHand = await db.StockLevel.Where(l => l.ItemId == item.AppId).SumAsync(l => l.Quantity, ct);
        var reserved = await db.StockReservation.Where(r => r.ItemId == item.AppId).SumAsync(r => r.Quantity, ct);
        var wasLow = setting.IsLow;
        (setting.ReorderLevel, setting.TargetLevel, setting.IsLow) = (level, target, StockRules.IsBelowReorderLevel(onHand, level));
        setting.ReorderRevision++;
        await db.SaveChangesAsync(ct);
        if (setting.IsLow && !wasLow)
        {
            await _ledger.PublishLowAsync(item, onHand, StockRules.Available(onHand, reserved), ct);
            await db.SaveChangesAsync(ct);
        }

        // what is done is answered, also when the caller has gone meanwhile
        await tx.CommitAsync(CancellationToken.None);
        return (await DtosAsync([item.AppId], CancellationToken.None))[0];
    }

    // ------------------------------------------------------------------------------------------------------------- inside

    /// <summary>The stocks of <paramref name="ids"/>, for whoever answered for the right already.</summary>
    internal async Task<IReadOnlyList<StockLevelDto>> DtosAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await _levels.DtosAsync(await _levels.ForAsync(ids, ct), ct);

    /// <summary>Lines of the journal by id, for whoever answered for the right already.</summary>
    internal async Task<IReadOnlyList<MovementDto>> ManyMovementsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await MovementDtosAsync(
            await _context.Db.StockMovement.AsNoTracking().Where(m => ids.Contains(m.AppId)).OrderBy(m => m.Id)
                .Select(m => new MovementRow(m, m.Location!.AppId, m.Location.Code, m.Location.Name)).ToListAsync(ct),
            ct);

    /// <summary>
    /// The rows of the list: an item at each location where something lies or is reserved; an item without either once, at the location it was last
    /// kept (or at none).
    /// </summary>
    private async Task<(IReadOnlyList<StockRowDto> Rows, int Total)> RowsAsync(ListRequest request, CancellationToken ct)
    {
        var items = await _levels.AllAsync(null, ct);
        var sites = (await _levels.SitesAsync(ct)).ToDictionary(s => s.Id);
        var rows = new List<StockRowDto>();
        var orders = await OnOrderAsync(ct);
        foreach (var item in items)
        {
            var first = rows.Count;
            var places = item.Places.Where(p => p.OnHand != 0m || p.Reserved != 0m).OrderByDescending(p => sites[p.LocationId].IsDefault).ThenBy(p => sites[p.LocationId].Name, StringComparer.CurrentCulture).ToList();
            if (places.Count == 0)
            {
                var last = item.Places.OrderByDescending(p => p.Moved).FirstOrDefault();
                rows.Add(Row(item, last, last is null ? null : sites[last.LocationId]));
            }

            rows.AddRange(places.Select(p => Row(item, p, sites[p.LocationId])));
            if (orders is not null)
            {
                var way = orders.GetValueOrDefault(item.Item.AppId);
                var next = way?.Orders.FirstOrDefault();
                rows[first] = rows[first] with { Ordered = way?.Ordered ?? 0m, OrderNumber = next?.Number, OrderId = next?.OrderId };
            }
        }

        var total = rows.Count;
        if (StockError.Clean(request.Search) is { } search)
        {
            var found = (await _context.Items.TrackedAsync(search, ct)).Select(i => i.AppId).ToHashSet();
            rows.RemoveAll(r => !found.Contains(r.ItemId));
        }

        return (rows, total);
    }

    private static StockRowDto Row(StockItem item, StockPlace? place, StockSite? site) => new()
    {
        ItemId = item.Item.AppId,
        ItemNumber = item.Item.Number,
        ItemName = item.Item.Name,
        Category = item.Item.Category,
        Unit = item.Item.UnitLabel,
        LocationId = site?.AppId,
        LocationCode = site?.Code,
        LocationName = site?.Name,
        OnHand = place?.OnHand ?? 0m,
        Reserved = place?.Reserved ?? 0m,
        Available = StockRules.Available(place?.OnHand ?? 0m, place?.Reserved ?? 0m),
        TotalOnHand = item.OnHand,
        ReorderLevel = item.ReorderLevel,
        IsLow = item.IsLow,
        AverageCost = item.Cost,
        Value = item.Cost is null ? null : StockRules.Value(place?.OnHand ?? 0m, item.Cost),
        Moved = place?.Moved,
    };

    private async Task<ListSpec<StockRowDto>> LevelSpecAsync(CancellationToken ct) =>
        StockLists.LevelSpec(_context.Actor.Language, await _levels.SitesAsync(ct), _context.SeesCosts, _context.Purchasing.Available, _context.Now);

    /// <summary>What placed orders still bring, by item; null without the module purchasing.</summary>
    private async Task<Dictionary<Guid, OnOrderDto>?> OnOrderAsync(CancellationToken ct) =>
        _context.Purchasing is { Available: true } purchasing ? (await purchasing.OnOrderAsync(null, ct)).Where(o => o.Ordered > 0m).ToDictionary(o => o.ItemId) : null;

    private async Task<ListSpec<StockMovement>> MovementSpecAsync(CancellationToken ct) =>
        StockLists.MovementSpec(_context.Actor.Language, await _levels.SitesAsync(ct), _context.SeesCosts, _context.HiddenDocuments());

    private async Task<ListSpec<StockReservation>> ReservationSpecAsync(CancellationToken ct) =>
        StockLists.ReservationSpec(_context.Actor.Language, await _levels.SitesAsync(ct), _context.HiddenDocuments());

    /// <summary>The line of the item on the stocktake that is open at a location, when it is counted there; the stocktake is held until the transaction ends.</summary>
    private async Task<StocktakeLine?> CountedLineAsync(long location, Guid item, CancellationToken ct)
    {
        var db = _context.Db;
        return await db.Stocktake.FirstOrDefaultAsync(s => s.LocationId == location && s.Status == StocktakeStatus.Open, ct) is { } open
               && await db.LockAsync(open, ct) && open.Status == StocktakeStatus.Open
            ? await db.StocktakeLine.FirstOrDefaultAsync(l => l.StocktakeId == open.Id && l.ItemId == item && l.Counted != null, ct)
            : null;
    }

    private sealed record MovementRow(StockMovement Movement, Guid LocationId, string LocationCode, string LocationName);

    private async Task<IReadOnlyList<MovementDto>> MovementDtosAsync(IReadOnlyList<MovementRow> rows, CancellationToken ct)
    {
        var units = await UnitsAsync(rows.Select(r => r.Movement.ItemId), ct);
        var sees = _context.SeesCosts;
        var hidden = _context.HiddenDocuments();
        bool Names(StockMovement movement) => movement.ReferenceType is null || !hidden.Contains(movement.ReferenceType);
        return [.. rows.Select(r => new MovementDto
        {
            Id = r.Movement.AppId,
            ItemId = r.Movement.ItemId,
            ItemNumber = r.Movement.ItemNumber,
            ItemName = r.Movement.ItemName,
            Unit = units.GetValueOrDefault(r.Movement.ItemId, string.Empty),
            LocationId = r.LocationId,
            LocationCode = r.LocationCode,
            LocationName = r.LocationName,
            Kind = r.Movement.Kind,
            Quantity = r.Movement.Quantity,
            Balance = r.Movement.Balance,
            UnitCost = sees ? r.Movement.UnitCost : null,
            MovementDate = r.Movement.MovementDate,
            Booked = r.Movement.CreateDate,
            ReferenceType = Names(r.Movement) ? r.Movement.ReferenceType : null,
            ReferenceId = Names(r.Movement) ? r.Movement.ReferenceId : null,
            ReferenceLabel = Names(r.Movement) ? r.Movement.ReferenceLabel : null,
            Note = r.Movement.Note,
            Extensions = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(r.Movement.Extensions, BizJson.Options) ?? [],
        })];
    }

    /// <summary>The label of the unit of each item that still exists.</summary>
    private async Task<IReadOnlyDictionary<Guid, string>> UnitsAsync(IEnumerable<Guid> items, CancellationToken ct) =>
        (await _context.Items.FindManyAsync([.. items.Distinct()], ct)).ToDictionary(i => i.AppId, i => i.UnitLabel);

    /// <summary>
    /// Runs a booking by hand in its own transaction and answers its first line. From the commit on nothing stops it: a caller that has gone would
    /// else hear of an error, and book again what is booked.
    /// </summary>
    private async Task<MovementDto> InTransactionAsync(Func<Task<IReadOnlyList<StockMovement>>> book, CancellationToken ct)
    {
        var db = _context.Db;
        db.ChangeTracker.Clear();
        IReadOnlyList<StockMovement> booked;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            booked = await book();
            await tx.CommitAsync(CancellationToken.None);
        }

        return (await ManyMovementsAsync([booked[0].AppId], CancellationToken.None))[0];
    }

    private static decimal Quantity(decimal? value, string field, bool positive = false)
    {
        var quantity = value ?? throw StockError.Of("required", "stock.Error.QuantityRequired", field);
        return StockRules.IsBookable(quantity) && (!positive || quantity > 0m)
            ? StockRules.Round(quantity)
            : throw StockError.Of("quantity", positive ? "stock.Error.QuantityPositive" : "stock.Error.Quantity", field, StockRules.MaxQuantity);
    }

    /// <summary>A quantity that may be 0 but not less: a count, a level.</summary>
    internal static decimal? Counted(decimal? value, string field) => value switch
    {
        null => null,
        < 0m or > StockRules.MaxQuantity => throw StockError.Of("quantity", "stock.Error.Counted", field, StockRules.MaxQuantity),
        _ => StockRules.Round(value.Value),
    };

    private async Task<DateOnly> DateAsync(DateOnly? date, string field, CancellationToken ct)
    {
        var today = await _context.TodayAsync(ct);
        return date is null || date <= today ? date ?? today : throw StockError.Of("date", "stock.Error.DateFuture", field);
    }
}

/// <summary>
/// The stocks for <c>GET changes</c> (K-16): a level that was booked, reserved or given a reorder level answers with the whole stock of its item
/// (<see cref="StockLevelDto"/>), so a client keeps one record for each item.
/// </summary>
internal sealed class LevelChangeRecords(StockContext context, StockService stock) : Kernel.Client.IChangeRecords
{
    public string RecordType => StockModule.LevelType;

    public string? ReadPermission => StockModule.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var rows = await context.Db.StockLevel.AsNoTracking().Where(l => ids.Contains(l.AppId)).Select(l => new { l.AppId, l.ItemId }).ToListAsync(ct);
        var levels = (await stock.DtosAsync([.. rows.Select(r => r.ItemId).Distinct()], ct)).ToDictionary(l => l.ItemId);
        return rows.Where(r => levels.ContainsKey(r.ItemId)).ToDictionary(r => r.AppId, r => (object)levels[r.ItemId]);
    }
}

/// <summary>A changed reorder level for <c>GET changes</c>: the whole stock of the item, as <see cref="LevelChangeRecords"/>.</summary>
internal sealed class SettingChangeRecords(StockContext context, StockService stock) : Kernel.Client.IChangeRecords
{
    public string RecordType => StockModule.ItemSettingType;

    public string? ReadPermission => StockModule.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var rows = await context.Db.StockSetting.AsNoTracking().Where(s => ids.Contains(s.AppId)).Select(s => new { s.AppId, s.ItemId }).ToListAsync(ct);
        var levels = (await stock.DtosAsync([.. rows.Select(r => r.ItemId).Distinct()], ct)).ToDictionary(l => l.ItemId);
        return rows.Where(r => levels.ContainsKey(r.ItemId)).ToDictionary(r => r.AppId, r => (object)levels[r.ItemId]);
    }
}

/// <summary>The lines of the journal for <c>GET changes</c> (K-16).</summary>
internal sealed class MovementChangeRecords(StockService stock) : Kernel.Client.IChangeRecords
{
    public string RecordType => StockModule.MovementType;

    public string? ReadPermission => StockModule.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        (await stock.ManyMovementsAsync(ids, ct)).ToDictionary(m => m.Id, m => (object)m);
}
