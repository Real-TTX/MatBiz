using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Stock;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Events;
using MatBiz.Stock.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Stock.Business;

/// <summary>An order as the stock sees it: its state and its lines with items.</summary>
internal sealed record StockOrder(Guid Id, string Number, string State, IReadOnlyList<StockOrderLine> Lines);

/// <summary>A line of an order with an item.</summary>
internal sealed record StockOrderLine(Guid Id, Guid ItemId, decimal Quantity);

/// <summary>
/// What orders do to the stock (W-01, port of generation 2's <c>StockBooker</c>): a confirmed order holds its goods, any other holds nothing, and a
/// completed one books them out. The reservation is always worked out from the order as it stands now, never from what an event said once: events
/// come twice and not always in order. One worker at a time for each order (<c>StockSql.LockOrderAsync</c>).
/// </summary>
internal sealed class OrderStock(StockContext context, IDocuments documents)
{
    private readonly StockLedger _ledger = new(context);

    /// <summary>Whether orders book anything at all (<see cref="StockModule.BookSales"/>).</summary>
    private bool BooksSales => context.Settings.GetBool(StockModule.BookSales);

    /// <summary>Whether a completed order takes its goods out (<see cref="StockModule.IssueOn"/>).</summary>
    private bool IssuesOnOrder => context.Settings.Get(StockModule.IssueOn) == StockModule.IssueOnOrder;

