using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Service;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Service;
using MatBiz.Domain.Stock;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Service.Data;
using MatBiz.Service.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Service.Business;

/// <summary>
/// What service orders do to the stock (E-09). It makes the stock what the orders say, however often and in whatever order it is asked to: the material of an open order is held,
/// that of a done one leaves once, and comes back once when the order is taken up again. The two databases have no transaction together: the key of a booking is the id of the
/// completion, so a crash between the booking and the note about it books nothing twice. What was used while the module stock was off is never booked later.
/// </summary>
internal sealed class ServiceStock(ServiceScope scope, ILogger<ServiceStock> logger)
{
    private ServiceDbContext Db => scope.Db;

    /// <summary>Lets the stock follow an order at once; when it cannot, the event of the change tries again.</summary>
    public async Task TrySyncAsync(Guid order, CancellationToken ct)
    {
        try
        {
            await SyncAsync(order, ct);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The stock could not follow the service order {Order} at once; it is tried again.", order);
        }
    }

    /// <summary>Lets the stock follow an order, as the system of the company; also one that is deleted.</summary>
    public async Task SyncAsync(Guid order, CancellationToken ct)
    {
        if (!scope.Stock.Available || scope.Actor.CompanyId is not { } company)
        {
            return;
        }

        using var system = scope.Host.RunAs(BizActor.System(company));
        Db.ChangeTracker.Clear();
        try
        {
            await using var tx = await Db.Database.BeginTransactionAsync(ct);

            // one worker at a time for each order
            var held = await Db.ServiceOrder.FirstOrDefaultAsync(o => o.AppId == order, ct) is { } found && await Db.LockAsync(found, ct) ? found : null;
            var material = held is null ? [] : await Db.ServiceOrderItem.AsNoTracking().Where(i => i.OrderId == held.Id && i.ItemId != null).OrderBy(i => i.Id).ToListAsync(ct);
            var completions = await Db.OrderCompletion.Where(c => c.OrderAppId == order).OrderBy(c => c.Id).ToListAsync(ct);
            var source = new StockSource(ServiceNames.OrderRecord, order, held?.Number ?? (completions.Count > 0 ? completions[^1].OrderNumber : null));

            // what the order holds changes with the booking: goods that leave are never counted as gone and still held
            foreach (var completion in completions.Where(c => c.IsWaiting).ToList())
            {
                if (completion.ReopenedDate is null)
                {
                    completion.BookedDate = scope.Now;
                    await scope.Stock.BookAsync(source with { Date = completion.DoneDate, Holds = Needs() }, KeyOf(completion), await LinesAsync(material, ct), ct);
                }
                else
                {
                    completion.ReversalBookedDate = scope.Now;
                    await scope.Stock.ReverseAsync(source with { Date = completion.ReopenedDate, Holds = Needs() }, KeyOf(completion), ct);
                }
            }

            await Db.SaveChangesAsync(ct);
            await scope.Stock.ReserveAsync(source, Needs(), ct);
            await tx.CommitAsync(ct);

            // held is what an open order has on it, and what a done one took that did not leave yet
            List<StockHoldLine> Needs() => held is not null && (ServiceRules.IsOpen(held.Status) || completions.Any(c => c.IsWaiting && c.ReopenedDate is null))
                ? [.. material.Select(i => new StockHoldLine(i.AppId, i.ItemId!.Value, Math.Clamp(i.Quantity, 0m, StockRules.MaxQuantity)))]
                : [];
        }
        finally
        {
            Db.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// Every order the stock may not have followed: open ones with material, those with something it still has to book, and those it still holds goods for although they are done, given up
    /// or gone. While a module was off nobody told it. One that fails is tried again the next time and stops none of the others.
    /// </summary>
    public async Task CatchUpAsync(CancellationToken ct)
    {
        if (!scope.Stock.Available || scope.Actor.CompanyId is null)
        {
            return;
        }

        var open = await ServiceScope.Open(Db.ServiceOrder.AsNoTracking()).Where(o => Db.ServiceOrderItem.Any(i => i.OrderId == o.Id && i.ItemId != null)).OrderBy(o => o.Id).Select(o => o.AppId).ToListAsync(ct);
        var waiting = await Db.OrderCompletion.AsNoTracking()
            .Where(c => c.BooksStock && ((c.ReopenedDate == null && c.BookedDate == null) || (c.ReopenedDate != null && c.ReversalBookedDate == null))).OrderBy(c => c.Id).Select(c => c.OrderAppId).ToListAsync(ct);
        var holding = await scope.Levels.HoldersAsync(ServiceNames.OrderRecord, ct);
        foreach (var order in waiting.Concat(open).Concat(holding).Distinct())
        {
            try
            {
                await SyncAsync(order, ct);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "The stock could not follow the service order {Order}; it is tried again in an hour.", order);
            }
        }
    }

    private static string KeyOf(OrderCompletion completion) => "done:" + completion.AppId.ToString("N");

    /// <summary>The lines of a booking; an article that is gone is left out, one the stock keeps no count of is left out by the stock. Every one leaves with what it costs now, so it comes back with that.</summary>
    private async Task<List<StockBookingLine>> LinesAsync(List<ServiceOrderItem> material, CancellationToken ct)
    {
        var ids = material.Select(i => i.ItemId!.Value).Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var known = (await scope.Items.FindManyAsync(ids, ct)).ToDictionary(i => i.AppId);
        var levels = (await scope.Levels.LevelsAsync(ids, ct)).ToDictionary(l => l.ItemId);
        return
        [
            .. material.Where(i => known.ContainsKey(i.ItemId!.Value))
                .Select(i => new StockBookingLine(i.ItemId!.Value, -i.Quantity, levels.TryGetValue(i.ItemId.Value, out var level) ? level.AverageCost : known[i.ItemId.Value].PurchasePrice)),
        ];
    }
}

/// <summary>
/// The module's own events and the module stock that is switched on again (E-09), as the system of their company. An event says only which order; delivered twice, late or in another
/// order it changes nothing more. When the stock refuses, the outbox delivers again.
/// </summary>
internal sealed class ServiceStockHandler(ServiceStock stock) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Type == ModuleEvents.Enabled)
        {
            await stock.CatchUpAsync(ct);
        }
        else if (envelope.Data.ValueKind == JsonValueKind.Object && envelope.Data.Deserialize<ServiceOrderEvent>(BizJson.Options) is { } order)
        {
            await stock.SyncAsync(order.Id, ct);
        }
    }
}

/// <summary>Once an hour (E-09): due maintenances are planned when the company wants that, and the stock follows what it could not follow before.</summary>
internal sealed class ServiceJob(AssetService assets, ServiceStock stock) : IModuleJob
{
    public static readonly TimeSpan Every = TimeSpan.FromHours(1);

    public async Task RunAsync(CancellationToken ct)
    {
        await assets.PlanDueAsync(ct);
        await stock.CatchUpAsync(ct);
    }
}
