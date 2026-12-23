using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Stock.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Stock.Business;

/// <summary>
/// Stocktakes of the actor's company (W-01): one location, its items with what the books say, what was counted of each, and one step that books the
/// differences. Goods may move while people count: what the books say is taken down again with every count, so only the real difference is booked. At
/// most one is open for a location; a posted one never changes.
/// </summary>
public sealed class StocktakeService
{
    private readonly StockContext _context;
    private readonly StockLevels _levels;
    private readonly StockLedger _ledger;

    internal StocktakeService(StockContext context)
    {
        _context = context;
        _levels = new StockLevels(context);
        _ledger = new StockLedger(context);
    }

    /// <summary>Whether the actor may start, count and post.</summary>
    public bool CanBook => _context.Actor.Has(StockModule.Book);

    /// <summary>What the list of stocktakes offers.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) =>
        StockLists.StocktakeSpec(_context.Actor.Language, await _levels.SitesAsync(ct)).Describe(_context.Actor.Language);

    /// <summary>A page of the stocktakes, the latest first, without their items.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<StocktakeDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _context.Demand(StockModule.Read);
        return await ListRunner.RunAsync(
            _context.Db.Stocktake.AsNoTracking(),
            request,
            StockLists.StocktakeSpec(_context.Actor.Language, await _levels.SitesAsync(ct)),
            s => new StocktakeDto
            {
                Id = s.AppId,
                LocationId = s.Location!.AppId,
                LocationName = s.Location.Name,
                CountDate = s.CountDate,
                Status = s.Status,
                Posted = s.PostedDate,
                Lines = s.Lines.Count,
                Counted = s.Lines.Count(l => l.Counted != null),
                Differences = s.Lines.Count(l => l.Counted != null && l.Counted != l.Expected),
                Revision = s.Revision,
            },
            ct);
    }

    /// <summary>A stocktake with its items by name; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<StocktakeDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        _context.Demand(StockModule.Read);
        return (await ManyAsync([id], ct)).FirstOrDefault();
    }

    /// <summary>Starts a stocktake: every item with stock at the location, with what the books say now.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>unknown_location</c>, <c>location_inactive</c>, <c>stocktake_open</c>.</exception>
    public async Task<StocktakeDto> StartAsync(StocktakeStartInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(StockModule.Book);
        var today = await _context.TodayAsync(ct);
        var db = _context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAllAsync<Stocktake>(ct);
        var location = await _context.LocationAsync(input.LocationId, nameof(StocktakeStartInput.LocationId), ct);
        if (!(await _context.Sql.ShareLocationsAsync([location.Id], ct)).Contains(location.Id))
        {
            throw StockError.Of("location_inactive", "stock.Error.LocationInactive", nameof(StocktakeStartInput.LocationId), location.Name);
        }

        if (await db.Stocktake.AnyAsync(s => s.LocationId == location.Id && s.Status == StocktakeStatus.Open, ct))
        {
            throw StockError.Of("stocktake_open", "stock.Error.StocktakeOpen", nameof(StocktakeStartInput.LocationId), location.Name);
        }

        var there = await db.StockLevel.AsNoTracking().Where(l => l.LocationId == location.Id && l.Quantity != 0m).ToDictionaryAsync(l => l.ItemId, l => l.Quantity, ct);
        var items = await _context.Items.FindManyAsync(there.Keys, ct);
        var stocktake = new Stocktake
        {
            AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(),
            LocationId = location.Id,
            CountDate = today,
            Lines = [.. items.Where(i => i.TracksStock).Select(i => new StocktakeLine { ItemId = i.AppId, ItemNumber = i.Number, ItemName = i.Name, Expected = there[i.AppId] })],
        };
        db.Stocktake.Add(stocktake);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ManyAsync([stocktake.AppId], ct))[0];
    }

    /// <summary>
    /// Takes down what was counted; an item that is not on the stocktake yet (found on the shelf, nothing in the books) is added. With each count the
    /// books are read again: what was sold or received since the start is no difference.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>stocktake_posted</c>, <c>unknown_item</c>,
    /// <c>not_tracked</c>, <c>quantity</c>.</exception>
    public async Task<StocktakeDto> SetCountsAsync(Guid id, StocktakeCountsInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(StockModule.Book);
        var counts = new Dictionary<Guid, decimal?>();
        foreach (var count in input.Counts ?? [])
        {
            counts[count.ItemId] = StockService.Counted(count.Counted, nameof(StocktakeCountInput.Counted));
        }

        var db = _context.Db;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var stocktake = await OpenAsync(id, input.Revision, ct);
        var lines = await db.StocktakeLine.Where(l => l.StocktakeId == stocktake.Id).ToDictionaryAsync(l => l.ItemId, ct);
        var items = counts.Keys.ToList();
        var there = await db.StockLevel.AsNoTracking().Where(l => l.LocationId == stocktake.LocationId && items.Contains(l.ItemId)).ToDictionaryAsync(l => l.ItemId, l => l.Quantity, ct);
        foreach (var (itemId, counted) in counts)
        {
            if (!lines.TryGetValue(itemId, out var line))
            {
                var item = await _context.ItemAsync(itemId, nameof(StocktakeCountInput.ItemId), ct);
                line = new StocktakeLine { StocktakeId = stocktake.Id, Stocktake = stocktake, ItemId = item.AppId, ItemNumber = item.Number, ItemName = item.Name };
                lines[itemId] = line;
                db.StocktakeLine.Add(line);
            }

            (line.Counted, line.Expected) = (counted, there.GetValueOrDefault(itemId));
        }

        // always a change of the stocktake too: whoever saw the one before notices
        stocktake.CountedLines = lines.Values.Count(l => l.Counted is not null);
        db.Entry(stocktake).Property(s => s.CountedLines).IsModified = true;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ManyAsync([id], ct))[0];
    }

    /// <summary>
    /// Books the difference of every counted item as an adjustment and closes the stocktake. Items nobody counted stay as they are. All or nothing: one
    /// that would fall below zero (sold since it was counted) stops everything and is named.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>stocktake_posted</c>, <c>nothing_counted</c>,
    /// <c>below_zero</c>.</exception>
    public async Task<StocktakeDto> PostAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _context.Demand(StockModule.Book);
        var db = _context.Db;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var stocktake = await OpenAsync(id, revision, ct);
        var lines = await db.StocktakeLine.Where(l => l.StocktakeId == stocktake.Id && l.Counted != null).ToListAsync(ct);
        if (lines.Count == 0)
        {
            throw StockError.Of("nothing_counted", "stock.Error.NothingCounted", null);
        }

        var location = await db.Location.AsNoTracking().SingleAsync(l => l.Id == stocktake.LocationId, ct);
        var different = lines.Where(l => l.Counted != l.Expected).ToList();

        // an item that was deleted since, or is no longer counted, has no stock to put right
        var items = (await _context.Items.FindManyAsync([.. different.Select(l => l.ItemId)], ct)).Where(i => i.TracksStock).ToDictionary(i => i.AppId);
        var booked = different.Where(l => items.ContainsKey(l.ItemId)).ToList();
        var movements = await _ledger.BookAsync(
            new LedgerSource(
                await _context.TodayAsync(ct),
                StockModule.StocktakeType,
                stocktake.AppId,
                Label(_context.Actor.Language, stocktake.CountDate),
                stocktake.AppId),
            [.. booked.Select(l => new LedgerLine(items[l.ItemId], location, StockMovementKind.Adjustment, l.Counted!.Value - l.Expected))],
            ct);
        for (var i = 0; i < booked.Count; i++)
        {
            booked[i].MovementId = movements[i].AppId;
        }

        (stocktake.Status, stocktake.PostedDate) = (StocktakeStatus.Posted, _context.Now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ManyAsync([id], ct))[0];
    }

    /// <summary>Throws an open stocktake away; nothing is booked.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>stocktake_posted</c>.</exception>
    public async Task DiscardAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _context.Demand(StockModule.Book);
        var db = _context.Db;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Stocktake.Remove(await OpenAsync(id, revision, ct));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>What a stocktake is called: "Inventur 23.12.2026", the day as every page of the language writes it.</summary>
    internal static string Label(string language, DateOnly day) => Text.In(language, "stock.Stocktake.Label", day.ToString("d", HomeClock.CultureOf(language)));

    /// <summary>Stocktakes with their items, for whoever answered for the right already.</summary>
    internal async Task<IReadOnlyList<StocktakeDto>> ManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var rows = await _context.Db.Stocktake.AsNoTracking().Include(s => s.Location).Include(s => s.Lines).AsSplitQuery().Where(s => ids.Contains(s.AppId)).ToListAsync(ct);
        var units = (await _context.Items.FindManyAsync([.. rows.SelectMany(s => s.Lines).Select(l => l.ItemId).Distinct()], ct)).ToDictionary(i => i.AppId, i => i.UnitLabel);
        return [.. rows.Select(s => new StocktakeDto
        {
            Id = s.AppId,
            LocationId = s.Location!.AppId,
            LocationName = s.Location.Name,
            CountDate = s.CountDate,
            Status = s.Status,
            Posted = s.PostedDate,
            Lines = s.Lines.Count,
            Counted = s.Lines.Count(l => l.Counted is not null),
            Differences = s.Lines.Count(l => l.Counted is not null && l.Counted != l.Expected),
            Items = [.. s.Lines.OrderBy(l => l.ItemName, StringComparer.CurrentCulture).ThenBy(l => l.ItemNumber, StringComparer.Ordinal).Select(l => new StocktakeLineDto
            {
                Id = l.AppId,
                ItemId = l.ItemId,
                ItemNumber = l.ItemNumber,
                ItemName = l.ItemName,
                Unit = units.GetValueOrDefault(l.ItemId, string.Empty),
                Expected = l.Expected,
                Counted = l.Counted,
                Difference = l.Counted - l.Expected,
                MovementId = l.MovementId,
            })],
            Revision = s.Revision,
        })];
    }

    /// <summary>The stocktake to change, held until the transaction ends, still open and as the caller saw it.</summary>
    private async Task<Stocktake> OpenAsync(Guid id, long? revision, CancellationToken ct)
    {
        var db = _context.Db;
        db.ChangeTracker.Clear();
        var stocktake = await db.Stocktake.FirstOrDefaultAsync(s => s.AppId == id, ct);
        if (stocktake is null || !await db.LockAsync(stocktake, ct))
        {
            throw new BizException("not_found", "stock.Error.StocktakeNotFound");
        }

        if (stocktake.Status == StocktakeStatus.Posted)
        {
            throw StockError.Of("stocktake_posted", "stock.Error.StocktakePosted", null);
        }

        db.ExpectRevision(stocktake, revision);
        return stocktake;
    }
}

/// <summary>The stocktakes for <c>GET changes</c> (K-16): the DTO of <c>GET stock/stocktakes/{id}</c>.</summary>
internal sealed class StocktakeChangeRecords(StocktakeService stocktakes) : Kernel.Client.IChangeRecords
{
    public string RecordType => StockModule.StocktakeType;

    public string? ReadPermission => StockModule.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        (await stocktakes.ManyAsync(ids, ct)).ToDictionary(s => s.Id, s => (object)s);
}
