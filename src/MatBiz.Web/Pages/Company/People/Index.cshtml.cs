using MatBiz.Contracts.Lists;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company.People;

/// <summary>The persons of the company with their roles (<c>/Company/People</c>), with search and pager.</summary>
[RequireRight(KernelRights.RolesManage)]
public sealed class IndexModel(IBizHost host, PeopleService people) : AccessPageModel(host)
{
    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    [BindProperty(SupportsGet = true, Name = "q")]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true, Name = "page")]
    public int PageNumber { get; set; } = 1;

    public PageResult<CompanyPersonListItemDto> People { get; private set; } = new([], 0, 0, 1, PageSize);

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        People = await people.ListAsync(new PeopleQuery(Search, new PageQuery(PageNumber, PageSize)), ct);
        Toolbar = new ToolbarModel
        {
            Id = "people",
            Action = "/Company/People",
            Label = Text.T("rights.People.Title"),
            Search = Search,
            Total = People.Total,
            Matching = People.Matching,
            Noun = Text.T("rights.People.Noun"),
            NounOne = Text.T("rights.People.NounOne"),
        };
        Pager = new PagerModel { Page = People.Page, PageSize = People.PageSize, Total = People.Matching, Url = Toolbar.UrlWithPage };
        return Page();
    }
}
