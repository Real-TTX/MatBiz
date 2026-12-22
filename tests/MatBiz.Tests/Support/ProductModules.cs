using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Modules;

namespace MatBiz.Tests.Support;

/// <summary>
/// The modules of the product next to the tests (contacts, documents …; not the sample module, not the test modules): tests of the kernel that
/// look at "every module" leave them out, so a new module does not change what those tests see. A test of a module looks at its own.
/// </summary>
public static class ProductModules
{
    private static readonly Lazy<IReadOnlyList<IBizModule>> Found = new(() => ModuleDiscovery.Find(AppContext.BaseDirectory, development: false));

    private static readonly Lazy<HashSet<string>> FoundIds = new(() => new HashSet<string>(Found.Value.Select(m => m.Id), StringComparer.Ordinal));

    /// <summary>The ids of the product's modules.</summary>
    public static IReadOnlySet<string> Ids => FoundIds.Value;

    /// <summary>The core modules of the product (on with "own choice").</summary>
    public static IReadOnlyList<IBizModule> Core => [.. Found.Value.Where(m => m.Tier == ModuleTier.Core)];

    /// <summary>The extensions of the product (off until somebody switches them on; staff, E-13).</summary>
    public static IReadOnlyList<IBizModule> Extensions => [.. Found.Value.Where(m => m.Tier == ModuleTier.Extension)];

    /// <summary>
    /// Whether <paramref name="id"/> belongs to a module of the product: the module itself or anything with its prefix (a right, a record type,
    /// a tile, an event).
    /// </summary>
    public static bool Owns(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        var dot = id.IndexOf('.', StringComparison.Ordinal);
        return Ids.Contains(dot < 0 ? id : id[..dot]);
    }

    /// <summary>Whether <paramref name="type"/> (a DbContext, a service) comes from the assembly of a module of the product.</summary>
    public static bool Owns(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return Found.Value.Any(m => m.GetType().Assembly == type.Assembly);
    }

    /// <summary><paramref name="ids"/> without what belongs to the product's modules.</summary>
    public static IEnumerable<string> Without(IEnumerable<string> ids) => ids.Where(id => !Owns(id));
}
