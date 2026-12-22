using MatBiz.Contracts.Modules;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Rights;

/// <summary>The rights of the kernel and the services of roles, persons and keys (K-04).</summary>
public static class RightServices
{
    /// <summary>
    /// Declares a right of the kernel (<c>kernel.*</c>; always there, not switchable) in the kernel's manifest. The key is checked at once
    /// (<see cref="RightKey.IsValid(string?, string)"/>): lower case, at most 64 characters, letters, digits, <c>_</c> and dots, no dash.
    /// </summary>
    /// <exception cref="ArgumentException">The key is no right of the kernel.</exception>
    public static IServiceCollection AddKernelRight(this IServiceCollection services, string key, string labelKey, RightLevel level, string? hintKey = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(labelKey);
        if (!RightKey.IsValid(key, KernelManifest.ModuleId))
        {
            throw new ArgumentException($"The right '{key}' must begin with 'kernel.' and have only lower case letters, digits, '_' and dots, at most {RightKey.MaxLength} characters.", nameof(key));
        }

        return services.DescribeKernel(b => b.Right(key, labelKey, level, hintKey));
    }

    /// <summary>The rights of the kernel, the catalogue, the resolver, roles, persons, keys, the default roles and the demo person (called by <c>AddMatBizKernel</c>).</summary>
    internal static void AddRights(IServiceCollection services)
    {
        services.AddKernelRight(KernelRights.AuditRead, "rights.Kernel.AuditRead", RightLevel.Manager, "rights.Kernel.AuditRead.Hint");
        services.AddKernelRight(KernelRights.CompanyManage, "rights.Kernel.CompanyManage", RightLevel.Manager, "rights.Kernel.CompanyManage.Hint");
        services.AddKernelRight(KernelRights.ModulesManage, "rights.Kernel.ModulesManage", RightLevel.Manager, "rights.Kernel.ModulesManage.Hint");
        services.AddKernelRight(KernelRights.NumbersManage, "rights.Kernel.NumbersManage", RightLevel.Manager, "rights.Kernel.NumbersManage.Hint");
        services.AddKernelRight(KernelRights.SettingsManage, "rights.Kernel.SettingsManage", RightLevel.Manager, "rights.Kernel.SettingsManage.Hint");
        services.AddKernelRight(KernelRights.EventsRead, "rights.Kernel.EventsRead", RightLevel.Manager, "rights.Kernel.EventsRead.Hint");
        services.AddKernelRight(KernelRights.WebhooksManage, "rights.Kernel.WebhooksManage", RightLevel.Manager, "rights.Kernel.WebhooksManage.Hint");
        services.AddKernelRight(KernelRights.FieldsManage, "rights.Kernel.FieldsManage", RightLevel.Manager, "rights.Kernel.FieldsManage.Hint");
        services.AddKernelRight(KernelRights.LookupsManage, "rights.Kernel.LookupsManage", RightLevel.Manager, "rights.Kernel.LookupsManage.Hint");
        services.AddKernelRight(KernelRights.RolesManage, "rights.Kernel.RolesManage", RightLevel.Manager, "rights.Kernel.RolesManage.Hint");
        services.AddKernelRight(KernelRights.ApiKeysManage, "rights.Kernel.ApiKeysManage", RightLevel.Manager, "rights.Kernel.ApiKeysManage.Hint");
        services.DescribeKernel(b => b
            .Event<RoleEvent>(RightEvents.RoleSaved, RightEvents.Version, "rights.Event.RoleSaved")
            .Event<RoleEvent>(RightEvents.RoleDeleted, RightEvents.Version, "rights.Event.RoleDeleted")
            .Event<PersonRolesEvent>(RightEvents.PersonRolesChanged, RightEvents.Version, "rights.Event.PersonRolesChanged")
            .Event<ApiKeyEvent>(RightEvents.ApiKeyCreated, RightEvents.Version, "rights.Event.ApiKeyCreated")
            .Event<ApiKeyEvent>(RightEvents.ApiKeyRevoked, RightEvents.Version, "rights.Event.ApiKeyRevoked"));

        services.TryAddSingleton<RightsCache>();
        services.AddDatabaseCache<RightsCache>();
        services.TryAddScoped<IExternalAccess, NoExternalAccess>();
        services.TryAddScoped<IRightCatalog>(sp => new RightCatalog(sp.GetRequiredService<IModules>(), sp.GetRequiredService<IBizHost>()));
        services.TryAddScoped<IRightsResolver>(sp => new RightsResolver(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<IExternalAccess>(), sp.GetRequiredService<RightsCache>()));
        services.TryAddScoped(sp => new RoleService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IModules>(), sp.GetRequiredService<RightsCache>()));
        services.TryAddScoped(sp => new PeopleService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IAccounts>(),
            sp.GetRequiredService<CompanyMemberService>(), sp.GetRequiredService<IRightsResolver>(), sp.GetRequiredService<IExternalAccess>(),
            sp.GetRequiredService<RightsCache>()));
        services.TryAddScoped<IPeopleReader>(sp => new PeopleReader(sp.GetRequiredService<IAccounts>(), sp.GetRequiredService<CompanyMemberService>()));
        services.TryAddScoped(sp => new ApiKeyService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IModules>()));
        services.TryAddScoped(sp => new RoleDefaults(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<RightsCache>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ICompanySetupStep, RoleDefaults>(sp => sp.GetRequiredService<RoleDefaults>()));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ICompanyMemberStep, RoleDefaults>(sp => sp.GetRequiredService<RoleDefaults>()));
        services.TryAddSingleton(sp => new RoleStartup(sp.GetRequiredService<IServiceScopeFactory>()));
        services.AddDemoData<RoleDemo>();
    }
}
