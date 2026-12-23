using System.Data.Common;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Data;

/// <summary>Registering a database of MatBiz.</summary>
public static class BizDataServices
{
    /// <summary>
    /// Registers <typeparamref name="TContext"/> (scoped): its connection comes from <see cref="IBizHost.ConnectionString"/>, its migration
    /// history lives in its own schema, and <see cref="BizMigrator"/> migrates it at the start, after the kernel.
    /// </summary>
    public static IServiceCollection AddBizDbContext<TContext>(this IServiceCollection services)
        where TContext : BizDbContext =>
        services.AddBizDbContext<TContext>(BizContextType.ModuleOrder);

    /// <summary>
    /// The database of a module in the transaction of another one (V-09): a new <typeparamref name="TContext"/> on <paramref name="connection"/> in
    /// <paramref name="transaction"/>, for the handler of a document type that writes its own tables in the transaction of the core
    /// (<c>DocumentTransitionContext.Connection</c>). Saving it commits nothing; the caller disposes it, the connection stays open. The context of the
    /// scope is on a connection of its own and must not be used for it: it would wait for the transaction, or save what the core then rolls back.
    /// </summary>
    public static async Task<TContext> JoinAsync<TContext>(this IServiceProvider services, DbConnection connection, DbTransaction transaction, CancellationToken ct = default)
        where TContext : BizDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        var context = ActivatorUtilities.CreateInstance<TContext>(services, new DbContextOptionsBuilder<TContext>().UseNpgsql(connection).Options);
        try
        {
            await context.Database.UseTransactionAsync(transaction, ct);
            return context;
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    internal static IServiceCollection AddBizDbContext<TContext>(this IServiceCollection services, int order)
        where TContext : BizDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(d => d.ImplementationInstance is BizContextType known && known.Type == typeof(TContext)))
        {
            return services;
        }

        // no options here: BizDbContext.OnConfiguring takes the connection from the host of the scope
        services.AddDbContext<TContext>();
        services.AddSingleton(new BizContextType(typeof(TContext), order));
        return services;
    }
}

/// <summary>A registered database and when it is migrated: the kernel first, then every module in the order of registration.</summary>
/// <param name="Type">The context.</param>
/// <param name="Order"><see cref="KernelOrder"/> for the kernel, <see cref="ModuleOrder"/> for a module.</param>
internal sealed record BizContextType(Type Type, int Order)
{
    public const int KernelOrder = 0;

    public const int ModuleOrder = 1;
}
