using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Companies;

/// <summary>Every company of the installation (<c>/Settings/Companies</c>): a list with search, a filter for active and inactive ones and a pager; only for an administrator.</summary>
public sealed class IndexModel(IBizHost host, CompanyService companies) : UiPageModel
{
    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    [BindProperty(SupportsGet = true, Name = "q")]
    public string? Search { get; set; }

    /// <summary><c>active</c>, <c>inactive</c> or nothing.</summary>
    [BindProperty(SupportsGet = true, Name = "status")]
    public string? Status { get; set; }

    [BindProperty(SupportsGet = true, Name = "page")]
    public int PageNumber { get; set; } = 1;

    public PageResult<CompanyListItemDto> Companies { get; private set; } = new([], 0, 0, 1, PageSize);

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!host.Actor.IsAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var status = Status is "active" or "inactive" ? Status : null;
        bool? active = status is null ? null : status == "active";
        Companies = await companies.ListAsync(new CompanyQuery(Search, active, new PageQuery(PageNumber, PageSize)), ct);
        Toolbar = new ToolbarModel
        {
            Id = "companies",
            Action = "/Settings/Companies",
            Label = Text.T("company.List.Title"),
            Search = Search,
            Filters =
            [
                new FilterField("status", Text.T("company.List.Status"), [new FilterOption("active", Text.T("company.List.Active")), new FilterOption("inactive", Text.T("company.List.Inactive"))], status),
            ],
            Total = Companies.Total,
            Matching = Companies.Matching,
            Noun = Text.T("company.List.Noun"),
            NounOne = Text.T("company.List.NounOne"),
        };
        Pager = new PagerModel { Page = Companies.Page, PageSize = Companies.PageSize, Total = Companies.Matching, Url = Toolbar.UrlWithPage };
        return Page();
    }
}
