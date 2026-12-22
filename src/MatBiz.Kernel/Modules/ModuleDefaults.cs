using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// The modules of a company before anybody switched. A new company (<see cref="ICompanySetupStep"/>) gets a row for every installed module,
/// all off, and no <see cref="IBizModule.OnEnabledAsync"/>: its modules come from the industry chosen when it is created (K-22,
/// <c>CompanyCreationService</c>). At the start (<see cref="ModuleStartup"/>) every core module an active company has no row for yet (one that
/// came with an update) is written on and gets its <c>OnEnabledAsync</c>; a failing one leaves that module off and is logged; the company stays.
/// </summary>
public sealed class ModuleDefaults : ICompanySetupStep
{
    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly ModuleRegistry _modules;
    private readonly IServiceProvider _services;
    private readonly ILogger<ModuleDefaults> _logger;

    // the context and the register are internal, so the constructor is too: KernelServices registers a factory
    internal ModuleDefaults(IBizHost host, KernelDbContext db, ModuleRegistry modules, IServiceProvider services, ILogger<ModuleDefaults> logger)
    {
        _host = host;
        _db = db;
        _modules = modules;
        _services = services;
        _logger = logger;
    }

    /// <summary>After the default roles (K-04): a module's <c>OnEnabledAsync</c> may need them.</summary>
    public int Order => 500;

    /// <summary>
    /// Writes every installed module off for the new company <paramref name="companyId"/> (acting in it), so that no core module is on before
    /// its industry is applied, and keeps that state in the register. Runs no <c>OnEnabledAsync</c>.
    /// </summary>
    public async Task RunAsync(long companyId, CancellationToken ct)
    {
        Same(companyId);
        var rows = await _db.Set<ModuleState>().ToListAsync(ct);
        var known = rows.Select(r => r.ModuleId).ToHashSet(StringComparer.Ordinal);
        var added = false;
        foreach (var module in _modules.All.Where(m => !known.Contains(m.Id)))
        {
            var row = new ModuleState { ModuleId = module.Id, IsEnabled = false };
            _db.Add(row);
            rows.Add(row);
            added = true;
        }

        if (added)
        {
            await _db.SaveChangesAsync(ct);
        }

        _modules.Replace(companyId, ModuleSwitchService.State(rows));
    }

    /// <summary>
    /// Writes a row for every core module <paramref name="companyId"/> has none for and runs its <c>OnEnabledAsync</c>, then keeps the
    /// state of the company in the register. Acts in the company of <c>IBizHost.Actor</c>, which must be <paramref name="companyId"/>.
    /// </summary>
    public async Task PrepareAsync(long companyId, CancellationToken ct = default)
    {
        Same(companyId);
        var rows = await _db.Set<ModuleState>().ToListAsync(ct);
        var known = rows.Select(r => r.ModuleId).ToHashSet(StringComparer.Ordinal);
        var added = new List<ModuleState>();
        var now = _host.Clock.GetUtcNow().UtcDateTime;
        foreach (var module in _modules.All.Where(m => m.Tier == ModuleTier.Core && !known.Contains(m.Id)))
        {
            var row = new ModuleState { ModuleId = module.Id, IsEnabled = true, EnabledDate = now };
            _db.Add(row);
            rows.Add(row);
            added.Add(row);
        }

        if (added.Count > 0)
        {
            await _db.SaveChangesAsync(ct);
        }

        _modules.Replace(companyId, ModuleSwitchService.State(rows));
        foreach (var module in _modules.On(companyId).Where(m => added.Any(a => a.ModuleId == m.Id)))
        {
            try
            {
                await module.Module.OnEnabledAsync(new ModuleEnableContext(companyId, _services, IsFirstTime: true), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogError(ex, "Module {Module}: OnEnabledAsync failed in company {Company}; it stays off", module.Id, companyId);
                var row = added.First(a => a.ModuleId == module.Id);
                row.IsEnabled = false;
                row.DisabledDate = now;
                await _db.SaveChangesAsync(CancellationToken.None);
                _modules.Replace(companyId, ModuleSwitchService.State(rows));
            }
        }
    }

    /// <summary>Keeps the stored state of <paramref name="companyId"/> in the register without writing anything (a company out of use).</summary>
    public async Task LoadAsync(long companyId, CancellationToken ct = default)
    {
        Same(companyId);
        var rows = await _db.Set<ModuleState>().AsNoTracking().ToListAsync(ct);
        _modules.Replace(companyId, ModuleSwitchService.State(rows));
    }

    private void Same(long companyId)
    {
        if (_host.Actor.CompanyId != companyId)
        {
            throw new InvalidOperationException($"The modules of company {companyId} are prepared while acting in company {_host.Actor.CompanyId}.");
        }
    }
}

/// <summary>
/// The pass over the modules at the start, after the migrations (the host calls <see cref="PrepareAsync"/>): every active company gets what
/// <see cref="ModuleDefaults.PrepareAsync"/> gives it, every other company's state is loaded into the register.
/// </summary>
public sealed class ModuleStartup
{
    private readonly IServiceScopeFactory _scopes;

    internal ModuleStartup(IServiceScopeFactory scopes) => _scopes = scopes;

    /// <summary>Prepares the modules of every company, each as the system of that company.</summary>
    public async Task PrepareAsync(CancellationToken ct = default)
    {
        List<(long Id, bool IsActive)> companies;
        await using (var scope = _scopes.CreateAsyncScope())
        {
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
            {
                companies = [.. (await scope.ServiceProvider.GetRequiredService<KernelDbContext>().Set<Company>().AsNoTracking()
                    .OrderBy(c => c.Id).Select(c => new { c.Id, c.IsActive }).ToListAsync(ct)).Select(c => (c.Id, c.IsActive))];
            }
        }

        foreach (var (id, isActive) in companies)
        {
            await using var scope = _scopes.CreateAsyncScope();
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(id)))
            {
                var defaults = scope.ServiceProvider.GetRequiredService<ModuleDefaults>();
                await (isActive ? defaults.PrepareAsync(id, ct) : defaults.LoadAsync(id, ct));
            }
        }
    }
}
