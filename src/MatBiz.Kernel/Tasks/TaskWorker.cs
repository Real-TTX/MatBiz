using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Tasks;

/// <summary>
/// The way to MatDo in the background (C-08): every minute what is due of every company (<see cref="TaskSync.RunDueAsync"/>), as the system of that company. The companies are
/// served side by side and each has only so much time (<see cref="TaskSync.Budget"/>): a MatDo that hangs holds up nobody else for long. A company taken out of use waits
/// until it is used again.
/// </summary>
public sealed class TaskWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<TaskWorker> logger) : BackgroundService
{
    /// <summary>How many companies a pass serves at the same time.</summary>
    public const int CompaniesAtOnce = 4;

    /// <summary>The pause between two passes.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>One pass over every company; returns how many points were tried (the tests call it directly). A company that fails goes to the log, the others go on.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        using var gate = new SemaphoreSlim(CompaniesAtOnce);
        var tried = await Task.WhenAll((await CompaniesAsync(ct)).Select(async company =>
        {
            await gate.WaitAsync(ct);
            try
            {
                return await InCompanyAsync(company, ct);
            }
            finally
            {
                gate.Release();
            }
        }));
        return tried.Sum();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(25), clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The work with MatDo failed; it goes on at the next pass");
                }

                await Task.Delay(Interval, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // the application is stopping
        }
    }

    private async Task<int> InCompanyAsync(long company, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(company)))
            {
                return await scope.ServiceProvider.GetRequiredService<TaskSync>().RunDueAsync(TaskSync.BatchSize, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "The work with MatDo failed for the company {Company}", company);
            return 0;
        }
    }

    private async Task<List<long>> CompaniesAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
        {
            return await scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<Company>().AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
        }
    }
}
