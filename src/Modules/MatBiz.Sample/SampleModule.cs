using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Sample.Business;
using MatBiz.Sample.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Sample;

/// <summary>
/// The sample module (id <c>sample</c>): what every module's manifest looks like. Only in development and tests (<c>Modules:Sample</c>); a
/// core module, so it is on in a company until somebody switches it off.
/// </summary>
[DevelopmentModule]
public sealed class SampleModule : BizModule
{
    /// <summary>The right to write notes.</summary>
    public const string NotesWrite = "sample.notes.write";

    /// <summary>The feature the client sees while the module is on.</summary>
    public const string NotesFeature = "sample.notes";

    public override string Id => ModuleIds.Sample;

    public override string Icon => "file-text";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 900;

    public override void Describe(ModuleBuilder module) => module
        .Database<SampleDbContext>()
        .Right(NotesWrite, "sample.Right.NotesWrite", RightLevel.Staff)
        .Menu(new MenuEntry("sample.Menu.Notes", "/sample", "file-text", Order: 10))
        .Feature(NotesFeature);

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new SampleService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<SampleDbContext>()));
        services.AddDemoData<SampleDemo>();
    }
}
