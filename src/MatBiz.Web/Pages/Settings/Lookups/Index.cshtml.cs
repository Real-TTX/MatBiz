using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Lookups;

/// <summary>
/// The value lists of the company (<c>/Settings/Lookups</c>): those the modules that are on bring and the company's own, each with its own page
/// (<c>/Settings/Lookups/List</c>). Only with <see cref="KernelRights.LookupsManage"/>.
/// </summary>
public sealed class IndexModel(IBizHost host, LookupService lookups) : SettingsPageModel(host)
{
    /// <summary>The lists that match the search.</summary>
    public IReadOnlyList<LookupListDto> Lists { get; private set; } = [];

    public ToolbarModel Toolbar { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.LookupsManage) is { } refused)
        {
            return refused;
        }

        var all = await lookups.ListsAsync(ct);
        var search = ListQuery.Text(Request, "q");
        Lists = string.IsNullOrEmpty(search)
            ? all
            : [.. all.Where(l => l.Label.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                                 || l.Key.Contains(search, StringComparison.OrdinalIgnoreCase)
                                 || l.Values.Any(v => v.Label.Contains(search, StringComparison.CurrentCultureIgnoreCase)))];
        Toolbar = new ToolbarModel
        {
            Id = "lookups",
            Action = "/Settings/Lookups",
            Label = Text.T("fields.Lookups.Title"),
            Search = search,
            SearchPlaceholder = Text.T("fields.Lookups.Search"),
            Noun = Text.T("fields.Lookups.Noun"),
            NounOne = Text.T("fields.Lookups.NounOne"),
            Total = all.Count,
            Matching = Lists.Count,
        };
        return Page();
    }
}
