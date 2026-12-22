using MatBiz.Contracts.Records;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Pages;

/// <summary>
/// The search over every module (K-13): <c>/Search?q=</c> shows a group per kind of record the one who acts may read, in the modules that are
/// on; <c>?handler=Suggest</c> answers the search field of the header bar (<c>data-search-url</c>, MatUi FORM-23); <c>?handler=Records&amp;type=</c>
/// answers the picker of a reference field (<c>data-source-url</c>, MatUi FORM-25). Every member of a company may search; each kind keeps its right.
/// </summary>
public sealed class SearchModel(ISearch search) : PageModel
{
    /// <summary>What was searched, as it was typed.</summary>
    public string Q { get; private set; } = string.Empty;

    /// <summary>The hits.</summary>
    public SearchResultDto Result { get; private set; } = SearchResultDto.Empty;

    /// <summary>The toolbar with the search field.</summary>
    public ToolbarModel Toolbar { get; private set; } = null!;

    public async Task OnGetAsync(string? q, CancellationToken ct)
    {
        Q = q?.Trim() ?? string.Empty;
        Result = await search.SearchAsync(Q, RecordSearch.PerType, ct);
        Toolbar = new ToolbarModel
        {
            Id = "search",
            Action = "/Search",
            Label = Text.T("search.Title"),
            Search = Q,
            SearchPlaceholder = Text.T("search.Placeholder"),
            Noun = Text.T("search.Noun"),
            NounOne = Text.T("search.NounOne"),
            Total = Result.Count,
            Matching = Result.Count,
        };
    }

    /// <summary>The suggestions of the header bar: <c>{ groups: [ { name, items: [ { title, text, href, icon, kind, id } ] } ] }</c>, at most eight hits.</summary>
    public async Task<IActionResult> OnGetSuggestAsync(string? q, CancellationToken ct)
    {
        var result = await search.SuggestAsync(q, ct);
        return new JsonResult(new
        {
            groups = result.Groups.Select(g => new
            {
                name = g.Title,
                items = g.Items.Select(i => new
                {
                    title = i.Title,
                    text = i.Subtitle ?? string.Empty,
                    href = i.Href,
                    icon = i.Icon,
                    kind = i.Record.Type,
                    id = i.Record.Id,
                }),
            }),
        });
    }

    /// <summary>The records of one kind for a reference field: <c>{ items: [ { value, name, description } ], more: false }</c>.</summary>
    public async Task<IActionResult> OnGetRecordsAsync(string? type, string? q, CancellationToken ct)
    {
        var hits = string.IsNullOrEmpty(type) ? [] : await search.InTypeAsync(type, q, RecordSearch.PerType, ct);
        return new JsonResult(new
        {
            items = hits.Select(h => new { value = h.Record.Id.ToString("D"), name = h.Title, description = h.Subtitle ?? string.Empty }),
            more = false,
        });
    }
}
