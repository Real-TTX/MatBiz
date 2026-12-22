using System.Collections.Concurrent;
using System.Net;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Modules;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Tests.Events;

/// <summary>
/// The app of the event tests: two modules with an outbox of their own (<c>alpha</c> and <c>beta</c>, the databases of the module tests), each
/// with a handler of <c>alpha.thing.saved</c>, alpha also one for every event; a test <see cref="IEventTopology"/> that can switch a module off
/// per company (<see cref="EventProbe.Off"/>); a receiver of webhooks in memory (<see cref="Receiver"/>) and the API of K-07 under
/// <c>/api/apps/v1</c> (K-16 mounts it in the product).
/// </summary>
public sealed class EventsFactory : BizFactory
{
    public EventsFactory()
        : this(new EventProbe(), new WebhookReceiver())
    {
    }

    private EventsFactory(EventProbe probe, WebhookReceiver receiver)
        : base(services =>
        {
            services.AddSingleton(probe);
            services.AddBizModule(new EventAlphaModule());
            services.AddBizModule(new EventBetaModule());
            services.RemoveAll<IEventTopology>();
            services.AddSingleton<IEventTopology>(sp => new SwitchableTopology(new ModuleEventTopology(sp.GetRequiredService<IModules>(), sp.GetServices<BizContextType>(), sp.GetRequiredService<IServiceScopeFactory>()), probe));
            services.AddHttpClient(WebhookSender.ClientName).ConfigurePrimaryHttpMessageHandler(() => receiver);
            services.AddSingleton<IStartupFilter, EventsApiEndpoints>();
        })
    {
        Probe = probe;
        Receiver = receiver;
    }

    /// <summary>What the handlers saw and what they are told to do.</summary>
    public EventProbe Probe { get; }

    /// <summary>Every request to a webhook.</summary>
    public WebhookReceiver Receiver { get; }

    /// <summary>The dispatcher.</summary>
    public EventDispatcher Dispatcher => Services.GetRequiredService<EventDispatcher>();

    /// <summary>The sender of the webhooks.</summary>
    public WebhookSender Sender => Services.GetRequiredService<WebhookSender>();

    /// <summary>Saves a thing in alpha's (or beta's) database in <paramref name="companyId"/> and publishes its event there; returns the event's id.</summary>
    public Task<Guid> PublishAsync(long companyId, string title, bool inBeta = false) => AsAsync(TestActors.Admin(companyId), async sp =>
    {
        BizDbContext db = inBeta ? sp.GetRequiredService<BetaDbContext>() : sp.GetRequiredService<AlphaDbContext>();
        db.Add(new Thing { Title = title });
        var before = db.OutboxMessage.Local.ToList();
        db.Publish(inBeta ? EventBetaModule.Saved : EventAlphaModule.Saved, 1, new ThingSaved(Guid.Empty, title, 1));
        var message = db.OutboxMessage.Local.Except(before).Single();
        await db.SaveChangesAsync();
        return message.EventId;
    });

    /// <summary>The outbox row of <paramref name="eventId"/> in alpha's (or beta's) schema.</summary>
    internal Task<OutboxMessage> OutboxAsync(Guid eventId, bool inBeta = false) => AsAsync(TestActors.System(null), async sp =>
    {
        BizDbContext db = inBeta ? sp.GetRequiredService<BetaDbContext>() : sp.GetRequiredService<AlphaDbContext>();
        return await db.OutboxMessage.AsNoTracking().SingleAsync(m => m.EventId == eventId);
    });

    private sealed class EventsApiEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.MapWhen(
                c => c.Request.Path.StartsWithSegments("/api/apps/v1/events", StringComparison.Ordinal)
                     || c.Request.Path.StartsWithSegments("/api/apps/v1/webhooks", StringComparison.Ordinal),
                branch =>
                {
                    branch.UseRouting();
                    branch.UseEndpoints(e => EventsApi.Map(e.MapGroup("/api/apps/v1")));
                });
            next(app);
        };
    }
}

/// <summary>The test classes that share one <see cref="EventsFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class EventsCollection : ICollectionFixture<EventsFactory>
{
    public const string Name = "events";
}

/// <summary>The payload of the test events.</summary>
/// <param name="Id">The thing (empty in the tests).</param>
/// <param name="Title">Its title: the tests find their events by it.</param>
/// <param name="Count">A number.</param>
public sealed record ThingSaved(Guid Id, string Title, int Count);

/// <summary>Alpha: publishes <see cref="Saved"/>; <see cref="AlphaHandler"/> gets it, <see cref="EveryHandler"/> gets every event.</summary>
public sealed class EventAlphaModule : BizModule
{
    public const string Saved = "alpha.thing.saved";

