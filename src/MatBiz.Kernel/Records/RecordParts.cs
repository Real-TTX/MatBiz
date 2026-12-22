using MatBiz.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Records;

/// <summary>
/// The contributions of the modules that are on, made in the scope of the call: what <see cref="RecordManifest"/> declared, in the order of the
/// modules (<see cref="IBizModule.Order"/>, then the order of the declarations). A class is taken from the container when its module registered
/// it, else built from its public constructor.
/// </summary>
internal static class RecordParts
{
    /// <summary>The declarations of kind <typeparamref name="TDefinition"/> of the modules that are on in <paramref name="companyId"/>, ordered.</summary>
    public static IReadOnlyList<TDefinition> Of<TDefinition>(IModules modules, long? companyId, Func<TDefinition, string> moduleOf) =>
        [.. modules.Contributions<TDefinition>(companyId)
            .Select((d, i) => (Definition: d, Index: i))
            .OrderBy(x => OrderOf(modules, moduleOf(x.Definition)))
            .ThenBy(x => x.Index)
            .Select(x => x.Definition)];

    /// <summary>The place of <paramref name="moduleId"/> among the modules (the kernel first).</summary>
    public static int OrderOf(IModules modules, string moduleId) =>
        moduleId == modules.Kernel.Id ? int.MinValue : modules.Find(moduleId)?.Module.Order ?? int.MaxValue;

    /// <summary>An instance of <paramref name="type"/> in <paramref name="services"/>.</summary>
    public static T Make<T>(IServiceProvider services, Type type) =>
        (T)ActivatorUtilities.GetServiceOrCreateInstance(services, type);
}
