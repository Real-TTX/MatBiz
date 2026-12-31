using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Shell;

namespace MatBiz.Kernel.Editions;

/// <summary>
/// The areas of the menu in the order of the company's industry (<c>menu.areaOrder</c>), replacing the fixed order of K-11; without an
/// industry (or with "own choice") the fixed order. The titles stay the keys of the kernel (<c>kernel.Area.Operations</c>): an industry
/// renames an area through its <c>terms</c> ("Baustellen" in the trades). It also says what the menu leaves out while a module is off
/// (<c>menu.without</c>, B-02): a service company without a stock has no use for "Wareneingang"; and which entries stand first in their area
/// (<c>menu.first</c>, B-03): the building sites before the projects in the trades; and which stand in another area than their module
/// (<c>menu.move</c>, B-04): the production orders under "Fertigung" in a factory.
/// </summary>
internal sealed class EditionMenuAreas(IBizHost host, EditionState state, EditionCatalog catalog) : IMenuAreas
{
    public async Task<IReadOnlyList<MenuArea>> AreasAsync(CancellationToken ct)
    {
        var fixedAreas = FixedMenuAreas.Areas;
        return (await EditionAsync(ct))?.AreaOrder is { } order ? [.. order.Select(area => fixedAreas.First(a => a.Area == area))] : fixedAreas;
    }

    public async Task<IReadOnlySet<string>> LeftOutAsync(IReadOnlyCollection<string> on, CancellationToken ct) =>
        (await EditionAsync(ct))?.MenuWithout.Where(w => !on.Contains(w.Key, StringComparer.Ordinal)).SelectMany(w => w.Value).ToHashSet(StringComparer.Ordinal)
        ?? new HashSet<string>(StringComparer.Ordinal);

    public async Task<IReadOnlyList<string>> FirstAsync(CancellationToken ct) => (await EditionAsync(ct))?.MenuFirst ?? [];

    public async Task<IReadOnlyDictionary<string, ModuleArea>> MovedAsync(CancellationToken ct) => (await EditionAsync(ct))?.MenuMoved ?? new Dictionary<string, ModuleArea>();

    /// <summary>The industry of the company of the one who acts; null without one and with "own choice".</summary>
    private async Task<EditionFile?> EditionAsync(CancellationToken ct) =>
        host.Actor.CompanyId is { } company && await state.EditionOfAsync(company, ct) is { Length: > 0 } id ? catalog.Find(id) : null;
}
