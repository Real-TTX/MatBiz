using System.Collections.Concurrent;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Support;
using MatBiz.Web.Pages.Shared.Home;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Home;

/// <summary>
/// The app of the tests of "Heute" (K-18): two test modules, both extensions (off until a test switches them on), with one test tile per kind:
/// <c>tileone</c> has a key figure and a chart and the right <see cref="TileOneModule.Read"/>, <c>tiletwo</c> a list, rows with meters and
/// <c>tiletwo.flaky</c>, which fails or hangs when <see cref="TileProbe"/> says so. The probe also keeps the context each tile was asked with.
/// </summary>
public sealed class HomeFactory : BizFactory
{
    public HomeFactory()
        : base(services =>
        {
            // registered in the opposite order of their places: the order of the tiles comes from the modules and the tiles, not from here
            services.AddBizModule(new TileTwoModule());
            services.AddBizModule(new TileOneModule());
            services.AddSingleton<TileProbe>();
        })
    {
    }

    /// <summary>What the test tiles are told and what they saw.</summary>
    public TileProbe Probe => Services.GetRequiredService<TileProbe>();

    /// <summary>How the page draws its charts.</summary>
    public HomeViewOptions View => Services.GetRequiredService<HomeViewOptions>();

    /// <summary>A company with every core module and both test modules on.</summary>
    public async Task<TestCompany> CompanyWithTilesAsync(string name)
    {
        var company = await CreateCompanyAsync(name + " " + Guid.NewGuid().ToString("N")[..6]);
        await SwitchAsync(company.Id, TileOneModule.ModuleKey, true);
        await SwitchAsync(company.Id, TileTwoModule.ModuleKey, true);
        return company;
    }

    /// <summary>Switches <paramref name="module"/> in <paramref name="company"/> on or off.</summary>
    public Task SwitchAsync(long company, string module, bool on) =>
        AsAsync(TestActors.Admin(company), sp => on
            ? sp.GetRequiredService<ModuleSwitchService>().EnableAsync(module, false)
            : sp.GetRequiredService<ModuleSwitchService>().DisableAsync(module));

    /// <summary>"Heute" as <paramref name="actor"/>.</summary>
    public Task<HomeDto> HomeAsync(BizActor actor, HomePeriod? period = null) =>
        AsAsync(actor, sp => sp.GetRequiredService<IHome>().LoadAsync(period));

    /// <summary>The ids of the tiles of the test modules and the card "Zu erledigen" (the sample module brings its own), in order.</summary>
    public static IReadOnlyList<string> TestIds(HomeDto home) =>
        [.. home.Tiles.Select(t => t.Id).Where(id => id.StartsWith("tile", StringComparison.Ordinal) || id == "kernel.todos")];
}

/// <summary>The test classes that share one <see cref="HomeFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class HomeCollection : ICollectionFixture<HomeFactory>
{
    public const string Name = "home";
}

/// <summary>What the test tiles are told to do and what they saw.</summary>
public sealed class TileProbe
{
    /// <summary>The company whose flaky tile throws.</summary>
    public ConcurrentDictionary<long, bool> Failing { get; } = new();

    /// <summary>The company whose flaky tile waits until it is cancelled.</summary>
    public ConcurrentDictionary<long, bool> Hanging { get; } = new();

    /// <summary>The company whose flaky tile reads from the database for some seconds and does not hear that it is cancelled.</summary>
    public ConcurrentDictionary<long, bool> Reading { get; } = new();

    /// <summary>Set once the hanging tile waits.</summary>
    public TaskCompletionSource Waiting { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The context each tile was last asked with, per company and tile.</summary>
    public ConcurrentDictionary<(long Company, string Tile), TileContext> Asked { get; } = new();
}

/// <summary>The first test module: a key figure and a chart, both only with <see cref="Read"/>.</summary>
public sealed class TileOneModule : BizModule
{
    public const string ModuleKey = "tileone";

    public const string Read = "tileone.figures.read";

    public override string Id => ModuleKey;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Finance;

    public override int Order => 10;

    public override void Describe(ModuleBuilder module) => module
        .Right(Read, "tileone.Right.Read", RightLevel.Viewer)
        .Tile<OneChartTile>()
        .Tile<OneKpiTile>();
}

/// <summary>The second test module: a list, rows with meters and a flaky tile, for every member.</summary>
public sealed class TileTwoModule : BizModule
{
    public const string ModuleKey = "tiletwo";

    public override string Id => ModuleKey;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Goods;

    public override int Order => 20;

    public override void Describe(ModuleBuilder module) => module
        .Tile<TwoListTile>()
        .Tile<TwoMeterTile>()
        .Tile<TwoFlakyTile>();
}

/// <summary>A test tile that notes its context.</summary>
public abstract class TestTile(IBizHost host, TileProbe probe) : ITile
{
    public abstract string Id { get; }

    public virtual string? Permission => null;

    public abstract TileSize Size { get; }

    public abstract int Order { get; }

    protected IBizHost Host => host;

    protected TileProbe Probe => probe;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        probe.Asked[(host.Actor.CompanyId ?? 0, Id)] = context;
        return await MakeAsync(context, ct);
    }

