using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Home;

/// <summary>A tile made for this call, with its declaration and its place among the declarations.</summary>
/// <param name="Tile">The tile.</param>
/// <param name="Definition">Its declaration.</param>
/// <param name="ModuleOrder">The place of its module (the kernel first).</param>
/// <param name="Index">The place of its declaration among those of the modules.</param>
internal sealed record MadeTile(ITile Tile, TileDefinition Definition, int ModuleOrder, int Index);

/// <summary>Makes the tiles of the manifests in the scope of the call (K-18); a tile that cannot be made is logged and left out.</summary>
internal sealed class HomeTiles(IModules modules, IServiceProvider services, ILogger<HomeTiles> logger)
{
    /// <summary>The tiles of the kernel and of the modules that are on in <paramref name="companyId"/>.</summary>
    public IReadOnlyList<MadeTile> On(long companyId) => Make(modules.Contributions<TileDefinition>(companyId));

    /// <summary>The ids of the tiles of the kernel and of every installed module (on or off).</summary>
    public IReadOnlySet<string> InstalledIds() =>
        Make(modules.AllContributions<TileDefinition>()).Select(t => t.Tile.Id).ToHashSet(StringComparer.Ordinal);

    private List<MadeTile> Make(IReadOnlyList<TileDefinition> definitions)
    {
        var made = new List<MadeTile>();
        for (var i = 0; i < definitions.Count; i++)
        {
            var definition = definitions[i];
            try
            {
                made.Add(new MadeTile(RecordParts.Make<ITile>(services, definition.Implementation), definition, RecordParts.OrderOf(modules, definition.ModuleId), i));
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "The tile {Tile} of module {Module} cannot be made and is left out", definition.Implementation.Name, definition.ModuleId);
            }
        }

        return made;
    }
}
