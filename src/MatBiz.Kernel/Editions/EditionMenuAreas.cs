using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Shell;

namespace MatBiz.Kernel.Editions;

/// <summary>
/// The areas of the menu in the order of the company's industry (<c>menu.areaOrder</c>), replacing the fixed order of K-11; without an
/// industry (or with "own choice") the fixed order. The titles stay the keys of the kernel (<c>kernel.Area.Operations</c>): an industry
/// renames an area through its <c>terms</c> ("Baustellen" in the trades).
/// </summary>
internal sealed class EditionMenuAreas(IBizHost host, EditionState state, EditionCatalog catalog) : IMenuAreas
{
    public async Task<IReadOnlyList<MenuArea>> AreasAsync(CancellationToken ct)
    {
        var fixedAreas = FixedMenuAreas.Areas;
        if (host.Actor.CompanyId is not { } company
            || await state.EditionOfAsync(company, ct) is not { Length: > 0 } id
            || catalog.Find(id)?.AreaOrder is not { } order)
        {
            return fixedAreas;
        }

        return [.. order.Select(area => fixedAreas.First(a => a.Area == area))];
    }
}