    /// <summary>
    /// Makes the reservations of an order what the order says now. <paramref name="told"/> is the order as an event told it, for the time the module
    /// sales is off and nobody can ask it.
    /// </summary>
    public async Task SyncAsync(Guid order, StockOrder? told, CancellationToken ct)
    {
        var db = context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await context.Sql.LockOrderAsync(order, ct);
        var now = SalesIsOn ? await ReadAsync(order, ct) : told;
        await HoldAsync(order, now, now is { State: OrderStates.Confirmed } && BooksSales ? now.Lines : [], [], ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Lets go of what a completed order held and books its goods out, once for <paramref name="key"/>; that may take a location below zero.</summary>
    public async Task CompleteAsync(StockOrder order, Guid key, CancellationToken ct)
    {
        var db = context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await context.Sql.LockOrderAsync(order.Id, ct);
        if (!await context.Sql.ClaimAsync(key, ct))
        {
            return;
        }

        var places = await db.StockReservation.AsNoTracking().Where(r => r.OrderId == order.Id).ToDictionaryAsync(r => r.OrderLineId, r => r.LocationId, ct);
        var items = BooksSales && IssuesOnOrder ? await CountedAsync(order.Lines, ct) : new Dictionary<Guid, ItemRef>();
        var goods = order.Lines.Where(l => items.ContainsKey(l.ItemId) && StockRules.Round(l.Quantity) != 0m).ToList();
        var lines = new List<LedgerLine>();
        if (goods.Count > 0)
        {
            var home = await context.DefaultLocationAsync(ct);
            var used = places.Values.Distinct().ToList();
            var sites = await db.Location.AsNoTracking().Where(l => used.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);

            // a line with less than nothing brings goods back
            lines.AddRange(goods.Select(l => new LedgerLine(
                items[l.ItemId],
                places.TryGetValue(l.Id, out var place) && sites.TryGetValue(place, out var site) ? site : home,
                l.Quantity > 0m ? StockMovementKind.Issue : StockMovementKind.Receipt,
                -StockRules.Round(l.Quantity))));
        }

        await HoldAsync(order.Id, order, [], lines, ct);
        await _ledger.BookAsync(
            new LedgerSource(await context.TodayAsync(ct), SalesDocuments.Order, order.Id, order.Number, key) { AllowNegative = true }, lines, ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// The reservations of every order anew (this module or sales was switched on: events of the time it was off never come): those that are confirmed
    /// now, and those that hold something from before. While sales is off nothing happens.
    /// </summary>
    public async Task RebuildAsync(CancellationToken ct)
    {
        if (!SalesIsOn)
        {
            return;
        }

        var orders = new HashSet<Guid>(await context.Db.StockReservation.AsNoTracking().Select(r => r.OrderId).Distinct().ToListAsync(ct));
        for (var page = 1; ; page++)
        {
            var found = await documents.ListAsync(new DocumentQuery(SalesDocuments.Order, State: OrderStates.Confirmed, Page: new PageQuery(page, PageQuery.MaxPageSize)), ct);
            orders.UnionWith(found.Items.Select(o => o.Id));
            if (found.Items.Count == 0 || page * PageQuery.MaxPageSize >= found.Matching)
            {
                break;
            }
        }

        foreach (var order in orders)
        {
            await SyncAsync(order, null, ct);
        }
    }

    /// <summary>
    /// Makes the reservations right after an item changed: goods that are counted from now on are held by the orders confirmed already, goods that are
    /// no longer counted by none. It asks the item as it is now, and does nothing while orders and item agree, so most changes cost one look.
    /// </summary>
    public async Task FollowAsync(Guid item, CancellationToken ct)
    {
        var db = context.Db;
        db.ChangeTracker.Clear();
        bool counted, differs;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await context.Sql.FollowItemAsync(item, ct);
            counted = await CountsAsync();
            differs = counted
                ? await db.StockSetting.AnyAsync(s => s.ItemId == item && s.LeftOut, ct)
                : await db.StockReservation.AnyAsync(r => r.ItemId == item, ct);
            await tx.CommitAsync(ct);
        }

        // with sales off nobody can ask the orders: they are all looked at again when it is switched on
        if (!differs || !SalesIsOn)
        {
            return;
        }

        await RebuildAsync(ct);
        if (counted)
        {
            // only now, so a rebuild that failed is done again
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await context.Sql.FollowItemAsync(item, ct);
            if (await CountsAsync())
            {
                await context.Sql.SetItemAsync(await context.Sql.LockItemAsync(item, ct) with { LeftOut = false }, ct);
            }

            await tx.CommitAsync(ct);
        }

        async Task<bool> CountsAsync() => (await context.Items.FindAsync(item, ct))?.TracksStock == true;
    }

    private bool SalesIsOn => context.Modules.IsOn(ModuleIds.Sales, context.Company);

    /// <summary>The order as it stands; null when it is gone.</summary>
    private async Task<StockOrder?> ReadAsync(Guid order, CancellationToken ct) =>
        await documents.GetAsync(order, ct) is { TypeId: SalesDocuments.Order } document
            ? new StockOrder(
                document.Id,
                document.Number ?? string.Empty,
                document.State,
                [.. document.Lines.Where(l => l is { Kind: DocumentLineKind.Item, ItemId: not null }).Select(l => new StockOrderLine(l.Id, l.ItemId!.Value, l.Quantity))])
            : null;

    /// <summary>
    /// Makes the reservations of an order those of <paramref name="lines"/> and takes the rows the booking of <paramref name="next"/> needs in the
    /// same go: locations first, then every item in the order of the ids. A level whose reservation changed gets a new revision.
    /// </summary>
    private async Task HoldAsync(Guid id, StockOrder? order, IReadOnlyList<StockOrderLine> lines, IReadOnlyList<LedgerLine> next, CancellationToken ct)
    {
        var db = context.Db;
        var held = await db.StockReservation.Where(r => r.OrderId == id).ToListAsync(ct);
        await context.Sql.ShareItemsAsync(lines.Select(l => l.ItemId), ct);
        var known = await KnownAsync(lines, ct);
        var items = known.Where(i => i.TracksStock).ToDictionary(i => i.AppId);

        // what this order would hold if the stock counted it; an item that is gone never will be
        var left = known.Where(i => !i.TracksStock).Select(i => i.AppId).ToList();
        var noted = await db.StockSetting.AsNoTracking().Where(s => left.Contains(s.ItemId) && s.LeftOut).Select(s => s.ItemId).ToListAsync(ct);
        left.RemoveAll(noted.Contains);
        var wanted = new List<StockReservation>();
        foreach (var line in lines.Where(l => items.ContainsKey(l.ItemId) && StockRules.Round(l.Quantity) > 0m))
        {
            // where the goods are held already, they stay
            var before = held.FirstOrDefault(r => r.OrderLineId == line.Id);
            var item = items[line.ItemId];
            wanted.Add(new StockReservation
            {
                OrderId = id,
                OrderNumber = order?.Number ?? string.Empty,
                OrderLineId = line.Id,
                ItemId = line.ItemId,
                ItemNumber = item.Number,
                ItemName = item.Name,
                LocationId = before?.LocationId ?? (await context.DefaultLocationAsync(ct)).Id,
                Quantity = StockRules.Round(line.Quantity),
            });
        }

        var gone = held.Where(r => wanted.All(w => !Same(r, w))).ToList();
        var added = wanted.Where(w => held.All(r => !Same(r, w))).ToList();
        if (gone.Count == 0 && added.Count == 0 && next.Count == 0 && left.Count == 0)
        {
            return;
        }

        List<StockReservation> changed = [.. gone, .. added];
        await context.Sql.ShareLocationsAsync(changed.Select(r => r.LocationId).Concat(next.Select(l => l.Location.Id)), ct);
        foreach (var item in changed.Select(r => r.ItemId).Concat(next.Select(l => l.Item.AppId)).Concat(left).Distinct().Order())
        {
            var row = await context.Sql.LockItemAsync(item, ct);
            if (left.Contains(item) && !row.LeftOut)
            {
                await context.Sql.SetItemAsync(row with { LeftOut = true }, ct);
            }
        }

        // the old lines go first: a line that changed has the same key as before
        db.StockReservation.RemoveRange(gone);
        await db.SaveChangesAsync(ct);
        db.StockReservation.AddRange(added);
        await db.SaveChangesAsync(ct);
        foreach (var (item, location) in changed.Select(r => (r.ItemId, r.LocationId)).Distinct().OrderBy(p => p.ItemId).ThenBy(p => p.LocationId))
        {
            await context.Sql.AddAsync(item, location, 0m, ct);
        }
    }

    private static bool Same(StockReservation a, StockReservation b) =>
        a.OrderLineId == b.OrderLineId && a.ItemId == b.ItemId && a.LocationId == b.LocationId && a.Quantity == b.Quantity && a.OrderNumber == b.OrderNumber;

    /// <summary>The items of <paramref name="lines"/> the stock keeps count of; a service, or an item that is gone, holds nothing.</summary>
    private async Task<IReadOnlyDictionary<Guid, ItemRef>> CountedAsync(IReadOnlyList<StockOrderLine> lines, CancellationToken ct) =>
        (await KnownAsync(lines, ct)).Where(i => i.TracksStock).ToDictionary(i => i.AppId);

    private async Task<IReadOnlyList<ItemRef>> KnownAsync(IReadOnlyList<StockOrderLine> lines, CancellationToken ct) =>
        lines.Count == 0 ? [] : await context.Items.FindManyAsync([.. lines.Select(l => l.ItemId).Distinct()], ct);
}

/// <summary>
/// A changed item (V-02): whether the stock counts it decides what confirmed orders hold of it. The event says only which item; it comes twice and
/// not always in order, so the item is asked.
/// </summary>
internal sealed class StockItemHandler(OrderStock orders) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind == JsonValueKind.Object && envelope.Data.Deserialize<ItemEvent>(BizJson.Options) is { } item)
        {
            await orders.FollowAsync(item.AppId, ct);
        }
    }
}

