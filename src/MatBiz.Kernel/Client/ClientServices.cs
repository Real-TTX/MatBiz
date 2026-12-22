using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Changes;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Devices;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Rights;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Client;

/// <summary>Registering the kernel's side of the client API (K-16; called by <c>AddMatBizKernel</c>).</summary>
internal static class ClientServices
{
    public static void AddClient(IServiceCollection services)
    {
        services.TryAddScoped<IClientSession>(sp => new ClientSession(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<IAccounts>(),
            sp.GetRequiredService<CompanyMemberService>(),
            sp.GetRequiredService<ICompanyReader>(),
            sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<IRightCatalog>(),
            sp.GetServices<IDevices>()));
        services.TryAddScoped<IChangeFeed>(sp => new ChangeFeed(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<IChangeLog>(),
            sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<KernelDbContext>(),
            sp.GetServices<IChangeRecords>()));
        services.TryAddScoped(sp => new IdempotencyStore(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>()));
    }
}
