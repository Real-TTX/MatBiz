using System.Reflection;
using MatBiz.Plugins.Sample;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;

namespace MatBiz.Tests.Platform;

public sealed class SettingsTests
{
    private static readonly SettingDefinition[] Definitions =
    [
        new("prefix", "Präfix", SettingType.Text) { Max = 5, Pattern = "^[A-Z-]*$" },
        new("digits", "Stellen", SettingType.Number) { Min = 3, Max = 10, Required = true },
        new("useLimit", "Limit", SettingType.Bool),
        new("limit", "Limit (EUR)", SettingType.Number) { Required = true, ShowIf = "useLimit", Min = 0 },
        new("mode", "Modus", SettingType.Select) { Options = [new("a", "A"), new("b", "B")] },
        new("hook", "Adresse", SettingType.Url),
    ];

    private static Dictionary<string, string> Check(params (string Key, string? Value)[] values)
        => SettingsService.Validate(Definitions, values.ToDictionary(v => v.Key, v => v.Value), tenantLevel: false);

    [Fact]
    public void Valid_values_pass() => Assert.Empty(Check(("prefix", "K-"), ("digits", "5"), ("useLimit", "true"), ("limit", "1000"), ("mode", "b"), ("hook", "https://x.test")));

    [Fact]
    public void Each_rule_of_a_definition_is_checked_on_the_server()
    {
        var errors = Check(("prefix", "toolong"), ("digits", "2"), ("mode", "c"), ("hook", "ftp://x"));
        Assert.Equal(["digits", "hook", "mode", "prefix"], errors.Keys.Order());
    }

    [Fact]
    public void A_dependent_field_is_required_only_when_it_is_shown()
    {
        Assert.DoesNotContain("limit", Check(("digits", "5"), ("useLimit", "false")).Keys);
        Assert.Contains("limit", Check(("digits", "5"), ("useLimit", "true,false")).Keys);
    }

    [Fact]
    public void On_the_level_of_a_tenant_an_empty_value_means_the_global_one()
        => Assert.Empty(SettingsService.Validate(Definitions, new Dictionary<string, string?> { ["digits"] = "" }, tenantLevel: true));
}

public sealed class PluginTests
{
    private static PluginManifest Manifest(Action<PluginManifest>? change = null)
    {
        var m = new PluginManifest { Id = "acme-hello", Name = "Hallo", Version = "1.0.0", Platform = ">=1.0 <2.0", EntryAssembly = "Acme.Hello.dll" };
        change?.Invoke(m);
        return m;
    }

    [Fact]
    public void The_manifest_of_the_sample_plugin_is_valid()
    {
        var path = Path.Combine(Root(), "plugins", "MatBiz.Plugins.Sample", "plugin.json");
        Assert.Empty(PluginManifest.Parse(File.ReadAllText(path)).Validate());
        var remote = Path.Combine(Root(), "plugins", "remote-sample", "plugin.json");
        Assert.Empty(PluginManifest.Parse(File.ReadAllText(remote)).Validate());
    }

    [Fact]
    public void A_plugin_for_another_platform_version_is_refused()
        => Assert.Contains(Manifest(m => m.Platform = ">=2.0").Validate(), e => e.Contains("Plattform", StringComparison.Ordinal));

    [Theory]
    [InlineData("api")]
    [InlineData("Acme")]
    [InlineData("a_b")]
    public void A_reserved_or_wrong_id_is_refused(string id) => Assert.NotEmpty(Manifest(m => m.Id = id).Validate());

    [Fact]
    public void A_remote_plugin_needs_an_address_and_an_assembly_plugin_its_dll()
    {
        Assert.NotEmpty(Manifest(m => { m.Kind = PluginKind.Remote; m.BaseUrl = "ftp://x"; }).Validate());
        Assert.NotEmpty(Manifest(m => m.EntryAssembly = "../evil.dll").Validate());
    }

    [Fact]
    public void The_sample_plugin_passes_the_static_check()
    {
        var dll = typeof(HelloModule).Assembly.Location;
        Assert.Empty(PluginInspector.Inspect(new Dictionary<string, byte[]> { [Path.GetFileName(dll)] = File.ReadAllBytes(dll) }));
    }

    [Fact]
    public void An_assembly_that_knows_the_host_or_starts_processes_is_refused()
    {
        // The tests reference the host (MatBiz.Web) and use System.Diagnostics.Process below: both are forbidden in a plugin.
        GC.KeepAlive(new System.Diagnostics.ProcessStartInfo("nichts"));
        var dll = Assembly.GetExecutingAssembly().Location;
        var problems = PluginInspector.Inspect(new Dictionary<string, byte[]> { [Path.GetFileName(dll)] = File.ReadAllBytes(dll) });
        Assert.Contains(problems, p => p.Contains("MatBiz.Web", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("Process", StringComparison.Ordinal));
        Assert.Contains(PluginInspector.Inspect(new Dictionary<string, byte[]> { ["native.dll"] = [0x4D, 0x5A, 0, 0] }), p => p.Contains("native.dll", StringComparison.Ordinal));
    }

    [Fact]
    public void The_hash_of_a_folder_changes_with_every_byte()
    {
        var folder = Directory.CreateTempSubdirectory("mb-hash-").FullName;
        File.WriteAllText(Path.Combine(folder, "a.txt"), "eins");
        var first = PluginService.HashFolder(folder);
        Assert.Equal(first, PluginService.HashFolder(folder));
        File.WriteAllText(Path.Combine(folder, "a.txt"), "zwei");
        Assert.NotEqual(first, PluginService.HashFolder(folder));
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void A_webhook_signature_verifies_only_its_body_and_secret()
    {
        var secret = WebhookSignature.NewSecret();
        var sig = WebhookSignature.Sign(secret, "1700000000", "{\"a\":1}");
        Assert.StartsWith("sha256=", sig);
        Assert.True(WebhookSignature.Verify(secret, "1700000000", "{\"a\":1}", sig));
        Assert.False(WebhookSignature.Verify(secret, "1700000000", "{\"a\":2}", sig));
        Assert.False(WebhookSignature.Verify(WebhookSignature.NewSecret(), "1700000000", "{\"a\":1}", sig));
    }

    /// <summary>The folder of the repository (the tests run in bin/...).</summary>
    public static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MatBiz.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("MatBiz.slnx not found above " + AppContext.BaseDirectory);
    }
}
