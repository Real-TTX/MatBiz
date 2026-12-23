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

/// <summary>A delivery note as its events tell it (W-02): its order and its lines with items, each by the line of the order.</summary>
internal sealed record StockDelivery(Guid Id, string Number, Guid OrderId, string OrderNumber, IReadOnlyList<StockOrderLine> Lines);

/// <summary>
/// What orders and their delivery notes do to the stock (W-01, port of generation 2's <c>StockBooker</c>; W-02): a confirmed order holds what is not
/// delivered yet, any other holds nothing. The goods go out with the delivery note or with the completed order (<see cref="StockModule.IssueOn"/>, as it is
/// set when the event is handled), never with both: whoever books looks into the journal first, what the other took out already. The reservation is always
/// worked out from the order as it stands now, never from what an event said once: events come twice and not always in order. One worker at a time for each
/// order (<c>StockSql.LockOrderAsync</c>).
/// </summary>
internal sealed class OrderStock(StockContext context, IDocuments documents)
{
    /// <summary>The step of a delivery note that is claimed when it goes out.</summary>
    private const string OutStep = "issue";

    /// <summary>The step of a delivery note that is claimed when it is taken back. Claimed first, the delivery books nothing any more.</summary>
    private const string BackStep = "cancel";

    /// <summary>The states of an order that holds goods.</summary>
    private static readonly string[] Holding = [OrderStates.Confirmed, OrderStates.PartlyDelivered, OrderStates.Delivered];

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
        await HoldAsync(order, now?.Number, await OpenAsync(now, ct), [], ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Lets go of what a completed order held and, when orders take goods out, books those out no delivery note took, once for <paramref name="key"/>; that
    /// may take a location below zero.
    /// </summary>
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

        // an order that was opened again since (its delivery was taken back) holds what it says now
        var now = SalesIsOn ? await ReadAsync(order.Id, ct) : order;
        await context.Sql.ShareItemsAsync(order.Lines.Select(l => l.ItemId), ct);
        IReadOnlyList<LedgerLine> lines = [];
        if (BooksSales && IssuesOnOrder)
        {
            var gone = await GoneAsync(order, ct);
            var rest = order.Lines.Where(l => !gone.ContainsKey(l.ItemId)).ToList();

            // of an item that went out in part, what is missing goes in one line
            rest.AddRange(order.Lines.Where(l => gone.ContainsKey(l.ItemId)).GroupBy(l => l.ItemId)
                .Select(g => new StockOrderLine(g.First().Id, g.Key, g.Sum(l => l.Quantity) - gone[g.Key].Total)));
            lines = await OutAsync(order.Id, rest, ct);
        }

        await HoldAsync(order.Id, order.Number, now?.State == OrderStates.Completed ? [] : await OpenAsync(now, ct), lines, ct);
        await _ledger.BookAsync(
            new LedgerSource(await context.TodayAsync(ct), SalesDocuments.Order, order.Id, order.Number, key) { AllowNegative = true }, lines, ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// An issued delivery note (W-02): its goods go out and the order holds that much less, once for each delivery note. Nothing goes out while completed
    /// orders take the goods out, nor for a delivery note that is taken back already.
    /// </summary>
    public async Task IssueAsync(StockDelivery delivery, Guid key, CancellationToken ct)
    {
        var db = context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await context.Sql.LockOrderAsync(delivery.OrderId, ct);
        var back = StepOf(delivery, BackStep);
        if (!await context.Sql.ClaimAsync(StepOf(delivery, OutStep), ct))
        {
            return;
        }

        var takenBack = await db.StockBooking.AsNoTracking().AnyAsync(b => b.Key == back, ct);
        var order = SalesIsOn ? await ReadAsync(delivery.OrderId, ct) : null;
        await context.Sql.ShareItemsAsync(delivery.Lines.Concat(order?.Lines ?? []).Select(l => l.ItemId), ct);
        IReadOnlyList<LedgerLine> lines = BooksSales && !IssuesOnOrder && !takenBack
            ? await OutAsync(delivery.OrderId, await NotGoneAsync(delivery, order, ct), ct)
            : [];
        var open = SalesIsOn ? await OpenAsync(order, ct) : await HeldAsync(delivery, lines.Count > 0 ? -1m : 0m, ct);
        await HoldAsync(delivery.OrderId, order?.Number ?? delivery.OrderNumber, open, lines, ct);
        await _ledger.BookAsync(
            new LedgerSource(await context.TodayAsync(ct), SalesDocuments.Delivery, delivery.Id, delivery.Number, key) { AllowNegative = true }, lines, ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// A cancelled delivery note (W-02): what the journal says went out with it comes back to where it was taken, and the order, open again, holds it. Once for
    /// each delivery note; one that booked nothing brings nothing back.
    /// </summary>
    public async Task ReturnAsync(StockDelivery delivery, Guid key, CancellationToken ct)
    {
        var db = context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await context.Sql.LockOrderAsync(delivery.OrderId, ct);
        if (!await context.Sql.ClaimAsync(StepOf(delivery, BackStep), ct))
        {
            return;
        }

        var order = SalesIsOn ? await ReadAsync(delivery.OrderId, ct) : null;
        var booked = await db.StockMovement.AsNoTracking()
            .Where(m => m.ReferenceType == SalesDocuments.Delivery && m.ReferenceId == delivery.Id)
            .GroupBy(m => new { m.ItemId, m.LocationId })
            .Select(g => new { g.Key.ItemId, g.Key.LocationId, Quantity = g.Sum(m => m.Quantity) })
            .Where(g => g.Quantity != 0m)
            .ToListAsync(ct);
        await context.Sql.ShareItemsAsync(booked.Select(b => b.ItemId).Concat((order?.Lines ?? []).Select(l => l.ItemId)), ct);
        var lines = new List<LedgerLine>();
        if (booked.Count > 0)
        {
            // where the goods were taken; a location that was taken out of use since cannot take them
            var home = await context.DefaultLocationAsync(ct);
            var used = booked.Select(b => b.LocationId).Distinct().ToList();
            var sites = await db.Location.AsNoTracking().Where(l => used.Contains(l.Id) && l.IsActive).ToDictionaryAsync(l => l.Id, ct);
            var items = (await context.Items.FindManyAsync([.. booked.Select(b => b.ItemId).Distinct()], ct)).ToDictionary(i => i.AppId);
            lines.AddRange(booked.Where(b => items.ContainsKey(b.ItemId)).OrderBy(b => b.ItemId).ThenBy(b => b.LocationId).Select(b => new LedgerLine(
                items[b.ItemId],
                sites.TryGetValue(b.LocationId, out var site) ? site : home,
                b.Quantity < 0m ? StockMovementKind.Receipt : StockMovementKind.Issue,
                -b.Quantity)));
        }

        var open = SalesIsOn ? await OpenAsync(order, ct) : await HeldAsync(delivery, lines.Count > 0 ? 1m : 0m, ct);
        await HoldAsync(delivery.OrderId, order?.Number ?? delivery.OrderNumber, open, lines, ct);
        await _ledger.BookAsync(
            new LedgerSource(await context.TodayAsync(ct), SalesDocuments.Delivery, delivery.Id, delivery.Number, key) { AllowNegative = true }, lines, ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// The reservations of every order anew (this module or sales was switched on: events of the time it was off never come): those that hold goods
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
            var found = await documents.ListAsync(new DocumentQuery(SalesDocuments.Order, Page: new PageQuery(page, PageQuery.MaxPageSize)) { States = Holding }, ct);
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
    /// What an order still holds, by line. While delivery notes take the goods out: what is ordered less what was delivered; while completed orders do:
    /// all of it. Never more of an item than the journal says is still here, for the setting may have been another one before.
    /// </summary>
    private async Task<IReadOnlyList<StockOrderLine>> OpenAsync(StockOrder? order, CancellationToken ct)
    {
        if (order is null || !BooksSales || !Holding.Contains(order.State))
        {
            return [];
        }

        var lines = order.Lines.Where(l => l.Quantity > 0m).ToList();
        if (!IssuesOnOrder && order.State != OrderStates.Confirmed && SalesIsOn)
        {
            var taken = await TakenAsync(order.Id, ct);
            lines = [.. lines.Select(l => l with { Quantity = Math.Max(0m, l.Quantity - taken.GetValueOrDefault(l.Id)) })];
        }

        var gone = await GoneAsync(order, ct);
        var left = gone.ToDictionary(g => g.Key, g => Math.Max(0m, order.Lines.Where(l => l.ItemId == g.Key).Sum(l => l.Quantity) - g.Value.Total));
        for (var i = 0; i < lines.Count; i++)
        {
            if (left.TryGetValue(lines[i].ItemId, out var rest))
            {
                lines[i] = lines[i] with { Quantity = Math.Min(lines[i].Quantity, rest) };
                left[lines[i].ItemId] = rest - lines[i].Quantity;
            }
        }

        return lines;
    }

    /// <summary>
    /// The lines of a delivery note that still have to go out: all of them, unless the completed order took goods out before (the setting was another one).
    /// Then only what is missing of what the order and its deliveries come to.
    /// </summary>
    private async Task<IReadOnlyList<StockOrderLine>> NotGoneAsync(StockDelivery delivery, StockOrder? order, CancellationToken ct)
    {
        var gone = await GoneAsync(order ?? new StockOrder(delivery.OrderId, delivery.OrderNumber, OrderStates.PartlyDelivered, delivery.Lines), ct);
        if (gone.Values.All(g => g.ByOrder == 0m))
        {
            return delivery.Lines;
        }

        var taken = order is null ? new Dictionary<Guid, decimal>() : await TakenAsync(order.Id, ct);
        var lines = delivery.Lines.Where(l => !gone.TryGetValue(l.ItemId, out var g) || g.ByOrder == 0m).ToList();
        foreach (var item in delivery.Lines.Except(lines).GroupBy(l => l.ItemId))
        {
            var ordered = (order?.Lines ?? []).Where(l => l.ItemId == item.Key).ToList();
            var missing = Math.Max(ordered.Sum(l => l.Quantity), ordered.Sum(l => taken.GetValueOrDefault(l.Id))) - gone[item.Key].Total;
            lines.Add(new StockOrderLine(item.First().Id, item.Key, Math.Clamp(missing, 0m, Math.Max(0m, item.Sum(l => l.Quantity)))));
        }

        return lines;
    }

    /// <summary>What issued delivery notes took of every line of an order.</summary>
    private async Task<Dictionary<Guid, decimal>> TakenAsync(Guid order, CancellationToken ct) =>
        (await documents.OpenQuantitiesAsync(order, SalesDocuments.Delivery, ct)).ToDictionary(q => q.LineId, q => q.Taken);

    /// <summary>
    /// What the journal says went out for an order, by item (only items something is out of): with the completed order itself, and with its delivery notes.
    /// </summary>
    private async Task<Dictionary<Guid, (decimal ByOrder, decimal Total)>> GoneAsync(StockOrder order, CancellationToken ct)
    {
        var db = context.Db;
        var byOrder = await SumsAsync(SalesDocuments.Order, [order.Id]);
        var deliveries = order.State == OrderStates.Confirmed ? [] : await DeliveriesAsync(order, ct);
        var byDelivery = deliveries.Count == 0 ? [] : await SumsAsync(SalesDocuments.Delivery, deliveries);
        return byOrder.Keys.Union(byDelivery.Keys)
            .Select(item => (Item: item, ByOrder: byOrder.GetValueOrDefault(item), Total: byOrder.GetValueOrDefault(item) + byDelivery.GetValueOrDefault(item)))
            .Where(g => g.ByOrder != 0m || g.Total != 0m)
            .ToDictionary(g => g.Item, g => (g.ByOrder, g.Total));

        async Task<Dictionary<Guid, decimal>> SumsAsync(string type, IReadOnlyList<Guid> ids) =>
            await db.StockMovement.AsNoTracking()
                .Where(m => m.ReferenceType == type && m.ReferenceId != null && ids.Contains(m.ReferenceId.Value))
                .GroupBy(m => m.ItemId)
                .Select(g => new { Item = g.Key, Quantity = -g.Sum(m => m.Quantity) })
                .ToDictionaryAsync(g => g.Item, g => g.Quantity, ct);
    }

    /// <summary>The delivery notes of an order; while sales is off those the journal knows.</summary>
    private async Task<IReadOnlyList<Guid>> DeliveriesAsync(StockOrder order, CancellationToken ct)
    {
        if (SalesIsOn)
        {
            return [.. (await documents.ChainAsync(order.Id, ct)).Successors.Where(d => d.TypeId == SalesDocuments.Delivery).Select(d => d.Id)];
        }

        var items = order.Lines.Select(l => l.ItemId).Distinct().ToList();
        var known = await context.Db.StockMovement.AsNoTracking()
            .Where(m => m.ReferenceType == SalesDocuments.Delivery && m.ReferenceId != null && items.Contains(m.ItemId))
            .Select(m => m.ReferenceId!.Value).Distinct().ToListAsync(ct);
        return known.Count == 0 ? [] : [.. (await documents.OriginsAsync(known, ct)).Where(o => o.Id == order.Id).Select(o => o.DocumentId)];
    }

    /// <summary>
    /// What the order of a delivery note holds after it, for the time sales is off: what it holds now and <paramref name="sign"/> the delivery. It is worked
    /// out anew as soon as sales is on again.
    /// </summary>
    private async Task<IReadOnlyList<StockOrderLine>> HeldAsync(StockDelivery delivery, decimal sign, CancellationToken ct)
    {
        var held = await context.Db.StockReservation.AsNoTracking().Where(r => r.OrderId == delivery.OrderId)
            .Select(r => new StockOrderLine(r.OrderLineId, r.ItemId, r.Quantity)).ToListAsync(ct);
        return sign == 0m
            ? held
            :
            [
                .. held.Concat(delivery.Lines.Select(l => l with { Quantity = sign * l.Quantity })).GroupBy(l => l.Id)
                    .Select(g => new StockOrderLine(g.Key, g.First().ItemId, Math.Max(0m, g.Sum(l => l.Quantity)))),
            ];
    }

    /// <summary>The lines that take goods out: those the stock counts, from where the order holds them, else from the default location.</summary>
    private async Task<IReadOnlyList<LedgerLine>> OutAsync(Guid order, IReadOnlyList<StockOrderLine> lines, CancellationToken ct)
    {
        var db = context.Db;
        var items = await CountedAsync(lines, ct);
        var goods = lines.Where(l => items.ContainsKey(l.ItemId) && StockRules.Round(l.Quantity) != 0m).ToList();
        if (goods.Count == 0)
        {
            return [];
        }

        var places = await db.StockReservation.AsNoTracking().Where(r => r.OrderId == order).ToDictionaryAsync(r => r.OrderLineId, r => r.LocationId, ct);
        var home = await context.DefaultLocationAsync(ct);
        var used = places.Values.Distinct().ToList();
        var sites = await db.Location.AsNoTracking().Where(l => used.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);

        // a line with less than nothing brings goods back
        return
        [
            .. goods.Select(l => new LedgerLine(
                items[l.ItemId],
                places.TryGetValue(l.Id, out var place) && sites.TryGetValue(place, out var site) ? site : home,
                l.Quantity > 0m ? StockMovementKind.Issue : StockMovementKind.Receipt,
                -StockRules.Round(l.Quantity))),
        ];
    }

    private static Guid StepOf(StockDelivery delivery, string step) => StockBookingService.KeyOf(new StockSource(SalesDocuments.Delivery, delivery.Id), step);

    /// <summary>
    /// Makes the reservations of an order those of <paramref name="lines"/> and takes the rows the booking of <paramref name="next"/> needs in the
    /// same go: locations first, then every item in the order of the ids. A level whose reservation changed gets a new revision.
    /// </summary>
    private async Task HoldAsync(Guid id, string? number, IReadOnlyList<StockOrderLine> lines, IReadOnlyList<LedgerLine> next, CancellationToken ct)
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
            // where the goods are held already, they stay; goods that come back are held where they lie
            var place = held.FirstOrDefault(r => r.OrderLineId == line.Id)?.LocationId
                        ?? next.FirstOrDefault(l => l.Kind == StockMovementKind.Receipt && l.Item.AppId == line.ItemId)?.Location.Id;
            var item = items[line.ItemId];
            wanted.Add(new StockReservation
            {
                OrderId = id,
                OrderNumber = number ?? string.Empty,
                OrderLineId = line.Id,
                ItemId = line.ItemId,
                ItemNumber = item.Number,
                ItemName = item.Name,
                LocationId = place ?? (await context.DefaultLocationAsync(ct)).Id,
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
/// The events of delivery notes (W-02), as the system of their company: issued takes the goods out, cancelled brings them back. Delivered at least once
/// and not always in order: a second one changes nothing, and what is cancelled first is never taken out.
/// </summary>
internal sealed class DeliveryHandler(OrderStock orders) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (envelope.Type == SalesEvents.DeliveryIssued && envelope.Data.Deserialize<DeliveryIssuedEvent>(BizJson.Options) is { } issued)
        {
            await orders.IssueAsync(Of(issued.DeliveryId, issued.Number, issued.OrderId, issued.OrderNumber, issued.Lines), envelope.Id, ct);
        }
        else if (envelope.Type == SalesEvents.DeliveryCancelled && envelope.Data.Deserialize<DeliveryCancelledEvent>(BizJson.Options) is { } cancelled)
        {
            await orders.ReturnAsync(Of(cancelled.DeliveryId, cancelled.Number, cancelled.OrderId, cancelled.OrderNumber, cancelled.Lines), envelope.Id, ct);
        }
    }

    private static StockDelivery Of(Guid id, string? number, Guid order, string? orderNumber, IReadOnlyList<DeliveryEventLine> lines) => new(
        id,
        number ?? string.Empty,
        order,
        orderNumber ?? string.Empty,
        [.. lines.Where(l => l.ItemId is not null).Select(l => new StockOrderLine(l.OrderLineId, l.ItemId!.Value, l.Quantity))]);
}

/// <summary>
/// The events of orders (V-06), as the system of their company: confirmed and cancelled make the reservation what the order says, completed lets go
/// and books out what no delivery note took. Delivered at least once: a second delivery changes nothing.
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
