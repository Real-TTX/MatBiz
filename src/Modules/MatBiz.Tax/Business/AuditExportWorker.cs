using System.Threading.Channels;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Tax.Data;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tax.Business;

/// <summary>Tells <see cref="AuditExportWorker"/> that a company waits for an export.</summary>
internal sealed class AuditExportSignal
{
    private readonly Channel<long> _companies = Channel.CreateBounded<long>(new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>What is dropped comes again with <see cref="AuditExportJob"/>.</summary>
    public void Raise(long company) => _companies.Writer.TryWrite(company);

    public IAsyncEnumerable<long> ReadAsync(CancellationToken ct) => _companies.Reader.ReadAllAsync(ct);
}

/// <summary>
/// Writes the exports for auditors, one after the other (S-03). It has a loop of its own, for an export can take many minutes and the jobs of the modules, which run one after the other, would wait for it.
/// </summary>
internal sealed class AuditExportWorker(IServiceScopeFactory scopes, AuditExportSignal signal, ILogger<AuditExportWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (AuditArchive.Sweep(Path.GetTempPath()) is > 0 and var left)
            {
                logger.LogInformation("{Count} temporary files of an interrupted export were deleted", left);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The temporary files of interrupted exports could not be deleted");
        }

        await foreach (var company in signal.ReadAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(company)))
                {
                    await scope.ServiceProvider.GetRequiredService<AuditExportRunner>().RunOpenAsync(stoppingToken);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "The exports for an auditor could not be written in company {Company}", company);
            }
        }
    }
}

/// <summary>Finds the exports nobody writes: those that wait since a restart, and those whose run is gone.</summary>
internal sealed class AuditExportJob(TaxDbContext db, IBizHost host, AuditExportSignal signal) : IModuleJob
{
    /// <summary>How often it looks.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    public async Task RunAsync(CancellationToken ct)
    {
        if (await AuditExportRunner.Open(db, host.Clock.GetUtcNow().UtcDateTime).AnyAsync(ct))
        {
            signal.Raise(host.Actor.CompanyId!.Value);
        }
    }
}

/// <summary>Takes an export, has it written and keeps the file, or notes that it failed.</summary>
internal sealed class AuditExportRunner(TaxScope scope, AuditExportWriter writer, ILogger<AuditExportRunner> logger)
{
    /// <summary>After this time without a sign of life a run is gone: the server was restarted.</summary>
    public static readonly TimeSpan Gone = TimeSpan.FromMinutes(10);

    /// <summary>How often an export is begun before it has failed.</summary>
    public const int MostAttempts = 3;

    /// <summary>The exports somebody has to write.</summary>
    internal static IQueryable<AuditExport> Open(TaxDbContext db, DateTime now)
    {
        var gone = now - Gone;
        return db.AuditExport.Where(e => e.State == AuditExportState.Waiting || (e.State == AuditExportState.Running && (e.AliveAt == null || e.AliveAt < gone)));
    }

    /// <summary>Writes every export of the company that is open; returns how many are done.</summary>
    public async Task<int> RunOpenAsync(CancellationToken ct)
    {
        var done = 0;
        while (await TakeAsync(ct) is { } row)
        {
            done += await RunAsync(row, ct) ? 1 : 0;
        }

        return done;
    }

    /// <summary>Takes the oldest open export for this run; null for none. Of two who try at once one gets it.</summary>
    internal async Task<AuditExport?> TakeAsync(CancellationToken ct)
    {
        while (await Open(scope.Db, scope.Now).AsNoTracking().OrderBy(e => e.Id).FirstOrDefaultAsync(ct) is { } row)
        {
            var (run, now) = (Guid.NewGuid(), scope.Now);
            if (row.Attempts >= MostAttempts)
            {
                await FailAsync(row.Id, row.RunId, ct);
                continue;
            }

            var taken = await Open(scope.Db, now).Where(e => e.Id == row.Id && e.RunId == row.RunId && e.Attempts == row.Attempts)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.State, AuditExportState.Running).SetProperty(e => e.RunId, run).SetProperty(e => e.AliveAt, now).SetProperty(e => e.Attempts, row.Attempts + 1), ct);
            if (taken == 1)
            {
                row.RunId = run;
                row.Attempts++;
                return row;
            }
        }

        return null;
    }

    /// <summary>Writes one export; false when it failed, or when another run has taken it over.</summary>
    internal async Task<bool> RunAsync(AuditExport row, CancellationToken ct)
    {
        try
        {
            using (scope.AsMatBiz(row.Language))
            {
                return await writer.WriteAsync(row, ct);
            }
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // the server stops: the next one begins again, and that was no failure
            await Mine(row).ExecuteUpdateAsync(
                s => s.SetProperty(e => e.State, AuditExportState.Waiting).SetProperty(e => e.RunId, (Guid?)null).SetProperty(e => e.Attempts, row.Attempts - 1), CancellationToken.None);
            throw;
        }
        catch (Exception error)
        {
            logger.LogError(error, "The export {Export} for an auditor failed (attempt {Attempt})", row.AppId, row.Attempts);
            scope.Db.ChangeTracker.Clear();
            if (row.Attempts >= MostAttempts)
            {
                await FailAsync(row.Id, row.RunId, ct);
            }
            else
            {
                await Mine(row).ExecuteUpdateAsync(s => s.SetProperty(e => e.State, AuditExportState.Waiting).SetProperty(e => e.RunId, (Guid?)null), ct);
            }

            return false;
        }
    }

    /// <summary>The row while this run has it.</summary>
    private IQueryable<AuditExport> Mine(AuditExport row) => scope.Db.AuditExport.Where(e => e.Id == row.Id && e.RunId == row.RunId && e.State == AuditExportState.Running);

    private Task FailAsync(long id, Guid? run, CancellationToken ct)
    {
        var now = scope.Now;
        return scope.Db.AuditExport.Where(e => e.Id == id && e.RunId == run && (e.State == AuditExportState.Running || e.State == AuditExportState.Waiting))
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.State, AuditExportState.Failed).SetProperty(e => e.FinishedAt, now), ct);
    }
}
