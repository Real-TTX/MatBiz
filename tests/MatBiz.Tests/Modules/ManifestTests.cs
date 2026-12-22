using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Modules;

namespace MatBiz.Tests.Modules;

/// <summary>The checks of the manifests (port of <c>RegistryTests</c>): a module that describes itself wrongly stops the start, and says why.</summary>
public sealed class ManifestTests
{
    [Theory]
    [InlineData("Abc")]
    [InlineData("ab c")]
    [InlineData("-abc")]
    [InlineData("ab-c")]
    [InlineData("1abc")]
    [InlineData("kernel")]
    [InlineData("settings")]
    [InlineData("api")]
    public void A_module_with_a_wrong_or_reserved_id_stops_the_start(string id)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Registry(new Module(id)));
        Assert.Contains($"Module '{id}'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_test_modules_and_the_sample_describe_themselves_correctly()
    {
        var registry = Registry([.. ModuleFactory.Usual, new Sample.SampleModule()]);
        Assert.Equal(["alpha", "beta", "gamma", "sample"], registry.All.Select(m => m.Id));
        Assert.Equal("kernel", registry.Kernel.Id);
        Assert.Contains(registry.AllContributions<Kernel.Events.EventDefinition>(), e => e.Type == ModuleEvents.Enabled);
    }

    [Fact]
    public void A_right_or_feature_must_carry_the_prefix_of_its_module()
    {
        Fails("the right 'other.things.read'", new Module("abc", m => m.Right("other.things.read", "x", RightLevel.Viewer)));
        Fails("the right 'abc.Things.read'", new Module("abc", m => m.Right("abc.Things.read", "x", RightLevel.Viewer)));
        Fails("the right 'abc.things-read'", new Module("abc", m => m.Right("abc.things-read", "x", RightLevel.Viewer)));
        Fails("the right 'abc.", new Module("abc", m => m.Right("abc." + new string('x', 64), "x", RightLevel.Viewer)));
        Fails("the feature 'other.chat'", new Module("abc", m => m.Feature("other.chat")));
        Fails("the event 'other.thing.done'", new Module("abc", m => m.Event<object>("other.thing.done", 1, "x")));
        Fails("the number range 'invoice'", new Module("abc", m => m.NumberRange("invoice", "x", "{n}")));

        var fine = Registry(new Module("abc", m => m.Right("abc.things_all.read", "x", RightLevel.Viewer).Feature("abc.chat").Event<object>("abc.thing.done", 1, "x")));
        Assert.Equal(["abc.things_all.read"], fine.AllContributions<RightDefinition>().Select(r => r.Key));
    }

    [Fact]
    public void A_menu_entry_must_point_into_the_area_of_its_module()
    {
        Fails("the menu entry 'abc.Menu.Foreign'", new Module("abc", m => m.Menu(new MenuEntry("abc.Menu.Foreign", "/crm/Customers", "users"))));
        Fails("the menu entry 'abc.Menu.Child'", new Module("abc", m => m.Menu(new MenuEntry("abc.Menu.Top", "/abc", "users", Children: [new MenuEntry("abc.Menu.Child", "/abcd", "x")]))));
        Fails("the entry 'abc.New' of the menu New", new Module("abc", m => m.Create("abc.New", "/other/Edit", "plus")));
        Fails("the record type 'abc.thing'", new Module("abc", m => m.RecordType("abc.thing", "x", "x", "/abc/Details")));

        Registry(new Module("abc", m => m
            .Menu(new MenuEntry("abc.Menu.Top", "/abc", "users", Children: [new MenuEntry("abc.Menu.Child", "/abc/List?x=1", "x")]))
            .Create("abc.New", "/abc/Edit", "plus")
            .RecordType("abc.thing", "x", "x", "/abc/Details?id={id}")));
    }

    [Fact]
    public void Modules_come_after_the_modules_they_require_and_a_missing_or_circular_requirement_is_refused()
    {
        var registry = Registry(new BetaModule(), new GammaModule(), new AlphaModule());
        Assert.Equal(["alpha", "beta", "gamma"], registry.All.Select(m => m.Id));
        var chain = Registry(new Module("cc", requires: ["bb"]), new Module("bb", requires: ["aa"]), new Module("aa"));
        Assert.Equal(["aa", "bb", "cc"], chain.All.Select(m => m.Id));

        Fails("it requires the module 'alpha', which is not installed", new BetaModule());
        Fails("its requirements go round in a circle (xx -> yy -> xx)", new Module("xx", requires: ["yy"]), new Module("yy", requires: ["xx"]));
        Fails("it names itself in Requires", new Module("xx", requires: ["xx"]));
        Fails("it names itself in Uses", new Module("xx", uses: ["xx"]));
        Fails("'nothing' in Uses is no id of ModuleIds", new Module("xx", uses: ["nothing"]));

        // Uses may name a module of the catalogue that is not installed; Requires may not
        Registry(new Module("xx", uses: [ModuleIds.Contacts]));
        Fails("it requires the module 'contacts', which is not installed", new Module("xx", requires: [ModuleIds.Contacts]));
    }

    [Fact]
    public void A_duplicate_id_schema_or_right_is_refused()
    {
        Fails("Module 'alpha': the id is used by 2 modules", new AlphaModule(), new AlphaModule());
        Fails("the schema 'abc' is declared 2 times", new Module("abc", m => m.Database<AlphaDbContext>().Database<BetaDbContext>()));
        Fails("the right 'abc.read' is declared 2 times", new Module("abc", m => m.Right("abc.read", "x", RightLevel.Viewer).Right("abc.read", "y", RightLevel.Staff)));
        Fails("the feature 'abc.chat' is declared 2 times", new Module("abc", m => m.Feature("abc.chat").Feature("abc.chat")));
    }

    [Fact]
    public void A_read_contract_without_an_empty_implementation_stops_the_start()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ModuleRegistry([ModuleManifest.Describe(new AlphaModule()), ModuleManifest.Describe(new BetaModule())], [], [], null));
        Assert.Contains("the read contract IBetaReader has no empty implementation", error.Message, StringComparison.Ordinal);
        Registry(new AlphaModule(), new BetaModule());
    }

    [Fact]
    public void Every_problem_is_named_at_once()
    {
        var problems = ModuleRules.Problems([ModuleManifest.Describe(new Module("Bad", m => m.Right("x", "x", RightLevel.Viewer))), ModuleManifest.Describe(new Module("ok", requires: ["nope"]))]);
        Assert.Equal(3, problems.Count);
    }

    /// <summary>The register of <paramref name="modules"/> with the empty implementation of beta's contract.</summary>
    internal static ModuleRegistry Registry(params IBizModule[] modules) =>
        new([.. modules.Select(ModuleManifest.Describe)], [], [new ContractFallback(typeof(IBetaReader), typeof(NoBetaReader))], null);

    private static void Fails(string reason, params IBizModule[] modules)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Registry(modules));
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    /// <summary>A module for one test.</summary>
    private sealed class Module(string id, Action<ModuleBuilder>? describe = null, string[]? requires = null, string[]? uses = null) : BizModule
    {
        public override string Id => id;

        public override ModuleTier Tier => ModuleTier.Extension;

        public override ModuleArea Area => ModuleArea.Operations;

        public override IReadOnlyList<string> Requires => requires ?? [];

        public override IReadOnlyList<string> Uses => uses ?? [];

        public override void Describe(ModuleBuilder module) => describe?.Invoke(module);
    }
}
