using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Shell;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace MatBiz.Tests.Shell;

/// <summary>The menu as data (K-11): which entries a person sees, in which order, with which badge; no database.</summary>
public sealed class MenuTests
{
    private const long Company = 7;

    [Fact]
    public async Task The_menu_shows_only_modules_that_are_on_and_entries_the_person_may_see()
    {
        // shop and stock are on, money is off; the person may read the shop but not the stock
        var kit = new MenuKit(on: ["shop", "stock"]);
        var menu = await kit.BuildAsync(TestActors.Person(Company, ShopModule.Read));

        Assert.Equal(["/shop/Quotes", "/shop"], Hrefs(menu, ModuleArea.Sales));
        Assert.DoesNotContain(menu.Groups, g => g.Area == ModuleArea.Finance);
        Assert.DoesNotContain(menu.AllItems, i => i.Href.StartsWith("/stock", StringComparison.Ordinal));
        Assert.All(menu.AllItems.Where(i => i.Href.StartsWith("/shop", StringComparison.Ordinal)), i => Assert.Equal("shop", i.ModuleId));

        // with the right of the stock its entry comes; with the module on, money's entries too
        var more = await kit.BuildAsync(TestActors.Person(Company, ShopModule.Read, StockModule.Read));
        Assert.Contains(more.AllItems, i => i.Href == "/stock");
        var all = await new MenuKit(on: ["shop", "stock", "money"]).BuildAsync(TestActors.Admin(Company));
        Assert.Contains(all.Groups, g => g.Area == ModuleArea.Finance);

        // without a company no module is on: only the kernel's entries are left
        var none = await kit.BuildAsync(TestActors.Person(Company, ShopModule.Read) with { CompanyId = null });
        Assert.Empty(none.Groups);
        Assert.Equal(["today"], none.Top.Select(i => i.Key));

        // nobody has no menu at all
        var nobody = await kit.BuildAsync(BizActor.Nobody);
        Assert.Empty(nobody.AllItems);
    }

    [Fact]
    public async Task Groups_follow_the_order_of_the_areas_and_an_empty_group_is_left_out()
    {
        var kit = new MenuKit(on: ["shop", "stock", "money"]);
        var menu = await kit.BuildAsync(TestActors.Admin(Company));

        // the modules are registered money, stock, shop: the areas decide, not the order of registration
        Assert.Equal([ModuleArea.Sales, ModuleArea.Goods, ModuleArea.Finance], menu.Groups.Select(g => g.Area));
        Assert.Equal(["Verkauf", "Ware", "Finanzen"], menu.Groups.Select(g => g.Title));

        // inside an area the order of the entries counts
        Assert.Equal(["/shop/Quotes", "/shop"], Hrefs(menu, ModuleArea.Sales));

        // another order of the areas (K-06 lays the industry's over them): the seam decides
        var reversed = await new MenuKit(on: ["shop", "stock", "money"], areas: new ReversedAreas()).BuildAsync(TestActors.Admin(Company));
        Assert.Equal([ModuleArea.Finance, ModuleArea.Goods, ModuleArea.Sales], reversed.Groups.Select(g => g.Area));
        Assert.Equal("Heute", reversed.Groups[0].Title);

        // the administration: the kernel's entries in their order
        Assert.Equal(["modules", "connections", "settings"], menu.Manage.Select(i => i.Key));
        Assert.Equal(["Module", "Verbindungen", "Einstellungen"], menu.Manage.Select(i => i.Title));
    }

    /// <summary>The seam of the industries (B-02): an entry that is no use while a module is off is not drawn, and is there again with the module.</summary>
    [Fact]
    public async Task An_entry_is_left_out_while_the_module_it_needs_is_off()
    {
        var areas = new WithoutStock();
        var without = await new MenuKit(on: ["shop", "money"], areas: areas).BuildAsync(TestActors.Admin(Company));
        Assert.Equal(["/shop"], Hrefs(without, ModuleArea.Sales));

        var with = await new MenuKit(on: ["shop", "money", "stock"], areas: areas).BuildAsync(TestActors.Admin(Company));
        Assert.Equal(["/shop/Quotes", "/shop"], Hrefs(with, ModuleArea.Sales));
    }

