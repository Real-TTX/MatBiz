using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Ai;

/// <summary>The registration of the connection with a language model (C-06).</summary>
internal static class AiServices
{
    /// <summary>The settings, their page's service, and a gateway that reaches nobody until the host registers its own.</summary>
    public static void AddAi(IServiceCollection services)
    {
        foreach (var setting in AiSettings.All)
        {
            services.AddKernelSetting(setting);
        }

        services.AddConnectionCheck(AiConnectionService.ConnectionId);
        services.TryAddScoped<IAiGateway, NoAiGateway>();
        services.TryAddScoped(sp => new AiConnectionService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<SettingsStore>(), sp.GetRequiredService<ISecretProtector>(),
            sp.GetRequiredService<IAuditLog>(), sp.GetRequiredService<IAiGateway>(), sp.GetRequiredService<ConnectionChecks>()));
    }
}
