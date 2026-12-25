using MatBiz.Contracts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// Switching the modules of the actor's company (ARCHITECTURE 4.2). Switching on names what is missing and takes it along on request, writes
/// the state and runs <see cref="IBizModule.OnEnabledAsync"/> as the person who switches, in their company; when that fails the module is off
/// again and the error comes back. Switching off is refused while a module that is on requires it. Both need
/// <see cref="KernelRights.ModulesManage"/>, publish <see cref="ModuleEvents"/> through the kernel's outbox and never delete data. Every
/// member of the company reads the list. The page "Modules" (K-06) calls this.
/// </summary>
public sealed class ModuleSwitchService
{
    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly ModuleRegistry _modules;
    private readonly IServiceProvider _services;
    private readonly ILogger<ModuleSwitchService> _logger;

    // the context and the register are internal, so the constructor is too: KernelServices registers a factory
    internal ModuleSwitchService(IBizHost host, KernelDbContext db, ModuleRegistry modules, IServiceProvider services, ILogger<ModuleSwitchService> logger)
    {
        _host = host;
        _db = db;
        _modules = modules;
        _services = services;
        _logger = logger;
    }

    /// <summary>Every installed module as the actor's company sees it, those required by others first.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public Task<IReadOnlyList<ModuleDto>> ListAsync(CancellationToken ct = default)
    {
        var company = RequireCompany();
        IReadOnlyList<ModuleDto> list = [.. _modules.All.Select(m => Dto(m, company))];
        return Task.FromResult(list);
    }

    /// <summary>What switching <paramref name="id"/> on (<paramref name="enable"/>) or off would do.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>module_unknown</c>.</exception>
    public Task<ModuleSwitchPlanDto> PlanAsync(string id, bool enable, CancellationToken ct = default)
    {
        var company = RequireCompany();
        return Task.FromResult(Plan(Require(id), enable, company));
    }

    /// <summary>
    /// Switches <paramref name="id"/> on; with <paramref name="withRequirements"/> also what it requires and is off (those first). Returns the
    /// module as the company sees it now.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>module_unknown</c>, <c>module_requires</c>, <c>module_enable_failed</c>.</exception>
    public async Task<ModuleDto> EnableAsync(string id, bool withRequirements, CancellationToken ct = default)
    {
        var company = RequireRight();
        var module = Require(id);
        var plan = Plan(module, enable: true, company);
        if (plan.AlsoEnable.Count > 0 && !withRequirements)
        {
            throw new BizException("module_requires", "modules.Error.Requires", Name(module), string.Join(", ", plan.AlsoEnable.Select(r => Name(_modules.Find(r)!))))
            {
                Field = nameof(ModuleEnableInput.WithRequirements),
            };
        }

        foreach (var target in plan.AlsoEnable.Select(r => _modules.Find(r)!).Append(module))
        {
            await SwitchOnAsync(target, company, ct);
        }

        return Dto(module, company);
    }

    /// <summary>Switches <paramref name="id"/> off; its data stay. Returns the module as the company sees it now.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>module_unknown</c>, <c>module_required_by</c>.</exception>
    public async Task<ModuleDto> DisableAsync(string id, CancellationToken ct = default)
    {
        var company = RequireRight();
        var module = Require(id);
        var plan = Plan(module, enable: false, company);
        if (!plan.CanSwitch)
        {
            throw new BizException("module_required_by", "modules.Error.RequiredBy", Name(module), string.Join(", ", plan.BlockedBy.Select(r => Name(_modules.Find(r)!))));
        }

        var rows = await RowsAsync(ct);
        var row = rows.FirstOrDefault(r => r.ModuleId == module.Id);
        var storedOn = row?.IsEnabled ?? module.Tier == ModuleTier.Core;
        if (!storedOn)
        {
            return Dto(module, company);
        }

        row ??= Add(rows, module.Id);
        row.IsEnabled = false;
        row.DisabledDate = Now();
        _db.Publish(ModuleEvents.Disabled, ModuleEvents.Version, new ModuleEventPayload(module.Id));
        await _db.SaveChangesAsync(ct);
        _modules.Replace(company, State(rows));
        _logger.LogInformation("Module {Module} switched off in company {Company}", module.Id, company);
        return Dto(module, company);
    }

    /// <summary>
    /// Since when (UTC) <paramref name="id"/> is on without a break in the actor's company: the last time it, or something it requires, was switched on; null when
    /// nobody ever switched one of them on. What a module must not make up for after it was off is told from here, whatever became of its
    /// <see cref="IBizModule.OnEnabledAsync"/>.
    /// </summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>module_unknown</c>.</exception>
    public async Task<DateTime?> OnSinceAsync(string id, CancellationToken ct = default)
    {
        RequireCompany();
        var chain = Required(Require(id));
        chain.Add(id);
        return await _db.Set<ModuleState>().AsNoTracking().Where(s => chain.Contains(s.ModuleId)).MaxAsync(s => s.EnabledDate, ct);
    }

    // ------------------------------------------------------------------------------------------------------------- the kernel's side

    /// <summary>The rows of the actor's company, tracked.</summary>
    internal async Task<List<ModuleState>> RowsAsync(CancellationToken ct) => await _db.Set<ModuleState>().ToListAsync(ct);