    /// <summary>The seam of the industries (B-03): the entries it names stand first in their area, whatever order their modules gave them; the others and the other areas stay.</summary>
    [Fact]
    public async Task The_entries_an_industry_puts_first_stand_first_in_their_area()
    {
        var plain = await new MenuKit(on: ["shop", "money", "stock"]).BuildAsync(TestActors.Admin(Company));
        Assert.Equal(["/shop/Quotes", "/shop"], Hrefs(plain, ModuleArea.Sales));

        var first = await new MenuKit(on: ["shop", "money", "stock"], areas: new OrdersFirst()).BuildAsync(TestActors.Admin(Company));
        Assert.Equal(["/shop", "/shop/Quotes"], Hrefs(first, ModuleArea.Sales));
        Assert.Equal(Hrefs(plain, ModuleArea.Goods), Hrefs(first, ModuleArea.Goods));
    }

    /// <summary>The seam of the industries (B-04): the entries it names stand in the area it names, the others stay where their module is.</summary>
    [Fact]
    public async Task An_entry_an_industry_moves_stands_in_the_other_area()
    {
        var menu = await new MenuKit(on: ["shop", "money", "stock"], areas: new QuotesInOperations()).BuildAsync(TestActors.Admin(Company));
        Assert.Equal(["/shop"], Hrefs(menu, ModuleArea.Sales));
        Assert.Equal(["/shop/Quotes"], Hrefs(menu, ModuleArea.Operations));
    }

    [Fact]
    public async Task A_parent_without_a_visible_child_is_left_out()
    {
        var kit = new MenuKit(on: ["stock"]);

        // the parent "More" has one child that needs stock.secret
        var without = await kit.BuildAsync(TestActors.Person(Company, StockModule.Read));
        Assert.DoesNotContain(without.AllItems, i => i.Key == "stock.Menu.More");
        Assert.Contains(without.AllItems, i => i.Href == "/stock");

        var with = await kit.BuildAsync(TestActors.Person(Company, StockModule.Read, StockModule.Secret));
        var parent = Assert.Single(with.AllItems, i => i.Key == "stock.Menu.More");
        Assert.True(parent.IsParent);
        Assert.Equal(["/stock/More/Secret"], parent.Children.Select(c => c.Href));

        // a child without a right of its own shows with its parent; what is below a child is not drawn (one level deep)
        var open = await kit.BuildAsync(TestActors.Person(Company, StockModule.Read, StockModule.Secret));
        Assert.DoesNotContain(open.AllItems, i => i.Href == "/stock/More/Secret/Deeper");
    }

    [Fact]
    public void The_longest_matching_address_is_the_active_item()
    {
        var menu = new MenuDto(
            [Item("today", "/")],
            [new MenuGroupDto(ModuleArea.Sales, "Verkauf", [Item("a", "/shop"), Item("b", "/shop/Quotes"), Parent("p", "/shop/More", Item("c", "/shop/More/Lists"))])],
            [Item("settings", "/Settings", also: ["/Company"]), Item("connections", "/Settings/Connections")]);

        Assert.Equal("/", MenuPaths.ActiveHref(menu, "/"));
        Assert.Equal("/shop", MenuPaths.ActiveHref(menu, "/shop"));
        Assert.Equal("/shop", MenuPaths.ActiveHref(menu, "/shop/Edit"));
        Assert.Equal("/shop/Quotes", MenuPaths.ActiveHref(menu, "/shop/Quotes/Edit"));
        Assert.Equal("/shop/Quotes", MenuPaths.ActiveHref(menu, "/SHOP/quotes/"));
        Assert.Equal("/shop/More/Lists", MenuPaths.ActiveHref(menu, "/shop/More/Lists"));

        // a parent is no page; "/" only for "/"; a longer word is no child
        Assert.Equal("/shop", MenuPaths.ActiveHref(menu, "/shop/More"));
        Assert.Null(MenuPaths.ActiveHref(menu, "/shopping"));
        Assert.Null(MenuPaths.ActiveHref(menu, "/Account/Profile"));

        // the settings stand for /Company, but a page of the menu goes first
        Assert.Equal("/Settings", MenuPaths.ActiveHref(menu, "/Company/People"));
        Assert.Equal("/Settings/Connections", MenuPaths.ActiveHref(menu, "/Settings/Connections"));
        Assert.Equal("/Settings", MenuPaths.ActiveHref(menu, "/Settings/Numbers"));
        Assert.Equal("settings", MenuPaths.ActiveItem(menu, "/Company")?.Key);
    }

