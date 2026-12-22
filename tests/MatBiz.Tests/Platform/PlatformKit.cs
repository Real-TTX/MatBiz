using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Platform;
using MatBiz.Tests.Support;
using MatPlatform;
using MatUi.Razor;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Tests.Platform;

/// <summary>
/// The app of the platform tests (C-01): <c>MAT_API_KEY</c> and a MatSMTP of the variables (<c>MATSMTP_HOST</c>, <c>MATSMTP_PASSWORD</c>), the extension module
/// <see cref="PlatformTestModule"/> (off until a test switches it on, with two rights, an entry of the menu "New" and a value of its own) and a list widget
/// <c>todos</c> with twelve rows (<see cref="TwelveTodos"/> in place of the one of K-17).
/// </summary>
public sealed class PlatformFactory : BizFactory
{
    /// <summary>The key of the platform.</summary>
    public const string ApiKey = "test-key-of-the-platform";

    /// <summary>The password of the MatSMTP of the variables: it never leaves the app.</summary>
    public const string SmtpPassword = "smtp-secret-of-the-test";

    /// <summary>The key of the MatAi of the variables: it never leaves the app.</summary>
    public const string AiKey = "ai-key-of-the-test";

    public PlatformFactory()
        : base(services =>
        {
            services.AddBizModule(new PlatformTestModule());
            // the kernel's own widget (K-17) makes way for twelve rows of its own
            services.RemoveAll<IPlatformListSource>();
            services.AddPlatformListSource<TwelveTodos>();
        })
    {
    }

    protected override IReadOnlyDictionary<string, string?> StartVariables { get; } = new Dictionary<string, string?>
    {
        [MatPlatformSettings.ApiKeyVariable] = ApiKey,
        ["MATSMTP_HOST"] = "smtp.example.test",
        ["MATSMTP_PASSWORD"] = SmtpPassword,
        ["MATAI_URL"] = "https://ai.example.test",
        ["MATAI_KEY"] = AiKey,
    };

    /// <summary>A client of the platform with the key.</summary>
    public HttpClient Platform()
    {
        var client = ApiClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", ApiKey);
        return client;
    }

    /// <summary>The icons of MatUi's sprite as the app has it in its web root.</summary>
    public IReadOnlySet<string> Icons() => PlatformIcons.Of(Services);
}

/// <summary>The icons of MatUi's sprite of a running app.</summary>
public static class PlatformIcons
{
    public static IReadOnlySet<string> Of(IServiceProvider services)
    {
        var sprite = services.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider.GetFileInfo(UiAssets.Sprite);
        Assert.True(sprite.Exists && sprite.PhysicalPath is not null, UiAssets.Sprite);
        return MatPlatformValidator.ReadSprite(sprite.PhysicalPath!);
    }
}

/// <summary>An extension (off until switched on) with two rights, an entry of the menu "New" and a value for the platform.</summary>
public sealed class PlatformTestModule : BizModule
{
    public const string ModuleId = "plat";
    public const string Read = "plat.things.read";
    public const string Manage = "plat.things.manage";

    public override string Id => ModuleId;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 950;

    public override void Describe(ModuleBuilder module) => module
        .Right(Read, "plat.Right.Read", RightLevel.Viewer)
        .Right(Manage, "plat.Right.Manage", RightLevel.Manager, "plat.Right.Manage.Hint")
        .Create("plat.Create.Thing", "/plat/new", "plus", Read);

    public override void ConfigureServices(IServiceCollection services, ModuleContext context) =>
        services.AddPlatformStateSource<PlatformTestValues>();
}

/// <summary>The value of <see cref="PlatformTestModule"/>: there only while the module is on somewhere.</summary>
public sealed class PlatformTestValues : IPlatformStateSource
{
    public string Module => PlatformTestModule.ModuleId;

    public Task<IReadOnlyList<PlatformValue>> ReadAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<PlatformValue>>([new PlatformValue("platThings", "plat.Value.Things", PlatformValueKinds.Number, "box", 7L)]);
}

/// <summary>The list widget <c>todos</c> as K-17 will bring it, with twelve rows (a kind and a number each).</summary>
public sealed class TwelveTodos : IPlatformListSource
{
    public string Id => "todos";

    public string Module => string.Empty;

    public string LabelKey => "plat.Widget.Todos";

    public string Icon => "list-checks";

    public string Url => "/";

    public Task<IReadOnlyList<PlatformListRow>> ReadAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<PlatformListRow>>([.. Enumerable.Range(1, 12).Select(i => new PlatformListRow("plat.Todo.Row", i) { Icon = "check", Level = "info" })]);
}
