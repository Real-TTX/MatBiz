using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Pages.Settings;

/// <summary>
/// The audit log of the company (<c>/Settings/Audit</c>): who changed what when. Search by person, action, record and correlation id; filter by
/// module, kind and period; newest first, 50 a page; the changed fields unfold under an entry. Only with <see cref="KernelRights.AuditRead"/>.
/// </summary>
[RequireRight(KernelRights.AuditRead)]
public sealed class AuditModel(AuditTrail trail, IBizHost host) : PageModel
{
    /// <summary>The periods of the filter and how far back each goes.</summary>
    public static readonly IReadOnlyDictionary<string, TimeSpan> Periods = new Dictionary<string, TimeSpan>(StringComparer.Ordinal)
    {
        ["day"] = TimeSpan.FromDays(1),
        ["week"] = TimeSpan.FromDays(7),
        ["month"] = TimeSpan.FromDays(30),
        ["year"] = TimeSpan.FromDays(365),
    };

    /// <summary>The kinds of the filter.</summary>
    public static readonly IReadOnlyList<string> Kinds = [.. AuditTrail.DataActions, AuditQuery.OtherKind];

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public IReadOnlyList<AuditEntryDto> Entries { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!host.Actor.Has(KernelRights.AuditRead))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var search = ListQuery.Text(Request, "q");
        var sources = await trail.SourcesAsync(ct);
        var source = ListQuery.Choice(Request, "source", [.. sources]);
        var kind = ListQuery.Choice(Request, "kind", [.. Kinds]);
        var period = ListQuery.Choice(Request, "period", [.. Periods.Keys]);
        DateTimeOffset? from = period is null ? null : host.Clock.GetUtcNow() - Periods[period];

        var page = await trail.SearchAsync(new AuditQuery(search, source, kind, from, null, new PageQuery(ListQuery.Page(Request))), ct);
        Entries = page.Items;
        Toolbar = new ToolbarModel
        {
            Id = "audit",
            Action = "/Settings/Audit",
            Label = Text.T("audit.Title"),
            Search = search,
            SearchPlaceholder = Text.T("audit.Search"),
            Noun = Text.T("audit.Noun"),
            NounOne = Text.T("audit.NounOne"),
            Total = page.Total,
            Matching = page.Matching,
            Filters =
            [
                new FilterField("source", Text.T("audit.Filter.Source"), [.. sources.Select(s => new FilterOption(s, s))], source),
                new FilterField("kind", Text.T("audit.Filter.Kind"), [.. Kinds.Select(k => new FilterOption(k, Text.T("audit.Kind." + k)))], kind),
                new FilterField("period", Text.T("audit.Filter.Period"), [.. Periods.Keys.Select(p => new FilterOption(p, Text.T("audit.Period." + p)))], period),
            ],
        };
        Pager = new PagerModel { Page = page.Page, PageSize = page.PageSize, Total = page.Matching, Url = Toolbar.UrlWithPage };
        return Page();
    }
}
