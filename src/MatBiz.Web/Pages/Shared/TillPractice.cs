using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Editions;
using MatBiz.Pos.Business;

namespace MatBiz.Web.Pages.Shared;

/// <summary>Which industries bring a till that is only for practice (E-10): the choice of the industry of a new company says so before there is a company.</summary>
public sealed class TillPractice(EditionCatalog catalog, SaleService sales)
{
    /// <summary>The ids of the industries with a till, when nobody signs its receipts in <paramref name="country"/> (null: the country of a new company).</summary>
    public IReadOnlySet<string> EditionsIn(string? country) =>
        sales.IsPracticeIn(country) ? catalog.All.Where(e => e.Modules.On.Contains(ModuleIds.Pos)).Select(e => e.Id).ToHashSet(StringComparer.Ordinal) : new HashSet<string>();
}