    [Fact]
    public void A_count_above_99_reads_99_plus()
    {
        Assert.Equal("99", MenuBadge.Count(99).Text);
        Assert.Equal("99+", MenuBadge.Count(100).Text);
        Assert.Equal("99+", MenuBadge.Count(12_345).Text);
        Assert.Equal("0", MenuBadge.Count(-3).Text);
        Assert.True(MenuBadge.Dot(MenuBadgeTone.Warn).IsDot);

        // the sum of a closed parent: the counts added up in the most urgent tone, a dot when a child is a dot
        var sum = MenuBadge.Sum([MenuBadge.Count(60, MenuBadgeTone.Info, "neu"), MenuBadge.Count(50, MenuBadgeTone.Error, "late"), null]);
        Assert.Equal(new MenuBadge("99+", MenuBadgeTone.Error, "neu, late"), sum);
        Assert.Equal(MenuBadge.Dot(MenuBadgeTone.Warn), MenuBadge.Sum([MenuBadge.Count(2), MenuBadge.Dot(MenuBadgeTone.Warn)]));
        Assert.Null(MenuBadge.Sum([]));
        Assert.Equal(MenuBadge.Count(5, MenuBadgeTone.Ok), MenuBadge.From(MenuBadge.Count(5, MenuBadgeTone.Ok).ToDto()));
    }

    [Fact]
    public async Task A_core_entry_without_its_page_is_hidden()
    {
        // the page "Modules" (K-06) is not there: its entry does not show, the others do
        var kit = new MenuKit(on: ["shop"], pages: new Pages("/Index", "/Settings/Index", "/Settings/Connections/Index"));
        var menu = await kit.BuildAsync(TestActors.Admin(Company));
        Assert.Equal(["connections", "settings"], menu.Manage.Select(i => i.Key));
        Assert.Equal(["/Settings/Connections", "/Settings"], menu.Manage.Select(i => i.Href));
        Assert.Equal("/", Assert.Single(menu.Top).Href);

        // a right or a condition of an entry hides it, too: the connections are for administrators, "Modules" needs its right
        var all = new MenuKit(on: ["shop"]);
        var person = await all.BuildAsync(TestActors.Person(Company, KernelRights.ModulesManage));
        Assert.Equal(["modules"], person.Manage.Select(i => i.Key));

        // the host's seam knows the Razor pages of the application
        await using var app = new TestApp(db: null, sample: true);
        var pages = app.Services.GetRequiredService<IMenuPages>();
        Assert.True(pages.Exists("/Index"));
        Assert.True(pages.Exists("/Settings/Index"));
        Assert.True(pages.Exists("/Settings/Connections/Index"));
        Assert.False(pages.Exists("/Settings/Nowhere"));
    }

