using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Hosting;

/// <summary>
/// Brings every schema up to date at the start: first <c>kernel</c>, then every registered module
/// (<see cref="BizDataServices.AddBizDbContext{TContext}"/>), each with the history in its own schema. The host calls it after the database
/// exists (<see cref="BizDatabase.EnsureDatabaseAsync"/>); a second start changes nothing.
/// </summary>
public sealed class BizMigrator
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IReadOnlyList<Type> _contexts;
    private readonly ILogger<BizMigrator> _logger;

    // the registrations are internal: the kernel builds the migrator itself (KernelServices)
    internal BizMigrator(IServiceScopeFactory scopes, IEnumerable<BizContextType> contexts, ILogger<BizMigrator> logger)
    {
        _scopes = scopes;
        _logger = logger;
        _contexts = [.. contexts.Select((c, i) => (c, i)).OrderBy(x => x.c.Order).ThenBy(x => x.i).Select(x => x.c.Type).Distinct()];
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
