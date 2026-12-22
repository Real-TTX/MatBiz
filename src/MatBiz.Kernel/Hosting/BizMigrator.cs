using MatBiz.Kernel.Data;
using MatBiz.Kernel.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Hosting;

/// <summary>
/// Brings every schema up to date at the start: first <c>kernel</c>, then every other registered database
/// (<see cref="BizDataServices.AddBizDbContext{TContext}"/>) that belongs to no module, then the databases of the modules in the order of
/// their requirements (<see cref="IModules.All"/>), also of a module that is off in every company; each with the history in its own schema.
/// The host calls it after the database exists (<see cref="BizDatabase.EnsureDatabaseAsync"/>); a second start changes nothing.
/// </summary>
public sealed class BizMigrator
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IReadOnlyList<Type> _contexts;
    private readonly ILogger<BizMigrator> _logger;

    // the registrations are internal: the kernel builds the migrator itself (KernelServices)
    internal BizMigrator(IServiceScopeFactory scopes, IEnumerable<BizContextType> contexts, IModules modules, ILogger<BizMigrator> logger)
    {
        _scopes = scopes;
        _logger = logger;
        var ofModules = modules.All.SelectMany(m => m.Of<DatabaseDefinition>()).Select(d => d.ContextType).ToList();
        var others = contexts.Select((c, i) => (c, i))
            .Where(x => !ofModules.Contains(x.c.Type))
            .OrderBy(x => x.c.Order).ThenBy(x => x.i)
            .Select(x => x.c.Type);
        _contexts = [.. others.Concat(ofModules).Distinct()];
    }

    /// <summary>The contexts in the order they are migrated.</summary>
    internal IReadOnlyList<Type> Contexts => _contexts;

    /// <summary>The schemas that lack a migration this build knows (the health of the platform says <c>down</c> then, C-01); empty when all are up to date.</summary>
    public async Task<IReadOnlyList<string>> PendingAsync(CancellationToken ct = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var pending = new List<string>();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(companyId: null)))
        {
            foreach (var type in _contexts)
            {
                var context = (BizDbContext)scope.ServiceProvider.GetRequiredService(type);
                if ((await context.Database.GetPendingMigrationsAsync(ct)).Any())
                {
                    pending.Add(context.DatabaseSchema);
                }
            }
        }

        return pending;
    }

    /// <summary>Migrates the kernel, then every module, as the system.</summary>
    public async Task MigrateAllAsync(CancellationToken ct = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var host = scope.ServiceProvider.GetRequiredService<IBizHost>();
        using (host.RunAs(BizActor.System(companyId: null)))
        {
            foreach (var type in _contexts)
            {
                var context = (BizDbContext)scope.ServiceProvider.GetRequiredService(type);
                _logger.LogInformation("Migrating the schema {Schema} ...", context.DatabaseSchema);
                await context.Database.MigrateAsync(ct);
            }
        }
    }
}
