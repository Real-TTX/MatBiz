using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Fields;

/// <summary>The registration of custom fields and value lists (K-10).</summary>
internal static class FieldServices
{
    /// <summary><see cref="LookupService"/> (also as <see cref="ILookups"/>), <see cref="CustomFieldService"/> and <see cref="ICustomFields"/>, scoped.</summary>
    internal static void AddFields(IServiceCollection services)
    {
        services.TryAddScoped(sp => new LookupService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IModules>()));
        services.TryAddScoped<ILookups>(sp => sp.GetRequiredService<LookupService>());
        services.TryAddScoped(sp => new CustomFieldService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<IModules>(), sp.GetRequiredService<LookupService>()));
        services.TryAddScoped<ICustomFields>(sp => new CustomFields(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<ILookups>(), sp.GetRequiredService<Records.IRecordLinks>()));
    }
}