/// <summary>
/// The module sales was switched on (K-07) after the stock: only now the orders can be asked what they hold. The other way round
/// <see cref="StockModule.OnEnabledAsync"/> asks them.
/// </summary>
internal sealed class StockModuleHandler(OrderStock orders) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind == JsonValueKind.Object && envelope.Data.Deserialize<ModuleEventPayload>(BizJson.Options)?.ModuleId == ModuleIds.Sales)
        {
            await orders.RebuildAsync(ct);
        }
    }
}

/// <summary>
/// The events of orders (V-06), as the system of their company: confirmed and cancelled make the reservation what the order says, completed lets go
/// and books out. Delivered at least once: a second delivery changes nothing.
/// </summary>
internal sealed class StockEventHandler(OrderStock orders) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind != JsonValueKind.Object
            || envelope.Data.Deserialize<SalesDocumentEvent>(BizJson.Options) is not { TypeId: SalesDocuments.Order } payload)
        {
            return;
        }

        var order = new StockOrder(
            payload.AppId,
            payload.Number ?? string.Empty,
            payload.State,
            [.. payload.Lines.Where(l => l.ItemAppId is not null).Select(l => new StockOrderLine(l.LineAppId, l.ItemAppId!.Value, l.Quantity))]);
        if (envelope.Type == SalesEvents.OrderCompleted)
        {
            await orders.CompleteAsync(order, envelope.Id, ct);
        }
        else
        {
            await orders.SyncAsync(order.Id, order, ct);
        }
    }
}
