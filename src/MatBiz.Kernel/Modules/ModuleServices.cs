using System.Reflection;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Modules;

/// <summary>Registering modules, the empty implementations of read contracts and parts of the kernel's manifest.</summary>
public static class ModuleServices
{
    private static readonly MethodInfo AddDatabaseMethod =
        typeof(ModuleServices).GetMethod(nameof(AddDatabase), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>
    /// Installs <paramref name="module"/>: describes it, registers what it declared (its database, the implementations of its read contracts,
    /// its jobs, handlers and feature conditions) and calls its <see cref="IBizModule.ConfigureServices"/>. <c>AddMatBizKernel</c> does this
    /// for every module it finds; the tests do it for their own modules. The register (<see cref="IModules"/>) checks all of them together
    /// when it is built at the start.
    /// </summary>
    public static IServiceCollection AddBizModule(this IServiceCollection services, IBizModule module, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(module);
        var manifest = ModuleManifest.Describe(module);
        services.AddSingleton(manifest);

        foreach (var database in manifest.Of<DatabaseDefinition>())
        {
            AddDatabaseMethod.MakeGenericMethod(database.ContextType).Invoke(null, [services]);
        }

        foreach (var provided in manifest.Of<ProvidedContract>())
        {
            services.TryAddScoped(provided.Implementation);
            AddContract(services, provided.Contract);
        }

        var types = manifest.Of<JobDefinition>().Select(j => j.JobType)
            .Concat(manifest.Of<EventSubscription>().Select(s => s.HandlerType))
            .Concat(manifest.Of<Contracts.Modules.FeatureDefinition>().Select(f => f.Condition).OfType<Type>());
        foreach (var type in types.Distinct())
        {
            services.TryAddScoped(type);
        }

        module.ConfigureServices(services, new ModuleContext(module.Id, configuration ?? new ConfigurationBuilder().Build()));
        return services;
    }

    /// <summary>
    /// The empty implementation of the read contract <typeparamref name="TContract"/>: what it resolves to while the module that provides it is
    /// off (or not installed). A contract that a module provides without one stops the start.
    /// </summary>
    public static IServiceCollection AddContractFallback<TContract, TEmpty>(this IServiceCollection services)
        where TContract : class
        where TEmpty : class, TContract
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(new ContractFallback(typeof(TContract), typeof(TEmpty)));
        services.TryAddScoped<TEmpty>();
        AddContract(services, typeof(TContract));
        return services;
    }

    /// <summary>A part of the kernel's manifest (id <c>kernel</c>) from a package of the kernel: its events, handlers, rights …</summary>
    public static IServiceCollection DescribeKernel(this IServiceCollection services, Action<ModuleBuilder> describe)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(describe);
        services.AddSingleton(new KernelPart(describe));
        return services;
    }

    /// <summary>The register, the switching, the defaults of a new company, the pass at the start and the jobs (called by <c>AddMatBizKernel</c>).</summary>
    internal static void AddModuleRegister(IServiceCollection services)
    {
        services.TryAddSingleton(sp => new ModuleRegistry(
            sp.GetServices<ModuleManifest>(), sp.GetServices<KernelPart>(), sp.GetServices<ContractFallback>(), sp.GetRequiredService<IServiceScopeFactory>()));
        services.TryAddSingleton<IModules>(sp => sp.GetRequiredService<ModuleRegistry>());
        services.AddDatabaseCache<ModuleRegistry>();
        services.TryAddScoped<ModuleStateHandler>();
        services.TryAddScoped(sp => new ModuleSwitchService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<ModuleRegistry>(), sp,
            sp.GetRequiredService<ILogger<ModuleSwitchService>>()));
        services.TryAddScoped(sp => new ModuleDefaults(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<ModuleRegistry>(), sp,
            sp.GetRequiredService<ILogger<ModuleDefaults>>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<Companies.ICompanySetupStep, ModuleDefaults>(sp => sp.GetRequiredService<ModuleDefaults>()));
        services.TryAddSingleton(sp => new ModuleStartup(sp.GetRequiredService<IServiceScopeFactory>()));
        services.TryAddSingleton(sp => new ModuleJobs(
            sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<ModuleRegistry>(), sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<ModuleJobs>>()));
        services.AddHostedService(sp => sp.GetRequiredService<ModuleJobs>());
    }

    private static void AddDatabase<TContext>(IServiceCollection services)
        where TContext : BizDbContext =>
        services.AddBizDbContext<TContext>();

    /// <summary>The contract per request: the implementation of the first providing module that is on in the actor's company, else the empty one.</summary>
    private static void AddContract(IServiceCollection services, Type contract) =>
        services.TryAddScoped(contract, sp =>
        {
            var modules = sp.GetRequiredService<ModuleRegistry>();
            var company = sp.GetRequiredService<IBizHost>().Actor.CompanyId;
            var provider = modules.AllContributions<ProvidedContract>().FirstOrDefault(p => p.Contract == contract && modules.IsOn(p.ModuleId, company));
            var type = provider?.Implementation
                ?? modules.FallbackOf(contract)
                ?? throw new InvalidOperationException($"The read contract {contract.Name} has no empty implementation.");
            return sp.GetRequiredService(type);
        });
}
