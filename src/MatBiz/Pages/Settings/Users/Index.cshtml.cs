using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Settings.Users;

/// <summary>Everybody who can sign in (<c>/Settings/Users</c>): a list with search, filters and a pager; only for an administrator (the folder's convention).</summary>
internal sealed class IndexModel(IAccounts accounts) : UiPageModel
{
    public const int PageSize = 25;

    [BindProperty(SupportsGet = true, Name = "q")]
    public string? Search { get; set; }

    /// <summary><c>admin</c>, <c>user</c> or nothing.</summary>
    [BindProperty(SupportsGet = true, Name = "role")]
    public string? Role { get; set; }

    /// <summary><c>active</c>, <c>inactive</c> or nothing.</summary>
    [BindProperty(SupportsGet = true, Name = "status")]
    public string? Status { get; set; }

    [BindProperty(SupportsGet = true, Name = "page")]
    public int PageNumber { get; set; } = 1;

    public PageResult<AccountListItemDto> Accounts { get; private set; } = new([], 0, 0, 1, PageSize);

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync()
    {
        var role = Role switch { "admin" => AccountRole.Admin, "user" => AccountRole.User, _ => (AccountRole?)null };
        var status = Status is "active" or "inactive" ? Status : null;
        Accounts = await accounts.ListAsync(new AccountQuery(Search, role, status is null ? null : status == "active", new PageQuery(PageNumber, PageSize)), Ct);
        Toolbar = new ToolbarModel
        {
            Id = "users",
            Action = "/Settings/Users",
            Label = Text.T("account.Users.Title"),
            Search = Search,
            Filters =
            [
                new FilterField("role", Text.T("account.Field.Role"), [new FilterOption("admin", Text.T("account.Role.Admin")), new FilterOption("user", Text.T("account.Role.User"))], role is null ? null : Role),
                new FilterField("status", Text.T("account.Users.Status"), [new FilterOption("active", Text.T("account.Users.Active")), new FilterOption("inactive", Text.T("account.Users.Inactive"))], status),
            ],
            Total = Accounts.Total,
            Matching = Accounts.Matching,
            Noun = Text.T("account.Users.Noun"),
            NounOne = Text.T("account.Users.NounOne"),
        };
        Pager = new PagerModel { Page = Accounts.Page, PageSize = Accounts.PageSize, Total = Accounts.Matching, Url = Toolbar.UrlWithPage };
        return Page();
    }
}
