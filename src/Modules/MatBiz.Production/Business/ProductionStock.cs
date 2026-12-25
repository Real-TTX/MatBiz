using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Production;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Production.Data;
using MatBiz.Production.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Production.Business;

/// <summary>
/// What the orders do to the stock (E-08). It makes the stock what the orders say, however often and in whatever order it is asked to: every output is booked once, its
/// components out and its article in with what they cost, in one booking; every output that was taken back is taken back there once; what open orders still need is held.
/// The two databases have no transaction together: the key of the stock is the id of the output, so a crash between the booking and the note about it books nothing twice.
/// One worker at a time for each order: it holds the row of the order.
/// </summary>
internal sealed class ProductionStock(ProductionScope scope)
{
    private ProductionDbContext Db => scope.Db;

    /// <summary>Lets the stock follow an order, as the system of the company.</summary>
    public async Task SyncAsync(Guid order, CancellationToken ct)
    {
        using var system = scope.Host.RunAs(BizActor.System(scope.Company));
        try
        {
            if (!scope.Booking.Available || !await FreezeCostsAsync(order, ct))
            {
                return;
            }

            await using var tx = await Db.Database.BeginTransactionAsync(ct);
            if (await scope.HoldAsync(order, ct) is not { } held)
            {
                return;
            }

            var source = new StockSource(ProductionNames.OrderRecord, held.AppId, held.Number);
            foreach (var output in held.Outputs.Where(o => o.IsWaiting).OrderBy(o => o.Id))
            {
                if (output.ReversedDate is null)
                {
                    await scope.Booking.BookAsync(source with { Date = output.OutputDate }, KeyOf(output), await LinesAsync(held, output, ct), ct);
                    output.BookedDate = scope.Now;
                }
                else
                {
                    await scope.Booking.ReverseAsync(source with { Date = output.ReversedDate }, KeyOf(output), ct);
                    output.ReversalBookedDate = scope.Now;
                }
            }

            if (Db.ChangeTracker.HasChanges())
            {
                // the order stays as it was for whoever is changing it; clients see that it is booked now
                Db.ShowAnew(held);
                await Db.SaveChangesAsync(ct);
            }

            await scope.Booking.ReserveAsync(source, Needs(held), ct);
            await tx.CommitAsync(ct);
        }
        finally
        {
            Db.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// Every order the stock may not have followed: open ones, and those with something the stock still has to book. While the module was off nobody told it, and the settings,
    /// the default location or an article may be another one than before.
    /// </summary>
    public async Task CatchUpAsync(CancellationToken ct)
    {
        List<Guid> orders;
        using (scope.Host.RunAs(BizActor.System(scope.Company)))
        {
            orders = await Db.ProductionOrder.AsNoTracking()
                .Where(o => o.Status == ProductionStatus.Planned || o.Status == ProductionStatus.Started
                            || o.Outputs.Any(p => p.BooksStock && ((p.ReversedDate == null && p.BookedDate == null) || (p.ReversedDate != null && p.ReversalBookedDate == null))))
                .OrderBy(o => o.Id).Select(o => o.AppId).ToListAsync(ct);
        }

        foreach (var order in orders)
        {
            await SyncAsync(order, ct);
        }
    }

    private static string KeyOf(ProductionOutput output) => "output:" + output.AppId.ToString("N");

    /// <summary>
    /// Writes down what a piece of every output costs before the first try to book it, in a transaction of its own: a second try after a crash books the same cost, whatever
    /// the average became in the meantime. The components leave at the average, so that is what they cost.
    /// </summary>
    /// <returns>Whether there is such an order.</returns>
    private async Task<bool> FreezeCostsAsync(Guid order, CancellationToken ct)
    {
        await using var tx = await Db.Database.BeginTransactionAsync(ct);
        if (await scope.HoldAsync(order, ct) is not { } held)
        {
            return false;
        }

        var waiting = held.Outputs.Where(o => o is { IsWaiting: true, ReversedDate: null, UnitCost: null }).ToList();
        if (waiting.Count > 0)
        {
            var taken = waiting.SelectMany(o => o.Consumed).Select(c => c.OrderComponent!.ComponentId).ToList();
            var (levels, items) = (await scope.LevelsAsync(taken, ct), await scope.ItemsAsync(taken, ct));
            foreach (var output in waiting)
            {
                output.UnitCost = BomRules.UnitCost(output.Consumed.Select(c => (c.Quantity, ProductionScope.CostOf(c.OrderComponent!.ComponentId, levels, items))), output.Quantity);
            }

            await Db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>The lines of a booking; an article that is gone, or that the stock keeps no count of, is left out.</summary>
    private async Task<IReadOnlyList<StockBookingLine>> LinesAsync(ProductionOrder order, ProductionOutput output, CancellationToken ct)
    {
        var items = await scope.ItemsAsync(output.Consumed.Select(c => c.OrderComponent!.ComponentId).Append(order.ItemId), ct);
        return
        [
            .. output.Consumed.OrderBy(c => c.OrderComponent!.Position).Where(c => items.ContainsKey(c.OrderComponent!.ComponentId))
                .Select(c => new StockBookingLine(c.OrderComponent!.ComponentId, -c.Quantity, Extensions: ProductionScope.Read(c.Extensions))),
            .. items.ContainsKey(order.ItemId) ? [new StockBookingLine(order.ItemId, output.Quantity, output.UnitCost, ProductionScope.Read(output.Extensions))] : Array.Empty<StockBookingLine>(),
        ];
    }

    /// <summary>What an open order still needs of each component.</summary>
    private List<StockHoldLine> Needs(ProductionOrder order) => !order.IsOpen || !scope.BooksStock
        ? []
        :
        [
            .. order.Components.Select(c => new StockHoldLine(
                c.AppId,
                c.ComponentId,
                Math.Max(0m, c.ActualQuantity - order.Outputs.Where(o => o.ReversedDate is null).SelectMany(o => o.Consumed).Where(t => t.OrderComponentId == c.Id).Sum(t => t.Quantity)))),
        ];
}

/// <summary>
/// The module's own events (E-08), as the system of their company: whatever happened to an order, the stock follows it. They say only which order; delivered twice, late or in
/// another order they change nothing more. When the stock refuses, the outbox delivers again.
/// </summary>
internal sealed class ProductionStockHandler(ProductionStock stock) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind == JsonValueKind.Object && envelope.Data.Deserialize<ProductionOrderEvent>(BizJson.Options) is { } order)
        {
            await stock.SyncAsync(order.Id, ct);
        }
    }
}

/// <summary>Once an hour every open order again (E-08): the settings, the default location or whether the stock counts a component may have changed since.</summary>
internal sealed class ProductionJob(ProductionStock stock) : IModuleJob
{
    public static readonly TimeSpan Every = TimeSpan.FromHours(1);

    public Task RunAsync(CancellationToken ct) => stock.CatchUpAsync(ct);
}
