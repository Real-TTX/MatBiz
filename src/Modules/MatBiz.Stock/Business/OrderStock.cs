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

    /// <summary>
    /// The step of a delivery note that is claimed when it is taken back, and the one of a cancelled order. Claimed first, neither takes anything out any more.
    /// </summary>
    private const string BackStep = "cancel";

    /// <summary>The states of an order that holds goods.</summary>
    private static readonly string[] Holding = [OrderStates.Confirmed, OrderStates.PartlyDelivered, OrderStates.Delivered];

    private readonly StockLedger _ledger = new(context);

    /// <summary>Whether orders book anything at all (<see cref="StockModule.BookSales"/>).</summary>
    private bool BooksSales => context.Settings.GetBool(StockModule.BookSales);

    /// <summary>Whether a completed order takes its goods out (<see cref="StockModule.IssueOn"/>).</summary>
    private bool IssuesOnOrder => context.Settings.Get(StockModule.IssueOn) == StockModule.IssueOnOrder;

    /// <summary>
    /// Makes the reservations of an order what the order says now; what a cancelled one took out itself (it was completed, and opened again when its delivery
    /// was taken back) comes back once. <paramref name="told"/> is the order as an event told it, for the time the module sales is off and nobody can ask it.
    /// </summary>
    public async Task SyncAsync(Guid order, StockOrder? told, CancellationToken ct)
    {
        var db = context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await context.Sql.LockOrderAsync(order, ct);
        var now = SalesIsOn ? await ReadAsync(order, ct) : told;
        var cancel = CancelOf(order);
        IReadOnlyList<LedgerLine> back = now?.State == OrderStates.Cancelled && await context.Sql.ClaimAsync(cancel, ct)
            ? await BackAsync(SalesDocuments.Order, order, now, ct)
            : [];
        await HoldAsync(order, now?.Number, await OpenAsync(now, [], ct), back, ct);
        await _ledger.BookAsync(
            new LedgerSource(await context.TodayAsync(ct), SalesDocuments.Order, order, now?.Number, cancel) { AllowNegative = true }, back, ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Lets go of what a completed order held and, when orders take goods out, books those out no delivery note took, once for <paramref name="key"/>; that
    /// may take a location below zero. What went out with the deliveries counts in full, also more than was ordered; an order that is cancelled by now
    /// takes nothing.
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
        if (BooksSales && IssuesOnOrder && now?.State != OrderStates.Cancelled && !await ClaimedAsync(CancelOf(order.Id), ct))
        {
            var gone = await GoneAsync(order, ct);
            var due = Due(order.Lines, await TakenAsync(order, ct));
            var rest = due.Where(l => !gone.ContainsKey(l.ItemId)).ToList();

            // of an item that went out in part, what is missing goes in one line, also when that is a piece that still comes back. While sales is off nobody
            // can ask whether more was delivered than ordered: then the order never brings back more than it took itself
            rest.AddRange(due.Where(l => gone.ContainsKey(l.ItemId)).GroupBy(l => l.ItemId).Select(g =>
            {
                var (sum, away) = (g.Sum(l => l.Quantity), gone[g.Key]);
                var missing = sum - away.Total;
                return new StockOrderLine(
                    g.First().Id,
                    g.Key,
                    SalesIsOn ? missing : sum >= 0m ? Math.Max(missing, -Math.Max(0m, away.ByOrder)) : Math.Min(missing, -Math.Min(0m, away.ByOrder)));
            }));
            lines = await OutAsync(order, rest, ct);
        }

        await HoldAsync(order.Id, order.Number, now?.State == OrderStates.Completed ? [] : await OpenAsync(now, lines, ct), lines, ct);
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
        if (!await context.Sql.ClaimAsync(StepOf(delivery, OutStep), ct))
        {
            return;
        }

        var takenBack = await ClaimedAsync(StepOf(delivery, BackStep), ct);
        var order = SalesIsOn ? await ReadAsync(delivery.OrderId, ct) : null;
        await context.Sql.ShareItemsAsync(delivery.Lines.Concat(order?.Lines ?? []).Select(l => l.ItemId), ct);
        IReadOnlyList<LedgerLine> lines = BooksSales && !IssuesOnOrder && !takenBack
            ? await OutAsync(order ?? Told(delivery), await NotGoneAsync(delivery, order, ct), ct)
            : [];
        var open = SalesIsOn ? await OpenAsync(order, [], ct) : await HeldAsync(delivery, lines.Count > 0 ? -1m : 0m, ct);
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
        var lines = await BackAsync(SalesDocuments.Delivery, delivery.Id, order, ct);
        var open = SalesIsOn ? await OpenAsync(order, [], ct) : await HeldAsync(delivery, lines.Count > 0 ? 1m : 0m, ct);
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

        var orders = new HashSet<Guid>(
            await context.Db.StockReservation.AsNoTracking().Where(r => r.ReferenceType == SalesDocuments.Order).Select(r => r.OrderId).Distinct().ToListAsync(ct));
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
                : await db.StockReservation.AnyAsync(r => r.ItemId == item && r.ReferenceType == SalesDocuments.Order, ct);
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
    /// all of it. The setting may have been another one before: then never more of an item than the journal, with <paramref name="next"/> the order itself is
    /// about to take, leaves of it.
    /// </summary>
    private async Task<IReadOnlyList<StockOrderLine>> OpenAsync(StockOrder? order, IReadOnlyList<LedgerLine> next, CancellationToken ct)
    {
        if (order is null || !BooksSales || !Holding.Contains(order.State))
        {
            return [];
        }

        var lines = order.Lines.Where(l => l.Quantity > 0m).ToList();
        var taken = await TakenAsync(order, ct);
        if (!IssuesOnOrder)
        {
            lines = [.. lines.Select(l => l with { Quantity = Math.Max(0m, l.Quantity - taken.GetValueOrDefault(l.Id)) })];
        }

        var gone = await GoneAsync(order, ct);
        foreach (var line in next)
        {
            var before = gone.GetValueOrDefault(line.Item.AppId);
            gone[line.Item.AppId] = (before.ByOrder - line.Quantity, before.Total - line.Quantity);
        }

        // what only delivery notes took is off the lines already while they take the goods out
        var due = Due(order.Lines, taken);
        var left = gone.Where(g => IssuesOnOrder || g.Value.ByOrder != 0m)
            .ToDictionary(g => g.Key, g => Math.Max(0m, due.Where(l => l.ItemId == g.Key).Sum(l => l.Quantity) - g.Value.Total));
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
        var gone = await GoneAsync(order ?? Told(delivery), ct);
        if (gone.Values.All(g => g.ByOrder == 0m))
        {
            return delivery.Lines;
        }

        var due = order is null ? [] : Due(order.Lines, await TakenAsync(order, ct));
        var lines = delivery.Lines.Where(l => !gone.TryGetValue(l.ItemId, out var g) || g.ByOrder == 0m).ToList();
        foreach (var item in delivery.Lines.Except(lines).GroupBy(l => l.ItemId))
        {
            var (missing, told) = (due.Where(l => l.ItemId == item.Key).Sum(l => l.Quantity) - gone[item.Key].Total, item.Sum(l => l.Quantity));
            lines.Add(new StockOrderLine(item.First().Id, item.Key, Math.Clamp(missing, Math.Min(0m, told), Math.Max(0m, told))));
        }

        return lines;
    }

    /// <summary>
    /// What has to be out of every line once the order is through: what was delivered when that is more than was ordered, in the direction of the line, else
    /// what was ordered. By line, for the same item may stand on two of them.
    /// </summary>
    private static List<StockOrderLine> Due(IReadOnlyList<StockOrderLine> lines, Dictionary<Guid, decimal> taken) =>
    [
        .. lines.Select(l => l with
        {
            Quantity = l.Quantity >= 0m ? Math.Max(l.Quantity, taken.GetValueOrDefault(l.Id)) : Math.Min(l.Quantity, taken.GetValueOrDefault(l.Id)),
        }),
    ];

    /// <summary>What issued delivery notes took of every line of an order; nothing of one that is only confirmed, and while sales is off and nobody can ask.</summary>
    private async Task<Dictionary<Guid, decimal>> TakenAsync(StockOrder order, CancellationToken ct) =>
        !SalesIsOn || order.State == OrderStates.Confirmed
            ? []
            : (await documents.OpenQuantitiesAsync(order.Id, SalesDocuments.Delivery, ct)).ToDictionary(q => q.LineId, q => q.Taken);

    /// <summary>The order of a delivery note while sales is off: only what the event says of it.</summary>
    private static StockOrder Told(StockDelivery delivery) => new(delivery.OrderId, delivery.OrderNumber, OrderStates.PartlyDelivered, delivery.Lines);

    /// <summary>
    /// What brings back everything the journal says a document took out, to where it was taken; to the default location when that one is out of use since.
    /// Holds the items of these lines and of <paramref name="order"/> against <see cref="FollowAsync"/>.
    /// </summary>
    private async Task<IReadOnlyList<LedgerLine>> BackAsync(string type, Guid document, StockOrder? order, CancellationToken ct)
    {
        var db = context.Db;

        // what booked once is undone each way on its own, for what went out and what came back with it are other pieces (E-02): a delivery note always, an order
        // unless it was opened again and booked a second time. Then only the sum counts, for the second booking may have taken back a part of the first.
        var eachWay = type == SalesDocuments.Delivery
            || await db.StockMovement.AsNoTracking().Where(m => m.ReferenceType == type && m.ReferenceId == document).Select(m => m.EventId).Distinct().CountAsync(ct) == 1;
        var booked = await db.StockMovement.AsNoTracking()
            .Where(m => m.ReferenceType == type && m.ReferenceId == document)
            .GroupBy(m => new { m.ItemId, m.LocationId, CameIn = eachWay && m.Quantity > 0m })
            .Select(g => new { g.Key.ItemId, g.Key.LocationId, Quantity = g.Sum(m => m.Quantity) })
            .Where(g => g.Quantity != 0m)
            .ToListAsync(ct);
        await context.Sql.ShareItemsAsync(booked.Select(b => b.ItemId).Concat((order?.Lines ?? []).Select(l => l.ItemId)), ct);
        if (booked.Count == 0)
        {
            return [];
        }

        var home = await context.DefaultLocationAsync(ct);
        var used = booked.Select(b => b.LocationId).Distinct().ToList();
        var sites = await db.Location.AsNoTracking().Where(l => used.Contains(l.Id) && l.IsActive).ToDictionaryAsync(l => l.Id, ct);
        var items = (await context.Items.FindManyAsync([.. booked.Select(b => b.ItemId).Distinct()], ct)).ToDictionary(i => i.AppId);
        return
        [
            .. booked.Where(b => items.ContainsKey(b.ItemId)).OrderBy(b => b.ItemId).ThenBy(b => b.LocationId).ThenBy(b => b.Quantity).Select(b => new LedgerLine(
                items[b.ItemId],
                sites.TryGetValue(b.LocationId, out var site) ? site : home,
                b.Quantity < 0m ? StockMovementKind.Receipt : StockMovementKind.Issue,
                -b.Quantity)),
        ];
    }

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

    /// <summary>
    /// The delivery notes of an order that stand; what a cancelled one took comes back with its own event, whenever that is handled. While sales is off those
    /// the journal knows.
    /// </summary>
    private async Task<IReadOnlyList<Guid>> DeliveriesAsync(StockOrder order, CancellationToken ct)
    {
        if (SalesIsOn)
        {
            return [.. (await documents.ChainAsync(order.Id, ct)).Successors
                .Where(d => d.TypeId == SalesDocuments.Delivery && d.Phase != DocumentPhase.Cancelled).Select(d => d.Id)];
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

    /// <summary>
    /// The lines that take goods out: those the stock counts, from where the order holds them, else from where it took the item last, else from the default
    /// location.
    /// </summary>
    private async Task<IReadOnlyList<LedgerLine>> OutAsync(StockOrder order, IReadOnlyList<StockOrderLine> lines, CancellationToken ct)
    {
        var db = context.Db;
        var items = await CountedAsync(lines, ct);
        var goods = lines.Where(l => items.ContainsKey(l.ItemId) && StockRules.Round(l.Quantity) != 0m).ToList();
        if (goods.Count == 0)
        {
            return [];
        }

        var places = await db.StockReservation.AsNoTracking().Where(r => r.OrderId == order.Id).ToDictionaryAsync(r => r.OrderLineId, r => r.LocationId, ct);
        var last = await LastAsync(order, [.. goods.Where(l => !places.ContainsKey(l.Id)).Select(l => l.ItemId).Distinct()], ct);
        var home = await context.DefaultLocationAsync(ct);
        var used = places.Values.Concat(last.Values).Distinct().ToList();
        var sites = await db.Location.AsNoTracking().Where(l => used.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);

        // a line with less than nothing brings goods back
        return
        [
            .. goods.Select(l => new LedgerLine(
                items[l.ItemId],
                Site(l),
                l.Quantity > 0m ? StockMovementKind.Issue : StockMovementKind.Receipt,
                -StockRules.Round(l.Quantity))),
        ];

        Location Site(StockOrderLine line) =>
            places.TryGetValue(line.Id, out var held) && sites.TryGetValue(held, out var site) ? site
            : last.TryGetValue(line.ItemId, out var before) && sites.TryGetValue(before, out site) && site.IsActive ? site
            : home;
    }

    /// <summary>Where an order took each of these items last: its reservation is gone when several delivery notes wait at the same moment.</summary>
    private async Task<Dictionary<Guid, long>> LastAsync(StockOrder order, IReadOnlyList<Guid> items, CancellationToken ct)
    {
        if (items.Count == 0)
        {
            return [];
        }

        var deliveries = await DeliveriesAsync(order, ct);
        return (await context.Db.StockMovement.AsNoTracking()
                .Where(m => items.Contains(m.ItemId) && m.Kind == StockMovementKind.Issue && m.ReferenceId != null
                            && ((m.ReferenceType == SalesDocuments.Order && m.ReferenceId == order.Id)
                                || (m.ReferenceType == SalesDocuments.Delivery && deliveries.Contains(m.ReferenceId.Value))))
                .OrderBy(m => m.Id).Select(m => new { m.ItemId, m.LocationId }).ToListAsync(ct))
            .GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => g.Last().LocationId);
    }

    private Task<bool> ClaimedAsync(Guid key, CancellationToken ct) => context.Db.StockBooking.AsNoTracking().AnyAsync(b => b.Key == key, ct);

    private static Guid CancelOf(Guid order) => StockBookingService.KeyOf(new StockSource(SalesDocuments.Order, order), BackStep);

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

        var (gone, added) = Holds.Difference(held, wanted);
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

        await Holds.WriteAsync(context, gone, added, ct);
    }

    /// <summary>The items of <paramref name="lines"/> the stock keeps count of; a service, or an item that is gone, holds nothing.</summary>
    private async Task<IReadOnlyDictionary<Guid, ItemRef>> CountedAsync(IReadOnlyList<StockOrderLine> lines, CancellationToken ct) =>
        (await KnownAsync(lines, ct)).Where(i => i.TracksStock).ToDictionary(i => i.AppId);

    private async Task<IReadOnlyList<ItemRef>> KnownAsync(IReadOnlyList<StockOrderLine> lines, CancellationToken ct) =>
        lines.Count == 0 ? [] : await context.Items.FindManyAsync([.. lines.Select(l => l.ItemId).Distinct()], ct);
}

/// <summary>How reservations change, whoever holds them; the locations and the items are locked before.</summary>
internal static class Holds
{
    /// <summary>What <paramref name="held"/> has too much and what <paramref name="wanted"/> has new.</summary>
    public static (List<StockReservation> Gone, List<StockReservation> Added) Difference(IReadOnlyList<StockReservation> held, IReadOnlyList<StockReservation> wanted) =>
        ([.. held.Where(r => wanted.All(w => !Same(r, w)))], [.. wanted.Where(w => held.All(r => !Same(r, w)))]);

    /// <summary>Writes the difference; a level whose reservation changed gets a new revision.</summary>
    public static async Task WriteAsync(StockContext context, IReadOnlyList<StockReservation> gone, IReadOnlyList<StockReservation> added, CancellationToken ct)
    {
        // the old lines go first: a line that changed has the same key as before
        var db = context.Db;
        db.StockReservation.RemoveRange(gone);
        await db.SaveChangesAsync(ct);
        db.StockReservation.AddRange(added);
        await db.SaveChangesAsync(ct);
        foreach (var (item, location) in gone.Concat(added).Select(r => (r.ItemId, r.LocationId)).Distinct().OrderBy(p => p.ItemId).ThenBy(p => p.LocationId))
        {
            await context.Sql.AddAsync(item, location, 0m, ct);
        }
    }

    private static bool Same(StockReservation a, StockReservation b) =>
        a.OrderLineId == b.OrderLineId && a.ItemId == b.ItemId && a.LocationId == b.LocationId && a.Quantity == b.Quantity && a.OrderNumber == b.OrderNumber;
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
/// <see cref="StockModule.OnEnabledAsync"/> asks them. A module that was switched off holds nothing any more (E-08): nobody can end what holds the goods; switched
/// on again it says anew what it holds.
/// </summary>
internal sealed class StockModuleHandler(OrderStock orders, StockContext context, StockBookingService booking) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind != JsonValueKind.Object || envelope.Data.Deserialize<ModuleEventPayload>(BizJson.Options)?.ModuleId is not { } module)
        {
            return;
        }

        if (envelope.Type == ModuleEvents.Enabled)
        {
            if (module == ModuleIds.Sales)
            {
                await orders.RebuildAsync(ct);
            }
        }
        else if (module != ModuleIds.Sales && !context.Modules.IsOn(module, context.Company))
        {
            var prefix = module + ".";
            var holding = await context.Db.StockReservation.AsNoTracking().Where(r => r.ReferenceType.StartsWith(prefix))
                .Select(r => new { r.ReferenceType, r.OrderId }).Distinct().ToListAsync(ct);
            foreach (var record in holding)
            {
                await booking.ReserveAsync(new StockSource(record.ReferenceType, record.OrderId), [], ct);
            }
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
