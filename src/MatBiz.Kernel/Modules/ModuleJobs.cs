using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// Runs the jobs of the modules (<c>Job&lt;TJob&gt;(every)</c>) in their rhythm: a job that is due runs once per active company where its
/// module is on, as the system of that company (<c>BizActor.System(companyId)</c>), each in a scope of its own. A failure is logged and stops
/// neither the other companies nor the other jobs. The first run of every job is at the first look after the start.
/// </summary>
public sealed class ModuleJobs : BackgroundService
{
    /// <summary>How often the background service looks for due jobs.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopes;
    private readonly ModuleRegistry _modules;
    private readonly TimeProvider _clock;
    private readonly ILogger<ModuleJobs> _logger;
    private readonly Dictionary<JobDefinition, DateTimeOffset> _due = [];
    private readonly SemaphoreSlim _gate = new(1, 1);

    // the register is internal, so the constructor is too: KernelServices registers a factory
    internal ModuleJobs(IServiceScopeFactory scopes, ModuleRegistry modules, TimeProvider clock, ILogger<ModuleJobs> logger)
    {
        _scopes = scopes;
        _modules = modules;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>Runs every job that is due now; returns how many runs there were (job × company).</summary>
    public async Task<int> RunDueAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var now = _clock.GetUtcNow();
            var due = _modules.AllContributions<JobDefinition>()
                .Where(j => !_due.TryGetValue(j, out var at) || at <= now)
                .ToList();
            if (due.Count == 0)
            {
                return 0;
            }

            foreach (var job in due)
            {
                _due[job] = now + job.Every;
            }

            var companies = await ActiveCompaniesAsync(ct);
            var runs = 0;
            foreach (var job in due)
            {
                foreach (var company in companies.Where(c => _modules.IsOn(job.ModuleId, c)))
                {
                    runs++;
                    await RunAsync(job, company, ct);
                }
            }

            return runs;
        }
        finally
        {
            _gate.Release();
        }
    }

    public override void Dispose()
    {
        _gate.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Tick, _clock);
        do
        {
            try
            {
                await RunDueAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "The jobs of the modules could not run");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunAsync(JobDefinition job, long company, CancellationToken ct)
    {
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(company)))
            {
                var run = (IModuleJob)scope.ServiceProvider.GetRequiredService(job.JobType);
                await run.RunAsync(ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "Module {Module}: the job {Job} failed in company {Company}", job.ModuleId, job.JobType.Name, company);
        }
    }

    private async Task<List<long>> ActiveCompaniesAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
        {
            return await scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<Company>().AsNoTracking()
                .Where(c => c.IsActive).OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
        }
    }
}
