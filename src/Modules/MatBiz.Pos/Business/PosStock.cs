using MatBiz.Contracts;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Documents;
using MatBiz.Pos.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Pos.Business;

/// <summary>
/// Books the goods of the sales in the stock. A sale only notes that its goods wait (<see cref="GoodsState.Pending"/>), in its own transaction; the booking follows after it, and again
/// whenever somebody asks, until it stands. The stock books one key once, so asking twice does no harm.
/// </summary>
internal sealed partial class PosStock(PosScope scope, ILogger<PosStock> logger)
{
    /// <summary>The key of the one booking of a sale.</summary>
    private const string Key = "goods";

    /// <summary>How many sales one round takes.</summary>
    private const int Round = 200;

    /// <summary>Books what waits: of <paramref name="only"/>, of the sales with one of <paramref name="items"/>, or all.</summary>
    /// <returns>Whether nothing of it waits any more.</returns>
    public async Task<bool> CatchUpAsync(Guid? only = null, IReadOnlyCollection<Guid>? items = null, CancellationToken ct = default)
    {
        var booking = scope.Service<IStockBooking>();
        if (scope.Actor.CompanyId is null || !booking.Available)
        {
            return false;
        }

        var waiting = scope.Db.Sale.AsNoTracking().Where(s => s.Goods == GoodsState.Pending);
        if (only is { } id)
        {
            // what a cancellation gives back has to be gone first
            waiting = waiting.Where(s => s.AppId == id || scope.Db.Sale.Any(c => c.AppId == id && c.OriginalId == s.Id));
        }
        else if (items is { } wanted)
        {
            var ids = wanted.ToArray();
            waiting = waiting.Where(s => s.TrackedItems.Any(t => ids.Contains(t)));
        }

        var all = true;
        foreach (var sale in await waiting.OrderBy(s => s.Id).Take(Round).ToListAsync(ct))
        {
            try
            {
                await BookAsync(booking, sale, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // it stays on the list: the job asks again
                LogFailed(logger, ex, sale.AppId);
                scope.Db.ChangeTracker.Clear();
                all = false;
            }
        }

        return all;
    }

    /// <summary>
    /// Where goods leave from or come back to: <paramref name="wanted"/> (where they left from), else the location of the till, else the default one; a location that is out of use
    /// takes nothing any more. By its id, so that a cancellation brings them back there. While the stock is off it cannot be asked, then the first one named holds.
    /// </summary>
    public async Task<Guid?> LocationAsync(Guid? wanted, Guid? till, CancellationToken ct)
    {
        var stock = scope.Service<IStockReader>();
        if (!stock.Available)
        {
            return wanted ?? till;
        }

        var locations = (await stock.LocationsAsync(ct)).Where(l => l.IsActive).ToList();
        return (locations.Find(l => l.Id == wanted) ?? locations.Find(l => l.Id == till) ?? locations.Find(l => l.IsDefault))?.Id;
    }

    private async Task BookAsync(IStockBooking booking, Sale sale, CancellationToken ct)
    {
        // whoever sells lets goods go, also without the right to read receipts
        using var receipts = scope.WithReceipts();
        if (await scope.Service<IDocuments>().GetAsync(sale.AppId, ct) is not { } receipt)
        {
            throw new InvalidOperationException($"The sale {sale.AppId} has no receipt.");
        }

        var lines = receipt.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.ItemId is not null && l.Quantity != 0m).ToList();
        var counted = (await scope.ItemsAsync(lines.Select(l => l.ItemId!.Value), ct)).Values.Where(i => i.TracksStock).Select(i => i.AppId).ToHashSet();
        var moves = lines.Where(l => counted.Contains(l.ItemId!.Value)).Select(l => new StockBookingLine(l.ItemId!.Value, -l.Quantity, null, l.Extensions.Count == 0 ? null : l.Extensions)).ToList();
        if (moves.Count > 0)
        {
            var source = new StockSource(PosNames.Receipt, sale.AppId, sale.Number) { Date = receipt.DocumentDate, LocationId = sale.LocationAppId };
            try
            {
                await booking.BookAsync(source, Key, moves, ct);
            }
            catch (BizException ex) when (ex.Code is "unknown_location" or "location_inactive" && source.LocationId is not null)
            {
                // the location was closed since: the one of the till now, else the default one
                var till = await scope.Db.Register.AsNoTracking().Where(r => r.Id == sale.RegisterId).Select(r => r.LocationAppId).FirstOrDefaultAsync(ct);
                await booking.BookAsync(source with { LocationId = await LocationAsync(null, till, ct) }, Key, moves, ct);
            }
        }

        await MarkAsync(sale.Id, ct);
    }

    /// <summary>Notes that the goods are booked; whoever was faster noted the same.</summary>
    private async Task MarkAsync(long id, CancellationToken ct)
    {
        try
        {
            if (await scope.Db.Sale.FirstOrDefaultAsync(s => s.Id == id, ct) is { Goods: GoodsState.Pending } row)
            {
                row.Goods = GoodsState.Booked;
                await scope.Db.SaveChangesAsync(ct);
            }
        }
        catch (Exception ex) when (ex is BizConflictException or DbUpdateConcurrencyException)
        {
            scope.Db.ChangeTracker.Clear();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The goods of the sale {Sale} could not be booked, the next round tries again.")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid sale);
}

/// <summary>Books goods that still wait (a stock that was switched off, a restart in between).</summary>
internal sealed class PosStockJob(PosStock stock) : Kernel.Modules.IModuleJob
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(5);

    public async Task RunAsync(CancellationToken ct) => await stock.CatchUpAsync(ct: ct);
}