    [Fact]
    public async Task A_badge_that_fails_does_not_break_the_menu()
    {
        var counted = new CountingBadge("/shop/Quotes", MenuBadge.Count(120, MenuBadgeTone.Warn, "offen"));
        var kit = new MenuKit(on: ["shop", "stock"], badges: [new BrokenBadge("/shop"), counted, new CountingBadge("/stock", MenuBadge.Dot())]);
        var actor = TestActors.Person(Company, ShopModule.Read);

        var menu = await kit.BuildAsync(actor);
        var quotes = Assert.Single(menu.AllItems, i => i.Href == "/shop/Quotes");
        Assert.Equal(new MenuBadgeDto("99+", MenuBadgeTone.Warn, "offen"), quotes.Badge);
        Assert.Null(Assert.Single(menu.AllItems, i => i.Href == "/shop").Badge);

        // the badge of an item that is not shown is not asked
        Assert.DoesNotContain(menu.AllItems, i => i.Href == "/stock");

        // asked once in 30 seconds per person and company
        await kit.BuildAsync(actor);
        Assert.Equal(1, counted.Calls);
        kit.Clock.Advance(TimeSpan.FromSeconds(31));
        await kit.BuildAsync(actor);
        Assert.Equal(2, counted.Calls);
        await kit.BuildAsync(actor with { PersonId = 99 });
        Assert.Equal(3, counted.Calls);

        // after a change in the company everybody there is asked anew, elsewhere nothing changed
        kit.Badges.Forget(Company + 1);
        await kit.BuildAsync(actor);
        Assert.Equal(3, counted.Calls);
        kit.Badges.Forget(Company);
        await kit.BuildAsync(actor);
        await kit.BuildAsync(actor with { PersonId = 99 });
        Assert.Equal(5, counted.Calls);
    }

    [Fact]
    public async Task The_entries_of_New_follow_the_modules_and_the_rights()
    {
        var kit = new MenuKit(on: ["shop", "stock"]);
        var entries = await kit.CreateAsync(TestActors.Person(Company, ShopModule.Write));
        Assert.Equal(["/shop/Edit"], entries.Select(e => e.Href));
        Assert.Equal("shop", entries[0].ModuleId);

        Assert.Empty(await kit.CreateAsync(TestActors.Person(Company)));
        Assert.Equal(["/shop/Edit", "/money/Edit"], (await new MenuKit(on: ["shop", "money"]).CreateAsync(TestActors.Admin(Company))).Select(e => e.Href));
        Assert.Empty(await kit.CreateAsync(BizActor.Nobody));
    }

    [Fact]
    public async Task A_core_entry_of_another_package_takes_its_place()
    {
        var kit = new MenuKit(on: ["shop"], more: [new KernelMenuEntry("tasks", "kernel.Menu.Today", "/Tasks/Index", "check", null, MenuPlace.Top, 20)]);
        var menu = await kit.BuildAsync(TestActors.Admin(Company));
        Assert.Equal(["/", "/Tasks"], menu.Top.Select(i => i.Href));
        Assert.Equal("/", KernelMenuEntry.HrefOf("/Index"));
        Assert.Equal("/Settings", KernelMenuEntry.HrefOf("/Settings/Index"));
        Assert.Equal("/Settings/Modules", KernelMenuEntry.HrefOf("/Settings/Modules"));
    }

    private static string[] Hrefs(MenuDto menu, ModuleArea area) => [.. menu.Groups.Single(g => g.Area == area).Items.Select(i => i.Href)];

    private static MenuItemDto Item(string key, string href, string[]? also = null) => new(key, key, href, "home", "kernel", null, [], also ?? []);

    private static MenuItemDto Parent(string key, string href, params MenuItemDto[] children) => new(key, key, href, "home", "kernel", null, children, []);

    // ------------------------------------------------------------------------------------------------------------- the modules of the menu

    /// <summary>Sales: two entries (the later one first by its order), one of them for every member.</summary>
    private sealed class ShopModule : BizModule
    {
        public const string Read = "shop.orders.read";
        public const string Write = "shop.orders.write";

        public override string Id => "shop";