    public override string Id => "alpha";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 10;

    public override void Describe(ModuleBuilder module) => module
        .Database<AlphaDbContext>()
        .Event<ThingSaved>(Saved, 1, "alpha.Event.Saved")
        .On<AlphaHandler>(Saved)
        .On<EveryHandler>("*");
}

/// <summary>Beta: publishes <see cref="Saved"/> and handles alpha's event with <see cref="BetaHandler"/>.</summary>
public sealed class EventBetaModule : BizModule
{
    public const string Saved = "beta.thing.saved";

    public override string Id => "beta";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 20;

    public override void Describe(ModuleBuilder module) => module
        .Database<BetaDbContext>()
        .Event<ThingSaved>(Saved, 1, "beta.Event.Saved")
        .On<BetaHandler>(EventAlphaModule.Saved);
}

/// <summary>Alpha's handler of its own event.</summary>
public sealed class AlphaHandler(EventProbe probe, IBizHost host) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct) => probe.Handle("alpha", envelope, host.Actor);
}

/// <summary>Beta's handler of alpha's event.</summary>
public sealed class BetaHandler(EventProbe probe, IBizHost host) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct) => probe.Handle("beta", envelope, host.Actor);
}

/// <summary>Alpha's handler of every event.</summary>
public sealed class EveryHandler(EventProbe probe, IBizHost host) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct) => probe.Handle("every", envelope, host.Actor);
}

/// <summary>What the test handlers saw, which of them fail and which module is off in which company.</summary>
public sealed class EventProbe
{
    /// <summary>Every call: handler, envelope, the actor it ran as.</summary>
    public ConcurrentQueue<(string Handler, EventEnvelope Envelope, BizActor Actor)> Calls { get; } = new();

    /// <summary>Handler and title of the events it fails on.</summary>
    public ConcurrentDictionary<(string Handler, string Title), bool> Failing { get; } = new();

    /// <summary>Module and company that the test topology says are off.</summary>
    public ConcurrentDictionary<(string Module, long Company), bool> Off { get; } = new();

    /// <summary>The calls of <paramref name="handler"/> with <paramref name="eventId"/>.</summary>
    public int CallsOf(string handler, Guid eventId) => Calls.Count(c => c.Handler == handler && c.Envelope.Id == eventId);

    internal Task Handle(string handler, EventEnvelope envelope, BizActor actor)
    {
        Calls.Enqueue((handler, envelope, actor));
        var title = envelope.Data.ValueKind == System.Text.Json.JsonValueKind.Object && envelope.Data.TryGetProperty("title", out var t) ? t.GetString() ?? string.Empty : string.Empty;
        return Failing.ContainsKey((handler, title)) ? throw new InvalidOperationException($"{handler} fails on purpose") : Task.CompletedTask;
    }
}

/// <summary>The register's topology, but a module the probe names is off in that company.</summary>
internal sealed class SwitchableTopology(IEventTopology inner, EventProbe probe) : IEventTopology
{
    public IReadOnlyList<OutboxDefinition> Outboxes => inner.Outboxes;

    public IReadOnlyList<EventDefinition> Events => inner.Events;

    public IReadOnlyList<EventSubscription> Subscriptions => inner.Subscriptions;

    public bool IsEnabled(string moduleId, long? companyId) =>
        !(companyId is { } company && probe.Off.ContainsKey((moduleId, company))) && inner.IsEnabled(moduleId, companyId);
}

/// <summary>
/// A receiver of webhooks in memory: keeps every request with its headers and body and answers 200, unless the host of the address is
/// <c>wrong.test</c> (500). Never disposed by the HTTP client factory.
/// </summary>
public sealed class WebhookReceiver : HttpMessageHandler
{
    /// <summary>The requests: address, headers (name → value), body.</summary>
    public ConcurrentQueue<(Uri Url, Dictionary<string, string> Headers, string Body)> Requests { get; } = new();

    /// <summary>The requests of the delivery of <paramref name="eventId"/>.</summary>
    public IReadOnlyList<(Uri Url, Dictionary<string, string> Headers, string Body)> Of(Guid eventId) =>
        [.. Requests.Where(r => r.Headers.TryGetValue("X-MatBiz-Delivery", out var id) && id == eventId.ToString())];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue((request.RequestUri!, headers, body));
        return new HttpResponseMessage(request.RequestUri!.Host == "wrong.test" ? HttpStatusCode.InternalServerError : HttpStatusCode.OK);
    }

    protected override void Dispose(bool disposing)
    {
        // shared by every client of the factory for the life of the test app
    }
}
