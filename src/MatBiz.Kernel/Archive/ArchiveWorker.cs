using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Archive;

/// <summary>
/// The work with MatPaper in the background (C-07): every minute the due files of every company go there (<see cref="ArchiveService.RunDueAsync"/>) and the marked receipts are
/// fetched when the time a company chose has passed (<see cref="PaperReceiptService.PullIfDueAsync"/>), company by company as the system of that company.
/// </summary>
public sealed class ArchiveWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ArchiveWorker> logger) : BackgroundService
{
    /// <summary>How many files a pass sends per company: a MatPaper that is slow holds up nobody for long.</summary>
    public const int BatchSize = 20;

    /// <summary>The pause between two passes.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>One pass over every company; returns how many files were tried (the tests call it directly). A company that fails goes to the log, the others go on.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        var tried = 0;
        foreach (var company in await CompaniesAsync(ct))
        {
            tried += await InCompanyAsync(company, sp => sp.GetRequiredService<ArchiveService>().RunDueAsync(BatchSize, ct), ct);
            await InCompanyAsync(company, async sp => await sp.GetRequiredService<PaperReceiptService>().PullIfDueAsync(ct) ? 1 : 0, ct);
        }

        return tried;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The work with MatPaper failed; it goes on at the next pass");
                }

                await Task.Delay(Interval, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // the application is stopping
        }
    }

    private async Task<int> InCompanyAsync(long company, Func<IServiceProvider, Task<int>> work, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(company)))
            {
                return await work(scope.ServiceProvider);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "The work with MatPaper failed for the company {Company}", company);
            return 0;
        }
    }

    private async Task<List<long>> CompaniesAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
        {
            return await scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<Company>().AsNoTracking().OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
        }
    }
}
