using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rental;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Rental.Data;
using MatBiz.Rental.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Rental.Business;

/// <summary>
/// What renting out does to the stock (E-12): what is handed out leaves, what comes back comes in, what is missing stays out. The two databases have no transaction together: the key of a
/// booking is the way and the id of the line, so a crash between the booking and the note about it books nothing twice. What was handed out while the module stock was off is never booked
/// later.
/// </summary>
internal sealed class RentalStock(RentalScope scope, ILogger<RentalStock> logger)
{
    private RentalDbContext Db => scope.Db;

    /// <summary>Lets the stock follow a contract at once; when it cannot, the event of the change tries again.</summary>
    public async Task TrySyncAsync(Guid contract, CancellationToken ct)
    {
        try
        {
            await SyncAsync(contract, ct);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The stock could not follow the rental contract {Contract} at once; it is tried again.", contract);
        }
    }

    /// <summary>The lines the stock still has something to do for.</summary>
    private static IQueryable<RentalLine> Waiting(IQueryable<RentalLine> lines) =>
        lines.Where(l => l.StockItemId != null && ((l.HandedOutOn != null && l.StockOutDate == null) || (l.ReturnedOn != null && l.StockInDate == null)));

    /// <summary>Lets the stock follow a contract, as the system of the company.</summary>
    public async Task SyncAsync(Guid contract, CancellationToken ct)
    {
        if (!scope.Stock.Available || scope.Actor.CompanyId is not { } company || !await Waiting(Db.RentalLine).AnyAsync(l => l.Contract!.AppId == contract, ct))
        {
            return;
        }

        using var system = scope.Host.RunAs(BizActor.System(company));
        Db.ChangeTracker.Clear();
        try
        {
            await using var transaction = await Db.Database.BeginTransactionAsync(ct);

            // one worker at a time for each contract
            var held = await RentalScope.HoldAsync(Db, contract, ct);
            var source = new StockSource(RentalNames.ContractRecord, held.AppId, held.Number);
            foreach (var line in await Waiting(Db.RentalLine).Where(l => l.ContractId == held.Id).OrderBy(l => l.Id).ToListAsync(ct))
            {
                line.Contract = held;
                if (line.StockOutDate is null)
                {
                    await scope.Stock.BookAsync(source with { Date = line.HandedOutOn }, "out:" + line.AppId.ToString("N"), [new StockBookingLine(line.StockItemId!.Value, -line.Quantity)], ct);
                    line.StockOutDate = scope.Now;
                }

                if (line.ReturnedOn is { } day && line.StockInDate is null)
                {
                    var back = line.Quantity - (line.ReturnState == RentalReturnState.Missing ? line.AffectedQuantity : 0);
                    if (back > 0)
                    {
                        await scope.Stock.BookAsync(source with { Date = day }, "in:" + line.AppId.ToString("N"), [new StockBookingLine(line.StockItemId!.Value, back)], ct);
                    }

                    line.StockInDate = scope.Now;
                }
            }

            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        finally
        {
            Db.ChangeTracker.Clear();
        }
    }

    /// <summary>Every contract the stock may not have followed. One that fails is tried again the next time and stops none of the others.</summary>
    public async Task CatchUpAsync(CancellationToken ct)
    {
        if (!scope.Stock.Available || scope.Actor.CompanyId is null)
        {
            return;
        }

        foreach (var contract in await Waiting(Db.RentalLine.AsNoTracking()).Select(l => l.Contract!.AppId).Distinct().ToListAsync(ct))
        {
            await TrySyncAsync(contract, ct);
        }
    }
}

/// <summary>
/// The module's own events and the module stock that is switched on again (E-12), as the system of their company. An event says only which contract; delivered twice, late or in another
/// order it changes nothing more. When the stock refuses, the outbox delivers again.
/// </summary>
internal sealed class RentalStockHandler(RentalStock stock) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Type == ModuleEvents.Enabled)
        {
            await stock.CatchUpAsync(ct);
        }
        else if (envelope.Data.ValueKind == JsonValueKind.Object && envelope.Data.Deserialize<RentalContractEvent>(BizJson.Options) is { } contract)
        {
            await stock.SyncAsync(contract.Id, ct);
        }
    }
}

/// <summary>Once an hour (E-12): the stock follows what it could not follow before.</summary>
internal sealed class RentalJob(RentalStock stock) : IModuleJob
{
    public static readonly TimeSpan Every = TimeSpan.FromHours(1);

    public Task RunAsync(CancellationToken ct) => stock.CatchUpAsync(ct);
}