    protected abstract Task<TileDto?> MakeAsync(TileContext context, CancellationToken ct);
}

/// <summary><c>tileone.revenue</c>: a key figure with a change and a pill.</summary>
public sealed class OneKpiTile(IBizHost host, TileProbe probe) : TestTile(host, probe)
{
    public override string Id => "tileone.revenue";

    public override string? Permission => TileOneModule.Read;

    public override TileSize Size => TileSize.Small;

    public override int Order => 10;

    protected override Task<TileDto?> MakeAsync(TileContext context, CancellationToken ct) =>
        Task.FromResult<TileDto?>(new TileDto(Id, TileKind.Kpi, "Umsatz im Zeitraum")
        {
            Icon = "currency",
            Href = "/tileone",
            Kpi = new KpiTile(context.Money(48920m), "+12,4 %", TileTone.Ok, "zum Vormonat", "3 offen", TileTone.Warn) { RawValue = 48920m, RawDelta = 0.124m },
        });
}

/// <summary><c>tileone.chart</c>: bars of three months, this year against the one before.</summary>
public sealed class OneChartTile(IBizHost host, TileProbe probe) : TestTile(host, probe)
{
    public override string Id => "tileone.chart";

    public override string? Permission => TileOneModule.Read;

    public override TileSize Size => TileSize.Wide;

    public override int Order => 50;

    protected override Task<TileDto?> MakeAsync(TileContext context, CancellationToken ct) =>
        Task.FromResult<TileDto?>(new TileDto(Id, TileKind.Chart, "Umsatz netto")
        {
            Href = "/tileone/Reports",
            MoreText = "Auswertungen",
            Chart = new ChartTile(
                ChartType.Bar,
                ["Jan", "Feb", "Mär"],
                [
                    new ChartSeries("2026", [100m, 200m, 50m], ["100,00 €", "200,00 €", "50,00 €"]),
                    new ChartSeries("2025", [80m, 150m, 120m], ["80,00 €", "150,00 €", "120,00 €"], IsComparison: true),
                ])
            { Partial = 2 },
        });
}

/// <summary><c>tiletwo.latest</c>: a list of seven rows (the page shows five) with a link and a pill.</summary>
public sealed class TwoListTile(IBizHost host, TileProbe probe) : TestTile(host, probe)
{
    public override string Id => "tiletwo.latest";

    public override TileSize Size => TileSize.Wide;

    public override int Order => 30;

    protected override Task<TileDto?> MakeAsync(TileContext context, CancellationToken ct) =>
        Task.FromResult<TileDto?>(new TileDto(Id, TileKind.List, "Letzte Belege")
        {
            Href = "/tiletwo",
            MoreText = "Alle Belege",
            List = new ListTile(
                [new ListColumn("Beleg"), new ListColumn("Kunde"), new ListColumn("Brutto", IsNumber: true)],
                [.. Enumerable.Range(1, 7).Select(i => new ListRow(["RE-" + i, "Kunde " + i, i + ",00 €"], "/tiletwo/" + i, i == 1 ? "Bezahlt" : null, TileTone.Ok))]),
        });
}

/// <summary><c>tiletwo.stock</c>: rows with meters (below the reorder level).</summary>
public sealed class TwoMeterTile(IBizHost host, TileProbe probe) : TestTile(host, probe)
{
    public override string Id => "tiletwo.stock";

    public override TileSize Size => TileSize.Wide;

    public override int Order => 40;

    protected override Task<TileDto?> MakeAsync(TileContext context, CancellationToken ct) =>
        Task.FromResult<TileDto?>(new TileDto(Id, TileKind.Meter, "Unter Meldebestand")
        {
            Meter = new MeterTile([new MeterRow("Lautsprecherkabel", "A-00214 · Hauptlager", 2, 10, TileTone.Error, "2 / 10")]),
        });
}

/// <summary><c>tiletwo.flaky</c>: a small figure, or an error, or a wait for ever, as <see cref="TileProbe"/> says.</summary>
public sealed class TwoFlakyTile(IBizHost host, TileProbe probe, IServiceProvider services) : TestTile(host, probe)
{
    public override string Id => "tiletwo.flaky";

    public override TileSize Size => TileSize.Small;

    public override int Order => 20;

    protected override async Task<TileDto?> MakeAsync(TileContext context, CancellationToken ct)
    {
        var company = Host.Actor.CompanyId ?? 0;
        if (Probe.Failing.ContainsKey(company))
        {
            throw new InvalidOperationException("The flaky tile is broken.");
        }

        if (Probe.Hanging.ContainsKey(company))
        {
            Probe.Waiting.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        }

        if (Probe.Reading.ContainsKey(company))
        {
            var reading = services.GetRequiredService<KernelDbContext>().Database.ExecuteSqlRawAsync("SELECT pg_sleep(3)", CancellationToken.None);
            Probe.Waiting.TrySetResult();
            await reading;
        }

        return new TileDto(Id, TileKind.Kpi, "Wackelig") { Kpi = new KpiTile("7") };
    }
}
