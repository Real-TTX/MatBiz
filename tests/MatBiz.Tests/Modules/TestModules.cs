using System.Collections.Concurrent;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Modules;

/// <summary>
/// The modules of the tests, never in the product: <c>alpha</c> (core module with a database, a right, a menu entry and two features),
/// <c>beta</c> (extension that requires alpha: database, right, menu entry, feature, a read contract and a job) and <c>gamma</c> (extension that
/// uses alpha); <c>delta</c> (a core module) is the one that "comes with an update". They report to <see cref="ModuleProbe"/>.
/// </summary>
public abstract class TestModule : BizModule
{
    public override ModuleArea Area => ModuleArea.Operations;

    public override Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        context.Services.GetService<ModuleProbe>()?.Enabled(Id, context);
        return Task.CompletedTask;
    }
}

/// <summary>A core module.</summary>
public sealed class AlphaModule : TestModule
{
    public const string Read = "alpha.things.read";

    public override string Id => "alpha";

    public override ModuleTier Tier => ModuleTier.Core;

    public override int Order => 10;

    public override void Describe(ModuleBuilder module) => module
        .Database<AlphaDbContext>()
        .Right(Read, "alpha.Right.Read", RightLevel.Viewer)
        .Menu(new MenuEntry("alpha.Menu.Things", "/alpha", "layers", Read, 1, [new MenuEntry("alpha.Menu.New", "/alpha/Edit", "plus")]))
        .Feature("alpha.basic")
        .Feature<ProbeCondition>("alpha.maybe");
}

/// <summary>An extension that requires alpha.</summary>
public sealed class BetaModule : TestModule
{
    public const string Write = "beta.things.write";

    public override string Id => "beta";

    public override ModuleTier Tier => ModuleTier.Extension;

    public override int Order => 20;

    public override IReadOnlyList<string> Requires => ["alpha"];

    public override void Describe(ModuleBuilder module) => module
        .Database<BetaDbContext>()
        .Right(Write, "beta.Right.Write", RightLevel.Staff)
        .Menu(new MenuEntry("beta.Menu.Things", "/beta", "layers"))
        .Feature("beta.extra")
        .Feature<ReaderCondition>("beta.reads")
        .Provides<IBetaReader, BetaReader>()
        .Job<BetaJob>(TimeSpan.FromHours(1));

    public override void ConfigureServices(IServiceCollection services, ModuleContext context) =>
        services.AddContractFallback<IBetaReader, NoBetaReader>();
}

/// <summary>An extension that uses alpha when it is on.</summary>
public sealed class GammaModule : TestModule
{
    public override string Id => "gamma";

    public override ModuleTier Tier => ModuleTier.Extension;

    public override int Order => 30;

    public override IReadOnlyList<string> Uses => ["alpha"];
}

/// <summary>A core module that comes with an update.</summary>
public sealed class DeltaModule : TestModule
{
    public override string Id => "delta";

    public override ModuleTier Tier => ModuleTier.Core;

    public override int Order => 40;
}

/// <summary>A read contract of beta.</summary>
public interface IBetaReader
{
    /// <summary>Who answers.</summary>
    string Who { get; }
}

/// <summary>Beta's implementation.</summary>
public sealed class BetaReader : IBetaReader
{
    public string Who => "beta";
}

/// <summary>The empty implementation while beta is off.</summary>
public sealed class NoBetaReader : IBetaReader
{
    public string Who => "nobody";
}

/// <summary>Beta's job: notes the company it ran in.</summary>
public sealed class BetaJob(IBizHost host, ModuleProbe probe) : IModuleJob
{
    public Task RunAsync(CancellationToken ct)
    {
        probe.Jobs.Enqueue(host.Actor.CompanyId ?? -1);
        return Task.CompletedTask;
    }
}

/// <summary>The condition of <c>alpha.maybe</c>: <see cref="ModuleProbe.Condition"/>.</summary>
public sealed class ProbeCondition(ModuleProbe probe) : IFeatureCondition
{
    public Task<bool> IsAvailableAsync(long companyId, CancellationToken ct) => Task.FromResult(probe.Condition);
}

/// <summary>The condition of <c>beta.reads</c>: the contract it is made with is beta's, not the empty one of nobody's company.</summary>
public sealed class ReaderCondition(IBetaReader reader) : IFeatureCondition
{
    public Task<bool> IsAvailableAsync(long companyId, CancellationToken ct) => Task.FromResult(reader.Who == "beta");
}

