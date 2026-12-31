using MatBiz.Contracts.Modules;

namespace MatBiz.Kernel.Shell;

/// <summary>An area of the menu as the company sees it: its place and the text key of its title.</summary>
/// <param name="Area">The area.</param>
/// <param name="TitleKey">The text key of its title.</param>
public sealed record MenuArea(ModuleArea Area, string TitleKey);

/// <summary>
/// The order and the titles of the areas of the menu for the one who acts (a seam: K-06 lays the words and the order of the company's
/// industry over them, "Baustellen" for Operations in the trades). Every area appears once.
/// </summary>
public interface IMenuAreas
{
    /// <summary>The areas in the order of the menu.</summary>
    Task<IReadOnlyList<MenuArea>> AreasAsync(CancellationToken ct);

    /// <summary>
    /// The entries (their text keys) the menu leaves out while the modules <paramref name="on"/> are the ones that are on (B-02); none unless the
    /// company's industry names some. Only the menu: the pages stay, with their rights.
    /// </summary>
    Task<IReadOnlySet<string>> LeftOutAsync(IReadOnlyCollection<string> on, CancellationToken ct) => Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());

    /// <summary>
    /// The entries (their text keys) that stand first in their area, in this order (B-03); every other one follows in the order its module gave it. None unless the
    /// company's industry names some.
    /// </summary>
    Task<IReadOnlyList<string>> FirstAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>
    /// The entries (their text keys) that stand in another area than the one of their module (B-04), with that area. None unless the company's industry names some.
    /// </summary>
    Task<IReadOnlyDictionary<string, ModuleArea>> MovedAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, ModuleArea>>(new Dictionary<string, ModuleArea>());
}

/// <summary>The fixed order of the areas: Sales, Goods, Finance, Operations.</summary>
internal sealed class FixedMenuAreas : IMenuAreas
{
    /// <summary>The areas in their fixed order.</summary>
    public static IReadOnlyList<MenuArea> Areas { get; } =
    [
        new(ModuleArea.Sales, "kernel.Area.Sales"),
        new(ModuleArea.Goods, "kernel.Area.Goods"),
        new(ModuleArea.Finance, "kernel.Area.Finance"),
        new(ModuleArea.Operations, "kernel.Area.Operations"),
    ];

    public Task<IReadOnlyList<MenuArea>> AreasAsync(CancellationToken ct) => Task.FromResult(Areas);
}
