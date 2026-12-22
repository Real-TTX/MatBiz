using System.Net;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Events;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Events;

/// <summary>The registration of the delivery of events and of the webhooks (K-07).</summary>
public static class EventServices
{
    /// <summary>
    /// The kernel's part of the catalogue (the events of companies and the webhook test), <see cref="IEventTopology"/> from the
    /// register, <see cref="IEventPublisher"/>, <see cref="IEventCatalog"/>, the services of the pages (secrets through K-09's <see cref="ISecretProtector"/>), the HTTP client of the webhooks
    /// and the two background services <see cref="EventDispatcher"/> and <see cref="WebhookSender"/>. The host
    /// registers data protection with its key ring (<c>{data}/keys</c>).
    /// </summary>
    internal static void AddEvents(IServiceCollection services)
    {
        services.DescribeKernel(kernel => kernel
            .Event<CompanyEvent>(CompanyEvents.Created, CompanyEvents.Version, "events.Event.CompanyCreated")
            .Event<CompanyEvent>(CompanyEvents.Changed, CompanyEvents.Version, "events.Event.CompanyChanged")
            .Event<CompanyEvent>(CompanyEvents.Deactivated, CompanyEvents.Version, "events.Event.CompanyDeactivated")
            .Event<WebhookTestEvent>(WebhookEvents.Test, WebhookEvents.Version, "events.Event.WebhookTest"));

        services.TryAddSingleton<IEventTopology>(sp => new ModuleEventTopology(sp.GetRequiredService<IModules>(), sp.GetServices<BizContextType>(), sp.GetRequiredService<IServiceScopeFactory>()));
        services.TryAddSingleton<EventParties>();
        services.AddDatabaseCache<EventParties>();
        services.TryAddScoped<IEventPublisher>(sp => new KernelEventPublisher(sp.GetRequiredService<KernelDbContext>()));
        services.TryAddScoped<IEventCatalog>(sp => new ModuleEventCatalog(sp.GetRequiredService<IEventTopology>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IModules>()));
        services.TryAddScoped<IWebhookQueue>(sp => new WebhookQueue(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<ISecretProtector>()));
        services.TryAddScoped(sp => new EventLogService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IEventTopology>(), sp));
        services.TryAddScoped(sp => new WebhookService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<ISecretProtector>(),
            sp.GetRequiredService<IEventCatalog>(), sp.GetRequiredService<EventParties>(), sp));
        services.TryAddSingleton(sp => new EventCleanup(
            sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<IEventTopology>(), sp.GetRequiredService<TimeProvider>()));

        services.AddHttpClient(WebhookSender.ClientName, client =>
            {
                client.Timeout = WebhookSender.Timeout;

                // only the status of an answer counts: never keep more of its body (a receiver that sends without end)
                client.MaxResponseContentBufferSize = WebhookSender.MaxAnswerBytes;
                client.DefaultRequestHeaders.UserAgent.Clear();
                client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", WebhookSender.UserAgent);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None });

        services.TryAddSingleton(sp => new EventDispatcher(
            sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<IEventTopology>(), sp.GetRequiredService<EventParties>(),
            sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<EventDispatcher>>()));
        services.TryAddSingleton<WebhookSender>();
        services.AddHostedService(sp => sp.GetRequiredService<EventDispatcher>());
        services.AddHostedService(sp => sp.GetRequiredService<WebhookSender>());
    }
}
