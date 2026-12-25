using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Production;
using MatBiz.Domain.Stock;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Production.Data;
using MatBiz.Production.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Production.Business;

/// <summary>
/// What the orders do to the stock (E-08). It makes the stock what the orders say, however often and in whatever order it is asked to: every output is booked once, its
/// components out and its article in with what they cost, in one booking; every output that was taken back is taken back there once; what open orders still need is held.
/// The two databases have no transaction together: the key of the stock is the id of the output, so a crash between the booking and the note about it books nothing twice.
/// One worker at a time for each order: it holds the row of the order.
/// </summary>
internal sealed class ProductionStock(ProductionScope scope, ILogger<ProductionStock> logger)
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
            await scope.OneReportAsync(ct);
            if (await scope.HoldAsync(order, ct) is not { } held)
            {
                return;
            }

            // what the order holds changes with the booking: goods that leave are never counted as gone and still held
            var source = new StockSource(ProductionNames.OrderRecord, held.AppId, held.Number);
            foreach (var output in held.Outputs.Where(o => o.IsWaiting).OrderBy(o => o.Id).ToList())
            {
                if (output.ReversedDate is null)
                {
                    if (await LinesAsync(held, output, ct) is { } lines)
                    {
                        output.BookedDate = scope.Now;
                        await scope.Booking.BookAsync(source with { Date = output.OutputDate, Holds = Needs(held) }, KeyOf(output), lines, ct);
                    }
                }
                else
                {
                    output.ReversalBookedDate = scope.Now;
                    await scope.Booking.ReverseAsync(source with { Date = output.ReversedDate, Holds = Needs(held) }, KeyOf(output), ct);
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
    /// the default location or an article may be another one than before. One that fails is tried again the next time and stops none of the others.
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
            try
            {
                await SyncAsync(order, ct);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "The stock could not follow the production order {Order}; it is tried again in an hour.", order);
            }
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
                // what was used up without a piece costs what it costs, all of it
                output.UnitCost = BomRules.UnitCost(
                    output.Consumed.Select(c => (c.Quantity, ProductionScope.CostOf(c.OrderComponent!.ComponentId, levels, items))), output.Quantity == 0m ? 1m : output.Quantity);
            }

            await Db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>
    /// The lines of a booking; a component that is gone, or that the stock keeps no count of, is left out. Every component leaves with what it costs now, so it comes back
    /// with that. Null when the article that was made cannot come in any more: components never leave alone, the report waits until it is taken back.
    /// </summary>
    private async Task<IReadOnlyList<StockBookingLine>?> LinesAsync(ProductionOrder order, ProductionOutput output, CancellationToken ct)
    {
        var parts = output.Consumed.Select(c => c.OrderComponent!.ComponentId).ToList();
        var items = await scope.ItemsAsync(parts.Append(order.ItemId), ct);
        if (output.Quantity > 0m && items.GetValueOrDefault(order.ItemId) is not { TracksStock: true })
        {
            logger.LogWarning("The stock keeps no count of what the production order {Order} made; the report waits.", order.AppId);
            return null;
        }

        var levels = await scope.LevelsAsync(parts, ct);
        return
        [
            .. output.Consumed.OrderBy(c => c.OrderComponent!.Position).Where(c => items.ContainsKey(c.OrderComponent!.ComponentId))
                .Select(c => new StockBookingLine(
                    c.OrderComponent!.ComponentId, -c.Quantity, ProductionScope.CostOf(c.OrderComponent.ComponentId, levels, items), ProductionScope.Read(c.Extensions))),
            .. output.Quantity > 0m ? [new StockBookingLine(order.ItemId, output.Quantity, output.UnitCost, ProductionScope.Read(output.Extensions))] : Array.Empty<StockBookingLine>(),
        ];
    }

    /// <summary>
    /// What an order holds of each component: what it still needs while it is open, and what a report took that the stock did not book yet. What comes back is not there
    /// before its booking, so it is held with that.
    /// </summary>
    private List<StockHoldLine> Needs(ProductionOrder order)
    {
        return !scope.BooksStock ? [] : [.. order.Components.Select(c => new StockHoldLine(c.AppId, c.ComponentId, Math.Clamp(Of(c), 0m, StockRules.MaxQuantity)))];

        decimal Of(OrderComponent c)
        {
            var needed = order.IsOpen ? Math.Max(0m, c.ActualQuantity - Taken(c, o => o.ReversedDate is null)) : 0m;
            var returning = Taken(c, o => o is { IsWaiting: true, ReversedDate: not null, BookedDate: not null });
            return Math.Max(0m, needed - returning) + Taken(c, o => o is { IsWaiting: true, ReversedDate: null });
        }

        decimal Taken(OrderComponent c, Func<ProductionOutput, bool> which) =>
            order.Outputs.Where(which).SelectMany(o => o.Consumed).Where(t => t.OrderComponentId == c.Id).Sum(t => t.Quantity);
    }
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
