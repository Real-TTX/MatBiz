using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Stock;
using MatBiz.Kernel.Events;
using MatBiz.Stock.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Stock.Business;

/// <summary>
/// What goods receipts of purchasing do to the stock (W-03): one that is booked brings its goods in at what they cost, one that is taken back takes out what
/// the journal says it brought. Once for each goods receipt, whatever comes twice or in the wrong order: one that was taken back first brings nothing. The
/// journal names the order. Locks as everywhere (<c>StockSql</c>): the order, the step, the items, the locations, the rows.
/// </summary>
internal sealed class GoodsStock(StockContext context)
{
    private const string InStep = "receive";

    private const string BackStep = "reverse";

    private readonly StockLedger _ledger = new(context);

    /// <summary>Brings the goods of a receipt in, to its location or the default one.</summary>
    public async Task ReceiveAsync(GoodsReceivedEvent goods, CancellationToken ct)
    {
        var db = context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await context.Sql.LockOrderAsync(goods.OrderId, ct);
        var key = StepOf(goods.ReceiptId, InStep);
        if (!await context.Sql.ClaimAsync(key, ct))
        {
            return;
        }

        var takenBack = await db.StockBooking.AsNoTracking().AnyAsync(b => b.Key == StepOf(goods.ReceiptId, BackStep), ct);
        var lines = goods.Lines.Where(l => l.ItemId is not null && StockRules.Round(l.Quantity) != 0m).ToList();
        if (!takenBack && lines.Count > 0 && context.Settings.GetBool(StockModule.BookPurchasing))
        {
            await context.Sql.ShareItemsAsync(lines.Select(l => l.ItemId!.Value), ct);
            var items = (await context.Items.FindManyAsync([.. lines.Select(l => l.ItemId!.Value).Distinct()], ct)).Where(i => i.TracksStock).ToDictionary(i => i.AppId);
            var place = await db.Location.AsNoTracking().FirstOrDefaultAsync(l => l.AppId == goods.LocationId && l.IsActive, ct) ?? await context.DefaultLocationAsync(ct);
            await _ledger.BookAsync(
                Source(goods.ReceiptDate, goods.OrderId, goods.OrderNumber, key),
                [
                    .. lines.Where(l => items.ContainsKey(l.ItemId!.Value)).Select(l => new LedgerLine(items[l.ItemId!.Value], place, StockMovementKind.Receipt, StockRules.Round(l.Quantity))
                    {
                        UnitCost = l.UnitCost, Note = goods.ReceiptNumber,
                    }),
                ],
                ct);
        }

        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Takes out what the journal says a goods receipt brought, from where it brought it, and its cost out of the average; to do so may take a location below
    /// zero, for the goods are gone.
    /// </summary>
    public async Task ReverseAsync(GoodsReversedEvent goods, CancellationToken ct)
    {
        var db = context.Db;
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await context.Sql.LockOrderAsync(goods.OrderId, ct);
        var key = StepOf(goods.ReceiptId, BackStep);
        if (!await context.Sql.ClaimAsync(key, ct))
        {
            return;
        }

        var brought = StepOf(goods.ReceiptId, InStep);
        var booked = await db.StockMovement.AsNoTracking().Where(m => m.EventId == brought).OrderBy(m => m.LineNo)
            .Select(m => new { m.ItemId, m.LocationId, m.Quantity, m.UnitCost }).ToListAsync(ct);
        if (booked.Count > 0)
        {
            await context.Sql.ShareItemsAsync(booked.Select(b => b.ItemId), ct);
            var items = (await context.Items.FindManyAsync([.. booked.Select(b => b.ItemId).Distinct()], ct)).ToDictionary(i => i.AppId);
            var used = booked.Select(b => b.LocationId).Distinct().ToList();
            var sites = await db.Location.AsNoTracking().Where(l => used.Contains(l.Id) && l.IsActive).ToDictionaryAsync(l => l.Id, ct);
            var home = await context.DefaultLocationAsync(ct);
            await _ledger.BookAsync(
                Source(await context.TodayAsync(ct), goods.OrderId, goods.OrderNumber, key),
                [
                    .. booked.Where(b => items.ContainsKey(b.ItemId)).Select(b => new LedgerLine(
                        items[b.ItemId], sites.TryGetValue(b.LocationId, out var site) ? site : home, StockMovementKind.Issue, -b.Quantity)
                    {
                        CostBack = b.UnitCost, Note = goods.ReceiptNumber,
                    }),
                ],
                ct);
        }

        await tx.CommitAsync(ct);
    }

    /// <summary>The ids of the bookings of a goods receipt: what brought its goods in, and what took them back.</summary>
    internal static IReadOnlyList<Guid> StepsOf(Guid receipt) => [StepOf(receipt, InStep), StepOf(receipt, BackStep)];

    private static LedgerSource Source(DateOnly day, Guid order, string? number, Guid key) => new(day, PurchasingDocuments.Order, order, number, key) { AllowNegative = true };

    private static Guid StepOf(Guid receipt, string step) => StockBookingService.KeyOf(new StockSource(PurchasingDocuments.Receipt, receipt), step);
}

/// <summary>The events of goods receipts (W-03), as the system of their company. Delivered at least once and not always in order.</summary>
internal sealed class GoodsReceiptHandler(GoodsStock goods) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (envelope.Type == PurchasingEvents.GoodsReceived && envelope.Data.Deserialize<GoodsReceivedEvent>(BizJson.Options) is { } received)
        {
            await goods.ReceiveAsync(received, ct);
        }
        else if (envelope.Type == PurchasingEvents.GoodsReversed && envelope.Data.Deserialize<GoodsReversedEvent>(BizJson.Options) is { } reversed)
        {
            await goods.ReverseAsync(reversed, ct);
        }
    }
}
