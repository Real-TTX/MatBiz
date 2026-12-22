using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Records;

/// <summary>The registration of links, search and the extension points of records and lines (K-13).</summary>
internal static class RecordServices
{
    /// <summary><see cref="IRecordLinks"/>, <see cref="ISearch"/>, <see cref="IRecordContributions"/> and <see cref="ILineExtensions"/>, scoped.</summary>
    public static void AddRecords(IServiceCollection services)
    {
        services.TryAddScoped(sp => new RecordSources(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IModules>(), sp));
        services.TryAddScoped<IRecordLinks>(sp => new RecordLinks(sp.GetRequiredService<RecordSources>()));
        services.TryAddScoped<ISearch>(sp => new RecordSearch(sp.GetRequiredService<RecordSources>(), sp.GetRequiredService<ILogger<RecordSearch>>()));
        services.TryAddScoped<IRecordContributions>(sp => new RecordContributions(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IModules>(), sp, sp.GetRequiredService<ILogger<RecordContributions>>()));
        services.TryAddScoped<ILineExtensions>(sp => new LineExtensions(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IModules>(), sp));
    }
}
