using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Editions;

/// <summary>The registration of the industries (K-06) and of creating a company with its industry (K-22).</summary>
internal static class EditionServices
{
    /// <summary>
    /// The catalogue of the industries (the development ones with <paramref name="development"/>), the state per company, the terms over the
    /// text catalogue (<see cref="IEditionTerms"/>, and for every <c>RunAs</c>), the order of the areas of the menu (replacing K-11's fixed
    /// one), the kernel's steps, <see cref="EditionService"/> and <see cref="ModuleCatalogService"/>. After <c>AddShell</c>.
    /// </summary>
    public static void AddEditions(IServiceCollection services, bool development)
    {
        services.TryAddSingleton(sp => new EditionCatalog(
            sp.GetServices<EditionSource>(), development, EditionKnown.Catalog, sp.GetService<ILogger<EditionCatalog>>()));
        services.TryAddSingleton(sp => new EditionState(sp.GetRequiredService<IServiceScopeFactory>()));
        services.AddDatabaseCache<EditionState>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IActorScopeListener, EditionTermsListener>(sp =>
            new EditionTermsListener(sp.GetRequiredService<EditionState>(), sp.GetRequiredService<EditionCatalog>())));
        services.TryAddScoped<IEditionTerms>(sp => new EditionTermsService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<EditionState>(), sp.GetRequiredService<EditionCatalog>()));
        services.Replace(ServiceDescriptor.Scoped<IMenuAreas>(sp => new EditionMenuAreas(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<EditionState>(), sp.GetRequiredService<EditionCatalog>())));

        services.TryAddScoped<EditionRun>();
        services.AddEditionStep<ModulesEditionStep>();
        services.AddEditionStep<LookupsEditionStep>();
        services.AddEditionStep<FieldsEditionStep>();
        services.AddEditionStep<SettingsEditionStep>();
        services.AddEditionStep<TermsEditionStep>();
        services.AddEditionStep<MenuEditionStep>();

        services.TryAddScoped(sp => new EditionService(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<KernelDbContext>(),
            sp.GetRequiredService<EditionCatalog>(),
            sp.GetRequiredService<EditionState>(),
            sp.GetRequiredService<EditionRun>(),
            sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<ModuleSwitchService>(),
            sp.GetServices<IEditionStep>(),
            sp.GetRequiredService<IAuditLog>(),
            sp.GetRequiredService<ILogger<EditionService>>()));
        services.TryAddScoped(sp => new CompanyCreationService(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<CompanyService>(),
            sp.GetRequiredService<EditionCatalog>(),
            sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<ILogger<CompanyCreationService>>()));
        services.TryAddScoped(sp => new ModuleCatalogService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IModules>(), sp.GetRequiredService<ModuleSwitchService>(),
            sp.GetRequiredService<EditionState>(), sp.GetRequiredService<EditionCatalog>()));
    }
}
