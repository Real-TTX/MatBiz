using MatBiz.Host.Connections.Cards;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Support;

/// <summary>
/// Pages as someone without a database and without a sign-in: the app's <see cref="IBizHost"/> with a fixed actor (the standalone host for everything else).
/// F-06 brings the full door (<c>ClientAs</c>); this is the small one for the shell's own tests.
/// </summary>
public static class Acting
{
    /// <summary>An administrator: has every right.</summary>
    public static BizActor Admin { get; } = BizActor.Nobody with { PersonId = 1, DisplayName = "Admin", IsAdmin = true };

    /// <summary>A person who is no administrator.</summary>
    public static BizActor Person { get; } = BizActor.Nobody with { PersonId = 2, DisplayName = "Person" };

    /// <summary>
    /// The app of <paramref name="app"/> whose requests all run as <paramref name="actor"/>. The cards of the core on the page of the connections (C-10) count
    /// people, devices and backups in the database, so they are away here; <c>ConnectionCardTests</c> has them.
    /// </summary>
    public static WebApplicationFactory<Program> As(this TestApp app, BizActor actor) =>
        app.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddScoped<IBizHost>(sp => new FixedActorHost(ActivatorUtilities.CreateInstance<StandaloneBizHost>(sp), actor));
            foreach (var card in services.Where(s => s.ServiceType == typeof(IConnectionCard) && s.ImplementationType?.Namespace == typeof(IdentityCard).Namespace).ToList())
            {
                services.Remove(card);
            }
        }));

    private sealed class FixedActorHost(IBizHost inner, BizActor actor) : IBizHost
    {
        public BizActor Actor => actor;

        public TimeProvider Clock => inner.Clock;

        public string ConnectionString => inner.ConnectionString;

        public string DataDirectory => inner.DataDirectory;

        public string BasePath => inner.BasePath;

        public string Layout => inner.Layout;

        public IDisposable RunAs(BizActor other) => inner.RunAs(other);
    }
}

/// <summary>Variables of the environment for the start of an app (<c>Program</c> reads them while it starts), put back at the end.</summary>
public sealed class EnvironmentScope : IDisposable
{
    private readonly Dictionary<string, string?> _before;

    public EnvironmentScope(IReadOnlyDictionary<string, string?> variables)
    {
        _before = variables.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        foreach (var (name, value) in variables)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    public void Dispose()
    {
        foreach (var (name, value) in _before)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }
}