        public override ModuleTier Tier => ModuleTier.Core;

        public override ModuleArea Area => ModuleArea.Sales;

        public override void Describe(ModuleBuilder module) => module
            .Menu(new MenuEntry("shop.Menu.Orders", "/shop", "store", Read, 20), new MenuEntry("shop.Menu.Quotes", "/shop/Quotes", "file-text", null, 10))
            .Create("shop.New", "/shop/Edit", "plus", Write, 10);
    }

    /// <summary>Goods: an entry with a right, and a parent whose only child needs another right.</summary>
    private sealed class StockModule : BizModule
    {
        public const string Read = "stock.items.read";
        public const string Secret = "stock.items.secret";

        public override string Id => "stock";

        public override ModuleTier Tier => ModuleTier.Core;

        public override ModuleArea Area => ModuleArea.Goods;

        public override void Describe(ModuleBuilder module) => module
            .Menu(
                new MenuEntry("stock.Menu.Items", "/stock", "box", Read, 10),
                new MenuEntry("stock.Menu.More", "/stock/More", "layers", Read, 20, [
                    new MenuEntry("stock.Menu.Secret", "/stock/More/Secret", "lock", Secret, 1, [new MenuEntry("stock.Menu.Deeper", "/stock/More/Secret/Deeper", "lock")]),
                ]));
    }

    /// <summary>Finance: an extension.</summary>
    private sealed class MoneyModule : BizModule
    {
        public override string Id => "money";

        public override ModuleTier Tier => ModuleTier.Extension;

        public override ModuleArea Area => ModuleArea.Finance;

        public override void Describe(ModuleBuilder module) => module
            .Menu(new MenuEntry("money.Menu.Payments", "/money", "currency"))
            .Create("money.New", "/money/Edit", "plus", order: 20);
    }

    private sealed class ReversedAreas : IMenuAreas
    {
        public Task<IReadOnlyList<MenuArea>> AreasAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<MenuArea>>(
        [
            new(ModuleArea.Finance, "kernel.Menu.Today"),
            new(ModuleArea.Operations, "kernel.Area.Operations"),
            new(ModuleArea.Goods, "kernel.Area.Goods"),
            new(ModuleArea.Sales, "kernel.Area.Sales"),
        ]);
    }

    private sealed class WithoutStock : IMenuAreas
    {
        public Task<IReadOnlyList<MenuArea>> AreasAsync(CancellationToken ct) => new FixedMenuAreas().AreasAsync(ct);

        public Task<IReadOnlySet<string>> LeftOutAsync(IReadOnlyCollection<string> on, CancellationToken ct) =>
            Task.FromResult<IReadOnlySet<string>>(on.Contains("stock") ? new HashSet<string>() : new HashSet<string> { "shop.Menu.Quotes" });
    }

    private sealed class OrdersFirst : IMenuAreas
    {
        public Task<IReadOnlyList<MenuArea>> AreasAsync(CancellationToken ct) => new FixedMenuAreas().AreasAsync(ct);

        public Task<IReadOnlyList<string>> FirstAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(["not.There", "shop.Menu.Orders"]);
    }

    private sealed class QuotesInOperations : IMenuAreas
    {
        public Task<IReadOnlyList<MenuArea>> AreasAsync(CancellationToken ct) => new FixedMenuAreas().AreasAsync(ct);

        public Task<IReadOnlyDictionary<string, ModuleArea>> MovedAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, ModuleArea>>(new Dictionary<string, ModuleArea> { ["shop.Menu.Quotes"] = ModuleArea.Operations });
    }

    private sealed class Pages(params string[] pages) : IMenuPages
    {
        public bool Exists(string page) => pages.Contains(page);
    }

    private sealed class CountingBadge(string href, MenuBadge badge) : IMenuBadge
    {
        public int Calls { get; private set; }

        public string Href => href;

        public Task<MenuBadge?> GetAsync(CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<MenuBadge?>(badge);
        }
    }

