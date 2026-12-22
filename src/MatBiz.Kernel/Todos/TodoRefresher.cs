using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Todos;

/// <summary>
/// Asks the sources of "Zu erledigen" (<see cref="ITodoSource"/>) once shortly after the start and then every hour: per active company, the
/// sources of the modules that are on there (the kernel's always), each in a scope of its own as the system of that company
/// (<c>BizActor.System</c>, <see cref="BizChannel.System"/>). A source that fails is logged and stops neither the others nor the other
/// companies. Deliberately simple: a common planner of background runs per company comes with P-01.
/// </summary>
public sealed class TodoRefresher : BackgroundService
{
    /// <summary>How often the sources are asked.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromHours(1);

    /// <summary>The pause after the start before the first run.</summary>
    public static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(20);

    private readonly IServiceScopeFactory _scopes;
    private readonly IModules _modules;
    private readonly TimeProvider _clock;
    private readonly ILogger<TodoRefresher> _logger;

    /// <summary>The refresher.</summary>
    public TodoRefresher(IServiceScopeFactory scopes, IModules modules, TimeProvider clock, ILogger<TodoRefresher> logger)
    {
        _scopes = scopes;
        _modules = modules;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>Asks every source of every active company once; returns how many sources ran without an error (the tests call it directly).</summary>
    public async Task<int> RefreshAllAsync(CancellationToken ct = default)
    {
        var done = 0;
        foreach (var company in await ActiveCompaniesAsync(ct))
        {
            done += await RefreshAsync(company, ct);
        }

        return done;
    }

    /// <summary>Asks the sources of the modules that are on in <paramref name="companyId"/>; returns how many ran without an error.</summary>
    public async Task<int> RefreshAsync(long companyId, CancellationToken ct = default)
    {
        List<(Type Type, string Module)> sources;
        await using (var scope = _scopes.CreateAsyncScope())
        {
            sources = [.. scope.ServiceProvider.GetServices<ITodoSource>().Select(s => (s.GetType(), s.Module))];
        }

        var done = 0;
        foreach (var (type, module) in sources.Where(s => s.Module == KernelManifest.ModuleId || _modules.IsOn(s.Module, companyId)))
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId)))
                {
                    var source = scope.ServiceProvider.GetServices<ITodoSource>().First(s => s.GetType() == type);
                    await source.RefreshAsync(scope.ServiceProvider.GetRequiredService<ITodoSink>(), ct);
                }

                done++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogError(ex, "The source of to-dos {Source} of module {Module} failed in company {Company}", type.Name, module, companyId);
            }
        }

        return done;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(FirstDelay, _clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RefreshAllAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "The refresh of the to-dos failed; it tries again in an hour");
                }

                await Task.Delay(Every, _clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // the application is stopping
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