    /// <summary>The state of <paramref name="rows"/>.</summary>
    internal static Dictionary<string, bool> State(IEnumerable<ModuleState> rows) =>
        rows.ToDictionary(r => r.ModuleId, r => r.IsEnabled, StringComparer.Ordinal);

    /// <summary>
    /// Writes <paramref name="module"/> on, then runs <see cref="IBizModule.OnEnabledAsync"/> for every module that came on by it (the module
    /// and those of its dependants whose state was on). A failure switches that module off again and comes back as
    /// <c>module_enable_failed</c>. From the first write on it runs to its end, also when the request behind it is gone: a module is on and ready, or off.
    /// </summary>
    internal async Task SwitchOnAsync(ModuleManifest module, long company, CancellationToken ct)
    {
        var rows = await RowsAsync(ct);
        var before = _modules.On(company).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var firstTime = rows.Where(r => r.EnabledDate is not null).Select(r => r.ModuleId).ToHashSet(StringComparer.Ordinal);
        if (before.Contains(module.Id))
        {
            return;
        }

        ct.ThrowIfCancellationRequested();
        ct = CancellationToken.None;
        var row = rows.FirstOrDefault(r => r.ModuleId == module.Id) ?? Add(rows, module.Id);
        var enabledBefore = row.EnabledDate;
        row.IsEnabled = true;
        row.EnabledDate = Now();
        await _db.SaveChangesAsync(ct);
        _modules.Replace(company, State(rows));

        foreach (var on in _modules.On(company).Where(m => !before.Contains(m.Id)))
        {
            var isFirstTime = !firstTime.Contains(on.Id);
            try
            {
                await on.Module.OnEnabledAsync(new ModuleEnableContext(company, _services, isFirstTime), ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Module {Module}: OnEnabledAsync failed in company {Company}; it stays off", on.Id, company);
                var failed = rows.FirstOrDefault(r => r.ModuleId == on.Id) ?? Add(rows, on.Id);
                failed.IsEnabled = false;
                failed.DisabledDate = Now();
                if (ReferenceEquals(failed, row))
                {
                    // it never got ready: the next try is still the first time when it was never on before
                    row.EnabledDate = enabledBefore;
                }

                await _db.SaveChangesAsync(ct);
                _modules.Replace(company, State(rows));
                throw new BizException("module_enable_failed", "modules.Error.EnableFailed", Name(on), ex.Message);
            }

            _db.Publish(ModuleEvents.Enabled, ModuleEvents.Version, new ModuleEventPayload(on.Id));
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("Module {Module} switched on in company {Company}", on.Id, company);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private ModuleSwitchPlanDto Plan(ModuleManifest module, bool enable, long company)
    {
        if (enable)
        {
            var missing = Missing(module, company);
            return new ModuleSwitchPlanDto(module.Id, true, missing, [], true);
        }

        var blockedBy = RequiredBy(module, company);
        return new ModuleSwitchPlanDto(module.Id, false, [], blockedBy, blockedBy.Count == 0);
    }

    /// <summary>What <paramref name="module"/> requires (and that requires) and is off, in the order of the register.</summary>
    private List<string> Missing(ModuleManifest module, long company)
    {
        var needed = Required(module);
        return [.. _modules.All.Where(m => needed.Contains(m.Id) && !_modules.IsOn(m.Id, company)).Select(m => m.Id)];
    }

    /// <summary>What <paramref name="module"/> requires, and what that requires.</summary>
    private HashSet<string> Required(ModuleManifest module)
    {
        var needed = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<string>(module.Requires);
        while (open.TryPop(out var id))
        {
            if (_modules.Find(id) is { } required && needed.Add(id))
            {
                foreach (var next in required.Requires)
                {
                    open.Push(next);
                }
            }
        }

        return needed;
    }

    /// <summary>The modules that are on and require <paramref name="module"/>.</summary>
    private List<string> RequiredBy(ModuleManifest module, long company) =>
        [.. _modules.All.Where(m => m.Requires.Contains(module.Id) && _modules.IsOn(m.Id, company)).Select(m => m.Id)];

    private ModuleDto Dto(ModuleManifest module, long company)
    {
        var language = _host.Actor.Language;
        var m = module.Module;
        return new ModuleDto(
            m.Id,
            Text.In(language, m.NameKey),
            Text.In(language, m.DescriptionKey),
            m.Icon,
            m.Tier,
            m.Area,
            m.Order,
            [.. m.Requires],
            [.. m.Uses],
            _modules.IsOn(m.Id, company),
            RequiredBy(module, company),
            Missing(module, company));
    }

    private string Name(ModuleManifest module) => Text.In(_host.Actor.Language, module.Module.NameKey);

    private ModuleState Add(List<ModuleState> rows, string moduleId)
    {
        var row = new ModuleState { ModuleId = moduleId };
        _db.Add(row);
        rows.Add(row);
        return row;
    }

    private DateTime Now() => _host.Clock.GetUtcNow().UtcDateTime;

    private ModuleManifest Require(string id) =>
        _modules.Find(id) ?? throw new BizException("module_unknown", "modules.Error.Unknown", id ?? string.Empty);

    private long RequireCompany() =>
        _host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    private long RequireRight()
    {
        var company = RequireCompany();
        if (!_host.Actor.Has(KernelRights.ModulesManage))
        {
            throw new BizException("forbidden", "modules.Error.Forbidden");
        }

        return company;
    }
}
