using MatBiz.Modules.Crm;
using MatBiz.Plugins.Sample;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using MatBiz.Web.Platform;

namespace MatBiz.Tests.Platform;

/// <summary>The registry checks what modules describe before anything is registered, and a plugin that is wrong never takes the application down.</summary>
public sealed class RegistryTests
{
    private sealed class Module(string id, Action<ModuleBuilder>? describe = null, string[]? dependsOn = null, string version = "1.0.0") : MatBizModule
    {
        public override string Id => id;

        public override string Name => "Test " + id;

        public override string Version => version;

        public override IReadOnlyList<string> DependsOn => dependsOn ?? [];

        public override void Describe(ModuleBuilder module) => describe?.Invoke(module);
    }

    private static ModuleRegistry Registry(params (IMatBizModule, bool, string?)[] modules)
        => new([(new PlatformCoreModule(), true, null), .. modules]);

    [Fact]
    public void The_core_and_the_crm_describe_themselves_correctly()
    {
        var registry = Registry((new CrmModule(), false, null));
        Assert.Empty(registry.Failures);
        Assert.Equal(["platform", "crm"], registry.Modules.Select(m => m.Id));
        Assert.NotNull(registry.Permission(CrmModule.Permissions.Write));
        Assert.NotNull(registry.Event(CrmModule.Events.CustomerCreated));
        Assert.Contains(registry.Databases, d => d.Schema == "crm");
    }

    [Theory]
    [InlineData("Crm")]
    [InlineData("crm module")]
    [InlineData("-crm")]
    public void A_built_in_module_with_a_wrong_id_stops_the_start(string id)
        => Assert.Throws<InvalidOperationException>(() => Registry((new Module(id), false, null)));

    [Fact]
    public void A_right_or_event_must_carry_the_prefix_of_its_module()
    {
        Assert.Throws<ArgumentException>(() => Registry((new Module("abc", m => m.Permission("crm.customers.read", "x")), false, null)));
        Assert.Throws<ArgumentException>(() => Registry((new Module("abc", m => m.Event<object>("other.thing.done", 1, "x")), false, null)));
    }

    [Fact]
    public void A_plugin_with_a_reserved_id_a_wrong_version_or_a_duplicate_right_is_left_out()
    {
        var registry = Registry(
            (new CrmModule(), false, null),
            (new Module("admin"), false, "admin"),
            (new Module("bad-version", version: "eins"), false, "bad-version"),
            (new Module("copycat", m => m.Permission("copycat.read", "x")), false, "copycat"),
            (new Module("copycat2", m => m.Event<object>("copycat2.x", 1, "y").Event<object>("copycat2.x", 1, "y")), false, "copycat2"));
        Assert.Equal(["platform", "crm", "copycat"], registry.Modules.Select(m => m.Id));
        Assert.Equal(3, registry.Failures.Count);
    }

    [Fact]
    public void Modules_come_after_the_modules_they_depend_on_and_a_missing_dependency_is_refused()
    {
        var registry = Registry((new HelloModule(), false, HelloModule.ModuleId), (new CrmModule(), false, null));
        Assert.Equal(["platform", "crm", "sample-hello"], registry.Modules.Select(m => m.Id));

        var without = Registry((new HelloModule(), false, HelloModule.ModuleId));
        Assert.DoesNotContain(without.Modules, m => m.Id == HelloModule.ModuleId);
        Assert.Contains(without.Failures, f => f.Message.Contains("crm", StringComparison.Ordinal));
    }

    [Fact]
    public void A_menu_entry_must_point_into_the_area_of_its_module()
        => Assert.Throws<InvalidOperationException>(() => Registry((new Module("abc", m => m.Menu("X", 1, new MenuEntry("Fremd", "/crm/Customers", "users"))), false, null)));

    [Fact]
    public void A_module_that_is_off_has_its_dependents_off_too_and_the_core_is_always_on()
    {
        var registry = Registry((new CrmModule(), false, null), (new HelloModule(), false, HelloModule.ModuleId));
        Assert.True(registry.IsEnabled("platform", null));
        Assert.False(registry.IsEnabled("crm", null));
        Assert.True(registry.IsEnabled("crm", 1));
        Assert.True(registry.IsEnabled("sample-hello", 1));
    }

    [Fact]
    public void The_rights_of_a_user_follow_the_defaults_of_the_modules()
    {
        var registry = Registry((new CrmModule(), false, null));
        var permissions = new PermissionService(registry, null!);
        Assert.True(permissions.RoleHas(PlatformRole.User, CrmModule.Permissions.Read));
        Assert.False(permissions.RoleHas(PlatformRole.User, CrmModule.Permissions.Delete));
        Assert.True(permissions.RoleHas(PlatformRole.Admin, CrmModule.Permissions.Delete));
        Assert.False(permissions.RoleHas(PlatformRole.Anonymous, CrmModule.Permissions.Read));
        Assert.False(permissions.RoleHas(PlatformRole.User, "crm.unknown"));
    }
}
