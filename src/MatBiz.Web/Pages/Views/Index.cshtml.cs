using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Lists;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Pages.Views;

/// <summary>
/// The saved views of the person (<c>/Views</c>, K-12), by list: each opens its list, each has its page to change it. <c>?list=</c> shows the
/// views of one list. Lists of modules that are off are left out (their views stay).
/// </summary>
public sealed class IndexModel(SavedViewService views, ListCatalog lists) : PageModel
{
    /// <summary>Only the views of this list.</summary>
    [BindProperty(SupportsGet = true, Name = "list")]
    public string? ListId { get; set; }

    /// <summary>The lists with views, each with its views in their order.</summary>
    public IReadOnlyList<(ListLink List, IReadOnlyList<SavedViewDto> Views)> Groups { get; private set; } = [];

    /// <summary>The one list asked for (<see cref="ListId"/>), also without views; null for all.</summary>
    public ListLink? Only { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        var all = await views.AllAsync(ct);
        var known = await lists.AllAsync(ct);
        Only = known.FirstOrDefault(l => l.Definition.Id == ListId);
        Groups = [.. known
            .Where(l => Only is null || l == Only)
            .Select(l => (l, (IReadOnlyList<SavedViewDto>)[.. all.Where(v => v.ListId == l.Definition.Id)]))
            .Where(g => g.Item2.Count > 0)];
    }

    /// <summary>The address of a view: its list with <c>?view=&lt;id&gt;</c>.</summary>
    public static string Open(ListLink list, SavedViewDto view)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(view);
        return list.Href + (list.Href.Contains('?', StringComparison.Ordinal) ? "&" : "?") + ListAddress.View + "=" + view.Id;
    }
}
