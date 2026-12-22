using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Lists;

/// <summary>The registration of the lists and the saved views (K-12).</summary>
internal static class ListServices
{
    /// <summary><see cref="SavedViewService"/> and <see cref="ListCatalog"/>, scoped.</summary>
    internal static void AddLists(IServiceCollection services)
    {
        services.TryAddScoped(sp => new SavedViewService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>()));
        services.TryAddScoped(sp => new ListCatalog(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IModules>(), sp, sp.GetServices<ListSource>()));
    }
}
