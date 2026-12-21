using MatBiz.Kernel.Hosting;
using MatBiz.Sample.Business;
using MatBiz.Sample.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Sample;

/// <summary>The services of the sample module (until K-05 brings <c>IBizModule</c>, the web layer calls this when <c>Modules:Sample</c> is on).</summary>
public static class SampleServices
{
    /// <summary>Registers the module's store and service.</summary>
    public static IServiceCollection AddSampleModule(this IServiceCollection services)
    {
        services.AddSingleton<SampleStore>();
        services.AddScoped(sp => new SampleService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<SampleStore>()));
        return services;
    }
}
