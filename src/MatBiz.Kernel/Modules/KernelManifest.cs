using MatBiz.Contracts.Modules;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// The manifest of the kernel (ARCHITECTURE 4.1): not a switchable module, but it declares itself with the same builder under the id
/// <c>kernel</c> (rights <c>kernel.*</c>, events <c>kernel.*</c>). It is <see cref="IModules.Kernel"/>, always on, never in
/// <see cref="IModules.All"/>. Another package of the kernel adds its part with <c>services.DescribeKernel(…)</c> instead of changing this file.
/// </summary>
internal sealed class KernelManifest : BizModule
{
    /// <summary>The id of the kernel.</summary>
    public const string ModuleId = "kernel";

    public override string Id => ModuleId;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 0;

    public override void Describe(ModuleBuilder module) => module
        .Event<ModuleEventPayload>(ModuleEvents.Enabled, ModuleEvents.Version, "kernel.Event.ModuleEnabled")
        .Event<ModuleEventPayload>(ModuleEvents.Disabled, ModuleEvents.Version, "kernel.Event.ModuleDisabled")
        .On<ModuleStateHandler>(ModuleEvents.Enabled)
        .On<ModuleStateHandler>(ModuleEvents.Disabled);
}
