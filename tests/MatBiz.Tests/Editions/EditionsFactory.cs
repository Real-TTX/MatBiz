using System.Collections.Concurrent;
using System.Reflection;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Editions;

/// <summary>
/// The app of the industry tests: the test modules <c>shop</c> (core: a value list, a kind of record with custom fields, three settings, a
/// number range, a menu entry titled <c>numbers.Title</c>), <c>pay</c> (extension), <c>till</c> (extension that requires pay), <c>extra</c>
/// (core, named by no industry) and <c>bonus</c> (extension); the industries <c>probe</c>, <c>second</c> and the broken one from
/// <c>Editions/Files</c> (whose names come from this project's <c>Resources/Texts</c>).
/// </summary>
public sealed class EditionsFactory : BizFactory
{
    static EditionsFactory() => TextCatalog.AddSource(typeof(EditionsFactory).Assembly);

    public EditionsFactory()
        : base(services =>
        {
            foreach (var module in new IBizModule[] { new ShopModule(), new PayModule(), new TillModule(), new ExtraModule(), new BonusModule() })
            {
                services.AddBizModule(module);
            }

            foreach (var (name, json) in Files())
            {
                services.AddSingleton(new EditionSource(name, json));
            }
        })
    {
    }

    /// <summary>What the test modules saw (one for the process).</summary>
    public static EditionProbe Probe { get; } = new();

    /// <summary>The files of <c>Editions/Files</c> by name (<c>probe.json</c> …).</summary>
    public static IReadOnlyList<(string Name, string Json)> Files()
    {
        var assembly = typeof(EditionsFactory).Assembly;
        const string prefix = "MatBiz.Tests.Editions.Files.";
        return
        [
            .. assembly.GetManifestResourceNames().Where(r => r.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal)
                .Select(r => (r[prefix.Length..], Read(assembly, r))),
        ];
    }

    /// <summary>The industries as <paramref name="actor"/>.</summary>
    public Task<T> EditionsAsync<T>(BizActor actor, Func<EditionService, Task<T>> action) =>
        AsAsync(actor, sp => action(sp.GetRequiredService<EditionService>()));

    /// <summary>The page's modules as <paramref name="actor"/>.</summary>
    public Task<T> ModulesAsync<T>(BizActor actor, Func<ModuleCatalogService, Task<T>> action) =>
        AsAsync(actor, sp => action(sp.GetRequiredService<ModuleCatalogService>()));

    /// <summary>A company of its own, with its core modules (shop, extra, sample) on.</summary>
    public async Task<long> NewCompanyAsync(string name) => (await CreateCompanyAsync(name + " " + Guid.NewGuid().ToString("N")[..6])).Id;

    private static string Read(Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>The test classes that share one <see cref="EditionsFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class EditionsCollection : ICollectionFixture<EditionsFactory>
{
    public const string Name = "editions";
}

/// <summary>What the test modules saw: every <c>OnEnabledAsync</c> by company, in order.</summary>
public sealed class EditionProbe
{
    public ConcurrentQueue<(long Company, string Module)> Enabled { get; } = new();

    /// <summary>The modules switched on in <paramref name="company"/>, in order.</summary>
    public IReadOnlyList<string> EnabledIn(long company) => [.. Enabled.Where(e => e.Company == company).Select(e => e.Module)];
}

/// <summary>A test module that notes its <c>OnEnabledAsync</c>.</summary>
public abstract class EditionTestModule : BizModule
{
    public override Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        EditionsFactory.Probe.Enabled.Enqueue((context.CompanyId, Id));
        return Task.CompletedTask;
    }
}

/// <summary>A core module with a value list, custom fields, settings, a number range and a menu entry.</summary>
public sealed class ShopModule : EditionTestModule
{
    public override string Id => "shop";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 10;

    public override void Describe(ModuleBuilder module) => module
        .Menu(new MenuEntry("numbers.Title", "/shop", "store"))
        .Lookup("shop.group", "sample.Lookup.Mood", new LookupSeed("walkin", "sample.Mood.Good"))
        .CustomFields("shop.order", "sample.Fields.Note")
        .Setting(new SettingDefinition("shop.mode", "sample.Setting.Layout", SettingType.Select)
        {
            Default = "net",
            Options = [new SettingOption("net", "sample.Setting.Layout.Cards"), new SettingOption("gross", "sample.Setting.Layout.Table")],
        })
        .Setting(new SettingDefinition("shop.days", "sample.Setting.MaxNotes", SettingType.Number) { Default = "14", Min = 1, Max = 90 })
        .Setting(new SettingDefinition("shop.tips", "sample.Setting.Forward", SettingType.Bool) { Default = "false" })
        .NumberRange("shop.receipt", "numbers.Column.Name", "B-{NNNN}")
        .Tile<ShopTile>();
}

/// <summary>An extension in Finance.</summary>
public sealed class PayModule : EditionTestModule
{
    public override string Id => "pay";

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Finance;

    public override int Order => 20;

    public override void Describe(ModuleBuilder module) => module.Menu(new MenuEntry("pay.Menu.Pay", "/pay", "currency"));
}

/// <summary>An extension in Sales that requires pay.</summary>
public sealed class TillModule : EditionTestModule
{
    public override string Id => "till";

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 5;

    public override IReadOnlyList<string> Requires => ["pay"];

    public override void Describe(ModuleBuilder module) => module.Menu(new MenuEntry("till.Menu.Till", "/till", "calculator"));
}

/// <summary>A core module no industry names.</summary>
public sealed class ExtraModule : EditionTestModule
{
    public override string Id => "extra";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 40;
}

/// <summary>An extension the probe industry recommends.</summary>
public sealed class BonusModule : EditionTestModule
{
    public override string Id => "bonus";

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Goods;

    public override int Order => 50;
}

/// <summary>Actors of the industry tests.</summary>
public static class EditionActors
{
    /// <summary>A person who may switch the modules (and nothing else).</summary>
    public static BizActor Manager(long company, string language = "de") =>
        TestActors.Person(company, KernelRights.ModulesManage) with { Language = language };

    /// <summary>A member without rights.</summary>
    public static BizActor Member(long company, string language = "de") => TestActors.Person(company) with { Language = language };
}

/// <summary>The tile of the shop on "Heute" (<c>shop.tile</c>), which the industry <c>probe</c> puts first (K-18).</summary>
public sealed class ShopTile : ITile
{
    public string Id => "shop.tile";

    public string? Permission => null;

    public TileSize Size => TileSize.Small;

    public int Order => 500;

    public Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct) =>
        Task.FromResult<TileDto?>(new TileDto(Id, TileKind.Kpi, "Laden") { Kpi = new KpiTile("1") });
}