/// <summary>What the test modules saw, and what they are told to do (fail, say yes).</summary>
public sealed class ModuleProbe
{
    /// <summary>Every <c>OnEnabledAsync</c>: module, company, first time, the company the actor worked in.</summary>
    public ConcurrentQueue<(string Module, long Company, bool FirstTime, long? ActorCompany)> Enables { get; } = new();

    /// <summary>The companies beta's job ran in.</summary>
    public ConcurrentQueue<long> Jobs { get; } = new();

    /// <summary>The modules whose <c>OnEnabledAsync</c> fails.</summary>
    public ConcurrentDictionary<string, bool> Failing { get; } = new(StringComparer.Ordinal);

    /// <summary>What <see cref="ProbeCondition"/> answers.</summary>
    public bool Condition { get; set; }

    /// <summary>The <c>OnEnabledAsync</c> of <paramref name="module"/> in <paramref name="company"/>.</summary>
    public IReadOnlyList<bool> EnablesOf(string module, long company) =>
        [.. Enables.Where(e => e.Module == module && e.Company == company).Select(e => e.FirstTime)];

    /// <summary>What happens while <c>OnEnabledAsync</c> of a module runs (the request behind the switch goes away).</summary>
    public Action<string>? During { get; set; }

    internal void Enabled(string module, ModuleEnableContext context)
    {
        During?.Invoke(module);
        var actor = context.Services.GetRequiredService<IBizHost>().Actor;
        Enables.Enqueue((module, context.CompanyId, context.IsFirstTime, actor.CompanyId));
        if (Failing.ContainsKey(module))
        {
            throw new InvalidOperationException($"{module} fails on purpose.");
        }
    }
}

/// <summary>A row of the test modules' databases (the same shape as the sample's note).</summary>
internal sealed class Thing : CompanyEntity
{
    public string Title { get; set; } = string.Empty;

    [NoAudit]
    public string Body { get; set; } = string.Empty;
}

/// <summary>Alpha's database, schema <c>alpha</c>.</summary>
internal sealed class AlphaDbContext(DbContextOptions<AlphaDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    public override string Schema => "alpha";

    public DbSet<Thing> Thing => Set<Thing>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Thing>(e => e.Property(x => x.Title).HasMaxLength(200));
}

/// <summary>Beta's database, schema <c>beta</c>.</summary>
internal sealed class BetaDbContext(DbContextOptions<BetaDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    public override string Schema => "beta";

    public DbSet<Thing> Thing => Set<Thing>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Thing>(e => e.Property(x => x.Title).HasMaxLength(200));
}

/// <summary>
/// The app with the test modules in its register (alpha, beta, gamma; <paramref name="more"/> after them) and a <see cref="ModuleProbe"/>;
/// <c>Modules:Sample</c> is on as in every <see cref="BizFactory"/>.
/// </summary>
public class ModuleFactory : BizFactory
{
    public ModuleFactory()
        : this(new ModuleProbe(), [])
    {
    }

    private ModuleFactory(ModuleProbe probe, IBizModule[] modules)
        : base(services => Install(services, probe, modules))
    {
        Probe = probe;
    }

    private ModuleFactory(ModuleProbe probe, IBizModule[] modules, TestDb database)
        : base(services => Install(services, probe, modules), database)
    {
        Probe = probe;
    }

    /// <summary>What the test modules saw.</summary>
    public ModuleProbe Probe { get; }

    /// <summary>The usual test modules.</summary>
    public static IBizModule[] Usual => [new AlphaModule(), new BetaModule(), new GammaModule()];

    /// <summary>An app with exactly <paramref name="modules"/>, in this order of registration.</summary>
    public static ModuleFactory With(params IBizModule[] modules) => new(new ModuleProbe(), modules);

    /// <summary>An app with exactly <paramref name="modules"/> on <paramref name="database"/>, which it leaves behind.</summary>
    public static ModuleFactory On(TestDb database, params IBizModule[] modules) => new(new ModuleProbe(), modules, database);

    /// <summary>The register.</summary>
    public IModules Modules => Services.GetRequiredService<IModules>();

    /// <summary>Switching, as <paramref name="actor"/>.</summary>
    public Task<T> SwitchAsync<T>(BizActor actor, Func<ModuleSwitchService, Task<T>> action) =>
        AsAsync(actor, sp => action(sp.GetRequiredService<ModuleSwitchService>()));

    private static void Install(IServiceCollection services, ModuleProbe probe, IBizModule[] modules)
    {
        services.AddSingleton(probe);
        foreach (var module in modules.Length == 0 ? Usual : modules)
        {
            services.AddBizModule(module);
        }
    }
}

/// <summary>The test classes that share one <see cref="ModuleFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class ModuleCollection : ICollectionFixture<ModuleFactory>
{
    public const string Name = "modules";
}