    private sealed class BrokenBadge(string href) : IMenuBadge
    {
        public string Href => href;

        public Task<MenuBadge?> GetAsync(CancellationToken ct) => throw new InvalidOperationException("the count is broken");
    }

    /// <summary>A <see cref="MenuService"/> over the three modules (registered money, stock, shop) and the kernel's entries, without a database.</summary>
    private sealed class MenuKit
    {
        private readonly FixedModules _modules;
        private readonly IMenuAreas _areas;
        private readonly IMenuPages _pages;
        private readonly IReadOnlyList<IMenuBadge> _badges;
        private readonly IReadOnlyList<KernelMenuEntry> _entries;

        public MenuKit(string[] on, IMenuAreas? areas = null, IMenuPages? pages = null, IMenuBadge[]? badges = null, KernelMenuEntry[]? more = null)
        {
            _modules = new FixedModules([new MoneyModule(), new StockModule(), new ShopModule()], on);
            _areas = areas ?? new FixedMenuAreas();
            _pages = pages ?? new EveryMenuPage();
            _badges = badges ?? [];
            _entries = [.. ShellServices.Entries, .. more ?? []];
        }

        public FakeTimeProvider Clock { get; } = new(BizFactory.Start);

        public MenuBadgeCache Badges { get; } = new();

        public async Task<MenuDto> BuildAsync(BizActor actor) => await Service(actor).BuildAsync();

        public async Task<IReadOnlyList<CreateEntryDto>> CreateAsync(BizActor actor) => await Service(actor).CreateEntriesAsync();

        private MenuService Service(BizActor actor)
        {
            // the conditions of the kernel's entries; "Settings" shows for administrators here (its own condition reads the settings)
            var services = new ServiceCollection()
                .AddSingleton<AdministratorsOnly>()
                .AddSingleton<AnySettings>(_ => throw new InvalidOperationException("not here"))
                .BuildServiceProvider();
            var entries = _entries.Select(e => e.Condition == typeof(AnySettings) ? e with { Condition = typeof(AdministratorsOnly) } : e).ToList();
            return new MenuService(new Host(actor, Clock), _modules, entries, _badges, _areas, _pages, Badges, services, NullLogger<MenuService>.Instance);
        }
    }

    private sealed class Host(BizActor actor, TimeProvider clock) : IBizHost
    {
        public BizActor Actor => actor;

        public TimeProvider Clock => clock;

        public string ConnectionString => string.Empty;

        public string DataDirectory => string.Empty;

        public string BasePath => "/";

        public string Layout => "_Layout";

        public IDisposable RunAs(BizActor other) => throw new NotSupportedException();
    }

    /// <summary>The register with fixed modules, those of <c>on</c> on in every company.</summary>
    private sealed class FixedModules(IBizModule[] modules, string[] on) : IModules
    {
        public IReadOnlyList<ModuleManifest> All { get; } = [.. modules.Select(ModuleManifest.Describe)];

        public ModuleManifest Kernel { get; } = ModuleManifest.Describe(new KernelManifest());

        public ModuleManifest? Find(string? id) => All.FirstOrDefault(m => m.Id == id);

        public bool IsOn(string id, long? companyId) => companyId is not null && on.Contains(id);

        public IReadOnlyList<ModuleManifest> On(long? companyId) => [.. All.Where(m => IsOn(m.Id, companyId))];

        public IReadOnlyList<T> Contributions<T>(long? companyId) => [.. Kernel.Of<T>(), .. On(companyId).SelectMany(m => m.Of<T>())];

        public IReadOnlyList<T> AllContributions<T>() => [.. Kernel.Of<T>(), .. All.SelectMany(m => m.Of<T>())];

        public IReadOnlyList<RightDefinition> RightsOf(long? companyId) => Contributions<RightDefinition>(companyId);

        public Task<IReadOnlyList<string>> FeaturesAsync(long? companyId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }
}
